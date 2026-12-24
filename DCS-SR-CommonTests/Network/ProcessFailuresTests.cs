using System;
using System.Linq;
using System.Threading;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Server;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NLog.Config;
using NLog.Targets;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Network;

/// <summary>The console server's start thread, and what nobody catches.</summary>
[TestClass]
public class ProcessFailuresTests
{
    [TestMethod]
    public void TheServerStartsOnABackgroundThread()
    {
        using var running = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();

        var thread = ProcessFailures.StartInBackground(() =>
        {
            running.Set();
            release.Wait();
        });
        try
        {
            Assert.IsTrue(running.Wait(10_000), "it did not start");
            Assert.IsTrue(thread.IsBackground, "a start that hangs would keep the process alive");
        }
        finally
        {
            release.Set();
            Assert.IsTrue(thread.Join(10_000));
        }
    }

    [TestMethod]
    public void AFailureNobodyCatchesIsWrittenToTheLog()
    {
        var previous = NLog.LogManager.Configuration;
        var lines = new MemoryTarget { Layout = "${level}|${message}|${exception:format=Message}" };
        var logging = new LoggingConfiguration();
        logging.LoggingRules.Add(new LoggingRule("*", NLog.LogLevel.Info, lines));
        NLog.LogManager.Configuration = logging;
        try
        {
            ProcessFailures.Unhandled(new InvalidOperationException("the roof is on fire"));
            ProcessFailures.UnobservedTask(new InvalidOperationException("and the floor"));

            Assert.IsTrue(lines.Logs.Any(l => l.StartsWith("Fatal|") && l.EndsWith("|the roof is on fire")));
            Assert.IsTrue(lines.Logs.Any(l => l.StartsWith("Error|") && l.EndsWith("|and the floor")));
        }
        finally
        {
            NLog.LogManager.Configuration = previous;
        }
    }
}
