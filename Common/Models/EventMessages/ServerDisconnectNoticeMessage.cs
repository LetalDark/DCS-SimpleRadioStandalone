namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Models.EventMessages;

/// <summary>The server said why it is about to close the connection (kicked, banned).</summary>
public class ServerDisconnectNoticeMessage
{
    public ServerDisconnectNoticeMessage(NetworkMessage.DisconnectReasonCode reason)
    {
        Reason = reason;
    }

    public NetworkMessage.DisconnectReasonCode Reason { get; }
}
