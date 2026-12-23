using Ciribob.DCS.SimpleRadio.Standalone.Common.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Network;

[TestClass]
public class DisconnectNoticeTests
{
    [TestMethod]
    public void NoticeCarriesTheReason()
    {
        var json = new NetworkMessage
        {
            MsgType = NetworkMessage.MessageType.DISCONNECT_NOTICE,
            DisconnectReason = NetworkMessage.DisconnectReasonCode.BANNED_ON_CONNECT
        }.Encode();

        var read = NetworkMessage.Decode(json.Trim());

        Assert.AreEqual(NetworkMessage.MessageType.DISCONNECT_NOTICE, read.MsgType);
        Assert.AreEqual(NetworkMessage.DisconnectReasonCode.BANNED_ON_CONNECT, read.DisconnectReason);
    }

    [TestMethod]
    public void OtherMessagesDoNotCarryAReason()
    {
        var json = new NetworkMessage { MsgType = NetworkMessage.MessageType.PING }.Encode();

        Assert.IsFalse(json.Contains("DisconnectReason"));
        Assert.IsNull(NetworkMessage.Decode(json.Trim()).DisconnectReason);
    }

    [TestMethod]
    public void MessageTypeIsANumberAndTheNoticeWasAppendedAtTheEnd()
    {
        // Older clients read the type as a number and treat one they do not know as "unknown": the notice must not
        // shift the numbers of the types that already existed.
        Assert.AreEqual(11, (int)NetworkMessage.MessageType.GATEWAY_CLIENT_DISCONNECT);
        Assert.AreEqual(12, (int)NetworkMessage.MessageType.DISCONNECT_NOTICE);
    }

    [TestMethod]
    public void UnknownTypeAndUnknownPropertyDoNotBreakTheReader()
    {
        // What a client or server older than the notice does with it: it is read, it is not one of the known types.
        var read = NetworkMessage.Decode(
            "{\"MsgType\":99,\"Version\":\"2.4.1.0\",\"DisconnectReason\":0,\"SomethingNew\":true}");

        Assert.IsNotNull(read);
        Assert.IsFalse(System.Enum.IsDefined(read.MsgType));
    }
}
