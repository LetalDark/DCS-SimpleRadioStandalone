using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings.Setting;
using NLog;
using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Server;

/// <summary>
///     POST /eam/passwords: changes the External AWACS Mode passwords while the server runs.
///     The passwords travel in the JSON body, never in the URL (the URL is logged), and are never logged or
///     echoed back. Clients that are already connected are not touched: the new passwords only apply to the
///     next attempt to enter EAM.
///     Body: {"blue":"...","red":"..."} (aliases "azul"/"roja"). Each one is optional but at least one is needed;
///     a missing one stays as it is, and "red": "" turns the red password off.
/// </summary>
public static class EamPasswordChange
{
    public const int MaxBodyBytes = 4096;
    public const int MaxPasswordLength = 128;

    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    public sealed class Body
    {
        [JsonPropertyName("blue")] public string Blue { get; set; }
        [JsonPropertyName("red")] public string Red { get; set; }
        [JsonPropertyName("azul")] public string Azul { get; set; }
        [JsonPropertyName("roja")] public string Roja { get; set; }
    }

    public sealed class Result
    {
        public int StatusCode { get; init; }

        /// <summary>
        ///     JSON response. Never contains a password
        /// </summary>
        public object Data { get; init; }
    }

    /// <summary>
    ///     Why a password is not acceptable, or null if it is. An empty password is only valid where
    ///     <paramref name="allowEmpty" /> says so (red: empty = off)
    /// </summary>
    public static string Validate(string password, bool allowEmpty)
    {
        if (password == null) return "Password must be a string";
        if (password.Length == 0) return allowEmpty ? null : "Password cannot be empty";
        if (password.Length > MaxPasswordLength) return $"Password is longer than {MaxPasswordLength} characters";
        if (password != password.Trim()) return "Password cannot start or end with spaces";
        if (password.Contains(',')) return "Password cannot contain commas";
        if (password.Any(char.IsControl)) return "Password cannot contain control characters";

        // server.cfg is read with SharpConfig: a value inside braces is an array (reading it throws) and quotes
        // at the ends of a value are dropped, so those would not be the password that was sent
        if (password.StartsWith('{') && password.EndsWith('}')) return "Password cannot be wrapped in braces";
        if (password.StartsWith('"') || password.EndsWith('"')) return "Password cannot start or end with a double quote";

        return null;
    }

    /// <summary>
    ///     Applies the request body to the settings (in memory first, then server.cfg).
    ///     400: invalid body or password (nothing changes), 500: changed in memory but server.cfg was not written
    /// </summary>
    public static Result Apply(ServerSettingsStore settings, string body)
    {
        Body parsed;
        try
        {
            parsed = string.IsNullOrWhiteSpace(body) ? null : JsonSerializer.Deserialize<Body>(body, JsonOptions);
        }
        catch (JsonException)
        {
            // The exception text is not logged or returned: it could carry part of the body
            return Error(400, "Body is not valid JSON with string values");
        }

        if (parsed == null) return Error(400, "Body must be a JSON object like {\"blue\":\"...\",\"red\":\"...\"}");

        if (parsed.Blue != null && parsed.Azul != null && parsed.Blue != parsed.Azul)
            return Error(400, "Both \"blue\" and \"azul\" were sent with different values");
        if (parsed.Red != null && parsed.Roja != null && parsed.Red != parsed.Roja)
            return Error(400, "Both \"red\" and \"roja\" were sent with different values");

        var blue = parsed.Blue ?? parsed.Azul;
        var red = parsed.Red ?? parsed.Roja;

        if (blue == null && red == null) return Error(400, "Send at least \"blue\" or \"red\"");

        if (blue != null)
        {
            var problem = Validate(blue, false);
            if (problem != null) return Error(400, problem, "blue");
        }

        if (red != null)
        {
            var problem = Validate(red, true);
            if (problem != null) return Error(400, problem, "red");
        }

        var oldBlue = settings.GetExternalAWACSModeSetting(ServerSettingsKeys.EXTERNAL_AWACS_MODE_BLUE_PASSWORD)
            .StringValue;
        var oldRed = settings.GetExternalAWACSModeSetting(ServerSettingsKeys.EXTERNAL_AWACS_MODE_RED_PASSWORD)
            .StringValue;

        // With the same password on both, blue always wins and red could never be used
        var finalBlue = blue ?? oldBlue;
        var finalRed = red ?? oldRed;
        if (finalBlue.Length > 0 && finalBlue == finalRed)
            return Error(400, "Blue and red cannot have the same password");

        var blueChanged = blue != null && blue != oldBlue;
        var redChanged = red != null && red != oldRed;

        var saved = settings.SetExternalAWACSModePasswords(blue, red);

        Logger.Info(
            $"HTTP: External AWACS Mode passwords updated (blue changed: {blueChanged}, red changed: {redChanged})");

        if (!saved)
            return new Result
            {
                StatusCode = 500,
                Data = new
                {
                    Error = "Changed in memory but server.cfg could not be updated",
                    BlueChanged = blueChanged,
                    RedChanged = redChanged
                }
            };

        return new Result { StatusCode = 200, Data = new { BlueChanged = blueChanged, RedChanged = redChanged } };
    }

    private static Result Error(int status, string message, string field = null)
    {
        return new Result
        {
            StatusCode = status,
            Data = field == null ? new { Error = message } : new { Error = message, Field = field }
        };
    }
}
