using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using Caliburn.Micro;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Helpers;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.Player;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Server;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Server.ConnectionLogging;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings.Setting;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NLog.Config;
using NLog.Targets;
using NLog.Targets.Wrappers;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Network;

/// <summary>
///     A client that lost its connection and comes back while the server still holds the old one (it has not noticed
///     that it is dead). From the same address the new connection takes the old one's place; from another address it
///     does only once the old one has gone silent, so nobody can push a connected client out.
///     No sockets: the real ServerSync, with sessions that stand in for connections.
/// </summary>
[TestClass]
public class ReconnectionTests
{
    private const string Home = "192.0.2.10";
    private const string Elsewhere = "203.0.113.9";

    private static readonly string Me = new('m', 22);

    private string _dir;
    private string _previousCfg;
    private LoggingConfiguration _previousLogging;
    private MemoryTarget _connectionLines;
    private MemoryTarget _serverLines;
    private ConcurrentDictionary<string, SRClientBase> _clients;
    private ServerSync _server;

    [TestInitialize]
    public void Setup()
    {
        _previousCfg = ServerSettingsStore.CFG_FILE_NAME;
        _dir = Path.Combine(Path.GetTempPath(), "srs-reconnect-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        ServerSettingsStore.CFG_FILE_NAME = Path.Combine(_dir, "server.cfg");
        ServerSettingsStore.Instance.SetServerSetting(ServerSettingsKeys.UPNP_ENABLED, false);
        ServerSettingsStore.Instance.SetGeneralSetting(ServerSettingsKeys.CONNECTION_LOG_ENABLED, true);

        // the connection log and the server log into memory
        _previousLogging = NLog.LogManager.Configuration;
        _connectionLines = new MemoryTarget { Layout = "${message}" };
        _serverLines = new MemoryTarget { Layout = "${level}|${message}" };
        var logging = new LoggingConfiguration();
        logging.AddTarget(LoggingHelper.ConnectionTargetName,
            new AsyncTargetWrapper(new FileTarget { FileName = Path.Combine(_dir, "unused.csv") }));
        logging.LoggingRules.Add(new LoggingRule(ConnectionLogger.LoggerName, NLog.LogLevel.Info, _connectionLines)
            { Final = true });
        logging.LoggingRules.Add(new LoggingRule("*", NLog.LogLevel.Info, _serverLines));
        NLog.LogManager.Configuration = logging;

        _clients = new ConcurrentDictionary<string, SRClientBase>();
        _server = new ServerSync(_clients, new BannedIpList(), new EventAggregator());
    }

    [TestCleanup]
    public void Cleanup()
    {
        ServerSettingsStore.Instance.SetGeneralSetting(ServerSettingsKeys.CONNECTION_LOG_ENABLED, false);
        ServerSettingsStore.CFG_FILE_NAME = _previousCfg;
        NLog.LogManager.Configuration = _previousLogging;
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
        private readonly ServerSync _server;

        public bool Closed { get; private set; }

        public FakeSession(ServerSync server, string address) : base(server, new BannedIpList())
        {
            _server = server;
            _remote = new IPEndPoint(IPAddress.Parse(address), 50123);
            ConnectionLog = server.ConnectionOpened(_remote.Address);
            server.RegisterSession(this);
        }

        public override IPEndPoint RemoteEndPoint => _remote;

        public override bool Disconnect()
        {
            if (Closed) return false;

            Closed = true;
            OnDisconnected();
            _server.UnregisterSession(Id);
            return true;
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

    private void Send(FakeSession session, NetworkMessage.MessageType type, string name, double freq,
        string guid = null, string version = null)
    {
        _server.HandleMessage(session, new NetworkMessage
        {
            MsgType = type,
            Version = version ?? UpdaterChecker.MINIMUM_PROTOCOL_VERSION,
            Client = Description(guid ?? Me, name, freq)
        });
    }

    private FakeSession Connect(string address, string name, double freq)
    {
        var session = new FakeSession(_server, address);
        Send(session, NetworkMessage.MessageType.SYNC, name, freq);
        return session;
    }

    private double Frequency => _clients[Me].RadioInfo.radios[1].freq;

    private string[] ConnectionLines => _connectionLines.Logs.Where(l => !l.StartsWith("EVENT")).ToArray();

    [TestMethod]
    public void FromTheSameAddressTheNewConnectionTakesTheOldOnesPlace()
    {
        var old = Connect(Home, "Anna", 251e6);

        var again = Connect(Home, "Anna", 252e6);

        Assert.AreEqual(again.Id, _clients[Me].ClientSession);
        Assert.AreEqual(Me, again.SRSGuid);
        Assert.AreEqual(252e6, Frequency);
        Assert.IsTrue(old.Closed, "the old connection was left open");
        Assert.IsFalse(again.Closed);

        // what used to fail: the next radio change of the new connection
        Send(again, NetworkMessage.MessageType.RADIO_UPDATE, "Anna", 253e6);
        Assert.AreEqual(253e6, Frequency);
    }

    [TestMethod]
    public void NothingFromTheReplacedConnectionCountsAndClosingItAgainRemovesNothing()
    {
        var old = Connect(Home, "Anna", 251e6);
        var again = Connect(Home, "Anna", 252e6);

        Send(old, NetworkMessage.MessageType.RADIO_UPDATE, "Stale", 111e6);
        Send(old, NetworkMessage.MessageType.SYNC, "Stale", 111e6);
        _server.HandleDisconnect(old);

        Assert.AreEqual("Anna", _clients[Me].Name);
        Assert.AreEqual(252e6, Frequency);
        Assert.AreEqual(again.Id, _clients[Me].ClientSession);
    }

    [TestMethod]
    public void ClosingAConnectionThatNoLongerHoldsTheEntryLeavesIt()
    {
        var old = Connect(Home, "Anna", 251e6);
        var again = Connect(Home, "Anna", 252e6);

        // as if the old one closed on its own, on another thread, just after the new one had taken over
        _server.HandleDisconnect(old);

        Assert.IsTrue(_clients.ContainsKey(Me));
        Assert.AreEqual(again.Id, _clients[Me].ClientSession);

        again.Disconnect();
        Assert.IsFalse(_clients.ContainsKey(Me), "the entry stayed after its own connection closed");
    }

    [TestMethod]
    public void TheAudioAddressAndTheMuteStayWithTheClient()
    {
        Connect(Home, "Anna", 251e6);
        var voip = new IPEndPoint(IPAddress.Parse(Home), 40000);
        _clients[Me].VoipPort = voip;
        _clients[Me].Muted = true;

        Connect(Home, "Anna", 251e6);

        Assert.AreEqual(voip, _clients[Me].VoipPort);
        Assert.IsTrue(_clients[Me].Muted, "coming back lifted a mute");
    }

    [TestMethod]
    public void TheConnectionLogClosesTheOldConnectionBeforeItOpensTheNewOne()
    {
        Connect(Home, "Anna", 251e6);
        var again = Connect(Home, "Anna", 251e6);
        again.Disconnect();

        var lines = ConnectionLines;
        CollectionAssert.AreEqual(new[] { "CONNECT", "DISCONNECT", "CONNECT", "DISCONNECT" },
            lines.Select(l => l.Split(", ")[0]).ToArray(), string.Join("\n", lines));
        StringAssert.EndsWith(lines[1], ", timeout");
        StringAssert.Contains(lines[1], "Anna");
        StringAssert.EndsWith(lines[3], ", cierre");
    }

    [TestMethod]
    public void AnOlderConnectionThatSpeaksLateDoesNotTakeTheClientBack()
    {
        var late = new FakeSession(_server, Home);
        var current = Connect(Home, "Anna", 252e6);

        Send(late, NetworkMessage.MessageType.SYNC, "Stale", 111e6);

        Assert.IsTrue(late.Closed);
        Assert.IsFalse(current.Closed);
        Assert.AreEqual(current.Id, _clients[Me].ClientSession);
        Assert.AreEqual(252e6, Frequency);
    }

    [TestMethod]
    public void FromAnotherAddressTheNewcomerIsDisconnectedAndTheClientStays()
    {
        var holder = Connect(Home, "Anna", 251e6);

        var newcomer = Connect(Elsewhere, "Intruder", 111e6);

        Assert.IsTrue(newcomer.Closed, "the newcomer was left connected and ignored");
        Assert.IsNull(newcomer.SRSGuid);
        Assert.IsFalse(holder.Closed, "a connected client was pushed out");
        Assert.AreEqual(holder.Id, _clients[Me].ClientSession);
        Assert.AreEqual("Anna", _clients[Me].Name);
        Assert.AreEqual(251e6, Frequency);
        Assert.AreEqual(1, _serverLines.Logs.Count(l => l.StartsWith("Warn") && l.Contains("another address")),
            string.Join("\n", _serverLines.Logs));
        Assert.AreEqual(1, ConnectionLines.Length, "the refused connection got into the connection log");

        // whatever was already on its way from it
        Send(newcomer, NetworkMessage.MessageType.RADIO_UPDATE, "Intruder", 111e6);
        Assert.AreEqual(251e6, Frequency);

        Send(holder, NetworkMessage.MessageType.RADIO_UPDATE, "Anna", 254e6);
        Assert.AreEqual(254e6, Frequency);
    }

    /// <summary>The 22-byte UDP packet a client sends every 15 seconds, from the given address.</summary>
    private bool Ping(string address, int port = 40000)
    {
        var router = new UDPVoiceRouter(_clients, new EventAggregator());
        return router.HandlePing(Encoding.ASCII.GetBytes(Me), new IPEndPoint(IPAddress.Parse(address), port));
    }

    private void Later(int milliseconds)
    {
        _server.Clock = () => Environment.TickCount64 + milliseconds;
    }

    [TestMethod]
    public void FromAnotherAddressTheNewConnectionTakesThePlaceOfASilentOne()
    {
        var old = Connect(Home, "Anna", 251e6);
        Assert.IsTrue(Ping(Home));
        _clients[Me].Muted = true;

        Later(ServerSync.SilentAfterMs + 1000);
        var moved = Connect(Elsewhere, "Anna", 252e6);

        Assert.IsTrue(old.Closed, "the silent connection was left open");
        Assert.IsFalse(moved.Closed);
        Assert.AreEqual(moved.Id, _clients[Me].ClientSession);
        Assert.AreEqual(Me, moved.SRSGuid);
        Assert.AreEqual(IPAddress.Parse(Elsewhere), _clients[Me].ConnectionAddress);
        Assert.IsNull(_clients[Me].VoipPort, "voice would still go to the address the client has left");
        Assert.IsTrue(_clients[Me].Muted, "coming back lifted a mute");
        Assert.AreEqual(252e6, Frequency);

        Assert.IsTrue(Ping(Elsewhere, 40001));
        Assert.AreEqual(IPAddress.Parse(Elsewhere), _clients[Me].VoipPort.Address);
        Assert.IsFalse(Ping(Home), "a packet from the old address still counted");
        Send(moved, NetworkMessage.MessageType.RADIO_UPDATE, "Anna", 253e6);
        Assert.AreEqual(253e6, Frequency);

        var lines = ConnectionLines;
        CollectionAssert.AreEqual(new[] { "CONNECT", "DISCONNECT", "CONNECT" },
            lines.Select(l => l.Split(", ")[0]).ToArray(), string.Join("\n", lines));
        StringAssert.Contains(lines[1], Home);
        StringAssert.EndsWith(lines[1], ", timeout");
        StringAssert.Contains(lines[2], Elsewhere);
    }

    [TestMethod]
    public void FromAnotherAddressAConnectionHeardOnUdpLatelyKeepsItsPlace()
    {
        var holder = Connect(Home, "Anna", 251e6);
        Assert.IsTrue(Ping(Home));

        Later(ServerSync.SilentAfterMs - 1000);
        var newcomer = Connect(Elsewhere, "Intruder", 111e6);

        Assert.IsTrue(newcomer.Closed);
        Assert.IsFalse(holder.Closed, "a connected client was pushed out");
        Assert.AreEqual(holder.Id, _clients[Me].ClientSession);
        Assert.AreEqual(251e6, Frequency);
    }

    [TestMethod]
    public void VoiceCountsAsHearingTheClientToo()
    {
        Connect(Home, "Anna", 251e6);
        var router = new UDPVoiceRouter(_clients, new EventAggregator());
        var packet = new byte[60];
        Encoding.ASCII.GetBytes(Me).CopyTo(packet, packet.Length - 22);

        router.ResolveSender(new PendingPacket
        {
            RawBytes = packet, ReceivedFrom = new IPEndPoint(IPAddress.Parse(Elsewhere), 40000)
        });
        Assert.AreEqual(0, _clients[Me].LastUdpHeard, "a packet from somewhere else counted");

        router.ResolveSender(new PendingPacket
        {
            RawBytes = packet, ReceivedFrom = new IPEndPoint(IPAddress.Parse(Home), 40000)
        });
        Assert.AreNotEqual(0, _clients[Me].LastUdpHeard);
    }

    [TestMethod]
    public void FromAnotherAddressAClientNeverHeardOnUdpKeepsItsPlace()
    {
        var holder = Connect(Home, "Anna", 251e6);

        Later(3_600_000);
        var newcomer = Connect(Elsewhere, "Intruder", 111e6);

        Assert.IsTrue(newcomer.Closed);
        Assert.IsFalse(holder.Closed);
        Assert.AreEqual(holder.Id, _clients[Me].ClientSession);
    }

    [TestMethod]
    public void FromAnotherAddressAClientThatStillTalksOverTcpKeepsItsPlace()
    {
        var holder = Connect(Home, "Anna", 251e6);
        Assert.IsTrue(Ping(Home));

        // its UDP has stopped arriving, but it sent something a second ago
        Later(ServerSync.SilentAfterMs + 1000);
        holder.LastDataAt = _server.Clock() - 1000;
        var newcomer = Connect(Elsewhere, "Intruder", 111e6);

        Assert.IsTrue(newcomer.Closed);
        Assert.IsFalse(holder.Closed, "a connected client was pushed out");
        Assert.AreEqual(holder.Id, _clients[Me].ClientSession);
    }

    [TestMethod]
    public void AnOlderConnectionFromAnotherAddressDoesNotTakeASilentOnesPlace()
    {
        var late = new FakeSession(_server, Elsewhere);
        var current = Connect(Home, "Anna", 252e6);
        Assert.IsTrue(Ping(Home));

        Later(ServerSync.SilentAfterMs + 1000);
        Send(late, NetworkMessage.MessageType.SYNC, "Stale", 111e6);

        Assert.IsTrue(late.Closed);
        Assert.IsFalse(current.Closed);
        Assert.AreEqual(current.Id, _clients[Me].ClientSession);
    }

    [TestMethod]
    public void AConnectionWithAnUnsupportedVersionReplacesNobody()
    {
        var holder = Connect(Home, "Anna", 251e6);

        var old = new FakeSession(_server, Home);
        Send(old, NetworkMessage.MessageType.SYNC, "Anna", 111e6, version: "1.0.0.0");

        Assert.IsTrue(old.Closed);
        Assert.IsFalse(holder.Closed);
        Assert.AreEqual(holder.Id, _clients[Me].ClientSession);
    }

    [TestMethod]
    public void TheUnitsOfAReplacedGatewayConnectionGoWithIt()
    {
        var unit = new string('u', 22);
        var old = Connect("127.0.0.1", "Gateway", 251e6);
        var description = Description(unit, "Unit", 260e6);
        description.GatewayClient = true;
        _server.HandleMessage(old, new NetworkMessage
        {
            MsgType = NetworkMessage.MessageType.GATEWAY_CLIENT_FULL_UPDATE, Client = description
        });
        Assert.IsTrue(_clients.ContainsKey(unit));

        var again = Connect("127.0.0.1", "Gateway", 251e6);

        Assert.IsFalse(_clients.ContainsKey(unit), "the unit of the closed connection was left behind");
        Assert.AreEqual(again.Id, _clients[Me].ClientSession);
    }
}
