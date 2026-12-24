using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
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

/// <summary>Other threads read the client list while a client is being added to it.</summary>
[TestClass]
public class RegistrationOrderTests
{
    private string _dir;
    private string _previousCfg;

    [TestInitialize]
    public void Setup()
    {
        _previousCfg = ServerSettingsStore.CFG_FILE_NAME;
        _dir = Path.Combine(Path.GetTempPath(), "srs-register-" + Guid.NewGuid().ToString("N"));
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

    private sealed class FakeSession : SRSClientSession
    {
        public FakeSession(ServerSync server) : base(server, new BannedIpList())
        {
        }

        public override IPEndPoint RemoteEndPoint => new(IPAddress.Loopback, 50123);
    }

    /// <summary>The dictionary asks for the key's hash right before it adds an entry: a place to look from.</summary>
    private sealed class Watcher : IEqualityComparer<string>
    {
        public Action Look = () => { };

        public bool Equals(string x, string y) => string.Equals(x, y, StringComparison.Ordinal);

        public int GetHashCode(string value)
        {
            Look();
            return value.GetHashCode();
        }
    }

    [TestMethod]
    public void AClientAlreadyHasItsSessionWhenItAppearsInTheList()
    {
        var watcher = new Watcher();
        var clients = new ConcurrentDictionary<string, SRClientBase>(watcher);
        var server = new ServerSync(clients, new BannedIpList(), new EventAggregator());
        var session = new FakeSession(server);
        var client = new SRClientBase
        {
            ClientGuid = new string('a', 22), Name = "anna", RadioInfo = new PlayerRadioInfoBase(),
            LatLngPosition = new LatLngPosition()
        };

        var seenBeforeItWasThere = Guid.Empty;
        watcher.Look = () =>
        {
            if (clients.Count == 0) seenBeforeItWasThere = client.ClientSession;
        };

        server.HandleMessage(session, new NetworkMessage
        {
            MsgType = NetworkMessage.MessageType.SYNC,
            Version = UpdaterChecker.MINIMUM_PROTOCOL_VERSION,
            Client = client
        });

        Assert.IsTrue(clients.ContainsKey(client.ClientGuid));
        Assert.AreEqual(session.Id, seenBeforeItWasThere);
    }
}
