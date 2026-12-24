using System.Collections.Generic;
using System.Net;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Server;

/// <summary>
///     How many connections are open from each address. An IPv4 address is the same one when it arrives mapped in
///     IPv6, and an address with no connection left is forgotten.
/// </summary>
internal sealed class ConnectionsByAddress
{
    private readonly Dictionary<IPAddress, int> _open = new();

    /// <summary>One more from that address; returns how many there are now.</summary>
    public int Add(IPAddress address)
    {
        address = Unmapped(address);

        lock (_open)
        {
            _open.TryGetValue(address, out var count);
            return _open[address] = count + 1;
        }
    }

    public void Remove(IPAddress address)
    {
        address = Unmapped(address);

        lock (_open)
        {
            if (!_open.TryGetValue(address, out var count)) return;

            if (count > 1) _open[address] = count - 1;
            else _open.Remove(address);
        }
    }

    public int Count(IPAddress address)
    {
        address = Unmapped(address);

        lock (_open)
        {
            return _open.GetValueOrDefault(address);
        }
    }

    /// <summary>How many addresses have a connection open.</summary>
    public int Addresses
    {
        get
        {
            lock (_open)
            {
                return _open.Count;
            }
        }
    }

    private static IPAddress Unmapped(IPAddress address)
    {
        return address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
    }
}
