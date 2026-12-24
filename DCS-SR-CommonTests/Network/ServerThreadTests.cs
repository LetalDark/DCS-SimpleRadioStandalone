using System;
using System.IO;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Server.TransmissionLogging;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Network;

/// <summary>Nothing the server runs on a thread of its own may keep the process alive after it has stopped.</summary>
[TestClass]
public class ServerThreadTests
{
    private string _dir;
    private string _previousCfg;

    [TestInitialize]
    public void Setup()
    {
        _previousCfg = ServerSettingsStore.CFG_FILE_NAME;
        _dir = Path.Combine(Path.GetTempPath(), "srs-threads-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        ServerSettingsStore.CFG_FILE_NAME = Path.Combine(_dir, "server.cfg");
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

    [TestMethod]
    public void TheTransmissionLogThreadRunsInTheBackground()
    {
        var queue = new TransmissionLoggingQueue();

        queue.Start();
        try
        {
            Assert.IsTrue(queue.Worker.IsBackground);
        }
        finally
        {
            queue.Stop();
            Assert.IsTrue(queue.Worker.Join(10_000), "the thread did not end when asked to");
        }
    }
}
