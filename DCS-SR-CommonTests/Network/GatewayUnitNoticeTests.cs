using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using Caliburn.Micro;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Helpers;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.Player;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Server;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings.Setting;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Network;

/// <summary>When a gateway program goes, its units are out of the list before anybody is told.</summary>
[TestClass]
public class GatewayUnitNoticeTests
{
    private string _dir;
    private string _previousCfg;

    [TestInitialize]
    public void Setup()
    {
        _previousCfg = ServerSettingsStore.CFG_FILE_NAME;
        _dir = Path.Combine(Path.GetTempPath(), "srs-units-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        ServerSettingsStore.CFG_FILE_NAME = Path.Combine(_dir, "server.cfg");
        ServerSettingsStore.Instance.SetServerSetting(ServerSettingsKeys.UPNP_ENABLED, false);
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

    private sealed class GatewaySession : SRSClientSession
    {
        public GatewaySession(ServerSync server) : base(server, new BannedIpList())
        {
        }

        public override IPEndPoint RemoteEndPoint => new(IPAddress.Loopback, 50123);

        protected override bool Enqueue(byte[] buffer, long offset, long size)
        {
            return true;
        }
    }

    private sealed class RecordingServer : ServerSync
    {
        private readonly ConcurrentDictionary<string, SRClientBase> _list;

        /// <summary>For each departure announced: who, and who was still in the list at that moment.</summary>
        public readonly List<(string Gone, string[] Listed)> Departures = new();

        public RecordingServer(ConcurrentDictionary<string, SRClientBase> clients)
            : base(clients, new BannedIpList(), new EventAggregator())
        {
            _list = clients;
        }

        public override bool Multicast(string text)
        {
            return true;
        }

        public override bool MulticastAllExeceptOne(string text, Guid guid)
        {
            var message = NetworkMessage.Decode(text.Trim());
            if (message.MsgType == NetworkMessage.MessageType.CLIENT_DISCONNECT)
                Departures.Add((message.Client.ClientGuid, _list.Keys.ToArray()));
            return true;
        }
    }

    [TestMethod]
    public void TheUnitsAreOutOfTheListBeforeTheFirstNotice()
    {
        var clients = new ConcurrentDictionary<string, SRClientBase>();
        var server = new RecordingServer(clients);
        var session = new GatewaySession(server);
        var gateway = new string('g', 22);
        var units = new[] { new string('a', 22), new string('b', 22) };

        Send(server, session, NetworkMessage.MessageType.SYNC, gateway);
        foreach (var unit in units) Send(server, session, NetworkMessage.MessageType.GATEWAY_CLIENT_FULL_UPDATE, unit);
        Assert.AreEqual(3, clients.Count);

        server.HandleDisconnect(session);

        CollectionAssert.AreEquivalent(units.Append(gateway).ToArray(), server.Departures.Select(d => d.Gone).ToArray());
        Assert.AreEqual(gateway, server.Departures[0].Gone);
        foreach (var departure in server.Departures)
            Assert.AreEqual(0, departure.Listed.Length, "still listed: " + string.Join(", ", departure.Listed));
    }

    private static void Send(ServerSync server, SRSClientSession session, NetworkMessage.MessageType type, string guid)
    {
        server.HandleMessage(session, new NetworkMessage
        {
            MsgType = type,
            Version = UpdaterChecker.MINIMUM_PROTOCOL_VERSION,
            Client = new SRClientBase
            {
                ClientGuid = guid, Name = "n", RadioInfo = new PlayerRadioInfoBase(), LatLngPosition = new LatLngPosition()
            }
        });
    }
}
