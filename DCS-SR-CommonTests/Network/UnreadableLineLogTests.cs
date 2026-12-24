using System;
using System.IO;
using System.Net;
using System.Text;
using Caliburn.Micro;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.Player;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Server;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings.Setting;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Concurrent;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Network;

[TestClass]
public class UnreadableLineLogTests
{
    private string _dir;
    private string _previousCfg;

    [TestInitialize]
    public void Setup()
    {
        _previousCfg = ServerSettingsStore.CFG_FILE_NAME;
        _dir = Path.Combine(Path.GetTempPath(), "srs-badline-" + Guid.NewGuid().ToString("N"));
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

        public void Receive(string line)
        {
            var bytes = Encoding.UTF8.GetBytes(line + "\n");
            OnReceived(bytes, 0, bytes.Length);
        }
    }

    [TestMethod]
    public void TheLineIsNotWrittenEvenWithTraceOn()
    {
        var target = new NLog.Targets.MemoryTarget { Layout = "${message} ${exception:format=toString}" };
        var config = new NLog.Config.LoggingConfiguration();
        config.AddRule(NLog.LogLevel.Trace, NLog.LogLevel.Fatal, target);
        var previous = NLog.LogManager.Configuration;
        NLog.LogManager.Configuration = config;
        try
        {
            var session = new FakeSession(new ServerSync(new ConcurrentDictionary<string, SRClientBase>(),
                new BannedIpList(), new EventAggregator()));

            // a password message cut short, so that it cannot be read
            session.Receive("{\"MsgType\":7,\"ExternalAWACSModePassword\":\"made-up-secret\",");

            var log = string.Join("\n", target.Logs);
            StringAssert.Contains(log, "Unable to process JSON");
            Assert.IsFalse(log.Contains("made-up-secret"), log);
        }
        finally
        {
            NLog.LogManager.Configuration = previous;
        }
    }
}
