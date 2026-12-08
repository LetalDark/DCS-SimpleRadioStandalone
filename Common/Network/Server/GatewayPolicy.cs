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

    /// <summary>
    ///     Is the UDP packet from the same machine as the TCP connection? Same address once IPv4-mapped IPv6 is
    ///     unwrapped (the port is not compared: NAT gives TCP and UDP different ones), and any two loopback addresses
    ///     count as the same machine.
    /// </summary>
    public static bool SameMachine(IPAddress connection, IPAddress packet)
    {
        if (connection == null || packet == null) return false;

        if (connection.IsIPv4MappedToIPv6) connection = connection.MapToIPv4();
        if (packet.IsIPv4MappedToIPv6) packet = packet.MapToIPv4();

        if (IPAddress.IsLoopback(connection) && IPAddress.IsLoopback(packet)) return true;

        return connection.Equals(packet);
    }
}
