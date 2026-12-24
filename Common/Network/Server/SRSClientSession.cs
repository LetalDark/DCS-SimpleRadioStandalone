using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.EventMessages;
using Ciribob.DCS.SimpleRadio.Standalone.Common.NetCoreServer;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Server.ConnectionLogging;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Singletons;
using NLog;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Server;

public class SRSClientSession : TcpSession
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
    private readonly BannedIpList _bannedIps;

    /// <summary>
    ///     Most that can wait to be sent to one client. A SYNC reply takes about 2 KB per connected client, so this is
    ///     room for over 2000 of them; a single message larger than this still goes out when nothing else waits.
    /// </summary>
    internal const int MaxQueuedBytes = 5 * 1024 * 1024;

    private int _cutForNotReading;

    // What has been received and not yet made into messages
    private readonly IncomingLineBuffer _receiveBuffer = new();

    private readonly MessageBudget _messages = new();

    private string _ip;

    // Read once, when the connection opens: another thread may close the socket at any moment, and asking a closed
    // socket for its address throws. False until it has been read, so a failure to read it never exempts anybody
    private volatile bool _fromThisMachine;

    // The address this connection is counted under in ServerSync.OpenByAddress, until it has been given back
    private IPAddress _countedAs;

    private long _lastFullRadioSent;
    private int _port;

    // Set once the server has decided to close this connection (see DisconnectWithNotice): nothing the client sends
    // from then on is processed.
    private volatile bool _closing;

    // Set when the connection has closed, before what the server keeps of it is removed
    private volatile bool _closed;

    internal bool IsClosed => _closed;

    // the order the connections were accepted in: of two sessions of one client, the higher one is the newer
    private static long _lastOrder;

    internal long Order { get; } = Interlocked.Increment(ref _lastOrder);

    // Set when the server has decided this session no longer speaks for anybody (see Drop)
    private volatile bool _dropped;

    internal bool IsDropped => _dropped;

    /// <summary>
    ///     Closes a session that must not act on the client list again: an older connection of a client that has come
    ///     back, or a connection refused because another one holds its GUID. Nothing it sends from now on is processed.
    /// </summary>
    internal void Drop()
    {
        _dropped = true;
        _closing = true;
        Disconnect();
    }

    public ConcurrentDictionary<string, string> GatewayClients { get; set; } = new();

    /// <summary>
    ///     Where the client's TCP connection comes from. Virtual so the tests can stand in for a client on another
    ///     machine without opening sockets.
    /// </summary>
    public virtual IPEndPoint RemoteEndPoint => Socket?.RemoteEndPoint as IPEndPoint;

    /// <summary>
    ///     The side an External AWACS Mode password gave this client (0 for a wrong one); null when the client has not
    ///     used the password or has left EAM. While set, the client cannot pick its own side.
    /// </summary>
    public int? EamCoalition { get; set; }

    /// <summary>Set once the log has said that this session sent gateway messages from another machine.</summary>
    internal bool GatewayMessageWarningGiven { get; set; }

    /// <summary>
    ///     The GUID of the first message this session sent (SC-Radio: a session speaks for one client): whatever it
    ///     sends later about any other GUID is ignored. Null until then.
    /// </summary>
    internal string BoundGuid { get; set; }

    /// <summary>Set once the log has said that this session spoke for a GUID that is not its own.</summary>
    internal bool GuidWarningGiven { get; set; }

    public SRSClientSession(ServerSync server,
        BannedIpList bannedIps) : base(server)
    {
        _bannedIps = bannedIps;
    }

    public long LastMetaDataSent { get; set; }

    public long LastFullRadioSent
    {
        get => _lastFullRadioSent;
        set
        {
            _lastFullRadioSent = value;
            //metadata is always sent with a full update
            LastMetaDataSent = value;
        }
    }

    public long LastMessageReceived { get; set; }

    /// <summary>
    ///     When data last arrived on this connection (Environment.TickCount64), or when it was opened. A clock that
    ///     setting the time of the machine does not move.
    /// </summary>
    internal long LastDataAt { get; set; } = Environment.TickCount64;

    /// <summary>When the connection was opened (Environment.TickCount64).</summary>
    internal long OpenedAt { get; } = Environment.TickCount64;

    /// <summary>
    ///     How long since the other end last sent anything over TCP, an empty acknowledgement included, in
    ///     milliseconds. False where the system does not say (only Linux does here).
    /// </summary>
    internal virtual bool TryGetTcpSilence(out long milliseconds)
    {
        milliseconds = 0;
        if (!OperatingSystem.IsLinux() || Socket == null) return false;

        try
        {
            // struct tcp_info: tcpi_last_data_recv and tcpi_last_ack_recv are the 32 bit words at 52 and 56
            Span<byte> info = stackalloc byte[64];
            const int ipProtoTcp = 6, tcpInfo = 11;
            if (Socket.GetRawSocketOption(ipProtoTcp, tcpInfo, info) < 60) return false;

            milliseconds = Math.Min(BitConverter.ToUInt32(info.Slice(52, 4)), BitConverter.ToUInt32(info.Slice(56, 4)));
            return true;
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            return false;
        }
    }

    public string SRSGuid { get; set; }

    /// <summary>The connection log's record of this session, set when the socket opens.</summary>
    internal ConnectionLogSession ConnectionLog { get; set; }

    private readonly object _closeReasonLock = new();
    private ConnectionCloseReason? _closeReason;

    /// <summary>
    ///     Records why the server is closing this session, for the connection log. The first reason wins (a kick that
    ///     races with the client leaving keeps saying kick).
    /// </summary>
    internal void SetCloseReason(ConnectionCloseReason reason)
    {
        lock (_closeReasonLock)
        {
            _closeReason ??= reason;
        }
    }

    /// <summary>
    ///     Why the session ended: what the server set, or, if nothing, whether the connection broke (any socket
    ///     error, including a reset) or the client closed it.
    /// </summary>
    internal ConnectionCloseReason? GetCloseReason()
    {
        lock (_closeReasonLock)
        {
            return _closeReason;
        }
    }

    internal ConnectionCloseReason ClosedByClientOrNetwork()
    {
        return LastSocketError == SocketError.Success
            ? ConnectionCloseReason.ClientClosed
            : ConnectionCloseReason.Timeout;
    }

    // Called on the thread that accepts connections: an exception here would end the server
    protected override void OnConnected()
    {
        try
        {
            Welcome();
        }
        catch (Exception ex)
        {
            CloseAfterFailure(ex);
        }
    }

    private void Welcome()
    {
        var clientIp = RemoteEndPoint;
        _fromThisMachine = GatewayPolicy.IsLoopback(clientIp.Address);

        EventBus.Instance.PublishOnBackgroundThreadAsync(new SRSClientStatus
        {
            Connected = true,
            ClientIP = clientIp.ToString(),
            SRSGuid = SRSGuid
        });

        _ip = clientIp.Address.ToString();
        _port = clientIp.Port;

        ConnectionLog = ((ServerSync)Server).ConnectionOpened(clientIp.Address);
        ((ServerSync)Server).SetKeepAlive(Socket);

        var server = (ServerSync)Server;

        // Never the programs on the server's own machine: a crowd must not keep them out.
        // Before looking at the ban: an address that is banned must not take every place either.
        if (!_fromThisMachine)
        {
            var fromThere = CountFrom(clientIp.Address);

            if (server.MaxConnectionsPerAddress > 0 && fromThere > server.MaxConnectionsPerAddress)
            {
                server.LogRepeated(LogKind.TooManyFromAddress, Logger.Warn,
                    $"Refusing a connection: there are already {server.MaxConnectionsPerAddress} from that address - IP {clientIp.Address}");
                Disconnect();
                return;
            }
        }

        if (_bannedIps.Contains(clientIp.Address))
        {
            ((ServerSync)Server).LogRepeated(LogKind.BannedClient, Logger.Warn,
                "Disconnecting Banned Client -  " + clientIp.Address + " " + clientIp.Port);

            DisconnectWithNotice(NetworkMessage.DisconnectReasonCode.BANNED_ON_CONNECT, true);
            return;
        }

        // this one is already counted
        if (!_fromThisMachine && server.MaxConnections > 0 && server.ConnectedSessions > server.MaxConnections)
        {
            server.LogRepeated(LogKind.TooManyConnections, Logger.Warn,
                $"Refusing a connection: there are already {server.MaxConnections} - IP {clientIp.Address}");
            Disconnect();
        }
    }

    /// <summary>Counts this connection; returns how many there are from its address, this one included.</summary>
    private int CountFrom(IPAddress address)
    {
        var count = ((ServerSync)Server).OpenByAddress.Add(address);
        Interlocked.Exchange(ref _countedAs, address);

        // closed from another thread meanwhile: OnDisconnected may have run before there was anything to give back
        if (_closed) ReleaseAddress();

        return count;
    }

    // whoever gets there first, and only once
    private void ReleaseAddress()
    {
        var address = Interlocked.Exchange(ref _countedAs, null);
        if (address != null) ((ServerSync)Server).OpenByAddress.Remove(address);
    }

    /// <summary>
    ///     Tells the client why, then closes the connection. A plain Disconnect() throws away whatever is still waiting
    ///     to be sent, so the notice would never arrive: it is queued, and the socket is only closed once it has been
    ///     handed to the network stack (at most 500 ms).
    ///     With <paramref name="waitForClient" /> the close also waits a moment so that what the client already sent is
    ///     read first (closing a socket with unread data resets the connection, and the reset can destroy the notice
    ///     before the client reads it): used for a connection that has only just been opened, where the client's first
    ///     message is still on its way. That wait happens in the background so it never holds up the caller.
    /// </summary>
    /// <param name="logReason">
    ///     What the connection log says when it differs from what the client is told (banned.txt reloaded: the client
    ///     is told "banned", the log says "baneo-ip"). Null: derived from <paramref name="reason" />.
    /// </param>
    public void DisconnectWithNotice(NetworkMessage.DisconnectReasonCode reason, bool waitForClient,
        ConnectionCloseReason? logReason = null)
    {
        if (!IsConnected) return;

        SetCloseReason(logReason ?? reason switch
        {
            NetworkMessage.DisconnectReasonCode.KICKED => ConnectionCloseReason.Kicked,
            NetworkMessage.DisconnectReasonCode.BANNED => ConnectionCloseReason.Banned,
            _ => ConnectionCloseReason.RejectedBanned
        });

        _closing = true;

        try
        {
            SendAsync(new NetworkMessage
            {
                MsgType = NetworkMessage.MessageType.DISCONNECT_NOTICE,
                DisconnectReason = reason
            }.Encode());
        }
        catch (Exception ex)
        {
            ((ServerSync)Server).LogRepeated(LogKind.NoticeError, text => Logger.Warn(ex, text),
                "Unable to send the disconnect notice");
        }

        if (waitForClient)
            Task.Run(() => FlushAndDisconnect(150));
        else
            FlushAndDisconnect(0);
    }

    private void FlushAndDisconnect(int extraWaitMs)
    {
        try
        {
            var watch = Stopwatch.StartNew();
            while (IsConnected && BytesPending + BytesSending > 0 && watch.ElapsedMilliseconds < 500)
                Thread.Sleep(5);

            if (extraWaitMs > 0 && IsConnected)
            {
                try
                {
                    // the notice is on its way: end our side of the stream cleanly (FIN after the data)
                    Socket.Shutdown(SocketShutdown.Send);
                }
                catch (Exception)
                {
                }

                Thread.Sleep(extraWaitMs);
            }
        }
        catch (Exception ex)
        {
            Logger.Warn(ex, "Error while flushing the disconnect notice");
        }

        Disconnect();
    }

    /// <summary>What waits to be sent to this client.</summary>
    internal virtual long QueuedBytes => BytesPending + BytesSending;

    /// <summary>
    ///     A client that does not read lets what is sent to it pile up, so the queue has a limit, for each client and
    ///     for all of them together (ServerSync). It is looked at before adding to it.
    /// </summary>
    public override bool SendAsync(byte[] buffer, long offset, long size)
    {
        if (_cutForNotReading != 0) return false;

        var queued = QueuedBytes;
        if (queued > 0)
        {
            if (queued + size > MaxQueuedBytes)
            {
                DisconnectSlowClient();
                return false;
            }

            ((ServerSync)Server).CheckTotalQueued();
        }

        return Enqueue(buffer, offset, size);
    }

    /// <summary>Puts the data in the queue. Virtual so the tests can see the limits without a socket.</summary>
    protected virtual bool Enqueue(byte[] buffer, long offset, long size)
    {
        return base.SendAsync(buffer, offset, size);
    }

    /// <summary>
    ///     Closes the connection of a client that is not reading. Done on another thread: the caller may be going
    ///     through all the sessions, and closing one sends to all the others.
    /// </summary>
    internal void DisconnectSlowClient()
    {
        if (Interlocked.Exchange(ref _cutForNotReading, 1) != 0) return;

        _closing = true;
        SetCloseReason(ConnectionCloseReason.Timeout);
        ((ServerSync)Server).LogRepeated(LogKind.SlowClient, Logger.Warn,
            $"Disconnecting client: too much waiting to be sent to it - IP {_ip}");
        ThreadPool.UnsafeQueueUserWorkItem(session => session.Disconnect(), this, false);
    }

    protected override void OnDisconnected()
    {
        EventBus.Instance.PublishOnBackgroundThreadAsync(new SRSClientStatus
        {
            Connected = false,
            SRSGuid = SRSGuid,
            ClientIP = $"{_ip}:{_port}"
        });

        _closed = true;
        // a full fence after _closed, which CountFrom relies on
        Interlocked.MemoryBarrier();
        ReleaseAddress();
        _receiveBuffer.Reset();
        ((ServerSync)Server).HandleDisconnect(this);
    }

    /// <summary>The message in a line, or null if there is none (not JSON, or the JSON "null").</summary>
    private static NetworkMessage GetNetworkMessage(string line)
    {
        line = line.Trim();
        if (line.Length == 0) return null;

        try
        {
            return NetworkMessage.Decode(line);
        }
        catch (Exception ex)
        {
            // Can be extremely noisy, use only for debugging!
            // never the line itself: it may be a password message
            Logger.Trace(ex, "Unable to process JSON: {0} characters", line.Length);

            return null;
        }
    }

    // Called by the network layer, where nothing catches: an exception here would end the server
    protected override void OnReceived(byte[] buffer, long offset, long size)
    {
        if (_closing) return;

        try
        {
            LastMessageReceived = DateTime.Now.Ticks;
            LastDataAt = Environment.TickCount64;

            if (!_receiveBuffer.TryRead(buffer.AsSpan((int)offset, (int)size), HandleLine))
                DisconnectOversizedMessage();
        }
        catch (Exception ex)
        {
            CloseAfterFailure(ex);
        }
    }

    /// <summary>Something failed that nobody expected: that connection is closed, the server goes on.</summary>
    private void CloseAfterFailure(Exception failure)
    {
        _closing = true;

        try
        {
            ((ServerSync)Server).LogRepeated(LogKind.SessionError, text => Logger.Error(failure, text),
                $"Closing a connection after an error - IP {_ip}");
            SetCloseReason(ConnectionCloseReason.Timeout);
            Disconnect();
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Error while closing a connection");
        }
    }

    /// <summary>One message at a time; false once the connection is being closed.</summary>
    private bool HandleLine(string line)
    {
        if (!MaySendAnotherMessage())
        {
            DisconnectFloodingClient();
            return false;
        }

        // (the gateway entities this session carries are noted by ServerSync, once it knows the message is allowed)
        var message = GetNetworkMessage(line);
        if (message != null) ((ServerSync)Server).HandleMessage(this, message);

        return !_closing && !_closed;
    }

    /// <summary>
    ///     Counted before the line is read, whatever it holds. Programs on the server's own machine are not limited: a
    ///     gateway sends a message for every unit it carries.
    /// </summary>
    private bool MaySendAnotherMessage()
    {
        var server = (ServerSync)Server;
        var perSecond = server.MaxMessagesPerSecond;

        return perSecond <= 0 || _fromThisMachine || _messages.TryTake(server.Clock(), perSecond);
    }

    private void DisconnectFloodingClient()
    {
        _closing = true;

        var server = (ServerSync)Server;
        server.LogRepeated(LogKind.TooManyMessages, Logger.Warn,
            $"Disconnecting client: more than {server.MaxMessagesPerSecond} messages a second - IP {_ip}");

        // the same reason as a client that is cut off because too much is waiting to be sent to it
        SetCloseReason(ConnectionCloseReason.Timeout);
        Disconnect();
    }

    /// <summary>
    ///     A line longer than the server accepts: nothing more is read from this client and the connection is closed.
    ///     The warning has nothing the client sent in it.
    /// </summary>
    private void DisconnectOversizedMessage()
    {
        _closing = true;
        _receiveBuffer.Reset();

        ((ServerSync)Server).LogRepeated(LogKind.OversizedMessage, Logger.Warn,
            $"Disconnecting client: message longer than {IncomingLineBuffer.MaxLineBytes} bytes - IP {_ip}");

        // the same reason as a client that is cut off because too much is waiting to be sent to it
        SetCloseReason(ConnectionCloseReason.Timeout);
        Disconnect();
    }

    protected override void OnTrySendException(Exception ex)
    {
        ((ServerSync)Server).LogRepeated(LogKind.SendError, text => Logger.Error(ex, text),
            "Caught Client Session Exception");
    }

    protected override void OnError(SocketError error)
    {
        ((ServerSync)Server).LogRepeated(LogKind.SocketError, Logger.Error, $"Caught Socket Error: {error}");
    }

    /**
     * Send a full radio update every 120 seconds if one hasnt been sent
     * This will be triggered by a metadata UPDATE message
     */
    public bool ShouldSendFullRadioUpdate()
    {
        var lastSent = new TimeSpan(DateTime.Now.Ticks - LastFullRadioSent);
        return lastSent.TotalSeconds > Constants.CLIENT_UPDATE_INTERVAL_LIMIT - 5;
    }

    public bool ShouldSendMetadataUpdate()
    {
        var lastSent = new TimeSpan(DateTime.Now.Ticks - LastMetaDataSent);
        return lastSent.TotalSeconds > Constants.CLIENT_UPDATE_INTERVAL_LIMIT - 5;
    }
}