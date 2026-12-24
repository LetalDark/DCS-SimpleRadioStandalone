using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Caliburn.Micro;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Helpers;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.Player;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Server;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings.Setting;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Network;

/// <summary>
///     The real ServerSync against odd or abusive connections. No sockets: the sessions stand in for connections and
///     keep what would be written to them.
/// </summary>
[TestClass]
public class ServerHardeningTests
{
    private const string Home = "192.0.2.10";

    private static readonly string Me = new('m', 22);

    private string _dir;
    private string _previousCfg;
    private ConcurrentDictionary<string, SRClientBase> _clients;
    private RecordingServer _server;

    [TestInitialize]
    public void Setup()
    {
        _previousCfg = ServerSettingsStore.CFG_FILE_NAME;
        _dir = Path.Combine(Path.GetTempPath(), "srs-hardening-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        ServerSettingsStore.CFG_FILE_NAME = Path.Combine(_dir, "server.cfg");
        ServerSettingsStore.Instance.SetServerSetting(ServerSettingsKeys.UPNP_ENABLED, false);

        _clients = new ConcurrentDictionary<string, SRClientBase>();
        _server = new RecordingServer(_clients);
    }

    [TestCleanup]
    public void Cleanup()
    {
        ServerSettingsStore.CFG_FILE_NAME = _previousCfg;
        try
        {
            Directory.Delete(_dir, true);
        }
        catch (IOException)
        {
            // temp folder, the OS cleans it
        }
    }

    private sealed class FakeSession : SRSClientSession
    {
        private readonly IPEndPoint _remote;
        private readonly RecordingServer _server;

        public readonly List<NetworkMessage> Got = new();

        public bool Closed { get; private set; }

        public Action<NetworkMessage> WhenQueued { get; set; }

        /// <summary>What the system would say about TCP; null where it does not say.</summary>
        public long? TcpSilence { get; set; }

        internal override bool TryGetTcpSilence(out long milliseconds)
        {
            milliseconds = TcpSilence ?? 0;
            return TcpSilence.HasValue;
        }

        public FakeSession(RecordingServer server, string address, BannedIpList banned = null)
            : base(server, banned ?? new BannedIpList())
        {
            _server = server;
            _remote = new IPEndPoint(IPAddress.Parse(address), 50123);
            server.RegisterSession(this);
        }

        /// <summary>As when another thread has closed the socket: asking it for its address throws.</summary>
        public bool SocketGone { get; set; }

        /// <summary>Runs once, the next time the address is asked for.</summary>
        public Action WhenAddressRead { get; set; }

        public override IPEndPoint RemoteEndPoint
        {
            get
            {
                var then = WhenAddressRead;
                WhenAddressRead = null;
                then?.Invoke();
                return SocketGone ? throw new ObjectDisposedException(nameof(Socket)) : _remote;
            }
        }

        protected override bool Enqueue(byte[] buffer, long offset, long size)
        {
            var line = Encoding.UTF8.GetString(buffer, (int)offset, (int)size);
            var message = NetworkMessage.Decode(line.Trim());
            Got.Add(message);
            WhenQueued?.Invoke(message);
            return true;
        }

        public override bool Disconnect()
        {
            if (Closed) return false;

            Closed = true;
            OnDisconnected();
            _server.UnregisterSession(Id);
            return true;
        }

        /// <summary>What the socket layer calls once the connection is accepted.</summary>
        public void Open()
        {
            OnConnected();
        }

        public void Receive(string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            OnReceived(bytes, 0, bytes.Length);
        }
    }

    /// <summary>The real server, keeping what it would send to everybody.</summary>
    private sealed class RecordingServer : ServerSync
    {
        public readonly List<NetworkMessage> Sent = new();

        public Action<NetworkMessage> WhenSending { get; set; }

        public RecordingServer(ConcurrentDictionary<string, SRClientBase> clients)
            : base(clients, new BannedIpList(), new EventAggregator())
        {
        }

        public override bool Multicast(string text)
        {
            Keep(text);
            return true;
        }

        public override bool MulticastAllExeceptOne(string text, Guid guid)
        {
            Keep(text);
            return true;
        }

        private void Keep(string text)
        {
            var message = NetworkMessage.Decode(text.Trim());
            Sent.Add(message);
            WhenSending?.Invoke(message);
        }
    }

    private static SRClientBase Description(string guid, string name, double freq)
    {
        var info = new PlayerRadioInfoBase();
        info.radios[1] = new RadioBase { freq = freq, modulation = Modulation.AM };
        return new SRClientBase
        {
            ClientGuid = guid, Name = name, RadioInfo = info, LatLngPosition = new LatLngPosition()
        };
    }

    private void Send(FakeSession session, NetworkMessage.MessageType type, SRClientBase client)
    {
        _server.HandleMessage(session, new NetworkMessage
        {
            MsgType = type,
            Version = UpdaterChecker.MINIMUM_PROTOCOL_VERSION,
            Client = client
        });
    }

    private FakeSession Connect(string address, string guid, string name)
    {
        var session = new FakeSession(_server, address);
        Send(session, NetworkMessage.MessageType.SYNC, Description(guid, name, 251e6));
        return session;
    }

    /// <summary>
    ///     Closes <paramref name="session" /> from another thread, as a kick or a dead socket would, and says whether
    ///     it could finish while the caller was still sending.
    /// </summary>
    private static (bool Finished, Thread Other) CloseFromAnotherThread(FakeSession session)
    {
        var other = new Thread(() => session.Disconnect()) { IsBackground = true };
        other.Start();
        return (other.Join(500), other);
    }

    [TestMethod]
    public void NobodyLeavesBetweenTheListOfASyncAndItsSending()
    {
        var leaving = Connect("192.0.2.20", new string('x', 22), "Xavi");
        var session = new FakeSession(_server, Home);
        (bool Finished, Thread Other) closing = default;
        session.WhenQueued = message =>
        {
            if (message.MsgType == NetworkMessage.MessageType.SYNC) closing = CloseFromAnotherThread(leaving);
        };

        Send(session, NetworkMessage.MessageType.SYNC, Description(Me, "Anna", 251e6));

        Assert.IsFalse(closing.Finished, "a departure could be announced before the list that still has it");
        Assert.IsTrue(closing.Other.Join(10_000));
    }

    [TestMethod]
    [DataRow(NetworkMessage.MessageType.UPDATE)]
    [DataRow(NetworkMessage.MessageType.RADIO_UPDATE)]
    [DataRow(NetworkMessage.MessageType.EXTERNAL_AWACS_MODE_PASSWORD)]
    [DataRow(NetworkMessage.MessageType.EXTERNAL_AWACS_MODE_DISCONNECT)]
    public void AClientCannotBeAnnouncedGoneWhileNewsAboutItIsBeingSent(NetworkMessage.MessageType type)
    {
        var session = Connect(Home, Me, "Anna");
        (bool Finished, Thread Other) closing = default;
        _server.WhenSending = message =>
        {
            if (message.MsgType != NetworkMessage.MessageType.CLIENT_DISCONNECT && closing.Other == null)
                closing = CloseFromAnotherThread(session);
        };

        Send(session, type, Description(Me, "Bea", 252e6));

        Assert.IsNotNull(closing.Other, "nothing was sent to everybody");
        Assert.IsFalse(closing.Finished, "its departure could be sent in the middle");
        Assert.IsTrue(closing.Other.Join(10_000));
        Assert.AreEqual(NetworkMessage.MessageType.CLIENT_DISCONNECT, _server.Sent.Last().MsgType);
    }

    [TestMethod]
    public void NothingIsSaidAboutAClientAfterItsConnectionHasClosed()
    {
        var session = Connect(Home, Me, "Anna");
        _server.Sent.Clear();
        // the answer to the password cannot be sent: the connection closes there and then
        session.WhenQueued = _ => session.Disconnect();

        Send(session, NetworkMessage.MessageType.EXTERNAL_AWACS_MODE_PASSWORD, Description(Me, "Anna", 251e6));

        Assert.AreEqual(NetworkMessage.MessageType.CLIENT_DISCONNECT, _server.Sent.Single().MsgType);
    }

    private static string Lines(int count)
    {
        var ping = new NetworkMessage
            { MsgType = NetworkMessage.MessageType.PING, Client = new SRClientBase { ClientGuid = Me } }.Encode();
        return string.Concat(Enumerable.Repeat(ping, count));
    }

    [TestMethod]
    public void AConnectionThatFloodsIsClosed()
    {
        var now = 1_000_000L;
        _server.Clock = () => now;
        _server.MaxMessagesPerSecond = 50;
        var session = new FakeSession(_server, Home);

        // ten seconds' worth at once, then the rate
        session.Receive(Lines(500));
        Assert.IsFalse(session.Closed);
        now += 1000;
        session.Receive(Lines(50));
        Assert.IsFalse(session.Closed);

        session.Receive(Lines(1));

        Assert.IsTrue(session.Closed);
    }

    [TestMethod]
    [DataRow("127.0.0.1", 50)]
    [DataRow(Home, 0)]
    public void NoLimitForTheServersOwnMachineNorWhenItIsOff(string address, int perSecond)
    {
        _server.Clock = () => 1_000_000L;
        _server.MaxMessagesPerSecond = perSecond;
        var session = new FakeSession(_server, address);
        session.Open();

        session.Receive(Lines(2000));

        Assert.IsFalse(session.Closed);
    }

    [TestMethod]
    public void LinesStillBeingReadWhenTheSocketHasBeenClosedDoNotThrow()
    {
        var session = new FakeSession(_server, Home);
        session.Open();
        session.SocketGone = true;

        session.Receive(Lines(3));

        Assert.IsFalse(session.Closed, "it was not the reading that had to close it");
    }

    [TestMethod]
    public void AnErrorWhileReadingClosesThatConnectionOnly()
    {
        var other = Connect("192.0.2.20", new string('x', 22), "Xavi");
        var session = new FakeSession(_server, Home);
        _server.Clock = () => throw new InvalidOperationException("something nobody expected");

        session.Receive(Lines(1));

        Assert.IsTrue(session.Closed);
        Assert.IsFalse(other.Closed);
    }

    [TestMethod]
    [DataRow(Home)]
    [DataRow("127.0.0.1")]
    public void AConnectionWhoseAddressCannotBeReadIsClosedNotThrown(string address)
    {
        var session = new FakeSession(_server, address) { SocketGone = true };

        session.Open();

        Assert.IsTrue(session.Closed);
    }

    [TestMethod]
    public void TheDefaultLimitIsOnAndRoomy()
    {
        Assert.AreEqual(50, _server.MaxMessagesPerSecond);
    }

    [TestMethod]
    public void TheConnectionOverTheLimitIsRefused()
    {
        _server.MaxConnections = 2;

        var first = new FakeSession(_server, "192.0.2.1");
        first.Open();
        var second = new FakeSession(_server, "192.0.2.2");
        second.Open();
        var third = new FakeSession(_server, "192.0.2.3");
        third.Open();
        var local = new FakeSession(_server, "127.0.0.1");
        local.Open();

        Assert.IsFalse(first.Closed);
        Assert.IsFalse(second.Closed);
        Assert.IsTrue(third.Closed);
        Assert.IsFalse(local.Closed, "a program on the server's machine was kept out");
    }

    [TestMethod]
    public void TheDefaultConnectionLimitIsOnAndRoomy()
    {
        Assert.AreEqual(1000, _server.MaxConnections);
    }

    private FakeSession Opened(string address)
    {
        var session = new FakeSession(_server, address);
        session.Open();
        return session;
    }

    private int CountedFrom(string address)
    {
        return _server.OpenByAddress.Count(IPAddress.Parse(address));
    }

    [TestMethod]
    public void TheConnectionOverTheLimitFromOneAddressIsRefused()
    {
        _server.MaxConnectionsPerAddress = 2;

        var first = Opened(Home);
        // the same address, as an IPv6 socket would give it
        var second = Opened("::ffff:" + Home);
        var third = Opened(Home);
        var elsewhere = Opened("192.0.2.11");

        Assert.IsFalse(first.Closed);
        Assert.IsFalse(second.Closed);
        Assert.IsTrue(third.Closed);
        Assert.IsFalse(elsewhere.Closed, "one address kept another out");
        Assert.AreEqual(2, CountedFrom(Home), "the refused one kept its place");
    }

    [TestMethod]
    public void ABannedAddressCannotTakeMorePlacesThanTheOthers()
    {
        _server.MaxConnectionsPerAddress = 2;
        var banned = new BannedIpList();
        banned.Add(IPAddress.Parse(Home));

        var sessions = Enumerable.Range(0, 3).Select(_ => new FakeSession(_server, Home, banned)).ToList();
        sessions.ForEach(session => session.Open());

        // the first two wait to be told why; the third is closed at once
        CollectionAssert.AreEqual(new[] { false, false, true }, sessions.Select(session => session.Closed).ToArray());

        sessions.ForEach(session => session.Disconnect());
        Assert.AreEqual(0, _server.OpenByAddress.Addresses);
    }

    [TestMethod]
    public void AClosedConnectionGivesItsPlaceBack()
    {
        _server.MaxConnectionsPerAddress = 1;
        var first = Opened(Home);
        first.Disconnect();

        var second = Opened(Home);
        Assert.IsFalse(second.Closed);

        second.Disconnect();
        Assert.AreEqual(0, _server.OpenByAddress.Addresses);
    }

    [TestMethod]
    public void AConnectionClosedWhileItIsBeingOpenedKeepsNoPlace()
    {
        var session = new FakeSession(_server, Home);
        // as a send that fails on another thread before the connection has been counted
        session.WhenAddressRead = () => session.Disconnect();

        session.Open();

        Assert.IsTrue(session.Closed);
        Assert.AreEqual(0, _server.OpenByAddress.Addresses);
    }

    [TestMethod]
    [DataRow("127.0.0.1", 1)]
    [DataRow("::ffff:127.0.0.1", 1)]
    [DataRow(Home, 0)]
    public void NoLimitByAddressForTheServersOwnMachineNorWhenItIsOff(string address, int limit)
    {
        _server.MaxConnectionsPerAddress = limit;

        var sessions = Enumerable.Range(0, 60).Select(_ => Opened(address)).ToList();

        Assert.IsFalse(sessions.Any(session => session.Closed));
    }

    [TestMethod]
    public void TheDefaultLimitByAddressIsFifty()
    {
        Assert.AreEqual(50, _server.MaxConnectionsPerAddress);
    }

    /// <summary>A client registered now; the sweep then looks <paramref name="seconds" /> later.</summary>
    private FakeSession ClientQuietFor(int seconds, bool heardOnUdp, long? tcpSilenceSeconds, string address = Home)
    {
        var start = Environment.TickCount64;
        var session = Connect(address, Me, "Anna");
        if (heardOnUdp) _clients[Me].LastUdpHeard = start;
        session.TcpSilence = tcpSilenceSeconds * 1000;
        _server.Clock = () => start + seconds * 1000L + 500;
        return session;
    }

    [TestMethod]
    // heard on UDP before: 90 s of nothing at all
    [DataRow(89, true, 95L, false)]
    [DataRow(95, true, 95L, true)]
    // the other end still acknowledges over TCP: it is there, however quiet the program is
    [DataRow(600, true, 5L, false)]
    // never heard on UDP: twice as long
    [DataRow(95, false, 95L, false)]
    [DataRow(179, false, 185L, false)]
    [DataRow(185, false, 185L, true)]
    [DataRow(600, false, 10L, false)]
    // the system does not say when TCP last answered: nobody is closed by the sweep
    [DataRow(600, true, null, false)]
    public void OnlyAConnectionWithNothingAtAllComingFromItIsClosed(int quiet, bool heardOnUdp, long? tcp,
        bool closed)
    {
        var session = ClientQuietFor(quiet, heardOnUdp, tcp);

        _server.CloseDeadConnections();

        Assert.AreEqual(closed, session.Closed);
        Assert.AreEqual(!closed, _clients.ContainsKey(Me));
    }

    [TestMethod]
    public void AUdpPingKeepsAClientWhoseTcpIsStuck()
    {
        var session = ClientQuietFor(600, true, 600);
        _clients[Me].LastUdpHeard = _server.Clock() - 20_000;

        _server.CloseDeadConnections();

        Assert.IsFalse(session.Closed);
    }

    [TestMethod]
    public void TheServersOwnMachineAndASweepThatIsOffCloseNobody()
    {
        var local = ClientQuietFor(600, true, 600, "127.0.0.1");
        _server.CloseDeadConnections();
        Assert.IsFalse(local.Closed);

        var session = ClientQuietFor(600, true, 600);
        _server.DeadAfterSeconds = 0;
        _server.CloseDeadConnections();
        Assert.IsFalse(session.Closed);
    }

    [TestMethod]
    public void AConnectionThatNeverSaysWhoItIsIsClosed()
    {
        var start = Environment.TickCount64;
        var session = new FakeSession(_server, Home);
        _server.Clock = () => start + 80_000;
        _server.CloseDeadConnections();
        Assert.IsFalse(session.Closed);

        // saying something is not enough
        session.Receive("{}\n");
        _server.Clock = () => start + 92_000;
        _server.CloseDeadConnections();

        Assert.IsTrue(session.Closed);
    }

    [TestMethod]
    public void TheDefaultIsNinetySeconds()
    {
        Assert.AreEqual(90, _server.DeadAfterSeconds);
    }

    // a socket that is never connected nor listening: only its options are read back
    [TestMethod]
    [DataRow(90, 5, 15)]
    [DataRow(650, 5, 127)]
    [DataRow(651, 6, 106)]
    [DataRow(3600, 29, 123)]
    [DataRow(int.MaxValue, 32767, 127)]
    public void KeepAliveNeverAsksForMoreProbesThanTheSystemTakes(int seconds, int every, int probes)
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        _server.DeadAfterSeconds = seconds;

        _server.SetKeepAlive(socket);

        Assert.AreEqual(every,
            (int)socket.GetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval));
        Assert.AreEqual(probes,
            (int)socket.GetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount));
    }

    [TestMethod]
    public void KeepAliveOnASocketAlreadyClosedDoesNotThrow()
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.Dispose();

        _server.SetKeepAlive(socket);
    }

    [TestMethod]
    public void AnyByteThatArrivesCountsAsHearingFromTheConnection()
    {
        var session = new FakeSession(_server, Home) { LastDataAt = 0 };

        // not even a whole message
        session.Receive("{");

        Assert.AreNotEqual(0, session.LastDataAt);
    }

    [TestMethod]
    public void WhenItComesBackFromTheSameAddressItStillCountsAsHeardOnUdp()
    {
        Connect(Home, Me, "Anna");
        _clients[Me].LastUdpHeard = 12345;

        Connect(Home, Me, "Anna");

        Assert.AreEqual(12345, _clients[Me].LastUdpHeard);
    }

    [TestMethod]
    public void AClientThatSyncedWithoutRadiosCanStillSetThem()
    {
        var session = new FakeSession(_server, Home);
        Send(session, NetworkMessage.MessageType.SYNC, new SRClientBase { ClientGuid = Me, Name = "Anna" });
        _server.Sent.Clear();

        Send(session, NetworkMessage.MessageType.RADIO_UPDATE, Description(Me, "Anna", 252e6));

        Assert.AreEqual(252e6, _clients[Me].RadioInfo.radios[1].freq);
        Assert.AreEqual(NetworkMessage.MessageType.RADIO_UPDATE, _server.Sent.Single().MsgType);
    }

    [TestMethod]
    public void AClientThatSyncedWithoutAPositionCanStillChangeItsName()
    {
        var session = new FakeSession(_server, Home);
        Send(session, NetworkMessage.MessageType.SYNC, new SRClientBase { ClientGuid = Me, Name = "Anna" });
        _server.Sent.Clear();

        Send(session, NetworkMessage.MessageType.UPDATE, Description(Me, "Bea", 251e6));

        Assert.AreEqual("Bea", _clients[Me].Name);
        Assert.AreEqual(NetworkMessage.MessageType.UPDATE, _server.Sent.Single().MsgType);
    }

    [TestMethod]
    public void AGatewayUnitWithFewRadiosComesAndGoes()
    {
        var gateway = Connect("127.0.0.1", Me, "Gate");
        var unit = new string('u', 22);
        var few = Description(unit, "Unit", 251e6);
        few.RadioInfo.radios = new[] { new RadioBase(), null, new RadioBase { freq = 252e6 } };

        Send(gateway, NetworkMessage.MessageType.GATEWAY_CLIENT_FULL_UPDATE, few);

        Assert.AreEqual(3, _clients[unit].RadioInfo.radios.Length);
        Assert.AreEqual(252e6, _clients[unit].RadioInfo.radios[2].freq);

        _server.Sent.Clear();
        Send(gateway, NetworkMessage.MessageType.GATEWAY_CLIENT_DISCONNECT, few);

        Assert.IsFalse(_clients.ContainsKey(unit));
        Assert.AreEqual(NetworkMessage.MessageType.CLIENT_DISCONNECT, _server.Sent.Single().MsgType);
    }

    [TestMethod]
    public async Task AClientListThatCannotBeWrittenIsReportedNotThrown()
    {
        var path = Path.Combine(_dir, "clients-list.json");
        var odd = Description(Me, "Anna", 251e6);
        // JSON has no way to write it: the serializer throws
        odd.LatLngPosition.lat = double.NaN;

        Assert.IsNotNull(await ServerState.WriteClientList(new[] { odd }, path));
        // a folder where the file should be
        Assert.IsNotNull(await ServerState.WriteClientList(new[] { Description(Me, "Anna", 251e6) }, _dir));

        Assert.IsNull(await ServerState.WriteClientList(new[] { Description(Me, "Anna", 251e6) }, path));
        StringAssert.Contains(File.ReadAllText(path), "Anna");
    }
}
