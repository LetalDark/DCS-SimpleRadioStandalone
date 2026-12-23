using Ciribob.DCS.SimpleRadio.Standalone.Common.Helpers;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.Player;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Models;

public class NetworkMessage
{
    public enum MessageType
    {
        UPDATE, //META Data update - No Radio Information
        PING,
        SYNC,
        RADIO_UPDATE, //Only received server side
        SERVER_SETTINGS,
        CLIENT_DISCONNECT, // Client disconnected
        VERSION_MISMATCH,
        EXTERNAL_AWACS_MODE_PASSWORD, // Received server side to "authenticate"/pick side for external AWACS mode
        EXTERNAL_AWACS_MODE_DISCONNECT // Received server side on "voluntary" disconnect by the client (without closing the server connection)
        ,
        GATEWAY_CLIENT_FULL_UPDATE,
        GATEWAY_CLIENT_METADATA_UPDATE,
        GATEWAY_CLIENT_DISCONNECT,

        // Sent by the server just before it closes a connection on purpose (kick, ban), so the client can tell the
        // player why. Appended at the end: the type is a number on the wire and older clients, which do not know it,
        // log "unknown" and carry on (the connection is closed right after anyway).
        DISCONNECT_NOTICE
    }

    public enum DisconnectReasonCode
    {
        KICKED, // an administrator kicked the client
        BANNED, // an administrator banned the client (the IP goes to banned.txt)
        BANNED_ON_CONNECT // the client connected from a banned IP
    }

    // Source-generated metadata, so that native (NativeAOT) builds can read and write messages too: reflection-based JSON
    // doesn't work there. Reflection stays as the fallback.
    private static readonly IJsonTypeInfoResolver NetworkResolver =
        JsonTypeInfoResolver.Combine(NetworkMessageJsonContext.Default, new DefaultJsonTypeInfoResolver());

    private static readonly JsonSerializerOptions JsonSerializerSettings = new()
    {
        // strip out things not required for the TCP sync
        TypeInfoResolver = NetworkResolver
            .WithAddedModifier(JsonNetworkPropertiesResolver.StripNetworkIgnored)
            .WithAddedModifier(JsonNetworkPropertiesResolver.StripClientVersion),
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        IncludeFields = true,
    };

    private static readonly JsonSerializerOptions DecodeOptions = new()
    {
        TypeInfoResolver = NetworkResolver,
        IncludeFields = true,
    };

    public static NetworkMessage Decode(string json) => JsonSerializer.Deserialize<NetworkMessage>(json, DecodeOptions);

    public SRClientBase Client { get; set; }

    public MessageType MsgType { get; set; }

    public List<SRClientBase> Clients { get; set; }

    public Dictionary<string, string> ServerSettings { get; set; }

    public string ExternalAWACSModePassword { get; set; }

    public string Version { get; set; }

    // Informative full version of the client program (for SC-Radio, as in its About tab: "2.4.1.0-sc.19"). Sent by
    // the client with its messages, never by the server; the server only keeps the one in the first message of a
    // client and treats it as a label: it takes no decision from it. `Version` above is what the server checks.
    public string ClientVersion { get; set; }

    // Only set on DISCONNECT_NOTICE.
    public DisconnectReasonCode? DisconnectReason { get; set; }

    public string Encode()
    {
        Version = UpdaterChecker.VERSION;
        return JsonSerializer.Serialize(this, JsonSerializerSettings) + "\n";
    }
}

[JsonSourceGenerationOptions(IncludeFields = true)]
[JsonSerializable(typeof(NetworkMessage))]
internal partial class NetworkMessageJsonContext : JsonSerializerContext
{
}
