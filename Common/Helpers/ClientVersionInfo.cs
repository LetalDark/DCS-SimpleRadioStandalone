using System;
using System.Reflection;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Helpers;

/// <summary>
///     The informative version of a client program ("2.4.1.0-sc.19", the one in SC-Radio's About tab) that it tells
///     the server in <c>NetworkMessage.ClientVersion</c>, and how the server cleans what it receives. It is a label:
///     the numeric <c>NetworkMessage.Version</c> is still what the server checks.
/// </summary>
public static class ClientVersionInfo
{
    /// <summary>Longest version the server keeps (a real one is about 15 characters).</summary>
    public const int MaxLength = 64;

    private static string _local;

    /// <summary>The version of this program as it tells it to a server.</summary>
    public static string Local => _local ??= Informational(UpdaterChecker.VERSION);

    /// <summary>
    ///     The version of the running exe: its informational version without the git hash the SDK may add after
    ///     a "+" ("2.4.1.0-sc.19"; a release sets it from the tag), or the numeric one if it has none.
    /// </summary>
    public static string Informational(string numericVersion)
    {
        var info = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;
        return Informational(info, numericVersion);
    }

    /// <summary>The same from the text of the informational version (null or blank: use <c>numericVersion</c>).</summary>
    public static string Informational(string informationalVersion, string numericVersion)
    {
        var info = informationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            var plus = info.IndexOf('+');
            if (plus >= 0) info = info.Substring(0, plus);
        }

        return string.IsNullOrWhiteSpace(info) ? numericVersion : info;
    }

    /// <summary>
    ///     What the server keeps of a version a client sent: the text if it looks like a version (letters, digits
    ///     and . - _ + only, 1 to <see cref="MaxLength" /> characters, after trimming), else null. Anything else (a
    ///     line break, a comma, a quote, a long text) would end up in the connection log and the client list, so it is
    ///     not kept at all rather than cut or repaired.
    /// </summary>
    public static string Sanitize(string value)
    {
        if (value == null) return null;

        var text = value.Trim();
        if (text.Length == 0 || text.Length > MaxLength) return null;

        foreach (var c in text)
        {
            var allowed = c is >= '0' and <= '9' or >= 'a' and <= 'z' or >= 'A' and <= 'Z' or '.' or '-' or '_' or '+';
            if (!allowed) return null;
        }

        return text;
    }
}
