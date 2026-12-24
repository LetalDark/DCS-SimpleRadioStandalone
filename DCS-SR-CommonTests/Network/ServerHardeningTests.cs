using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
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

        public FakeSession(RecordingServer server, string address) : base(server, new BannedIpList())
        {
            _server = server;
            _remote = new IPEndPoint(IPAddress.Parse(address), 50123);
            server.RegisterSession(this);
        }

        public override IPEndPoint RemoteEndPoint => _remote;

        protected override bool Enqueue(byte[] buffer, long offset, long size)
        {
            var line = Encoding.UTF8.GetString(buffer, (int)offset, (int)size);
            Got.Add(NetworkMessage.Decode(line.Trim()));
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
            Sent.Add(NetworkMessage.Decode(text.Trim()));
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
