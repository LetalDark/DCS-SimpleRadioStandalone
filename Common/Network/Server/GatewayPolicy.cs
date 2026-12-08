using System.Net;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Server;

/// <summary>
///     Who may be a gateway. A client that says "Gateway" is sent every transmission, on any frequency and on either
///     side (UDPVoiceRouter), without any password: it is meant for programs running on the server's own machine, so
///     the flag is only taken from a connection that comes from there.
/// </summary>
internal static class GatewayPolicy
{
    /// <summary>True for 127.0.0.0/8 and ::1, also when they arrive as IPv4-mapped IPv6 (::ffff:127.0.0.1).</summary>
    public static bool IsLoopback(IPAddress address)
    {
        if (address == null) return false;

        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();

        return IPAddress.IsLoopback(address);
    }
}
