using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NLog;
using NLog.Config;
using NLog.Targets;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

[TestClass]
public class ScRadioForcedExitTests
{
    private sealed class Rig
    {
        public readonly List<int> Exits = new();
        public int Kills;
        public int Flushes;
        public readonly MemoryTarget Log = new("mem") { Layout = "${level}|${message}" };
        public readonly ScRadioForcedExit Sut;
        private readonly LogFactory _factory = new();

        public Rig(TimeSpan force, TimeSpan kill, Action<int> exit = null)
        {
            var config = new LoggingConfiguration(_factory);
            config.AddRuleForAllLevels(Log);
            _factory.Configuration = config;
            Sut = new ScRadioForcedExit(force, kill, _factory.GetLogger("test"),
                code =>
                {
                    lock (Exits) Exits.Add(code);
                    exit?.Invoke(code);
                },
                () => Interlocked.Increment(ref Kills),
                () => Interlocked.Increment(ref Flushes));
        }
    }

    private static bool WaitFor(Func<bool> cond, int ms = 3000)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < end)
        {
            if (cond()) return true;
            Thread.Sleep(10);
        }

        return cond();
    }

    [TestMethod]
    public void BeginLogsReasonAndForcesExitAfterDelay()
    {
        var rig = new Rig(TimeSpan.FromMilliseconds(150), TimeSpan.FromSeconds(30));

        Assert.IsTrue(rig.Sut.Begin("prueba"));

        Assert.IsTrue(rig.Log.Logs.Contains("Info|SC-Radio: cerrando (prueba)"));
        Assert.AreEqual(0, rig.Exits.Count, "no debe forzar antes del plazo");

        Assert.IsTrue(WaitFor(() => rig.Exits.Count == 1), "debe forzar la salida pasado el plazo");
        Assert.AreEqual(0, rig.Exits[0]);
        Assert.IsTrue(rig.Flushes >= 1, "vacia el log antes de salir");
        Assert.IsTrue(rig.Log.Logs.Any(l => l.StartsWith("Warn|SC-Radio: el proceso seguia vivo")));
    }

    [TestMethod]
    public void SecondBeginIsIgnored()
    {
        var rig = new Rig(TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(30));

        Assert.IsTrue(rig.Sut.Begin("uno"));
        Assert.IsFalse(rig.Sut.Begin("dos"));

        Assert.IsTrue(WaitFor(() => rig.Exits.Count == 1));
        Thread.Sleep(300);
        Assert.AreEqual(1, rig.Exits.Count, "un solo cierre forzado");
        Assert.AreEqual(1, rig.Log.Logs.Count(l => l.Contains("cerrando")));
        Assert.IsFalse(rig.Log.Logs.Any(l => l.Contains("dos")));
    }

    [TestMethod]
    public void NothingHappensWithoutBegin()
    {
        var rig = new Rig(TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(50));

        Thread.Sleep(300);

        Assert.AreEqual(0, rig.Exits.Count);
        Assert.AreEqual(0, rig.Kills);
    }

    [TestMethod]
    public void KillsIfExitDoesNotReturnInTime()
    {
        // Environment.Exit atascado (un manejador de salida que no termina): el segundo temporizador mata el proceso.
        using var blocked = new ManualResetEventSlim();
        var rig = new Rig(TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(100), _ => blocked.Wait(5000));

        rig.Sut.Begin("atascado");

        Assert.IsTrue(WaitFor(() => rig.Kills == 1), "debe matar el proceso si la salida no termina");
        blocked.Set();
    }

    [TestMethod]
    public void LoggerFailureDoesNotPreventExit()
    {
        var exits = 0;
        var sut = new ScRadioForcedExit(TimeSpan.FromMilliseconds(50), TimeSpan.FromSeconds(30),
            LogManager.CreateNullLogger(), _ => Interlocked.Increment(ref exits), () => { },
            () => throw new InvalidOperationException("log roto"));

        sut.Begin("log roto");

        Assert.IsTrue(WaitFor(() => exits == 1), "sale aunque vaciar el log falle");
    }
}
