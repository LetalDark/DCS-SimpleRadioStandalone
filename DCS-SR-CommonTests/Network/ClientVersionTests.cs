using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text.Json;
using Caliburn.Micro;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Helpers;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.Player;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Server;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Server.ConnectionLogging;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings.Setting;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Network;

/// <summary>
///     The client says which SC-Radio version it is ("2.4.1.0-sc.19") in <c>NetworkMessage.ClientVersion</c>; the
///     server keeps the one in the first message of each client, cleaned, and shows it in the client list and at the
///     end of the CONNECT line of the connection log. It is a label: nothing is decided from it.
/// </summary>
[TestClass]
public class ClientVersionTests
{
    private const string Guid = "AbCdEfGhIjKlMnOpQrStUv";
    private const string Ip = "203.0.113.5";

    // What every client and server uses to read what arrives (SRSClientSession, TCPClientHandler).
    private static readonly JsonSerializerOptions ReadOptions = new() { IncludeFields = true };

    // ---- the text itself ----

    [TestMethod]
    [DataRow("2.4.1.0-sc.19", "2.4.1.0-sc.19")]
    [DataRow("2.4.1.0", "2.4.1.0")]
    [DataRow("  2.4.1.0-sc.19  ", "2.4.1.0-sc.19")]
    [DataRow("2.4.1.0-beta_1+abc", "2.4.1.0-beta_1+abc")]
    public void AValidVersionIsKept(string sent, string kept)
    {
        Assert.AreEqual(kept, ClientVersionInfo.Sanitize(sent));
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("   ")]
    [DataRow("2.4.1.0\nCONNECT, fake, Fake, 1.2.3.4")] // a new line could write a line of its own in the log
    [DataRow("2.4.1.0\r2.4.1.0")]
    [DataRow("2.4.1.0\u2028x")]
    [DataRow("2.4.1.0, 1.2.3.4")] // the separator of the log
    [DataRow("2.4.1.0\"x")]
    [DataRow("2.4.1.0 x")]
    [DataRow("2.4.1.0\tx")]
    [DataRow("2.4.1.0\0")]
    [DataRow("${date}{0}")]
    [DataRow("<b>2.4</b>")]
    public void AnythingThatIsNotAVersionBecomesNull(string sent)
    {
        Assert.IsNull(ClientVersionInfo.Sanitize(sent));
    }

    [TestMethod]
    public void TooLongBecomesNull()
    {
        Assert.AreEqual(new string('1', ClientVersionInfo.MaxLength),
            ClientVersionInfo.Sanitize(new string('1', ClientVersionInfo.MaxLength)));
        Assert.IsNull(ClientVersionInfo.Sanitize(new string('1', ClientVersionInfo.MaxLength + 1)));
        Assert.IsNull(ClientVersionInfo.Sanitize(new string('1', 100000)));
    }

    [TestMethod]
    [DataRow("2.4.1.0-sc.19+4f1c2ab", "2.4.1.0.0", "2.4.1.0-sc.19")] // the git hash the SDK adds is dropped
    [DataRow("2.4.1.0-sc.19", "2.4.1.0", "2.4.1.0-sc.19")]
    [DataRow(null, "2.4.1.0", "2.4.1.0")]
    [DataRow("  ", "2.4.1.0", "2.4.1.0")]
    public void TheClientTextIsTheOneInTheAboutTab(string informational, string numeric, string expected)
    {
        Assert.AreEqual(expected, ClientVersionInfo.Informational(informational, numeric));
    }

    // ---- on the wire ----

    private class LegacyNetworkMessage
    {
        // How the message looks to a server or client that predates the field: no ClientVersion property.
        public NetworkMessage.MessageType MsgType { get; set; }
        public string Version { get; set; }
        public SRClientBase Client { get; set; }
    }

    [TestMethod]
    public void TheVersionTravelsInTheMessageAndOnlyWhenSet()
    {
        var with = new NetworkMessage { MsgType = NetworkMessage.MessageType.SYNC, ClientVersion = "2.4.1.0-sc.19" }
            .Encode();
        var without = new NetworkMessage { MsgType = NetworkMessage.MessageType.SYNC }.Encode();

        Assert.IsTrue(with.Contains("\"ClientVersion\":\"2.4.1.0-sc.19\""), with);
        Assert.IsFalse(without.Contains("ClientVersion"), without);
        Assert.AreEqual("2.4.1.0-sc.19", JsonSerializer.Deserialize<NetworkMessage>(with.Trim(), ReadOptions).ClientVersion);
        Assert.IsNull(JsonSerializer.Deserialize<NetworkMessage>(without.Trim(), ReadOptions).ClientVersion);
    }

    [TestMethod]
    public void AnOlderServerOrClientReadsTheMessageAndIgnoresTheField()
    {
        var json = new NetworkMessage
        {
            MsgType = NetworkMessage.MessageType.SYNC,
            ClientVersion = "2.4.1.0-sc.19",
            Client = new SRClientBase { ClientGuid = Guid, Name = "Pilot" }
        }.Encode();

        var legacy = JsonSerializer.Deserialize<LegacyNetworkMessage>(json.Trim(), ReadOptions);

        Assert.AreEqual(NetworkMessage.MessageType.SYNC, legacy.MsgType);
        Assert.AreEqual(Guid, legacy.Client.ClientGuid);
        Assert.AreEqual(UpdaterChecker.VERSION, legacy.Version);
    }

    [TestMethod]
    public void AClientWithoutTheFieldStillReads()
    {
        // An old client: the message has Version and no ClientVersion at all.
        var read = JsonSerializer.Deserialize<NetworkMessage>(
            "{\"Client\":{\"ClientGuid\":\"" + Guid + "\",\"Name\":\"Old\"},\"MsgType\":2,\"Version\":\"2.4.0.0\"}",
            ReadOptions);

        Assert.AreEqual("2.4.0.0", read.Version);
        Assert.IsNull(read.ClientVersion);
        Assert.IsNull(read.Client.ClientVersion);
    }

    [TestMethod]
    public void TheServerNeverSendsAClientsVersionToOtherClients()
    {
        var json = new NetworkMessage
        {
            MsgType = NetworkMessage.MessageType.SYNC,
            Client = new SRClientBase { ClientGuid = Guid, ClientVersion = "2.4.1.0-sc.19" },
            Clients = new List<SRClientBase> { new() { ClientGuid = Guid, ClientVersion = "2.4.1.0-sc.19" } }
        }.Encode();

        Assert.IsFalse(json.Contains("ClientVersion"), json);
    }

    [TestMethod]
    public void TheClientListExportHasTheVersionAndNullWhenThereIsNone()
    {
        // The options of HttpServer's /clients (and of the client export file).
        var export = new ClientListExport
        {
            Clients = new List<SRClientBase>
            {
                new() { ClientGuid = "a", ClientVersion = "2.4.1.0-sc.19" },
                new() { ClientGuid = "b" }
            },
            ServerVersion = UpdaterChecker.VERSION
        };
        var json = JsonSerializer.Serialize(export, new JsonSerializerOptions
        {
            TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver
            {
                Modifiers = { JsonNetworkPropertiesResolver.StripNetworkIgnored }
            },
            IncludeFields = true
        });

        using var doc = JsonDocument.Parse(json);
        var clients = doc.RootElement.GetProperty("Clients");
        Assert.AreEqual("2.4.1.0-sc.19", clients[0].GetProperty("ClientVersion").GetString());
        Assert.AreEqual(JsonValueKind.Null, clients[1].GetProperty("ClientVersion").ValueKind);
    }

    // ---- what the server keeps ----

    private string _dir;
    private string _previousCfg;
    private ConcurrentDictionary<string, SRClientBase> _clients;
    private ServerSync _server;

    [TestInitialize]
    public void Setup()
    {
        _previousCfg = ServerSettingsStore.CFG_FILE_NAME;
        _dir = Path.Combine(Path.GetTempPath(), "srs-clientversion-test-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        ServerSettingsStore.CFG_FILE_NAME = Path.Combine(_dir, "server.cfg");
        ServerSettingsStore.Instance.SetServerSetting(ServerSettingsKeys.UPNP_ENABLED, false);

        _clients = new ConcurrentDictionary<string, SRClientBase>();
        _server = new ServerSync(_clients, new BannedIpList(), new EventAggregator());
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

        public override IPEndPoint RemoteEndPoint { get; } = new(IPAddress.Parse(Ip), 50123);
    }

    private FakeSession Session() => new(_server);

    private void Send(FakeSession session, NetworkMessage.MessageType type, string clientVersion,
        string versionInsideClient = null, string version = null)
    {
        _server.HandleMessage(session, new NetworkMessage
        {
            MsgType = type,
            Version = version ?? UpdaterChecker.MINIMUM_PROTOCOL_VERSION,
            ClientVersion = clientVersion,
            Client = new SRClientBase
            {
                ClientGuid = Guid,
                Name = "Pilot",
                LatLngPosition = new LatLngPosition(),
                ClientVersion = versionInsideClient
            }
        });
    }

    [TestMethod]
    public void TheServerKeepsTheVersionOfTheFirstMessage()
    {
        Send(Session(), NetworkMessage.MessageType.SYNC, "2.4.1.0-sc.19");

        Assert.AreEqual("2.4.1.0-sc.19", _clients[Guid].ClientVersion);
    }

    [TestMethod]
    public void AClientThatDoesNotSendItStillEntersAndHasNoVersion()
    {
        Send(Session(), NetworkMessage.MessageType.SYNC, null);

        Assert.IsTrue(_clients.ContainsKey(Guid));
        Assert.IsNull(_clients[Guid].ClientVersion);
    }

    [TestMethod]
    public void WhatComesLaterDoesNotChangeIt()
    {
        var session = Session();
        Send(session, NetworkMessage.MessageType.SYNC, "2.4.1.0-sc.19");
        Send(session, NetworkMessage.MessageType.UPDATE, "9.9.9.9-fake");
        Send(session, NetworkMessage.MessageType.RADIO_UPDATE, "9.9.9.9-fake");
        Send(session, NetworkMessage.MessageType.UPDATE, null);

        Assert.AreEqual("2.4.1.0-sc.19", _clients[Guid].ClientVersion);
    }

    [TestMethod]
    public void AVersionThatOnlyShowsUpLaterIsNotTaken()
    {
        var session = Session();
        Send(session, NetworkMessage.MessageType.SYNC, null);
        Send(session, NetworkMessage.MessageType.UPDATE, "2.4.1.0-sc.19");

        Assert.IsNull(_clients[Guid].ClientVersion);
    }

    [TestMethod]
    public void TheVersionInsideTheClientDescriptionIsNotTrusted()
    {
        var session = Session();
        Send(session, NetworkMessage.MessageType.SYNC, null, "2.4.1.0-sc.19");
        Assert.IsNull(_clients[Guid].ClientVersion);

        Send(session, NetworkMessage.MessageType.UPDATE, null, "2.4.1.0-sc.20");
        Assert.IsNull(_clients[Guid].ClientVersion);
    }

    [TestMethod]
    public void AMaliciousVersionIsDroppedButTheClientStillEnters()
    {
        foreach (var bad in new[]
                 {
                     "2.4.1.0\nCONNECT, ZZZZZZZZZZZZZZZZZZZZZZ, Fake, 1.2.3.4",
                     new string('9', 100000), "x, y", "\"quote"
                 })
        {
            _clients.Clear();
            Send(Session(), NetworkMessage.MessageType.SYNC, bad);

            Assert.IsTrue(_clients.ContainsKey(Guid), "the client must still enter");
            Assert.IsNull(_clients[Guid].ClientVersion);
        }
    }

    [TestMethod]
    public void TheNumericVersionTheServerChecksIsUntouched()
    {
        // an old client below the minimum protocol is still turned away, with or without the new field
        Send(Session(), NetworkMessage.MessageType.SYNC, "2.4.1.0-sc.19", version: "1.0.0.0");
        Assert.IsFalse(_clients.ContainsKey(Guid));

        // no Version at all is still turned away
        _server.HandleMessage(Session(), new NetworkMessage
        {
            MsgType = NetworkMessage.MessageType.SYNC,
            ClientVersion = "2.4.1.0-sc.19",
            Client = new SRClientBase { ClientGuid = Guid, LatLngPosition = new LatLngPosition() }
        });
        // Encode() is not used here, so Version really is null
        Assert.IsFalse(_clients.ContainsKey(Guid));
    }

    // ---- the connection log ----

    private readonly List<string> _lines = new();
    private DateTime _now = new(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);

    private ConnectionLogTracker NewTracker()
    {
        return new ConnectionLogTracker(l =>
        {
            lock (_lines) _lines.Add(l);
        }, () => true, () => _now);
    }

    [TestMethod]
    public void ConnectEndsWithTheVersion()
    {
        var tracker = NewTracker();
        var session = tracker.Open(Ip);

        tracker.Update(session, Guid, "Pilot One", "2.4.1.0-sc.19");
        _now = _now.AddSeconds(30);
        tracker.Close(session, Guid, "Pilot One", ConnectionCloseReason.ClientClosed);

        CollectionAssert.AreEqual(new[]
        {
            $"CONNECT, {Guid}, Pilot One, {Ip}, 2.4.1.0-sc.19",
            $"DISCONNECT, {Guid}, Pilot One, {Ip}, 30, cierre"
        }, _lines);
    }

    [TestMethod]
    public void ConnectIsTheSameAsBeforeWhenTheClientSentNoVersion()
    {
        var tracker = NewTracker();
        var session = tracker.Open(Ip);

        tracker.Update(session, Guid, "Pilot One", null);

        CollectionAssert.AreEqual(new[] { $"CONNECT, {Guid}, Pilot One, {Ip}" }, _lines);
    }

    [TestMethod]
    public void ConnectWaitingForTheNameStillCarriesTheVersionOfTheFirstMessage()
    {
        var tracker = NewTracker();
        var session = tracker.Open(Ip);

        tracker.Update(session, Guid, "---", "2.4.1.0-sc.19");
        Assert.AreEqual(0, _lines.Count);
        tracker.Update(session, Guid, "Late Name", "9.9.9.9-other"); // not the first one: ignored
        tracker.Update(session, Guid, "Newer Name", "9.9.9.9-other");

        Assert.AreEqual($"CONNECT, {Guid}, Late Name, {Ip}, 2.4.1.0-sc.19", _lines[0]);
        Assert.AreEqual($"RENAME, {Guid}, Newer Name, {Ip}, Late Name", _lines[1]);
    }

    [TestMethod]
    public void AClientThatLeavesWithoutANameGetsItsVersionInTheJoinedConnect()
    {
        var tracker = NewTracker();
        var session = tracker.Open(Ip);

        tracker.Update(session, Guid, "---", "2.4.1.0-sc.19");
        tracker.Close(session, Guid, "---", ConnectionCloseReason.ClientClosed);

        Assert.AreEqual($"CONNECT, {Guid}, , {Ip}, 2.4.1.0-sc.19", _lines[0]);
        Assert.AreEqual($"DISCONNECT, {Guid}, , {Ip}, 0, cierre", _lines[1]);
    }

    [TestMethod]
    public void AValueThatWouldBreakALineCannotReachTheLog()
    {
        // even if a caller skipped Sanitize, the line formatter still writes one line and one field
        var tracker = NewTracker();
        var session = tracker.Open(Ip);

        tracker.Update(session, Guid, "Pilot", "1.0\nCONNECT, x, y, z");

        Assert.AreEqual(1, _lines.Count);
        Assert.IsFalse(_lines[0].Contains('\n'));
        Assert.IsFalse(_lines[0].Contains('\r'));
    }
}
