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
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings.Setting;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Network;

/// <summary>
///     Who gets to hear what on an External AWACS Mode server: the EAM password is what puts a client on a side, and
///     the side is what keeps its audio from the other one. Two ways around it were open: a client claiming
///     "Gateway" (the server sends a gateway everything, on any frequency) and a client changing its own side after
///     the password gave it one.
///     No sockets: the real ServerSync and UDPVoiceRouter run on the same client list, and the client's address comes
///     from a stand-in session, so "another machine" and "this machine" can both be tested. Passwords are made up.
/// </summary>
[TestClass]
public class GatewayAndCoalitionTests
{
    private const string BluePassword = "test-blue-password";
    private const string RedPassword = "test-red-password";

    private const double RedFreq = 251.0e6;
    private const double BlueFreq = 252.0e6;

    private const string OtherMachine = "203.0.113.9";

    private string _dir;
    private string _previousCfg;
    private ConcurrentDictionary<string, SRClientBase> _clients;
    private ServerSync _server;
    private UDPVoiceRouter _router;
    private int _nextVoicePort;

    [TestInitialize]
    public void Setup()
    {
        _previousCfg = ServerSettingsStore.CFG_FILE_NAME;
        _dir = Path.Combine(Path.GetTempPath(), "srs-gateway-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        ServerSettingsStore.CFG_FILE_NAME = Path.Combine(_dir, "server.cfg");

        var settings = ServerSettingsStore.Instance;
        settings.SetServerSetting(ServerSettingsKeys.UPNP_ENABLED, false);
        settings.SetGeneralSetting(ServerSettingsKeys.EXTERNAL_AWACS_MODE, true);
        settings.SetGeneralSetting(ServerSettingsKeys.COALITION_AUDIO_SECURITY, true);
        settings.SetGeneralSetting(ServerSettingsKeys.SPECTATORS_AUDIO_DISABLED, false);
        Assert.IsTrue(settings.SetExternalAWACSModePasswords(BluePassword, RedPassword));

        _clients = new ConcurrentDictionary<string, SRClientBase>();
        var events = new EventAggregator();
        _server = new ServerSync(_clients, new BannedIpList(), events);
        _router = new UDPVoiceRouter(_clients, events);
        _nextVoicePort = 60000;
    }

    [TestCleanup]
    public void Cleanup()
    {
        // the store is shared by all the tests
        ServerSettingsStore.Instance.SetGeneralSetting(ServerSettingsKeys.EAM_COALITION_FROM_PASSWORD_ONLY, false);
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

    // ---- a client that never opens a socket: the server only sees its address and what it sends ----

    private sealed class FakeSession : SRSClientSession
    {
        private readonly IPEndPoint _remote;

        public FakeSession(ServerSync server, string address) : base(server, new BannedIpList())
        {
            _remote = new IPEndPoint(IPAddress.Parse(address), 50123);
        }

        public override IPEndPoint RemoteEndPoint => _remote;

        /// <summary>The message arrives the way it does from a socket: encoded, split into lines and handed to the session.</summary>
        public void Receive(NetworkMessage message)
        {
            var bytes = Encoding.UTF8.GetBytes(message.Encode());
            OnReceived(bytes, 0, bytes.Length);
        }
    }

    private sealed class Peer
    {
        public FakeSession Session;
        public string Guid;
        public IPEndPoint Voip;

        /// <summary>Where its UDP packets come from: the address of its TCP connection (what NAT gives a player), any port.</summary>
        public IPEndPoint Udp;
    }

    private static string GuidOf(string name) => name.PadRight(22, '_').Substring(0, 22);

    private static PlayerRadioInfoBase TunedTo(double freq)
    {
        var info = new PlayerRadioInfoBase();
        info.radios[0] = new RadioBase { freq = freq, modulation = Modulation.AM };
        return info;
    }

    private SRClientBase Description(string guid, string name, int coalition, bool gateway, double freq)
    {
        return new SRClientBase
        {
            ClientGuid = guid,
            Name = name,
            Coalition = coalition,
            Gateway = gateway,
            RadioInfo = TunedTo(freq),
            LatLngPosition = new LatLngPosition()
        };
    }

    private Peer Connect(string address, string name, double freq, int claimedCoalition = 0, bool claimsGateway = false)
    {
        var peer = new Peer
        {
            Session = new FakeSession(_server, address),
            Guid = GuidOf(name),
            Voip = new IPEndPoint(IPAddress.Loopback, _nextVoicePort++)
        };
        peer.Udp = new IPEndPoint(IPAddress.Parse(address), peer.Voip.Port);

        _server.HandleMessage(peer.Session, new NetworkMessage
        {
            MsgType = NetworkMessage.MessageType.SYNC,
            Version = UpdaterChecker.MINIMUM_PROTOCOL_VERSION,
            Client = Description(peer.Guid, name, claimedCoalition, claimsGateway, freq)
        });

        Assert.IsTrue(_clients.ContainsKey(peer.Guid), "the server did not take the client in");

        // the first voice packet (or ping) is what tells the server where to send audio
        _clients[peer.Guid].VoipPort = peer.Voip;
        return peer;
    }

    private void SendEamPassword(Peer peer, string password)
    {
        _server.HandleMessage(peer.Session, new NetworkMessage
        {
            MsgType = NetworkMessage.MessageType.EXTERNAL_AWACS_MODE_PASSWORD,
            Version = UpdaterChecker.MINIMUM_PROTOCOL_VERSION,
            ExternalAWACSModePassword = password,
            Client = new SRClientBase { ClientGuid = peer.Guid, Name = "EAM " + peer.Guid.TrimEnd('_') }
        });
    }

    private void SendEamDisconnect(Peer peer)
    {
        _server.HandleMessage(peer.Session, new NetworkMessage
        {
            MsgType = NetworkMessage.MessageType.EXTERNAL_AWACS_MODE_DISCONNECT,
            Version = UpdaterChecker.MINIMUM_PROTOCOL_VERSION,
            Client = new SRClientBase { ClientGuid = peer.Guid }
        });
    }

    /// <summary>The client reports itself again (a metadata update, or the full one with radios).</summary>
    private void Report(Peer peer, NetworkMessage.MessageType type, string name, int claimedCoalition, bool claimsGateway,
        double freq)
    {
        _server.HandleMessage(peer.Session, new NetworkMessage
        {
            MsgType = type,
            Version = UpdaterChecker.MINIMUM_PROTOCOL_VERSION,
            Client = Description(peer.Guid, name, claimedCoalition, claimsGateway, freq)
        });
    }

    private static UDPVoicePacket VoicePacket(string guid, double freq)
    {
        return new UDPVoicePacket
        {
            GuidBytes = Encoding.ASCII.GetBytes(guid),
            OriginalClientGuidBytes = Encoding.ASCII.GetBytes(guid),
            AudioPart1Bytes = new byte[] { 1, 2, 3 },
            AudioPart1Length = 3,
            Frequencies = new[] { freq },
            Modulations = new[] { (byte)Modulation.AM },
            Encryptions = new byte[] { 0 },
            UnitId = 1,
            PacketNumber = 1,
            RetransmissionCount = 0
        };
    }

    /// <summary>Where the server sends what <paramref name="speaker" /> transmits on <paramref name="freq" /> (the speaker's address is its stored one).</summary>
    private System.Collections.Generic.List<IPEndPoint> Outgoing(Peer speaker, double freq)
    {
        var packet = VoicePacket(speaker.Guid, freq);
        var raw = packet.EncodePacket();
        var outgoing = _router.GenerateOutgoingPacket(packet,
            new PendingPacket { RawBytes = raw, ReceivedFrom = speaker.Voip },
            speaker.Guid, _clients[speaker.Guid].Coalition);

        return outgoing?.OutgoingEndPoints ?? new System.Collections.Generic.List<IPEndPoint>();
    }

    /// <summary>Does the server send what <paramref name="speaker" /> transmits on <paramref name="freq" /> to <paramref name="listener" />?</summary>
    private bool Hears(Peer listener, Peer speaker, double freq)
    {
        return Outgoing(speaker, freq).Contains(listener.Voip);
    }

    // ---- who is who in these tests ----

    private Peer RedOperator()
    {
        var peer = Connect("127.0.0.1", "RedOp", RedFreq);
        SendEamPassword(peer, RedPassword);
        Assert.AreEqual(1, _clients[peer.Guid].Coalition, "the red password should put the client on red");
        return peer;
    }

    private Peer BlueOperator()
    {
        var peer = Connect("127.0.0.1", "BlueOp", BlueFreq);
        SendEamPassword(peer, BluePassword);
        Assert.AreEqual(2, _clients[peer.Guid].Coalition, "the blue password should put the client on blue");
        return peer;
    }

    // ---- (a) Gateway ----

    [TestMethod]
    public void BaselineClientWithoutPasswordHearsNothingOfARedChannel()
    {
        var red = RedOperator();
        var outsider = Connect(OtherMachine, "Outsider", 300.0e6);

        Assert.IsFalse(Hears(outsider, red, RedFreq));
    }

    [TestMethod]
    public void ClientOnAnotherMachineClaimingGatewayDoesNotHearEverything()
    {
        var red = RedOperator();
        var blue = BlueOperator();
        var outsider = Connect(OtherMachine, "Outsider", 300.0e6, claimsGateway: true);

        Assert.IsFalse(Hears(outsider, red, RedFreq), "heard a red channel without the red password");
        Assert.IsFalse(Hears(outsider, blue, BlueFreq), "heard a blue channel without the blue password");
        Assert.IsFalse(_clients[outsider.Guid].Gateway, "the server must not accept Gateway from another machine");
    }

    [TestMethod]
    public void GatewayFlagFromAnotherMachineIsNotKeptByLaterUpdates()
    {
        var red = RedOperator();
        var outsider = Connect(OtherMachine, "Outsider", 300.0e6);

        Report(outsider, NetworkMessage.MessageType.UPDATE, "Outsider", 0, true, 300.0e6);
        Report(outsider, NetworkMessage.MessageType.RADIO_UPDATE, "Outsider", 0, true, 300.0e6);

        Assert.IsFalse(_clients[outsider.Guid].Gateway);
        Assert.IsFalse(Hears(outsider, red, RedFreq));
    }

    [TestMethod]
    public void GatewayEntityMessageFromAnotherMachineCannotSetGateway()
    {
        var red = RedOperator();
        var outsider = Connect(OtherMachine, "Outsider", 300.0e6);

        // a gateway program reports the entities it carries; the flag in them is just as much the sender's word
        var entity = Description(GuidOf("Entity"), "Entity", 0, true, 300.0e6);
        entity.GatewayClient = false;
        _server.HandleMessage(outsider.Session, new NetworkMessage
        {
            MsgType = NetworkMessage.MessageType.GATEWAY_CLIENT_FULL_UPDATE,
            Version = UpdaterChecker.MINIMUM_PROTOCOL_VERSION,
            Client = entity
        });

        Assert.IsFalse(_clients.TryGetValue(entity.ClientGuid, out var stored) && stored.Gateway,
            "Gateway accepted from another machine through a gateway entity message");
    }

    [TestMethod]
    public void GatewayOnTheSameMachineStillHearsEverything()
    {
        var red = RedOperator();
        var blue = BlueOperator();
        var tool = Connect("127.0.0.1", "LocalTool", 300.0e6, claimsGateway: true);

        Assert.IsTrue(_clients[tool.Guid].Gateway);
        Assert.IsTrue(Hears(tool, red, RedFreq));
        Assert.IsTrue(Hears(tool, blue, BlueFreq));
    }

    [TestMethod]
    public void GatewayOverIpv6LoopbackAndMappedLoopbackIsStillTrusted()
    {
        var a = Connect("::1", "LocalV6", 300.0e6, claimsGateway: true);
        var b = Connect("::ffff:127.0.0.1", "LocalMapped", 300.0e6, claimsGateway: true);
        var c = Connect("127.0.0.2", "LocalOther", 300.0e6, claimsGateway: true);

        Assert.IsTrue(_clients[a.Guid].Gateway);
        Assert.IsTrue(_clients[b.Guid].Gateway);
        Assert.IsTrue(_clients[c.Guid].Gateway);
    }

    [TestMethod]
    public void GatewayFromPrivateNetworkAddressesIsNotLoopback()
    {
        foreach (var address in new[] { "192.168.1.20", "10.0.0.5", "172.16.4.4", "169.254.1.1", "::ffff:192.168.1.20", "fe80::1" })
        {
            var peer = Connect(address, "Remote" + address.Length, 300.0e6, claimsGateway: true);
            Assert.IsFalse(_clients[peer.Guid].Gateway, address + " was taken as loopback");
        }
    }

    private void FromGateway(Peer gateway, NetworkMessage.MessageType type, string guid)
    {
        var unit = Description(guid, "Changed", 1, false, 300.0e6);
        unit.GatewayClient = true;
        _server.HandleMessage(gateway.Session, new NetworkMessage
        {
            MsgType = type,
            Version = UpdaterChecker.MINIMUM_PROTOCOL_VERSION,
            Client = unit
        });
    }

    [TestMethod]
    public void AGatewayCannotChangeOrRemoveAClientThatHasItsOwnConnection()
    {
        var blue = BlueOperator();
        var tool = Connect("127.0.0.1", "LocalTool", 300.0e6, claimsGateway: true);

        FromGateway(tool, NetworkMessage.MessageType.GATEWAY_CLIENT_FULL_UPDATE, blue.Guid);
        FromGateway(tool, NetworkMessage.MessageType.GATEWAY_CLIENT_METADATA_UPDATE, blue.Guid);
        FromGateway(tool, NetworkMessage.MessageType.GATEWAY_CLIENT_DISCONNECT, blue.Guid);

        Assert.IsTrue(_clients.ContainsKey(blue.Guid));
        Assert.AreEqual(2, _clients[blue.Guid].Coalition);
        Assert.AreNotEqual("Changed", _clients[blue.Guid].Name);
        Assert.IsFalse(tool.Session.GatewayClients.ContainsKey(blue.Guid), "it would go when the gateway closes");
    }

    [TestMethod]
    public void AClientCannotChangeOrRemoveItselfWithGatewayMessages()
    {
        CoalitionFromPasswordOnly(true);
        var peer = Connect("127.0.0.1", "LocalTool", 300.0e6);

        // gateway messages do not go through the coalition check: they must not be a way round it
        FromGateway(peer, NetworkMessage.MessageType.GATEWAY_CLIENT_METADATA_UPDATE, peer.Guid);
        FromGateway(peer, NetworkMessage.MessageType.GATEWAY_CLIENT_FULL_UPDATE, peer.Guid);
        FromGateway(peer, NetworkMessage.MessageType.GATEWAY_CLIENT_DISCONNECT, peer.Guid);

        Assert.IsTrue(_clients.ContainsKey(peer.Guid));
        Assert.AreEqual(0, _clients[peer.Guid].Coalition);
        Assert.AreNotEqual("Changed", _clients[peer.Guid].Name);
    }

    [TestMethod]
    public void AGatewayStillAddsAndRemovesItsOwnUnits()
    {
        var tool = Connect("127.0.0.1", "LocalTool", 300.0e6, claimsGateway: true);
        var unit = GuidOf("Unit");

        FromGateway(tool, NetworkMessage.MessageType.GATEWAY_CLIENT_FULL_UPDATE, unit);
        Assert.IsTrue(_clients.ContainsKey(unit));

        FromGateway(tool, NetworkMessage.MessageType.GATEWAY_CLIENT_DISCONNECT, unit);
        Assert.IsFalse(_clients.ContainsKey(unit));
    }

    [TestMethod]
    public void RemovingAnUnknownUnitDoesNotRegisterTheGatewayUnderItsGuid()
    {
        var tool = Connect("127.0.0.1", "LocalTool", 300.0e6, claimsGateway: true);

        FromGateway(tool, NetworkMessage.MessageType.GATEWAY_CLIENT_DISCONNECT, GuidOf("Nobody"));

        Assert.AreEqual(tool.Guid, tool.Session.SRSGuid);
        Assert.AreEqual(1, _clients.Count);
    }

    // ---- (b) the side comes from the password ----

    [TestMethod]
    public void BaselineAClientOnRedHearsTheRedChannel()
    {
        var red = RedOperator();
        var listener = Connect("127.0.0.1", "RedListener", RedFreq);
        SendEamPassword(listener, RedPassword);

        Assert.IsTrue(Hears(listener, red, RedFreq));
    }

    [TestMethod]
    public void RedPasswordHolderCannotMoveItselfToBlueWithAnUpdate()
    {
        var blue = BlueOperator();
        var spy = Connect(OtherMachine, "RedSpy", BlueFreq);
        SendEamPassword(spy, RedPassword);
        Assert.IsFalse(Hears(spy, blue, BlueFreq));

        Report(spy, NetworkMessage.MessageType.UPDATE, "RedSpy", 2, false, BlueFreq);
        Assert.AreEqual(1, _clients[spy.Guid].Coalition, "a metadata update changed the side the password gave");
        Assert.IsFalse(Hears(spy, blue, BlueFreq));

        Report(spy, NetworkMessage.MessageType.RADIO_UPDATE, "RedSpy", 2, false, BlueFreq);
        Assert.AreEqual(1, _clients[spy.Guid].Coalition, "a radio update changed the side the password gave");
        Assert.IsFalse(Hears(spy, blue, BlueFreq));
    }

    [TestMethod]
    public void SyncAfterThePasswordDoesNotMoveTheClientEither()
    {
        var blue = BlueOperator();
        var spy = Connect(OtherMachine, "RedSpy", BlueFreq);
        SendEamPassword(spy, RedPassword);

        _server.HandleMessage(spy.Session, new NetworkMessage
        {
            MsgType = NetworkMessage.MessageType.SYNC,
            Version = UpdaterChecker.MINIMUM_PROTOCOL_VERSION,
            Client = Description(spy.Guid, "RedSpy", 2, false, BlueFreq)
        });

        Assert.AreEqual(1, _clients[spy.Guid].Coalition);
        Assert.IsFalse(Hears(spy, blue, BlueFreq));
    }

    [TestMethod]
    public void WrongPasswordLeavesTheClientOnNoSideEvenIfItClaimsOne()
    {
        var blue = BlueOperator();
        var guesser = Connect(OtherMachine, "Guesser", BlueFreq);
        SendEamPassword(guesser, "not-the-password");
        Assert.AreEqual(0, _clients[guesser.Guid].Coalition);

        Report(guesser, NetworkMessage.MessageType.UPDATE, "Guesser", 2, false, BlueFreq);

        Assert.AreEqual(0, _clients[guesser.Guid].Coalition);
        Assert.IsFalse(Hears(guesser, blue, BlueFreq));
    }

    [TestMethod]
    public void UpdatesStillChangeEverythingElseAfterThePassword()
    {
        var red = RedOperator();
        var listener = Connect("127.0.0.1", "RedListener", 300.0e6);
        SendEamPassword(listener, RedPassword);
        Assert.IsFalse(Hears(listener, red, RedFreq));

        // the same side as the password: retunes and renames as usual
        Report(listener, NetworkMessage.MessageType.RADIO_UPDATE, "Renamed", 1, false, RedFreq);

        Assert.AreEqual("Renamed", _clients[listener.Guid].Name);
        Assert.AreEqual(1, _clients[listener.Guid].Coalition);
        Assert.IsTrue(Hears(listener, red, RedFreq));
    }

    [TestMethod]
    public void LeavingEamLiftsTheLockAndTheSideGoesBackToNone()
    {
        var red = RedOperator();
        var client = Connect("127.0.0.1", "Visitor", RedFreq);
        SendEamPassword(client, RedPassword);
        Assert.IsTrue(Hears(client, red, RedFreq));

        SendEamDisconnect(client);
        Assert.AreEqual(0, _clients[client.Guid].Coalition);
        Assert.IsFalse(Hears(client, red, RedFreq));

        // back in with the other password: the new side is the one that counts
        SendEamPassword(client, BluePassword);
        Assert.AreEqual(2, _clients[client.Guid].Coalition);
        Report(client, NetworkMessage.MessageType.UPDATE, "Visitor", 1, false, RedFreq);
        Assert.AreEqual(2, _clients[client.Guid].Coalition);
    }

    [TestMethod]
    public void AnEamLessClientKeepsSettingItsOwnSide()
    {
        // not an EAM client (a plain game client on a server that also allows EAM): nothing changes for it
        var player = Connect("127.0.0.1", "Pilot", RedFreq, claimedCoalition: 2);
        Assert.AreEqual(2, _clients[player.Guid].Coalition);

        Report(player, NetworkMessage.MessageType.UPDATE, "Pilot", 1, false, RedFreq);
        Assert.AreEqual(1, _clients[player.Guid].Coalition);
    }

    // ---- (c) EAM_COALITION_FROM_PASSWORD_ONLY: the side is the password's from the first message ----

    private void CoalitionFromPasswordOnly(bool on)
    {
        var settings = ServerSettingsStore.Instance;
        settings.SetGeneralSetting(ServerSettingsKeys.EAM_COALITION_FROM_PASSWORD_ONLY, on);
        settings.SetGeneralSetting(ServerSettingsKeys.COALITION_AUDIO_SECURITY, true);
        settings.SetGeneralSetting(ServerSettingsKeys.SPECTATORS_AUDIO_DISABLED, true);
    }

    [TestMethod]
    public void TheKeyIsOffByDefault()
    {
        Assert.AreEqual("false", DefaultServerSettings.Defaults[ServerSettingsKeys.EAM_COALITION_FROM_PASSWORD_ONLY.ToString()]);
        Assert.IsFalse(ServerSettingsStore.Instance.GetGeneralSetting(ServerSettingsKeys.EAM_COALITION_FROM_PASSWORD_ONLY).BoolValue);
    }

    [TestMethod]
    public void WithoutThePasswordAClientThatSaysBlueIsOnNoSideAndHearsNothingBlue()
    {
        CoalitionFromPasswordOnly(true);
        var blue = BlueOperator();
        var outsider = Connect(OtherMachine, "Outsider", BlueFreq, claimedCoalition: 2);

        Assert.AreEqual(0, _clients[outsider.Guid].Coalition, "the side it declared was taken as its own");
        Assert.IsFalse(Hears(outsider, blue, BlueFreq), "heard blue audio without the blue password");
        Assert.IsFalse(Hears(blue, outsider, BlueFreq), "blue hears a client that has no side");

        Report(outsider, NetworkMessage.MessageType.UPDATE, "Outsider", 2, false, BlueFreq);
        Assert.AreEqual(0, _clients[outsider.Guid].Coalition, "UPDATE moved it");
        Report(outsider, NetworkMessage.MessageType.RADIO_UPDATE, "Outsider", 2, false, BlueFreq);
        Assert.AreEqual(0, _clients[outsider.Guid].Coalition, "RADIO_UPDATE moved it");
        _server.HandleMessage(outsider.Session, new NetworkMessage
        {
            MsgType = NetworkMessage.MessageType.SYNC,
            Version = UpdaterChecker.MINIMUM_PROTOCOL_VERSION,
            Client = Description(outsider.Guid, "Outsider", 2, false, BlueFreq)
        });
        Assert.AreEqual(0, _clients[outsider.Guid].Coalition, "SYNC moved it");
        Assert.IsFalse(Hears(outsider, blue, BlueFreq));
    }

    [TestMethod]
    public void WrongPasswordWithTheKeyLeavesTheClientOnNoSide()
    {
        CoalitionFromPasswordOnly(true);
        var blue = BlueOperator();
        var guesser = Connect(OtherMachine, "Guesser", BlueFreq, claimedCoalition: 2);
        SendEamPassword(guesser, "not-the-password");
        Report(guesser, NetworkMessage.MessageType.RADIO_UPDATE, "Guesser", 2, false, BlueFreq);

        Assert.AreEqual(0, _clients[guesser.Guid].Coalition);
        Assert.IsFalse(Hears(guesser, blue, BlueFreq));
    }

    [TestMethod]
    public void TheRealClientOrderEndsOnBlueAndHearsAndIsHeard()
    {
        CoalitionFromPasswordOnly(true);
        var blue = BlueOperator();

        // what SC-Radio's own client does with -eam: connect with the SYNC (carrying whatever side it had last time),
        // metadata and radio updates before the user's password goes out, the password, then the radio loop every 200 ms
        var me = Connect(OtherMachine, "Me", BlueFreq, claimedCoalition: 1);
        Assert.AreEqual(0, _clients[me.Guid].Coalition, "SYNC");
        Report(me, NetworkMessage.MessageType.UPDATE, "Me", 1, false, BlueFreq);
        Assert.AreEqual(0, _clients[me.Guid].Coalition, "UPDATE before the password");
        Report(me, NetworkMessage.MessageType.RADIO_UPDATE, "Me", 1, false, BlueFreq);
        Assert.AreEqual(0, _clients[me.Guid].Coalition, "RADIO_UPDATE before the password");
        Assert.IsFalse(Hears(me, blue, BlueFreq));

        SendEamPassword(me, BluePassword);
        Assert.AreEqual(2, _clients[me.Guid].Coalition, "the password");

        for (var i = 0; i < 3; i++)
        {
            Report(me, NetworkMessage.MessageType.RADIO_UPDATE, "Me", 2, false, BlueFreq);
            Report(me, NetworkMessage.MessageType.UPDATE, "Me", 2, false, BlueFreq);
            Assert.AreEqual(2, _clients[me.Guid].Coalition, "the radio loop");
        }

        Assert.IsTrue(Hears(me, blue, BlueFreq), "does not hear the blue operator");
        Assert.IsTrue(Hears(blue, me, BlueFreq), "the blue operator does not hear it");
    }

    [TestMethod]
    public void ReconnectingStartsOnNoSideAgainUntilThePasswordIsGivenAgain()
    {
        CoalitionFromPasswordOnly(true);
        var blue = BlueOperator();
        var first = Connect(OtherMachine, "Me", BlueFreq);
        SendEamPassword(first, BluePassword);
        Assert.IsTrue(Hears(first, blue, BlueFreq));

        // the connection drops (the server forgets the client) and the client comes back still saying blue
        _server.HandleDisconnect(first.Session);
        Assert.IsFalse(_clients.ContainsKey(first.Guid));

        var again = Connect(OtherMachine, "Me", BlueFreq, claimedCoalition: 2);
        Assert.AreEqual(0, _clients[again.Guid].Coalition, "the side from the earlier connection came back");
        Assert.IsFalse(Hears(again, blue, BlueFreq));
        Report(again, NetworkMessage.MessageType.RADIO_UPDATE, "Me", 2, false, BlueFreq);
        Assert.AreEqual(0, _clients[again.Guid].Coalition);

        SendEamPassword(again, BluePassword);
        Report(again, NetworkMessage.MessageType.RADIO_UPDATE, "Me", 2, false, BlueFreq);
        Assert.AreEqual(2, _clients[again.Guid].Coalition);
        Assert.IsTrue(Hears(again, blue, BlueFreq));
        Assert.IsTrue(Hears(blue, again, BlueFreq));
    }

    [TestMethod]
    public void LeavingEamWithTheKeyGoesBackToNoSideEvenIfTheClientKeepsClaiming()
    {
        CoalitionFromPasswordOnly(true);
        var blue = BlueOperator();
        var client = Connect(OtherMachine, "Visitor", BlueFreq);
        SendEamPassword(client, BluePassword);
        Assert.IsTrue(Hears(client, blue, BlueFreq));

        SendEamDisconnect(client);
        Report(client, NetworkMessage.MessageType.RADIO_UPDATE, "Visitor", 2, false, BlueFreq);

        Assert.AreEqual(0, _clients[client.Guid].Coalition);
        Assert.IsFalse(Hears(client, blue, BlueFreq));
    }

    [TestMethod]
    public void TheKeyDoesNothingWithEamOff()
    {
        CoalitionFromPasswordOnly(true);
        ServerSettingsStore.Instance.SetGeneralSetting(ServerSettingsKeys.EXTERNAL_AWACS_MODE, false);

        var player = Connect("127.0.0.1", "Pilot", RedFreq, claimedCoalition: 2);
        Assert.AreEqual(2, _clients[player.Guid].Coalition);
        Report(player, NetworkMessage.MessageType.UPDATE, "Pilot", 1, false, RedFreq);
        Assert.AreEqual(1, _clients[player.Guid].Coalition);
    }

    [TestMethod]
    public void WithTheKeyOffAClientWithoutThePasswordStillKeepsItsDeclaredSide()
    {
        CoalitionFromPasswordOnly(false);
        var outsider = Connect(OtherMachine, "Outsider", BlueFreq, claimedCoalition: 2);
        Assert.AreEqual(2, _clients[outsider.Guid].Coalition);
        Report(outsider, NetworkMessage.MessageType.RADIO_UPDATE, "Outsider", 1, false, BlueFreq);
        Assert.AreEqual(1, _clients[outsider.Guid].Coalition);
    }

    // ---- (c) UDP: a packet is only taken for a client if it comes from that client's address ----

    private static byte[] GuidBytesOf(Peer peer) => Encoding.ASCII.GetBytes(peer.Guid);

    /// <summary>The client's first UDP packet (just its GUID): the server learns where to send its audio.</summary>
    private void Announce(Peer peer)
    {
        Assert.IsTrue(_router.HandlePing(GuidBytesOf(peer), peer.Udp), "the server did not take the client's own ping");
        peer.Voip = peer.Udp;
    }

    private PendingPacket VoiceFrom(string guid, double freq, IPEndPoint from)
    {
        return new PendingPacket { RawBytes = VoicePacket(guid, freq).EncodePacket(), ReceivedFrom = from };
    }

    [TestMethod]
    public void PingWithSomeoneElsesGuidFromAnotherAddressDoesNotMoveTheirAudio()
    {
        var speaker = Connect("198.51.100.4", "Speaker", RedFreq);
        var victim = Connect("192.0.2.77", "Victim", RedFreq);
        var attacker = Connect(OtherMachine, "Attacker", 300.0e6);
        Announce(speaker);
        Announce(victim);
        Announce(attacker);

        // baseline: the victim is who hears the speaker
        CollectionAssert.Contains(Outgoing(speaker, RedFreq), victim.Udp);

        // the attacker sends the victim's GUID from its own address
        _router.HandlePing(GuidBytesOf(victim), attacker.Udp);

        var sentTo = Outgoing(speaker, RedFreq);
        Assert.IsFalse(sentTo.Contains(attacker.Udp), "the victim's audio now goes to the attacker");
        CollectionAssert.Contains(sentTo, victim.Udp, "the victim no longer gets its own audio");
    }

    [TestMethod]
    public void VoiceWithSomeoneElsesGuidFromAnotherAddressIsNotTakenAsThem()
    {
        var victim = Connect("192.0.2.77", "Victim", RedFreq);
        var attacker = Connect(OtherMachine, "Attacker", 300.0e6);
        Announce(victim);
        Announce(attacker);

        var sender = _router.ResolveSender(VoiceFrom(victim.Guid, RedFreq, attacker.Udp));

        Assert.IsNull(sender, "the attacker's packet was taken as the victim speaking");
        Assert.AreEqual(victim.Udp, _clients[victim.Guid].VoipPort, "the victim's audio endpoint was changed by another address");
    }

    [TestMethod]
    public void VoiceFromTheClientsOwnAddressStillCountsAndFollowsAPortChange()
    {
        var player = Connect("192.0.2.77", "Player", RedFreq);
        Announce(player);

        var newPort = new IPEndPoint(player.Udp.Address, 61999); // the NAT mapping changed
        var sender = _router.ResolveSender(VoiceFrom(player.Guid, RedFreq, newPort));

        Assert.IsNotNull(sender);
        Assert.AreEqual(player.Guid, sender.ClientGuid);
        Assert.AreEqual(newPort, _clients[player.Guid].VoipPort);

        Assert.IsTrue(_router.HandlePing(GuidBytesOf(player), player.Udp));
        Assert.AreEqual(player.Udp, _clients[player.Guid].VoipPort);
    }

    [TestMethod]
    public void TwoPlayersBehindTheSameAddressBothKeepWorking()
    {
        var one = Connect(OtherMachine, "PlayerOne", RedFreq);
        var two = Connect(OtherMachine, "PlayerTwo", RedFreq);
        Announce(one);
        Announce(two);

        Assert.AreNotEqual(one.Udp, two.Udp);
        Assert.AreEqual(one.Udp, _clients[one.Guid].VoipPort);
        Assert.AreEqual(two.Udp, _clients[two.Guid].VoipPort);

        Assert.IsNotNull(_router.ResolveSender(VoiceFrom(one.Guid, RedFreq, one.Udp)));
        Assert.IsNotNull(_router.ResolveSender(VoiceFrom(two.Guid, RedFreq, two.Udp)));
        CollectionAssert.Contains(Outgoing(one, RedFreq), two.Udp);
        CollectionAssert.Contains(Outgoing(two, RedFreq), one.Udp);
    }

    [TestMethod]
    public void AddressesAreComparedWithIpv4MappedIpv6Normalised()
    {
        var mappedTcp = Connect("::ffff:203.0.113.20", "MappedTcp", RedFreq);
        var plainTcp = Connect("203.0.113.21", "PlainTcp", RedFreq);

        // TCP seen as ::ffff:a.b.c.d, UDP as a.b.c.d
        Assert.IsTrue(_router.HandlePing(GuidBytesOf(mappedTcp), new IPEndPoint(IPAddress.Parse("203.0.113.20"), 61100)));
        // and the other way round
        Assert.IsTrue(_router.HandlePing(GuidBytesOf(plainTcp), new IPEndPoint(IPAddress.Parse("::ffff:203.0.113.21"), 61101)));
        // a different address in either form is still refused
        Assert.IsFalse(_router.HandlePing(GuidBytesOf(mappedTcp), new IPEndPoint(IPAddress.Parse("::ffff:203.0.113.99"), 61102)));
        Assert.IsFalse(_router.HandlePing(GuidBytesOf(plainTcp), new IPEndPoint(IPAddress.Parse("203.0.113.99"), 61103)));
    }

    [TestMethod]
    public void AClientOnThisMachineIsTheSameAddressOverAnyLoopbackForm()
    {
        var local = Connect("127.0.0.1", "LocalPlayer", RedFreq);

        Assert.IsTrue(_router.HandlePing(GuidBytesOf(local), new IPEndPoint(IPAddress.Loopback, 61200)));
        Assert.IsTrue(_router.HandlePing(GuidBytesOf(local), new IPEndPoint(IPAddress.IPv6Loopback, 61201)));
        Assert.IsFalse(_router.HandlePing(GuidBytesOf(local), new IPEndPoint(IPAddress.Parse("192.0.2.5"), 61202)));
    }

    [TestMethod]
    public void TheRealClientOrderStillHearsAndIsHeardWithUdpFromItsOwnAddress()
    {
        CoalitionFromPasswordOnly(true);
        var blue = BlueOperator();
        Announce(blue);

        // SYNC and the updates first, then the UDP ping/voice, the password, the radio loop
        var me = Connect(OtherMachine, "Me", BlueFreq, claimedCoalition: 1);
        Announce(me);
        Report(me, NetworkMessage.MessageType.RADIO_UPDATE, "Me", 1, false, BlueFreq);
        SendEamPassword(me, BluePassword);
        Report(me, NetworkMessage.MessageType.UPDATE, "Me", 2, false, BlueFreq);

        Assert.IsNotNull(_router.ResolveSender(VoiceFrom(me.Guid, BlueFreq, me.Udp)), "its own voice is not taken");
        Assert.IsTrue(Hears(me, blue, BlueFreq), "does not hear the blue operator");
        Assert.IsTrue(Hears(blue, me, BlueFreq), "the blue operator does not hear it");
    }

    [TestMethod]
    public void AGatewayProgramOnThisMachineSpeaksForItsEntitiesAndOthersCannot()
    {
        var tool = Connect("127.0.0.1", "LocalTool", 300.0e6, claimsGateway: true);
        var listener = Connect("192.0.2.77", "Listener", RedFreq);
        Announce(listener);

        var entity = Description(GuidOf("Entity"), "Entity", 0, false, RedFreq);
        entity.GatewayClient = true;
        _server.HandleMessage(tool.Session, new NetworkMessage
        {
            MsgType = NetworkMessage.MessageType.GATEWAY_CLIENT_FULL_UPDATE,
            Version = UpdaterChecker.MINIMUM_PROTOCOL_VERSION,
            Client = entity
        });
        Assert.IsTrue(_clients.ContainsKey(entity.ClientGuid));

        var fromTool = new IPEndPoint(IPAddress.Loopback, 61300);
        Assert.IsNotNull(_router.ResolveSender(VoiceFrom(entity.ClientGuid, RedFreq, fromTool)),
            "the gateway program on this machine cannot speak for its entity");

        var fromElsewhere = new IPEndPoint(IPAddress.Parse(OtherMachine), 61301);
        Assert.IsNull(_router.ResolveSender(VoiceFrom(entity.ClientGuid, RedFreq, fromElsewhere)),
            "another machine speaks for a gateway entity");
        Assert.IsFalse(_router.HandlePing(Encoding.ASCII.GetBytes(entity.ClientGuid), fromElsewhere));
    }

    // ---- (d) GATEWAY_CLIENT_* messages only from this machine ----

    private void SendGateway(Peer from, NetworkMessage.MessageType type, SRClientBase client)
    {
        _server.HandleMessage(from.Session, new NetworkMessage
        {
            MsgType = type,
            Version = UpdaterChecker.MINIMUM_PROTOCOL_VERSION,
            Client = client
        });
    }

    [TestMethod]
    public void GatewayMessagesFromAnotherMachineChangeNothing()
    {
        var victim = Connect("192.0.2.77", "Victim", RedFreq);
        var attacker = Connect(OtherMachine, "Attacker", 300.0e6);

        // make an entity of a legitimate gateway program to try to overwrite or remove
        var tool = Connect("127.0.0.1", "LocalTool", 300.0e6, claimsGateway: true);
        var entity = Description(GuidOf("Entity"), "Entity", 0, false, RedFreq);
        entity.GatewayClient = true;
        SendGateway(tool, NetworkMessage.MessageType.GATEWAY_CLIENT_FULL_UPDATE, entity);
        Assert.IsTrue(_clients.ContainsKey(entity.ClientGuid));

        // new entity
        SendGateway(attacker, NetworkMessage.MessageType.GATEWAY_CLIENT_FULL_UPDATE,
            Description(GuidOf("Fake"), "Fake", 1, false, RedFreq));
        SendGateway(attacker, NetworkMessage.MessageType.GATEWAY_CLIENT_METADATA_UPDATE,
            Description(GuidOf("Fake2"), "Fake2", 1, false, RedFreq));
        Assert.IsFalse(_clients.ContainsKey(GuidOf("Fake")), "full update from another machine created an entity");
        Assert.IsFalse(_clients.ContainsKey(GuidOf("Fake2")), "metadata update from another machine created an entity");

        // change an existing entity and a real client
        SendGateway(attacker, NetworkMessage.MessageType.GATEWAY_CLIENT_METADATA_UPDATE,
            Description(entity.ClientGuid, "Renamed", 2, false, RedFreq));
        SendGateway(attacker, NetworkMessage.MessageType.GATEWAY_CLIENT_METADATA_UPDATE,
            Description(victim.Guid, "Renamed", 2, false, RedFreq));
        Assert.AreEqual("Entity", _clients[entity.ClientGuid].Name);
        Assert.AreEqual("Victim", _clients[victim.Guid].Name);
        Assert.AreEqual(0, _clients[victim.Guid].Coalition);

        // remove them
        SendGateway(attacker, NetworkMessage.MessageType.GATEWAY_CLIENT_DISCONNECT, Description(entity.ClientGuid, "Entity", 0, false, RedFreq));
        SendGateway(attacker, NetworkMessage.MessageType.GATEWAY_CLIENT_DISCONNECT, Description(victim.Guid, "Victim", 0, false, RedFreq));
        Assert.IsTrue(_clients.ContainsKey(entity.ClientGuid), "a gateway disconnect from another machine removed an entity");
        Assert.IsTrue(_clients.ContainsKey(victim.Guid), "a gateway disconnect from another machine removed a real client");
    }

    [TestMethod]
    public void GatewayMessagesFromThisMachineStillCreateUpdateAndRemoveEntities()
    {
        var tool = Connect("127.0.0.1", "LocalTool", 300.0e6, claimsGateway: true);
        var entity = Description(GuidOf("Entity"), "Entity", 1, false, RedFreq);
        entity.GatewayClient = true;

        SendGateway(tool, NetworkMessage.MessageType.GATEWAY_CLIENT_FULL_UPDATE, entity);
        Assert.AreEqual("Entity", _clients[entity.ClientGuid].Name);
        Assert.IsTrue(_clients[entity.ClientGuid].GatewayClient);

        var renamed = Description(entity.ClientGuid, "Renamed", 2, false, RedFreq);
        renamed.GatewayClient = true;
        SendGateway(tool, NetworkMessage.MessageType.GATEWAY_CLIENT_METADATA_UPDATE, renamed);
        Assert.AreEqual("Renamed", _clients[entity.ClientGuid].Name);
        Assert.AreEqual(2, _clients[entity.ClientGuid].Coalition);

        SendGateway(tool, NetworkMessage.MessageType.GATEWAY_CLIENT_DISCONNECT, renamed);
        Assert.IsFalse(_clients.ContainsKey(entity.ClientGuid));
    }

    [TestMethod]
    public void TheWarningForGatewayMessagesFromAnotherMachineComesOncePerSession()
    {
        var attacker = Connect(OtherMachine, "Attacker", 300.0e6);
        var other = Connect("203.0.113.50", "Other", 300.0e6);

        var target = new NLog.Targets.MemoryTarget { Layout = "${level}|${message}" };
        var config = new NLog.Config.LoggingConfiguration();
        config.AddRuleForAllLevels(target);
        var previous = NLog.LogManager.Configuration;
        NLog.LogManager.Configuration = config;
        try
        {
            for (var i = 0; i < 3; i++)
            {
                SendGateway(attacker, NetworkMessage.MessageType.GATEWAY_CLIENT_FULL_UPDATE,
                    Description(GuidOf("Fake" + i), "Fake", 1, false, RedFreq));
                SendGateway(attacker, NetworkMessage.MessageType.GATEWAY_CLIENT_DISCONNECT,
                    Description(GuidOf("Fake" + i), "Fake", 1, false, RedFreq));
            }

            var afterFirstSession = target.Logs.Count(l => l.Contains("gateway messages") && l.StartsWith("Warn"));
            Assert.AreEqual(1, afterFirstSession, string.Join("\n", target.Logs));

            SendGateway(other, NetworkMessage.MessageType.GATEWAY_CLIENT_FULL_UPDATE,
                Description(GuidOf("FakeOther"), "Fake", 1, false, RedFreq));
            Assert.AreEqual(2, target.Logs.Count(l => l.Contains("gateway messages") && l.StartsWith("Warn")), string.Join("\n", target.Logs));
        }
        finally
        {
            NLog.LogManager.Configuration = previous;
        }
    }

    // ---- (e) a session only speaks for the GUID of its first message ----

    private static SRClientBase Said(string guid, string name, int coalition = 0)
    {
        return new SRClientBase { ClientGuid = guid, Name = name, Coalition = coalition, LatLngPosition = new LatLngPosition() };
    }

    private void SendAs(Peer from, NetworkMessage.MessageType type, SRClientBase client, string password = null)
    {
        _server.HandleMessage(from.Session, new NetworkMessage
        {
            MsgType = type,
            Version = UpdaterChecker.MINIMUM_PROTOCOL_VERSION,
            ExternalAWACSModePassword = password,
            Client = client
        });
    }

    [TestMethod]
    public void EamPasswordForSomeoneElsesGuidFromAnotherSessionChangesNothing()
    {
        var victim = RedOperator();
        var name = _clients[victim.Guid].Name;
        var attacker = Connect(OtherMachine, "Attacker", 300.0e6);

        SendAs(attacker, NetworkMessage.MessageType.EXTERNAL_AWACS_MODE_PASSWORD, Said(victim.Guid, "Pwned"), BluePassword);

        Assert.AreEqual(name, _clients[victim.Guid].Name, "the victim's name was changed from another session");
        Assert.AreEqual(1, _clients[victim.Guid].Coalition, "the victim's side was changed from another session");
    }

    [TestMethod]
    public void EamPasswordWithAWrongPasswordForSomeoneElsesGuidDoesNotThrowThemOffTheirSide()
    {
        var victim = RedOperator();
        var attacker = Connect(OtherMachine, "Attacker", 300.0e6);

        SendAs(attacker, NetworkMessage.MessageType.EXTERNAL_AWACS_MODE_PASSWORD, Said(victim.Guid, "Pwned"), "wrong");

        Assert.AreEqual(1, _clients[victim.Guid].Coalition, "the victim lost its side to a wrong password sent by someone else");
        Assert.AreNotEqual("Pwned", _clients[victim.Guid].Name);
    }

    [TestMethod]
    public void EamDisconnectForSomeoneElsesGuidFromAnotherSessionChangesNothing()
    {
        var victim = RedOperator();
        var name = _clients[victim.Guid].Name;
        var attacker = Connect(OtherMachine, "Attacker", 300.0e6);

        SendAs(attacker, NetworkMessage.MessageType.EXTERNAL_AWACS_MODE_DISCONNECT, Said(victim.Guid, "x"));

        Assert.AreEqual(1, _clients[victim.Guid].Coalition, "the victim was taken out of EAM from another session");
        Assert.AreEqual(name, _clients[victim.Guid].Name);
    }

    [TestMethod]
    public void UpdateWithSomeoneElsesGuidFromAnotherSessionChangesNothing()
    {
        var victim = Connect("192.0.2.77", "Victim", RedFreq);
        var attacker = Connect(OtherMachine, "Attacker", 300.0e6);

        foreach (var type in new[] { NetworkMessage.MessageType.UPDATE, NetworkMessage.MessageType.RADIO_UPDATE, NetworkMessage.MessageType.SYNC })
            SendAs(attacker, type, Said(victim.Guid, "Pwned", 2));

        Assert.AreEqual("Victim", _clients[victim.Guid].Name);
        Assert.AreEqual(0, _clients[victim.Guid].Coalition);
        Assert.AreEqual("Attacker", _clients[attacker.Guid].Name, "the attacker's own entry took what it said about the victim");
    }

    [TestMethod]
    public void ASessionCannotRegisterAnotherGuidAfterItsFirstMessage()
    {
        var attacker = Connect(OtherMachine, "Attacker", 300.0e6);

        foreach (var type in new[] { NetworkMessage.MessageType.UPDATE, NetworkMessage.MessageType.RADIO_UPDATE, NetworkMessage.MessageType.SYNC })
            SendAs(attacker, type, Said(GuidOf("Phantom"), "Phantom", 1));

        Assert.IsFalse(_clients.ContainsKey(GuidOf("Phantom")), "a second GUID was registered from the same session");
        Assert.AreEqual(attacker.Guid, attacker.Session.SRSGuid, "the session was moved to another GUID");
    }

    [TestMethod]
    public void AFirstMessageWithSomeoneElsesGuidFromAnotherMachineChangesNothing()
    {
        var victim = RedOperator();
        var name = _clients[victim.Guid].Name;
        var attacker = new Peer { Session = new FakeSession(_server, OtherMachine), Guid = victim.Guid };

        SendAs(attacker, NetworkMessage.MessageType.EXTERNAL_AWACS_MODE_PASSWORD, Said(victim.Guid, "Pwned"), BluePassword);
        SendAs(attacker, NetworkMessage.MessageType.UPDATE, Said(victim.Guid, "Pwned", 2));
        SendAs(attacker, NetworkMessage.MessageType.EXTERNAL_AWACS_MODE_DISCONNECT, Said(victim.Guid, "Pwned"));

        Assert.AreEqual(name, _clients[victim.Guid].Name);
        Assert.AreEqual(1, _clients[victim.Guid].Coalition);
    }

    [TestMethod]
    public void AFirstMessageWithAGatewayEntitysGuidFromAnotherMachineChangesNothing()
    {
        var tool = Connect("127.0.0.1", "LocalTool", 300.0e6, claimsGateway: true);
        var entity = Description(GuidOf("Entity"), "Entity", 0, false, RedFreq);
        entity.GatewayClient = true;
        SendGateway(tool, NetworkMessage.MessageType.GATEWAY_CLIENT_FULL_UPDATE, entity);

        var attacker = new Peer { Session = new FakeSession(_server, OtherMachine), Guid = entity.ClientGuid };
        SendAs(attacker, NetworkMessage.MessageType.EXTERNAL_AWACS_MODE_PASSWORD, Said(entity.ClientGuid, "Pwned"), BluePassword);

        Assert.AreEqual("Entity", _clients[entity.ClientGuid].Name);
        Assert.AreEqual(0, _clients[entity.ClientGuid].Coalition);
    }

    [TestMethod]
    public void TheOwnGuidKeepsWorkingInEveryMessageType()
    {
        var me = Connect(OtherMachine, "Me", BlueFreq);

        SendAs(me, NetworkMessage.MessageType.UPDATE, Said(me.Guid, "Renamed"));
        Assert.AreEqual("Renamed", _clients[me.Guid].Name);

        SendEamPassword(me, BluePassword);
        Assert.AreEqual(2, _clients[me.Guid].Coalition);
        Assert.AreEqual("EAM Me", _clients[me.Guid].Name);

        SendEamDisconnect(me);
        Assert.AreEqual(0, _clients[me.Guid].Coalition);
    }

    [TestMethod]
    public void ReconnectingFromTheSameAddressWhileTheOldSessionIsStillThereKeepsWorking()
    {
        var blue = BlueOperator();
        var old = Connect(OtherMachine, "Me", BlueFreq);

        // the old connection has not been noticed as dead yet when the client comes back
        var again = new Peer { Session = new FakeSession(_server, OtherMachine), Guid = old.Guid };
        SendAs(again, NetworkMessage.MessageType.SYNC, Description(old.Guid, "Me", 0, false, BlueFreq));
        SendEamPassword(again, BluePassword);
        Assert.AreEqual(2, _clients[old.Guid].Coalition, "the password from the new session of the same client did not work");

        _server.HandleDisconnect(old.Session);
        SendAs(again, NetworkMessage.MessageType.UPDATE, Said(old.Guid, "Me", 2));
        Assert.IsTrue(_clients.ContainsKey(old.Guid), "the client did not come back once the old session was gone");
        Assert.AreEqual(2, _clients[old.Guid].Coalition);
    }

    [TestMethod]
    public void TheWarningForAnotherGuidComesOncePerSession()
    {
        var victim = Connect("192.0.2.77", "Victim", RedFreq);
        var attacker = Connect(OtherMachine, "Attacker", 300.0e6);
        var other = Connect("203.0.113.50", "Other", 300.0e6);

        var target = new NLog.Targets.MemoryTarget { Layout = "${level}|${message}" };
        var config = new NLog.Config.LoggingConfiguration();
        config.AddRuleForAllLevels(target);
        var previous = NLog.LogManager.Configuration;
        NLog.LogManager.Configuration = config;
        try
        {
            for (var i = 0; i < 3; i++)
            {
                SendAs(attacker, NetworkMessage.MessageType.UPDATE, Said(victim.Guid, "Pwned"));
                SendAs(attacker, NetworkMessage.MessageType.EXTERNAL_AWACS_MODE_PASSWORD, Said(victim.Guid, "Pwned"), BluePassword);
            }

            Assert.AreEqual(1, target.Logs.Count(l => l.Contains("another client's GUID") && l.StartsWith("Warn")), string.Join("\n", target.Logs));

            SendAs(other, NetworkMessage.MessageType.UPDATE, Said(victim.Guid, "Pwned"));
            Assert.AreEqual(2, target.Logs.Count(l => l.Contains("another client's GUID") && l.StartsWith("Warn")), string.Join("\n", target.Logs));
        }
        finally
        {
            NLog.LogManager.Configuration = previous;
        }
    }

    [TestMethod]
    public void GatewayMessagesFromAnotherMachineCannotMakeTheSessionRemoveAClientWhenItCloses()
    {
        var victim = Connect("192.0.2.77", "Victim", RedFreq);
        var attacker = Connect(OtherMachine, "Attacker", 300.0e6);

        // through the socket path, where the session notes which GUIDs its gateway messages were about
        attacker.Session.Receive(new NetworkMessage
        {
            MsgType = NetworkMessage.MessageType.GATEWAY_CLIENT_FULL_UPDATE,
            Client = Description(victim.Guid, "Victim", 0, false, RedFreq)
        });
        _server.HandleDisconnect(attacker.Session);

        Assert.IsTrue(_clients.ContainsKey(victim.Guid), "closing a session removed a client it never owned");
    }

    [TestMethod]
    public void AGatewayProgramsEntitiesAreStillRemovedWhenItsSessionCloses()
    {
        var tool = Connect("127.0.0.1", "LocalTool", 300.0e6, claimsGateway: true);
        var entity = Description(GuidOf("Entity"), "Entity", 0, false, RedFreq);
        entity.GatewayClient = true;

        tool.Session.Receive(new NetworkMessage { MsgType = NetworkMessage.MessageType.GATEWAY_CLIENT_FULL_UPDATE, Client = entity });
        Assert.IsTrue(_clients.ContainsKey(entity.ClientGuid));

        _server.HandleDisconnect(tool.Session);
        Assert.IsFalse(_clients.ContainsKey(entity.ClientGuid));
        Assert.IsFalse(_clients.ContainsKey(tool.Guid));
    }

    [TestMethod]
    public void AGatewayMessageWithoutAClientDoesNotBreakTheSession()
    {
        var attacker = Connect(OtherMachine, "Attacker", 300.0e6);
        var tool = Connect("127.0.0.1", "LocalTool", 300.0e6, claimsGateway: true);

        foreach (var session in new[] { attacker.Session, tool.Session })
            session.Receive(new NetworkMessage { MsgType = NetworkMessage.MessageType.GATEWAY_CLIENT_FULL_UPDATE, Client = null });
    }
}
