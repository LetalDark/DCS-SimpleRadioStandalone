using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Caliburn.Micro;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Helpers;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.EventMessages;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.Player;
using Ciribob.DCS.SimpleRadio.Standalone.Common.NetCoreServer;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Server.ConnectionLogging;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings.Setting;
using NLog;
using LogManager = NLog.LogManager;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Server;

public partial class ServerSync : TcpServer, IHandle<ServerSettingsChangedMessage>
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    private readonly BannedIpList _bannedIps;

    private readonly ConcurrentDictionary<string, SRClientBase> _clients = new();

    // one session at a time decides who holds a GUID
    private readonly object _registrationLock = new();

    /// <summary>
    ///     How long a connection has to be silent before the same client, coming back from another address, takes its
    ///     place. A client sends a UDP ping every 15 seconds: this is three of them in a row lost.
    /// </summary>
    internal const int SilentAfterMs = 45_000;

    /// <summary>Milliseconds that only go forward; the tests move it on.</summary>
    internal Func<long> Clock { get; set; } = () => Environment.TickCount64;

    /// <summary>MAX_MESSAGES_PER_SECOND, as it was when the server started; 0: no limit.</summary>
    internal int MaxMessagesPerSecond { get; set; }

    /// <summary>MAX_CONNECTIONS, as it was when the server started; 0: no limit.</summary>
    internal int MaxConnections { get; set; }

    /// <summary>MAX_CONNECTIONS_PER_ADDRESS, as it was when the server started; 0: no limit.</summary>
    internal int MaxConnectionsPerAddress { get; set; }

    /// <summary>The open connections that count towards it: not the ones from this machine, nor the banned ones.</summary>
    internal ConnectionsByAddress OpenByAddress { get; } = new();
    private readonly ConnectionLogger _connectionLog;
    private readonly IEventAggregator _eventAggregator;
    private readonly NatHandler _natHandler;

    // Set when the server starts stopping: the sessions it then closes are logged as "servidor"
    private volatile bool _stopping;

    private readonly ServerSettingsStore _serverSettings;

    // one line a minute of each kind for what a client can make happen as often as it likes
    private readonly ConcurrentDictionary<LogKind, LogThrottle> _repeated = new();

    internal void LogRepeated(LogKind kind, Action<string> log, string message)
    {
        _repeated.GetOrAdd(kind, _ => new LogThrottle(60_000)).Write(log, message);
    }

    /// <summary>
    ///     Most that can wait to be sent to all clients together: the limit on each one does not bound the total, as
    ///     there is no limit on how many connect. Past it, the ones with the most waiting are disconnected.
    /// </summary>
    internal const long MaxTotalQueuedBytes = 128 * 1024 * 1024;

    private long _nextQueueCheck;

    /// <summary>Called when data is added behind data that is still waiting; looks at the total ten times a second.</summary>
    internal void CheckTotalQueued()
    {
        var now = Environment.TickCount64;
        var next = Interlocked.Read(ref _nextQueueCheck);
        if (now < next || Interlocked.CompareExchange(ref _nextQueueCheck, now + 100, next) != next) return;

        CutSlowestClients(Sessions.Values.OfType<SRSClientSession>(), MaxTotalQueuedBytes);
    }

    internal static void CutSlowestClients(IEnumerable<SRSClientSession> sessions, long maxTotal)
    {
        var queues = sessions.Select(session => (session, bytes: session.QueuedBytes)).Where(q => q.bytes > 0).ToList();
        var total = queues.Sum(q => q.bytes);
        if (total <= maxTotal) return;

        foreach (var (session, bytes) in queues.OrderByDescending(q => q.bytes))
        {
            session.DisconnectSlowClient();
            total -= bytes;
            if (total <= maxTotal) return;
        }
    }

    public ServerSync(ConcurrentDictionary<string, SRClientBase> connectedClients, BannedIpList _bannedIps,
        IEventAggregator eventAggregator) : base(IPAddress.Any,
        ServerSettingsStore.Instance.GetServerPort())
    {
        _clients = connectedClients;
        this._bannedIps = _bannedIps;
        _eventAggregator = eventAggregator;
        _eventAggregator.SubscribeOnPublishedThread(this);
        _serverSettings = ServerSettingsStore.Instance;
        _connectionLog = new ConnectionLogger(_serverSettings);
        MaxMessagesPerSecond = Limit(ServerSettingsKeys.MAX_MESSAGES_PER_SECOND);
        MaxConnections = Limit(ServerSettingsKeys.MAX_CONNECTIONS);
        MaxConnectionsPerAddress = Limit(ServerSettingsKeys.MAX_CONNECTIONS_PER_ADDRESS);
        ReadDeadConnectionSetting();

        OptionKeepAlive = true;
        if (_serverSettings.GetServerSetting(ServerSettingsKeys.UPNP_ENABLED).BoolValue)
        {
            _natHandler = new(_serverSettings.GetServerPort());
        }
    }

    /// <summary>A limit from server.cfg: a number of 0 or more; anything else counts as the default.</summary>
    private int Limit(ServerSettingsKeys key)
    {
        if (int.TryParse(_serverSettings.GetServerSetting(key).StringValue, out var value) && value >= 0) return value;

        Logger.Warn($"{key} in server.cfg is not a number: using the default");
        return int.Parse(DefaultServerSettings.Defaults[key.ToString()]);
    }

    public async Task HandleAsync(ServerSettingsChangedMessage message, CancellationToken token)
    {
        await Task.Run(() =>
        {
            try
            {
                _connectionLog.RefreshSettings();
                HandleServerSettingsMessage();
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Exception Sending Server Settings ");
            }
        });
    }

    /// <summary>Called when a client opens its TCP connection; returns what the connection log keeps for it.</summary>
    internal ConnectionLogSession ConnectionOpened(IPAddress address)
    {
        try
        {
            if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
            return _connectionLog.Tracker.Open(address.ToString());
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Exception in the connection log");
            return null;
        }
    }

    /// <summary>Tells the connection log what the server now knows about the client of this session.</summary>
    private void UpdateConnectionLog(SRSClientSession state)
    {
        try
        {
            var guid = state.SRSGuid;
            if (guid == null) return;

            _clients.TryGetValue(guid, out var client);
            _connectionLog.Tracker.Update(state.ConnectionLog, guid, client?.Name, client?.ClientVersion);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Exception in the connection log");
        }
    }

    protected override TcpSession CreateSession()
    {
        return new SRSClientSession(this, _bannedIps);
    }

    protected override void OnError(SocketError error)
    {
        LogRepeated(LogKind.AcceptError, Logger.Error, $"TCP SERVER ERROR: {error}");
    }

    public async Task StartListeningAsync()
    {
        OptionKeepAlive = true;
        try
        {
            var handler = _natHandler;
            if (handler != null)
            {
                await handler.OpenNATAsync();
            }
            
            Start();
            StartSweeping();
        }
        catch (Exception ex)
        {
            try
            {
                var handler = _natHandler;
                if (handler != null)
                {
                    await handler.CloseNATAsync();
                }
            }
            catch
            {
            }

            Logger.Error(ex, "Unable to start the SRS Server");


            Environment.Exit(0);
        }
    }

    public void HandleDisconnect(SRSClientSession state)
    {
        var registered = false;

        // Removing the entry, logging it and telling the others are one step: a connection registering the same GUID
        // waits, so it cannot be announced first and then removed from the others' lists by this notice. Looking for
        // the GUID is inside too: the connection may be being registered right now.
        if (state != null)
            lock (_registrationLock)
            {
                registered = state.SRSGuid != null;
                if (registered) RemoveDisconnected(state);
            }

        if (!registered)
        {
            LogRepeated(LogKind.UnknownClientGone, Logger.Info, "Removed Disconnected Unknown Client");
            return;
        }

        try
        {
            _eventAggregator.PublishOnUIThreadAsync(
                new ServerStateMessage(true, new List<SRClientBase>(_clients.Values), state.SRSGuid));
        }
        catch (Exception ex)
        {
            Logger.Info(ex, "Exception Publishing Client Update After Disconnect");
        }
    }

    private void RemoveDisconnected(SRSClientSession state)
    {
        Logger.Info("Disconnecting Client");

        // only its own entry: a newer connection of the same client may hold the GUID by now
        SRClientBase client = null;
        if (_clients.TryGetValue(state.SRSGuid, out var held) && held.ClientSession == state.Id &&
            _clients.TryRemove(new KeyValuePair<string, SRClientBase>(state.SRSGuid, held)))
            client = held;

        try
        {
            // what the server decided (kick, ban...), else the server stopping, else how the connection ended
            var reason = state.GetCloseReason() ??
                         (_stopping ? ConnectionCloseReason.ServerStopped : state.ClosedByClientOrNetwork());
            _connectionLog.Tracker.Close(state.ConnectionLog, state.SRSGuid, client?.Name, reason);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Exception in the connection log");
        }

        if (client != null) Logger.Info("Removed Disconnected Client " + state.SRSGuid);

        // this runs on whichever thread closed the connection: nothing above would catch it
        try
        {
            HandleClientDisconnect(state, client);
        }
        catch (Exception ex)
        {
            LogRepeated(LogKind.HandlingError, text => Logger.Error(ex, text),
                "Exception telling the others that a client has gone");
        }
    }


    public void HandleMessage(SRSClientSession state, NetworkMessage message)
    {
        try
        {
            if (state.IsDropped) return;

            Logger.Debug($"Received:  Msg - {message.MsgType} from {state.SRSGuid}");

            // Everything from here on goes by the GUID in the message: one without it (or with an absurd one) is not
            // about anybody.
            if (!ClientLimits.HasUsableGuid(message.Client))
            {
                if (message.MsgType != NetworkMessage.MessageType.PING)
                    Logger.Debug($"Ignoring a message that names no client - {message.MsgType}");

                return;
            }

            ClientLimits.Trim(message.Client);

            // The client version is only taken from the message itself, once, when the client is registered: what
            // a client writes about itself inside its own description is not kept.
            message.Client.ClientVersion = null;

            if (IsGatewayMessage(message.MsgType) && !GatewayPolicy.IsLoopback(state.RemoteEndPoint?.Address))
            {
                // gateway messages create, change and remove other GUIDs' entries: only the program on this machine
                if (!state.GatewayMessageWarningGiven)
                {
                    state.GatewayMessageWarningGiven = true;
                    Logger.Warn(
                        $"Ignoring gateway messages from a client that is not on this machine - IP {state.RemoteEndPoint?.Address}");
                }

                return;
            }

            if (IsGatewayMessage(message.MsgType))
            {
                // SC-Radio: a gateway speaks for the units it carries, never for a client with its own connection
                if (_clients.TryGetValue(message.Client.ClientGuid, out var held) && held.ClientSession != Guid.Empty)
                {
                    LogRepeated(LogKind.ForeignGuid, Logger.Warn,
                        $"Ignoring a gateway message about a connected client - IP {state.RemoteEndPoint?.Address}");
                    return;
                }

                // the entities a gateway program carries are removed when its session closes
                if (message.MsgType != NetworkMessage.MessageType.GATEWAY_CLIENT_DISCONNECT)
                    state.GatewayClients[message.Client.ClientGuid] = message.Client.ClientGuid;
            }
            else if (!SpeaksForItsOwnGuid(state, message))
            {
                return;
            }

            LimitClaims(state, message);

            // SC-Radio: no gateway message registers the connection (a disconnect of a unit used to)
            if (!IsGatewayMessage(message.MsgType))
            {
                if (!HandleConnectedClient(state, message))
                {
                    LogRepeated(LogKind.InvalidClient, Logger.Info, $"Invalid Client - disconnecting {state.SRSGuid}");
                    // it was not registered: nothing it asked for is done, or the others would be told about it
                    return;
                }
            }

            switch (message.MsgType)
            {
                case NetworkMessage.MessageType.PING:
                    // Do nothing for now
                    break;
                case NetworkMessage.MessageType.UPDATE: //Partial metadata update
                    if (!HandleClientMetaDataUpdate(state, message, true, out var client))
                        if (state.ShouldSendFullRadioUpdate())
                            SendFullRadioUpdate(state, client);

                    break;
                case NetworkMessage.MessageType.RADIO_UPDATE: //Full update with radio info
                    var sent = HandleClientMetaDataUpdate(state, message, false, out var ignore);
                    HandleClientRadioUpdate(state, message, sent);
                    break;
                case NetworkMessage.MessageType.SYNC:
                    HandleRadioClientsSync(state, message);
                    break;
                case NetworkMessage.MessageType.SERVER_SETTINGS:
                    HandleServerSettingsMessage();
                    break;
                case NetworkMessage.MessageType.EXTERNAL_AWACS_MODE_PASSWORD:
                    HandleExternalAWACSModePassword(state, message.ExternalAWACSModePassword, message.Client);
                    break;
                case NetworkMessage.MessageType.EXTERNAL_AWACS_MODE_DISCONNECT:
                    HandleExternalAWACSModeDisconnect(state, message.Client);
                    break;
                case NetworkMessage.MessageType.GATEWAY_CLIENT_FULL_UPDATE:
                case NetworkMessage.MessageType.GATEWAY_CLIENT_METADATA_UPDATE:
                    //Update Metadata data and send metadata update
                    HandleGatewayClientUpdate(state, message);
                    break;
                case NetworkMessage.MessageType.GATEWAY_CLIENT_DISCONNECT:
                    HandleGatewayClientDisconnect(state, message.Client);
                    break;
                default:
                    LogRepeated(LogKind.UnknownType, Logger.Warn, "Recevied unknown message type");
                    break;
            }
        }
        catch (Exception ex)
        {
            LogRepeated(LogKind.HandlingError, text => Logger.Error(ex, text), "Exception Handling Message " + ex.Message);
        }

        UpdateConnectionLog(state);
    }

    /// <summary>
    ///     SC-Radio: a session speaks for one client, the one whose GUID is in its first message. Everything the
    ///     handlers do (password, leaving EAM, updates, sync, registering the client) goes by the GUID inside the
    ///     message, so a session that names another GUID would be acting on someone else's entry: such a message is
    ///     ignored. Who may hold a GUID that is already taken is decided by HandleConnectedClient.
    ///     Gateway messages are not about the session's own client: they are left to GatewayPolicy.
    /// </summary>
    private bool SpeaksForItsOwnGuid(SRSClientSession state, NetworkMessage message)
    {
        var guid = message.Client?.ClientGuid;
        if (string.IsNullOrEmpty(guid)) return true;

        state.BoundGuid ??= guid;

        if (string.Equals(state.BoundGuid, guid, StringComparison.Ordinal)) return true;

        if (!state.GuidWarningGiven)
        {
            state.GuidWarningGiven = true;
            Logger.Warn(
                $"Ignoring messages about another client's GUID - IP {state.RemoteEndPoint?.Address}, own {state.BoundGuid}");
        }

        return false;
    }

    /// <summary>
    ///     What a client says about itself is not taken at its word where it decides who hears whom: "Gateway" (every
    ///     transmission is sent to it) only from this machine, and, once an External AWACS Mode password has put it on
    ///     a side, that side stays whatever the later updates say. Done on the message itself, before anything
    ///     reads it, so the stored client, the answers and the broadcasts all carry the checked values.
    ///     With EAM_COALITION_FROM_PASSWORD_ONLY the side is the password's from the very first message: a client that
    ///     has not given a valid password is on no side (0), whatever it says.
    /// </summary>
    private void LimitClaims(SRSClientSession state, NetworkMessage message)
    {
        var client = message.Client;
        if (client == null) return;

        if (client.Gateway && !GatewayPolicy.IsLoopback(state.RemoteEndPoint?.Address))
        {
            if (client.ClientGuid == null || !_clients.ContainsKey(client.ClientGuid))
                LogRepeated(LogKind.GatewayFlag, Logger.Warn,
                    $"Ignoring Gateway flag from a client that is not on this machine - IP {state.RemoteEndPoint?.Address}");

            client.Gateway = false;
        }

        // gateway messages describe the units a gateway program carries, not the session's own client
        if (IsGatewayMessage(message.MsgType)) return;

        if (state.EamCoalition.HasValue)
            client.Coalition = state.EamCoalition.Value;
        else if (CoalitionFromPasswordOnly())
            client.Coalition = 0;
    }

    private static bool IsGatewayMessage(NetworkMessage.MessageType type)
    {
        return type is NetworkMessage.MessageType.GATEWAY_CLIENT_FULL_UPDATE
            or NetworkMessage.MessageType.GATEWAY_CLIENT_METADATA_UPDATE
            or NetworkMessage.MessageType.GATEWAY_CLIENT_DISCONNECT;
    }

    /// <summary>EAM_COALITION_FROM_PASSWORD_ONLY, which only means something while External AWACS Mode is on.</summary>
    private bool CoalitionFromPasswordOnly()
    {
        return _serverSettings.GetGeneralSetting(ServerSettingsKeys.EXTERNAL_AWACS_MODE).BoolValue
               && _serverSettings.GetGeneralSetting(ServerSettingsKeys.EAM_COALITION_FROM_PASSWORD_ONLY).BoolValue;
    }

    private void HandleGatewayClientDisconnect(SRSClientSession state, SRClientBase disconnectedClient)
    {
        state.GatewayClients.TryRemove(disconnectedClient.ClientGuid, out _);

        bool removed;
        // under the lock, as every departure: not between the list of a SYNC and its sending
        lock (_registrationLock)
        {
            removed = _clients.TryRemove(disconnectedClient.ClientGuid, out _);
            if (removed)
                Multicast(new NetworkMessage
                {
                    Client = disconnectedClient.DeepClone(),
                    MsgType = NetworkMessage.MessageType.CLIENT_DISCONNECT
                }.Encode());
        }

        if (removed)
        {
            Logger.Info("Removed Disconnected Gateway Client " + disconnectedClient.ClientGuid);

            try
            {
                _eventAggregator.PublishOnUIThreadAsync(
                    new ServerStateMessage(true, new List<SRClientBase>(_clients.Values), state.SRSGuid));
            }
            catch (Exception ex)
            {
                Logger.Info(ex, "Exception Publishing Client Update After Disconnect");
            }
        }
    }

    private void HandleGatewayClientUpdate(SRSClientSession state, NetworkMessage message)
    {
        SRClientBase client;
        if (!_clients.TryGetValue(message.Client.ClientGuid, out client))
        {
            client = message.Client.DeepClone();
            client.ConnectionAddress = state.RemoteEndPoint?.Address;
            _clients[message.Client.ClientGuid] = client;

            // closed from another thread meanwhile: its units may have been removed before this one was there
            Interlocked.MemoryBarrier();
            if (state.IsClosed)
            {
                _clients.TryRemove(new KeyValuePair<string, SRClientBase>(message.Client.ClientGuid, client));
                return;
            }
        }

        if (message.Client.LatLngPosition == null) message.Client.LatLngPosition = new LatLngPosition();

        if (message.MsgType == NetworkMessage.MessageType.GATEWAY_CLIENT_METADATA_UPDATE)
        {
            bool changed = !client.MetaDataEquals(message.Client, true);

            if (changed)
            {
                //copy the data we need
                client.Name = message.Client.Name;
                client.Coalition = message.Client.Coalition;
                client.LatLngPosition = message.Client.LatLngPosition;
                client.Seat = message.Client.Seat;
                client.AllowRecord = message.Client.AllowRecord;

                //send update to everyone
                //Remove Client Radio Info
                var replyMessage = new NetworkMessage
                {
                    MsgType = NetworkMessage.MessageType.UPDATE,
                    Client = new SRClientBase
                    {
                        ClientGuid = client.ClientGuid,
                        Coalition = client.Coalition,
                        Name = client.Name,
                        LatLngPosition = client.LatLngPosition,
                        Seat = client.Seat,
                        AllowRecord = client.AllowRecord,
                        Gateway = client.Gateway,
                        DISEntityId = client.DISEntityId,
                        //remove radios
                        RadioInfo = null
                    }
                };

                MulticastWhileOpen(state, replyMessage);
                _eventAggregator.PublishOnUIThreadAsync(new ServerStateMessage(true,
                    new List<SRClientBase>(_clients.Values)));
            }
        }
        else if (message.MsgType == NetworkMessage.MessageType.GATEWAY_CLIENT_FULL_UPDATE)
        {
            var replyMessage = new NetworkMessage
            {
                MsgType = NetworkMessage.MessageType.RADIO_UPDATE,
                Client = new SRClientBase
                {
                    ClientGuid = client.ClientGuid,
                    Coalition = client.Coalition,
                    Name = client.Name,
                    LatLngPosition = client.LatLngPosition,
                    RadioInfo = client.RadioInfo, //send radio info
                    Seat = client.Seat,
                    DISEntityId = client.DISEntityId,
                    Gateway = client.Gateway,
                    AllowRecord = client.AllowRecord
                }
            };
            MulticastWhileOpen(state, replyMessage);

            _eventAggregator.PublishOnUIThreadAsync(new ServerStateMessage(true,
                new List<SRClientBase>(_clients.Values)));
        }
    }

    /// <summary>
    ///     What a connection says about a client in the list, to everybody: not once that connection is closed, or
    ///     after the CLIENT_DISCONNECT the others would add the client again, for good. Both are sent under the same
    ///     lock, so one is wholly before the other.
    /// </summary>
    private void MulticastWhileOpen(SRSClientSession session, NetworkMessage message, bool toSender = true)
    {
        var encoded = message.Encode();

        lock (_registrationLock)
        {
            if (session.IsClosed || session.IsDropped) return;

            if (toSender) Multicast(encoded);
            else MulticastAllExeceptOne(encoded, session.Id);
        }
    }

    /// <summary>
    ///     Makes sure the session's client is in the list; false if its message must not be handled. A GUID that
    ///     another connection still holds goes to the newest connection when both come from the same address (a
    ///     client that came back before the server noticed that its old connection had died), and the older one is
    ///     closed. From a different address (the client's router got a new one) that happens only once the older
    ///     connection has gone silent (see HasGoneSilent); until then the newcomer is closed: anybody connected can
    ///     see the GUIDs, so one is not enough to push a client out.
    /// </summary>
    private bool HandleConnectedClient(SRSClientSession state, NetworkMessage message)
    {
        var srClient = message.Client;
        if (_clients.TryGetValue(srClient.ClientGuid, out var held) && held.ClientSession == state.Id) return true;

        // outside the lock: telling an old client that it is too old can take a moment
        if (!HasSupportedVersion(state, message)) return false;

        // read once, before anything changes: a socket closed by another thread cannot be asked afterwards
        var address = state.RemoteEndPoint?.Address;

        lock (_registrationLock)
        {
            SRSClientSession older = null;
            var moved = false;

            if (_clients.TryGetValue(srClient.ClientGuid, out held))
            {
                // a unit a gateway program carries has no connection of its own
                var holder = held.ClientSession == Guid.Empty
                    ? null
                    : FindSession(held.ClientSession) as SRSClientSession;

                if (!GatewayPolicy.SameMachine(held.ConnectionAddress, address))
                {
                    if (held.ClientSession == Guid.Empty || !HasGoneSilent(held, holder))
                    {
                        LogRepeated(LogKind.GuidInUse, Logger.Warn,
                            $"Disconnecting client: its GUID is in use by a connection from another address - IP {address}");
                        state.Drop();
                        return false;
                    }

                    moved = true;
                }
                // nothing to replace: the message is about the unit
                else if (held.ClientSession == Guid.Empty) return true;

                older = holder;
                if (older != null && older.Order > state.Order)
                {
                    // late data from the connection that has already been replaced
                    state.Drop();
                    return false;
                }
            }

            var registered = Register(state, message, address, held, moved);

            // the old connection goes even if the new one has closed meanwhile: its entry has been taken
            if (older != null) CloseReplaced(older, held, address);

            if (!registered)
            {
                // with no entry left, closing either connection would tell the others nothing
                if (held != null) AnnounceGone(held, state.Id);
                return false;
            }
        }

        _eventAggregator.PublishOnUIThreadAsync(new ServerStateMessage(true,
            new List<SRClientBase>(_clients.Values)));

        return true;
    }

    /// <summary>False, and the connection is closed, for a client with no version or one too old.</summary>
    private bool HasSupportedVersion(SRSClientSession state, NetworkMessage message)
    {
        var clientIp = state.RemoteEndPoint;
        if (!Version.TryParse(message.Version, out var clientVersion))
        {
            LogRepeated(LogKind.Unversioned, Logger.Warn,
                "Disconnecting Unversioned Client -  " + clientIp.Address + " " + clientIp.Port);
            state.Disconnect();
            return false;
        }

        var protocolVersion = Version.Parse(UpdaterChecker.MINIMUM_PROTOCOL_VERSION);

        if (clientVersion < protocolVersion)
        {
            LogRepeated(LogKind.UnsupportedVersion, Logger.Warn,
                $"Disconnecting Unsupported  Client Version - Version {clientVersion} IP {clientIp.Address} Port {clientIp.Port}");
            HandleVersionMismatch(state);

            //close socket after
            state.Disconnect();

            return false;
        }

        return true;
    }

    /// <summary>
    ///     True if nothing has come from the client for SilentAfterMs: no UDP packet and nothing on its TCP
    ///     connection. A client the server has never heard on UDP (it cannot reach that port, or does not use it)
    ///     keeps its place: its silence says nothing about whether it is still there.
    /// </summary>
    private bool HasGoneSilent(SRClientBase entry, SRSClientSession holder)
    {
        var heard = entry.LastUdpHeard;
        if (heard == 0) return false;

        var limit = Clock() - SilentAfterMs;
        return heard < limit && (holder == null || holder.LastDataAt < limit);
    }

    /// <summary>
    ///     Puts the client's entry in the list, over the one it replaces if there is one. <c>moved</c>: it replaces one
    ///     that came from another address.
    /// </summary>
    private bool Register(SRSClientSession state, NetworkMessage message, IPAddress address, SRClientBase replaced,
        bool moved)
    {
        //add to proper list
        var srClient = message.Client;
        srClient.ConnectionAddress = address;
        srClient.ClientVersion = CleanClientVersion(message.ClientVersion);
        // set before anyone can see the entry: it is what says this client has a connection of its own
        srClient.ClientSession = state.Id;
        if (replaced != null)
        {
            // until its next UDP ping the audio keeps going where it went, and it still counts as heard there when it
            // was, unless the client is somewhere else now (the old address may be somebody else's by then). A muted
            // client stays muted
            if (!moved)
            {
                srClient.VoipPort = replaced.VoipPort;
                srClient.LastUdpHeard = replaced.LastUdpHeard;
            }

            srClient.Muted = replaced.Muted;
        }

        _clients[srClient.ClientGuid] = srClient;

        state.SRSGuid = srClient.ClientGuid;

        // closed from another thread meanwhile: HandleDisconnect may have run before there was anything to remove
        Interlocked.MemoryBarrier();
        if (state.IsClosed)
        {
            _clients.TryRemove(new KeyValuePair<string, SRClientBase>(srClient.ClientGuid, srClient));
            return false;
        }

        return true;
    }

    /// <summary>
    ///     Closes the connection a client has replaced. Its DISCONNECT is written here, so that it is in the
    ///     connection log before the CONNECT of the new one. <c>from</c> is the new connection's address: neither
    ///     socket is asked, as both may be closed already.
    /// </summary>
    private void CloseReplaced(SRSClientSession older, SRClientBase entry, IPAddress from)
    {
        try
        {
            LogRepeated(LogKind.Replaced, Logger.Info,
                $"Client is back before its old connection was closed: closing the old one - IP {from}");

            older.SetCloseReason(ConnectionCloseReason.Timeout);
            _connectionLog.Tracker.Close(older.ConnectionLog, entry.ClientGuid, entry.Name,
                older.GetCloseReason() ?? ConnectionCloseReason.Timeout);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Exception in the connection log");
        }
        finally
        {
            older.Drop();
        }
    }

    /// <summary>
    ///     Tells the others that a client has gone, when the connection that was taking its place closed before it was
    ///     done: they still have it in their lists and nothing else would remove it.
    /// </summary>
    private void AnnounceGone(SRClientBase client, Guid except)
    {
        if (_clients.ContainsKey(client.ClientGuid)) return;

        MulticastAllExeceptOne(new NetworkMessage
        {
            Client = client,
            MsgType = NetworkMessage.MessageType.CLIENT_DISCONNECT
        }.Encode(), except);

        _eventAggregator.PublishOnUIThreadAsync(new ServerStateMessage(true,
            new List<SRClientBase>(_clients.Values)));
    }

    private string CleanClientVersion(string sent)
    {
        var clean = ClientVersionInfo.Sanitize(sent);
        // only the size, never the text: it is not trusted and the log is not the place for it
        if (clean == null && !string.IsNullOrWhiteSpace(sent))
            LogRepeated(LogKind.ClientVersion, Logger.Warn,
                $"Ignoring a client version that is not a version ({sent.Length} characters)");
        return clean;
    }

    private void HandleServerSettingsMessage()
    {
        //send server settings
        var replyMessage = new NetworkMessage
        {
            MsgType = NetworkMessage.MessageType.SERVER_SETTINGS,
            ServerSettings = _serverSettings.ToDictionary()
        };

        Multicast(replyMessage.Encode());
    }

    private void HandleVersionMismatch(SRSClientSession session)
    {
        //send server settings
        var replyMessage = new NetworkMessage
        {
            MsgType = NetworkMessage.MessageType.VERSION_MISMATCH
        };
        if (session.Socket != null) session.Socket.SendTimeout = 1000;
        session.Send(replyMessage.Encode());
    }

    private bool HandleClientMetaDataUpdate(SRSClientSession session, NetworkMessage message, bool send,
        out SRClientBase client)
    {
        var changed = false;
        if (_clients.TryGetValue(session.SRSGuid, out client))
            if (client != null)
            {
                if (message.Client.LatLngPosition == null) message.Client.LatLngPosition = new LatLngPosition();

                // an entry registered without a position has none to compare with
                changed = client.LatLngPosition == null || !client.MetaDataEquals(message.Client, true);

                //check timeout
                if (changed || session.ShouldSendMetadataUpdate())
                {
                    //copy the data we need
                    client.Name = message.Client.Name;
                    client.Coalition = message.Client.Coalition;
                    client.LatLngPosition = message.Client.LatLngPosition;
                    client.Seat = message.Client.Seat;
                    client.AllowRecord = message.Client.AllowRecord;
                    client.DISEntityId = message.Client.DISEntityId;

                    //send update to everyone
                    //Remove Client Radio Info
                    var replyMessage = new NetworkMessage
                    {
                        MsgType = NetworkMessage.MessageType.UPDATE,
                        Client = new SRClientBase
                        {
                            ClientGuid = client.ClientGuid,
                            Coalition = client.Coalition,
                            Name = client.Name,
                            LatLngPosition = client.LatLngPosition,
                            Seat = client.Seat,
                            AllowRecord = client.AllowRecord,
                            Gateway = client.Gateway,
                            DISEntityId = client.DISEntityId,
                            //remove radios
                            RadioInfo = null
                        }
                    };

                    if (send)
                    {
                        //Client state updated
                        MulticastWhileOpen(session, replyMessage);
                        session.LastMetaDataSent = DateTime.Now.Ticks;
                        _eventAggregator.PublishOnUIThreadAsync(new ServerStateMessage(true,
                            new List<SRClientBase>(_clients.Values)));
                    }
                }
            }

        return changed;
    }

    private void HandleClientDisconnect(SRSClientSession srsSession, SRClientBase client)
    {
        // the units of a gateway program go with its connection, and before anybody is told: what the server holds is
        // complete whatever happens while the notices are sent
        var gone = new List<SRClientBase>();
        // null when the entry is no longer this session's: the client is still there
        if (client != null) gone.Add(client);

        foreach (var gatewayClientGuid in srsSession.GatewayClients.Keys)
            if (_clients.TryRemove(gatewayClientGuid, out var gatewayClient))
            {
                Logger.Info("Removed Gateway Client " + gatewayClient.ClientGuid);
                gone.Add(gatewayClient);
            }

        foreach (var goneClient in gone)
            MulticastAllExeceptOne(new NetworkMessage
            {
                Client = goneClient,
                MsgType = NetworkMessage.MessageType.CLIENT_DISCONNECT
            }.Encode(), srsSession.Id);

        try
        {
            srsSession.Dispose();
        }
        catch (Exception)
        {
            // ignored
        }
    }

    private void HandleClientRadioUpdate(SRSClientSession session, NetworkMessage message, bool send)
    {
        if (_clients.TryGetValue(session.SRSGuid, out var client))
            if (client != null)
            {
                var changed = false;

                //shouldnt be the case but just incase...
                if (message.Client.RadioInfo == null)
                {
                    message.Client.RadioInfo = new PlayerRadioInfoBase();
                    changed = true;
                }
                else
                {
                    // nor radios, after a SYNC without them: its first ones are a change
                    changed = client.RadioInfo == null || !client.RadioInfo.Equals(message.Client.RadioInfo);
                }

                client.RadioInfo = message.Client.RadioInfo;

                var lastSent = new TimeSpan(DateTime.Now.Ticks - session.LastFullRadioSent);

                //send update to everyone
                if (send || changed || lastSent.TotalSeconds > Constants.CLIENT_UPDATE_INTERVAL_LIMIT - 5)
                    SendFullRadioUpdate(session, client);
            }
    }

    private void SendFullRadioUpdate(SRSClientSession session, SRClientBase client)
    {
        var replyMessage = new NetworkMessage
        {
            MsgType = NetworkMessage.MessageType.RADIO_UPDATE,
            Client = new SRClientBase
            {
                ClientGuid = client.ClientGuid,
                Coalition = client.Coalition,
                Name = client.Name,
                LatLngPosition = client.LatLngPosition,
                RadioInfo = client.RadioInfo, //send radio info
                Seat = client.Seat,
                DISEntityId = client.DISEntityId,
                Gateway = client.Gateway,
                AllowRecord = client.AllowRecord
            }
        };
        MulticastWhileOpen(session, replyMessage);
        //marks both as metadata is included in full radio
        session.LastFullRadioSent = DateTime.Now.Ticks;
        _eventAggregator.PublishOnUIThreadAsync(new ServerStateMessage(true,
            new List<SRClientBase>(_clients.Values)));
    }

    private void HandleRadioClientsSync(SRSClientSession session, NetworkMessage message)
    {
        //store new client
        var replyMessage = new NetworkMessage
        {
            MsgType = NetworkMessage.MessageType.SYNC,
            ServerSettings = _serverSettings.ToDictionary(),
            Version = UpdaterChecker.VERSION
        };

        // the list is copied and queued in one step: a CLIENT_DISCONNECT sent in between would arrive before the list
        // that still has that client, which would then stay in this client's list for good
        lock (_registrationLock)
        {
            replyMessage.Clients = new List<SRClientBase>(_clients.Values);
            session.SendAsync(replyMessage.Encode());
        }

        //send update to everyone
        var update = new NetworkMessage
        {
            MsgType = NetworkMessage.MessageType.RADIO_UPDATE,
            Client = new SRClientBase
            {
                ClientGuid = message.Client.ClientGuid,
                RadioInfo = message.Client.RadioInfo,
                Name = message.Client.Name,
                Coalition = message.Client.Coalition,
                Seat = message.Client.Seat,
                DISEntityId = message.Client.DISEntityId,
                Gateway = message.Client.Gateway,
                LatLngPosition = message.Client.LatLngPosition,
                AllowRecord = message.Client.AllowRecord
            }
        };

        // sending the reply can close the connection
        MulticastWhileOpen(session, update);
    }

    private void HandleExternalAWACSModePassword(SRSClientSession session, string password, SRClientBase client)
    {
        // Response of clientCoalition = 0 indicates authentication success (or external AWACS mode disabled)
        var clientCoalition = 0;
        if (_serverSettings.GetGeneralSetting(ServerSettingsKeys.EXTERNAL_AWACS_MODE).BoolValue
            && !string.IsNullOrWhiteSpace(password))
        {
            if (_serverSettings.GetExternalAWACSModeSetting(ServerSettingsKeys.EXTERNAL_AWACS_MODE_BLUE_PASSWORD)
                    .StringValue == password)
                clientCoalition = 2;
            else if (_serverSettings.GetExternalAWACSModeSetting(ServerSettingsKeys.EXTERNAL_AWACS_MODE_RED_PASSWORD)
                         .StringValue == password) clientCoalition = 1;
        }

        // from here on the password decides the side (see LimitClaims); with EAM off nothing is pinned
        if (_serverSettings.GetGeneralSetting(ServerSettingsKeys.EXTERNAL_AWACS_MODE).BoolValue)
            session.EamCoalition = clientCoalition;

        if (_clients.TryGetValue(client.ClientGuid, out var entry))
        {
            entry.Coalition = clientCoalition;
            entry.Name = client.Name;

            _eventAggregator.PublishOnUIThreadAsync(new ServerStateMessage(true,
                new List<SRClientBase>(_clients.Values)));
        }

        var replyMessage = new NetworkMessage
        {
            Client = new SRClientBase
            {
                Coalition = clientCoalition
            },
            MsgType = NetworkMessage.MessageType.EXTERNAL_AWACS_MODE_PASSWORD
        };

        session.SendAsync(replyMessage.Encode());

        var message = new NetworkMessage
        {
            MsgType = NetworkMessage.MessageType.UPDATE,
            Client = new SRClientBase
            {
                ClientGuid = client.ClientGuid,
                Coalition = clientCoalition,
                Name = client.Name,
                LatLngPosition = client.LatLngPosition,
                Seat = client.Seat,
                AllowRecord = client.AllowRecord,
                Gateway = client.Gateway,
                DISEntityId = client.DISEntityId,
            }
        };

        MulticastWhileOpen(session, message);
    }

    private void HandleExternalAWACSModeDisconnect(SRSClientSession session, SRClientBase client)
    {
        session.EamCoalition = null;

        if (_clients.TryGetValue(client.ClientGuid, out var entry))
        {
            entry.Coalition = 0;
            entry.Name = "";

            _eventAggregator.PublishOnUIThreadAsync(new ServerStateMessage(true,
                new List<SRClientBase>(_clients.Values)));

            var message = new NetworkMessage
            {
                MsgType = NetworkMessage.MessageType.RADIO_UPDATE,
                Client = new SRClientBase
                {
                    ClientGuid = client.ClientGuid,
                    Coalition = client.Coalition,
                    Name = client.Name,
                    RadioInfo = new PlayerRadioInfoBase(),
                    LatLngPosition = client.LatLngPosition,
                    Seat = client.Seat,
                    AllowRecord = client.AllowRecord,
                    Gateway = client.Gateway,
                    DISEntityId = client.DISEntityId,
                }
            };

            MulticastWhileOpen(session, message, false);
        }
    }

    public void RequestStop()
    {
        _stopping = true;
        StopSweeping();

        try
        {
            _natHandler?.CloseNATAsync();
        }
        catch
        {
        }

        try
        {
            DisconnectAll();
            Stop();
            _clients.Clear();
        }
        catch (Exception)
        {
        }
    }
}