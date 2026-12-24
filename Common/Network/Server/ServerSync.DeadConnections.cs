using System;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Server.ConnectionLogging;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings.Setting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Server;

/// <summary>
///     A client whose machine or network is gone says nothing, and TCP alone can take a quarter of an hour (with data
///     waiting to be sent to it) or hours (with none) to notice. DEAD_CONNECTION_SECONDS (90) does it sooner, in two
///     ways. Keepalive probes on every connection close the ones with nothing waiting. A sweep closes the ones with
///     data waiting, and only where the system says when the other end last acknowledged anything (Linux): an
///     application may say nothing on TCP for three minutes and never be heard on UDP, but a machine that is there
///     and reachable keeps acknowledging. So nobody is closed for being quiet:
///     <list type="bullet">
///         <item>heard on UDP before: closed when UDP, TCP data and TCP acknowledgements are all that old</item>
///         <item>
///             never heard on UDP: twice as long, as after a cut TCP may take a while to retry and there is no UDP ping
///             to say sooner that the client is back
///         </item>
///         <item>
///             a connection that has not said who it is after that long is not a client: closed on any system
///         </item>
///         <item>connections from the server's own machine are left alone</item>
///     </list>
/// </summary>
public partial class ServerSync
{
    /// <summary>Below this a client that is there could be closed: a UDP ping every 15 s, and some slack.</summary>
    private const int LeastDeadAfterSeconds = 60;

    private const int SweepEveryMs = 5000;

    internal const int KeepAliveIdleSeconds = 15;
    internal const int KeepAliveEverySeconds = 5;

    // the most Linux takes: asked for more, it keeps its own count, which with these intervals closes far too soon
    private const int MostKeepAliveProbes = 127;
    private const int LongestKeepAliveEverySeconds = 32767;

    private Timer _sweep;
    private int _sweeping;

    /// <summary>DEAD_CONNECTION_SECONDS, as it was when the server started; 0: never.</summary>
    internal int DeadAfterSeconds { get; set; }

    private void ReadDeadConnectionSetting()
    {
        var seconds = Limit(ServerSettingsKeys.DEAD_CONNECTION_SECONDS);
        DeadAfterSeconds = seconds == 0 ? 0 : Math.Max(seconds, LeastDeadAfterSeconds);
    }

    private void StartSweeping()
    {
        if (DeadAfterSeconds == 0) return;

        _sweep = new Timer(_ => CloseDeadConnections(), null, SweepEveryMs, SweepEveryMs);
    }

    private void StopSweeping()
    {
        _sweep?.Dispose();
        _sweep = null;
    }

    /// <summary>
    ///     Probes a connection that has been quiet, so that the system closes it once the probes have gone unanswered
    ///     for the rest of the time.
    /// </summary>
    internal void SetKeepAlive(Socket socket)
    {
        if (DeadAfterSeconds == 0 || socket == null) return;

        // the probes are further apart for a long time, so that there are never too many
        var rest = DeadAfterSeconds - KeepAliveIdleSeconds;
        var every = Math.Clamp((rest - 1) / MostKeepAliveProbes + 1, KeepAliveEverySeconds,
            LongestKeepAliveEverySeconds);

        try
        {
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, KeepAliveIdleSeconds);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, every);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount,
                Math.Min(rest / every, MostKeepAliveProbes));
        }
        catch (SocketException ex)
        {
            // an old system: the connection keeps the times it has
            LogRepeated(LogKind.SocketError, text => Logger.Warn(ex, text), "Unable to set the keepalive times");
        }
        catch (ObjectDisposedException)
        {
            // closed by another thread already
        }
    }

    internal void CloseDeadConnections()
    {
        // one sweep at a time
        if (DeadAfterSeconds == 0 || Interlocked.Exchange(ref _sweeping, 1) != 0) return;

        try
        {
            foreach (var session in Sessions.Values.OfType<SRSClientSession>())
                try
                {
                    CloseIfDead(session);
                }
                catch (Exception ex)
                {
                    LogRepeated(LogKind.HandlingError, text => Logger.Error(ex, text),
                        "Exception looking for dead connections");
                }
        }
        finally
        {
            Interlocked.Exchange(ref _sweeping, 0);
        }
    }

    private void CloseIfDead(SRSClientSession session)
    {
        if (session.IsClosed) return;

        var address = session.RemoteEndPoint?.Address;
        if (address == null || GatewayPolicy.IsLoopback(address)) return;

        var now = Clock();
        var limit = DeadAfterSeconds * 1000L;

        if (session.SRSGuid == null)
        {
            if (now - session.OpenedAt <= limit) return;

            LogRepeated(LogKind.SilentConnection, Logger.Info,
                $"Closing a connection that never said who it is - IP {address}");
            session.Drop();
            return;
        }

        // cheap first: nearly every connection has been heard lately one way or the other
        var heard = _clients.TryGetValue(session.SRSGuid, out var client) && client.ClientSession == session.Id
            ? client.LastUdpHeard
            : 0;
        if (heard == 0) limit *= 2;

        var silence = now - session.LastDataAt;
        if (heard != 0) silence = Math.Min(silence, now - heard);
        if (silence <= limit) return;

        // no way to tell (not Linux): leave it to the system
        if (!session.TryGetTcpSilence(out var tcpSilence) || tcpSilence <= limit) return;

        LogRepeated(LogKind.DeadConnection, Logger.Info,
            $"Closing a connection not heard from for {Math.Min(silence, tcpSilence) / 1000} s - IP {address}");
        session.SetCloseReason(ConnectionCloseReason.Timeout);
        session.Drop();
    }
}
