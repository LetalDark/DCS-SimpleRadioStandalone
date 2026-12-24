using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Server.ConnectionLogging;

/// <summary>Why a session ended; the last field of a DISCONNECT line (see <see cref="ConnectionLogTracker.ReasonText" />).</summary>
public enum ConnectionCloseReason
{
    /// <summary>The server kicked the client (HTTP API or server UI).</summary>
    Kicked,

    /// <summary>The server banned the client's IP while it was connected.</summary>
    Banned,

    /// <summary>The client was connected when banned.txt was reloaded and its IP is now in it.</summary>
    BannedIp,

    /// <summary>
    ///     A banned IP tried to connect. Never written today: that session never identifies itself with a GUID, and
    ///     sessions without a GUID are not logged.
    /// </summary>
    RejectedBanned,

    /// <summary>The client closed the connection (it sent the end of the stream).</summary>
    ClientClosed,

    /// <summary>
    ///     The connection was cut or the client stopped answering (socket error, keep-alive, send buffer full, incoming
    ///     message too long).
    /// </summary>
    Timeout,

    /// <summary>The server stopped.</summary>
    ServerStopped
}

/// <summary>
///     What the connection log knows about one TCP session. Created when the socket opens (so the time connected
///     counts from then) and handed back to <see cref="ConnectionLogTracker" /> on every change.
/// </summary>
public sealed class ConnectionLogSession
{
    internal readonly object Lock = new();
    internal bool Closed;
    internal bool ConnectLogged;
    internal string Guid;
    internal string Ip;
    internal string ClientVersion; // the one the client had in its first message, null if it sent none
    internal string Name; // last real name seen, null while the client has not sent one
    internal string LoggedName; // the one the log has; behind Name while a RENAME is being held back
    internal DateTime OpenedUtc;
}

/// <summary>
///     Decides what goes in the connection log (one CONNECT and one DISCONNECT per client, and a RENAME when the name
///     changes in between) and formats the lines. It does not know about NLog: the lines are handed to
///     <c>writeLine</c>, which adds the date.
///
///     Line contract (after the date that NLog writes, "yyyy-MM-dd HH:mm:ss.ffff"):
///     <code>
///     CONNECT, guid, name, ip[, client version]
///     DISCONNECT, guid, name, ip, seconds connected, reason
///     RENAME, guid, new name, ip, previous name
///     EVENT, text
///     </code>
///     The reason is the last field of DISCONNECT and was added later: lines written before it have one field
///     less, so a reader must accept both. Values: expulsado, baneado, baneo-ip, rechazado-baneado, cierre,
///     timeout, servidor (see <see cref="ConnectionCloseReason" />).
///     The client version ("2.4.1.0-sc.19") was added later at the end of CONNECT, and only when the client told
///     it: a CONNECT of an older client, or of an older server, has no such field. A reader that takes the ip as
///     the last field of CONNECT reads it wrong with this one.
///     The name arrives after the connection is opened (in the SYNC or later), so CONNECT is written when the client
///     has a name. A client that leaves without ever sending one gets its CONNECT and DISCONNECT together, at the
///     moment it leaves, with an empty name. Sessions that never identify themselves (no GUID: a banned IP, a wrong
///     version, a port scan) are not logged.
///     The daily file has no size limit, so what one address can make it grow is limited: each CONNECT (with its
///     DISCONNECT) and each RENAME counts, <see cref="LinesAtOnce" /> at once and <see cref="LinesPerSecond" />
///     from then on. Past that a new connection is not logged (nor its DISCONNECT), a RENAME waits for its turn,
///     and an EVENT line says so.
/// </summary>
public sealed class ConnectionLogTracker
{
    /// <summary>What SRClientBase.Name holds when the client has no name.</summary>
    public const string NoName = "---";

    /// <summary>Plenty for a whole group behind one address coming back at the same time.</summary>
    internal const int LinesAtOnce = 100;

    internal const double LinesPerSecond = 0.5;

    private const int MostAddresses = 4096;
    private readonly Dictionary<string, (double Left, DateTime At)> _budgets = new();
    private DateTime _lastLimitNotice;

    private readonly Func<bool> _isEnabled;
    private readonly Func<DateTime> _utcNow;
    private readonly Action<string> _writeLine;

    public ConnectionLogTracker(Action<string> writeLine, Func<bool> isEnabled, Func<DateTime> utcNow = null)
    {
        _writeLine = writeLine;
        _isEnabled = isEnabled;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    public ConnectionLogSession Open(string ip)
    {
        return new ConnectionLogSession { Ip = ip ?? "", OpenedUtc = _utcNow() };
    }

    /// <summary>
    ///     Call after every message from the session, with the GUID and the name the server holds for it right now
    ///     (null if there is none yet). Cheap when nothing changed. <c>clientVersion</c> is what the server holds about
    ///     the client's version (null if none): only the first one given is kept.
    /// </summary>
    public void Update(ConnectionLogSession session, string guid, string name, string clientVersion = null)
    {
        if (session == null || guid == null) return;

        lock (session.Lock)
        {
            if (session.Closed) return;
            session.Guid ??= guid;
            if (!string.IsNullOrEmpty(clientVersion)) session.ClientVersion ??= clientVersion;

            if (!IsRealName(name)) return;

            session.Name = name;

            if (!session.ConnectLogged)
            {
                if (!_isEnabled() || !MayWrite(session.Ip)) return;
                WriteConnect(session);
            }
            else if (session.LoggedName != name)
            {
                if (!_isEnabled())
                {
                    session.LoggedName = name;
                }
                else if (MayWrite(session.Ip))
                {
                    _writeLine(
                        $"RENAME, {Field(session.Guid)}, {Field(name)}, {Field(session.Ip)}, {Field(session.LoggedName)}");
                    session.LoggedName = name;
                }
            }
        }
    }

    /// <summary>
    ///     Call once when the session ends, however it ends (the client leaves, a kick, a ban, the server stops),
    ///     saying why.
    ///     <c>name</c> is whatever the server still holds for the client, which may be empty or the no-name marker
    ///     (an EAM client that leaves EAM loses its name before the socket closes): then the last real name is used.
    /// </summary>
    public void Close(ConnectionLogSession session, string guid, string name, ConnectionCloseReason reason)
    {
        if (session == null) return;

        lock (session.Lock)
        {
            if (session.Closed) return;
            session.Closed = true;

            session.Guid ??= guid;
            if (session.Guid == null) return;

            if (IsRealName(name)) session.Name = name;

            if (!_isEnabled()) return;

            if (!session.ConnectLogged)
            {
                if (!MayWrite(session.Ip)) return;
                WriteConnect(session);
            }

            var seconds = (long)Math.Max(0, (_utcNow() - session.OpenedUtc).TotalSeconds);
            _writeLine(
                $"DISCONNECT, {Field(session.Guid)}, {Field(session.Name)}, {Field(session.Ip)}, {seconds}, {ReasonText(reason)}");
        }
    }

    /// <summary>The text of a reason in the log.</summary>
    public static string ReasonText(ConnectionCloseReason reason)
    {
        return reason switch
        {
            ConnectionCloseReason.Kicked => "expulsado",
            ConnectionCloseReason.Banned => "baneado",
            ConnectionCloseReason.BannedIp => "baneo-ip",
            ConnectionCloseReason.RejectedBanned => "rechazado-baneado",
            ConnectionCloseReason.ClientClosed => "cierre",
            ConnectionCloseReason.Timeout => "timeout",
            ConnectionCloseReason.ServerStopped => "servidor",
            _ => "cierre"
        };
    }

    public void Event(string text)
    {
        _writeLine($"EVENT, {Field(text)}");
    }

    private void WriteConnect(ConnectionLogSession session)
    {
        session.ConnectLogged = true;
        session.LoggedName = session.Name;
        var version = Field(session.ClientVersion);
        _writeLine($"CONNECT, {Field(session.Guid)}, {Field(session.Name)}, {Field(session.Ip)}" +
                   (version.Length > 0 ? ", " + version : ""));
    }

    /// <summary>Takes one line from what the address has left; false, and a notice, when it has none.</summary>
    private bool MayWrite(string ip)
    {
        lock (_budgets)
        {
            var now = _utcNow();

            if (_budgets.Count >= MostAddresses)
                foreach (var idle in _budgets.Keys.Where(key => Left(_budgets[key], now) >= LinesAtOnce).ToList())
                    _budgets.Remove(idle);

            var left = _budgets.TryGetValue(ip, out var budget) ? Left(budget, now) : LinesAtOnce;
            if (left >= 1)
            {
                _budgets[ip] = (left - 1, now);
                return true;
            }

            _budgets[ip] = (left, now);

            if (now - _lastLimitNotice >= TimeSpan.FromMinutes(1))
            {
                _lastLimitNotice = now;
                Event($"TOO MANY CHANGES FROM {ip}: SOME LINES ARE NOT WRITTEN");
            }

            return false;
        }
    }

    private static double Left((double Left, DateTime At) budget, DateTime now)
    {
        return Math.Min(LinesAtOnce, budget.Left + Math.Max(0, (now - budget.At).TotalSeconds) * LinesPerSecond);
    }

    private static bool IsRealName(string name)
    {
        return !string.IsNullOrWhiteSpace(name) && name != NoName;
    }

    /// <summary>
    ///     One value of a line. Names are typed by the client, so nothing in them may start a new line (a name with a
    ///     line break could write a line that looks real) and a comma or a quote is wrapped in quotes, like a CSV
    ///     field, so the fields still split the same way.
    /// </summary>
    public static string Field(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";

        var sb = new StringBuilder(value.Length);
        foreach (var c in value)
            sb.Append(char.IsControl(c) || c is (char)0x2028 or (char)0x2029 ? ' ' : c);

        var clean = sb.ToString().Trim();
        if (clean.IndexOfAny(new[] { ',', '"' }) >= 0) clean = "\"" + clean.Replace("\"", "\"\"") + "\"";

        return clean;
    }
}
