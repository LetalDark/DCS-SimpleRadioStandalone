using System.Collections.Generic;
using System.Linq;
using System.Net;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Server;

/// <summary>
/// Set of banned IPs shared by the server state, the TCP server and every client session.
/// Reads (one per connection) take no lock: the set is replaced as a whole on every change (copy on write),
/// so a ban, an unban or a reload from banned.txt is visible to new connections straight away
/// and a reload never leaves a moment with an empty list.
/// </summary>
public class BannedIpList
{
    private readonly object _writeLock = new();
    private volatile HashSet<IPAddress> _ips = new();

    public bool Contains(IPAddress ip)
    {
        return ip != null && _ips.Contains(ip);
    }

    public bool Add(IPAddress ip)
    {
        lock (_writeLock)
        {
            if (_ips.Contains(ip)) return false;

            _ips = new HashSet<IPAddress>(_ips) { ip };
            return true;
        }
    }

    public bool Remove(IPAddress ip)
    {
        lock (_writeLock)
        {
            if (!_ips.Contains(ip)) return false;

            var copy = new HashSet<IPAddress>(_ips);
            copy.Remove(ip);
            _ips = copy;
            return true;
        }
    }

    public void Replace(IEnumerable<IPAddress> ips)
    {
        lock (_writeLock)
        {
            _ips = new HashSet<IPAddress>(ips);
        }
    }

    public List<IPAddress> Snapshot()
    {
        return _ips.ToList();
    }
}
