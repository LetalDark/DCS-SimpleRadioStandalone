using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.Player;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Network;

/// <summary>
///     SC-Radio: what Encode writes (source-generated metadata, upstream 2.5.0.0) must be what the fork wrote before with
///     reflection only, including the fork's own fields and the client version that is never passed on.
/// </summary>
[TestClass]
public class ScRadioWireFormatTests
{
    // Encode as it was in SC-Radio 2.4.1.0-sc.19: reflection, and the client version a server keeps taken out.
    private static readonly JsonSerializerOptions Before = new()
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver
        {
            Modifiers = { RemoveClientVersionFromClients }
        },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        IncludeFields = true
    };

    private static void RemoveClientVersionFromClients(JsonTypeInfo type)
    {
        if (type.Kind != JsonTypeInfoKind.Object || type.Type != typeof(SRClientBase)) return;
        for (var i = type.Properties.Count - 1; i >= 0; i--)
            if (type.Properties[i].Name == "ClientVersion")
                type.Properties.RemoveAt(i);
    }

    private static SRClientBase Client(string guid)
    {
        var radio = new PlayerRadioInfoBase { unit = "External AWACS", unitId = 100000001 };
        radio.radios[1] = new RadioBase
            { freq = 251e6, modulation = Modulation.AM, enc = true, encKey = 7, secFreq = 243e6, Name = "UHF" };

        return new SRClientBase
        {
            ClientGuid = guid,
            Name = "Pilot",
            Coalition = 2,
            RadioInfo = radio,
            LatLngPosition = new LatLngPosition { lat = 1.5, lng = 2.5, alt = 3 },
            ClientVersion = "2.4.1.0-sc.19"
        };
    }

    private static IEnumerable<object[]> Messages()
    {
        foreach (var type in System.Enum.GetValues<NetworkMessage.MessageType>())
            yield return [type];
    }

    [TestMethod]
    [DynamicData(nameof(Messages))]
    public void EveryMessageTypeIsWrittenAsBefore(NetworkMessage.MessageType type)
    {
        var message = new NetworkMessage
        {
            MsgType = type,
            Client = Client("ufYS_WlLVkmFPjqCgxz6GA"),
            Clients = new List<SRClientBase> { Client("ekQoBgYx4U-XJIOL3g0CCA") },
            ServerSettings = new Dictionary<string, string> { ["LOS_ENABLED"] = "false" },
            ExternalAWACSModePassword = "x",
            ClientVersion = "2.4.1.0-sc.19",
            DisconnectReason = NetworkMessage.DisconnectReasonCode.BANNED_ON_CONNECT
        };

        var now = message.Encode();
        var before = JsonSerializer.Serialize(message, Before) + "\n";

        Assert.IsTrue(JsonNode.DeepEquals(JsonNode.Parse(before), JsonNode.Parse(now)), $"{before}\n{now}");
        Assert.IsTrue(now.EndsWith('\n') && now.IndexOf('\n') == now.Length - 1, "one message, one line");
        // the sender's own version, once; never inside a client description
        Assert.AreEqual(1, now.Split("\"ClientVersion\"").Length - 1, now);
    }

    [TestMethod]
    public void DecodeReadsTheForkFields()
    {
        var read = NetworkMessage.Decode(
            "{\"MsgType\":12,\"Version\":\"2.4.1.0\",\"DisconnectReason\":1,\"ClientVersion\":\"2.5.0.0-sc.1\"," +
            "\"Client\":{\"ClientGuid\":\"a\",\"Name\":\"n\",\"ClientVersion\":\"inside\"}}");

        Assert.AreEqual(NetworkMessage.MessageType.DISCONNECT_NOTICE, read.MsgType);
        Assert.AreEqual(NetworkMessage.DisconnectReasonCode.BANNED, read.DisconnectReason);
        Assert.AreEqual("2.5.0.0-sc.1", read.ClientVersion);
        // read as before; the server overwrites it (see ClientVersionTests)
        Assert.AreEqual("inside", read.Client.ClientVersion);
    }

    [TestMethod]
    [DataRow("{\"MsgType\":3,\"Client\":{}}")]
    [DataRow("{\"MsgType\":3,\"Client\":{\"RadioInfo\":{},\"LatLngPosition\":{}}}")]
    [DataRow("{\"MsgType\":3,\"Client\":{\"RadioInfo\":{\"radios\":[{},null],\"iff\":{},\"ambient\":{}}}}")]
    [DataRow("{\"MsgType\":2,\"Client\":null,\"Clients\":[null],\"ServerSettings\":{}}")]
    public void DecodeKeepsTheSameDefaultsForWhatIsNotSent(string wire)
    {
        // the server acts on these values (side, radios, position): missing ones must not turn into something else
        var reflection = new JsonSerializerOptions { IncludeFields = true };
        var before = JsonSerializer.Deserialize<NetworkMessage>(wire, reflection);

        Assert.AreEqual(JsonSerializer.Serialize(before, reflection),
            JsonSerializer.Serialize(NetworkMessage.Decode(wire), reflection));
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("not json")]
    [DataRow("{")]
    [DataRow("[]")]
    [DataRow("{\"MsgType\":\"SYNC\"}")]
    [DataRow("{\"MsgType\":2,\"Client\":[]}")]
    [DataRow("{\"MsgType\":2,\"Client\":{\"Coalition\":\"two\"}}")]
    [DataRow("{\"MsgType\":2,\"Client\":{\"RadioInfo\":{\"radios\":{}}}}")]
    [DataRow("{\"MsgType\":2} {\"MsgType\":2}")]
    public void DecodeRejectsMalformedTextWithAJsonException(string wire)
    {
        Assert.ThrowsExactly<JsonException>(() => NetworkMessage.Decode(wire));
    }

    [TestMethod]
    public void DecodeRejectsVeryDeepNestingWithAJsonException()
    {
        var deep = "{\"MsgType\":2,\"Unknown\":" + new string('[', 100000) + new string(']', 100000) + "}";

        Assert.ThrowsExactly<JsonException>(() => NetworkMessage.Decode(deep));
    }
}
