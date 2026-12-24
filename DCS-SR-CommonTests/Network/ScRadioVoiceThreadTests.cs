using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Client;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NLog;
using NLog.Config;
using NLog.Targets;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Network;

// SC-Radio: el hilo de la voz UDP es un async void: nada puede salirse de el, un fallo no puede dejarlo girando y una
// parada vale aunque llegue antes de que arranque.
[TestClass]
public class ScRadioVoiceThreadTests
{
    private const string Guid = "abcdefghijklmnopqrstuv";
    private const string Failure = "Voice handler exception";
    private const string Stopped = "UDP Voice Handler Thread Stop";

    // MemoryTarget is not safe to read while a loop that spins is writing to it
    private sealed class LogLines : TargetWithLayout
    {
        public readonly ConcurrentQueue<string> Logs = new();
        protected override void Write(LogEventInfo logEvent) => Logs.Enqueue(logEvent.Message);
    }

    private LogLines _log;
    private LoggingConfiguration _previousLogging;

    [TestInitialize]
    public void Setup()
    {
        _previousLogging = LogManager.Configuration;
        _log = new LogLines { Name = "voice" };
        var config = new LoggingConfiguration();
        config.AddRule(LogLevel.Info, LogLevel.Fatal, _log);
        LogManager.Configuration = config;
    }

    [TestCleanup]
    public void Cleanup()
    {
        LogManager.Configuration = _previousLogging;
    }

    private int Lines(string message) => _log.Logs.ToArray().Count(line => line.StartsWith(message, StringComparison.Ordinal));

    private async Task<bool> WaitFor(Func<bool> done, TimeSpan timeout)
    {
        var clock = Stopwatch.StartNew();
        while (!done() && clock.Elapsed < timeout) await Task.Delay(20);
        return done();
    }

    [TestMethod]
    public async Task APingThatAlwaysFailsIsRetriedEverySecondAndStopsAtOnce()
    {
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        // a "GUID" too long for a datagram: every ping fails
        var voice = new UDPVoiceHandler(new string('a', 70000), (IPEndPoint)server.Client.LocalEndPoint);
        voice.Connect();
        try
        {
            await Task.Delay(3500);
            var failures = Lines(Failure);
            Assert.IsTrue(failures is >= 2 and <= 6, $"failures in 3.5 s: {failures}");
        }
        finally
        {
            voice.RequestStop();
        }

        Assert.IsTrue(await WaitFor(() => Lines(Stopped) == 1, TimeSpan.FromMilliseconds(500)),
            "the wait after a failure is not cancelled");
    }

    [TestMethod]
    public async Task ASocketThatCannotBeOpenedDoesNotEndTheProcess()
    {
        // the client socket is IPv4: connecting it to an IPv6 address throws, as connecting with no network does
        var voice = new UDPVoiceHandler(Guid, new IPEndPoint(IPAddress.IPv6Loopback, 9));
        voice.Connect();
        try
        {
            await Task.Delay(2500);
            var failures = Lines(Failure);
            Assert.IsTrue(failures is >= 2 and <= 5, $"failures in 2.5 s: {failures}");
        }
        finally
        {
            voice.RequestStop();
        }

        Assert.IsTrue(await WaitFor(() => Lines(Stopped) == 1, TimeSpan.FromMilliseconds(500)), "not stopped");
    }

    [TestMethod]
    public async Task AFailedSendDoesNotEatTheNextPacketFromTheServer()
    {
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var voice = new UDPVoiceHandler(Guid, (IPEndPoint)server.Client.LocalEndPoint);
        voice.Connect();
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var ping = await server.ReceiveAsync(limit.Token);
            await server.SendAsync(ping.Buffer, ping.RemoteEndPoint);
            Assert.IsTrue(await WaitFor(() => voice.Ready, TimeSpan.FromSeconds(3)), "not ready");

            Assert.IsTrue(voice.Send(Packet(65450)), "the packet was not queued"); // too long for a datagram
            Assert.IsTrue(await WaitFor(() => Lines(Failure) == 1, TimeSpan.FromSeconds(3)), "the send did not fail");

            // what arrives next is heard, and what is said next goes out
            await server.SendAsync(new byte[100], ping.RemoteEndPoint);
            Assert.IsTrue(voice.EncodedAudio.TryTake(out var heard, TimeSpan.FromSeconds(4)), "the packet was lost");
            Assert.AreEqual(100, heard.Length);

            Assert.IsTrue(voice.Send(Packet(40)));
            byte[] said;
            do
            {
                said = (await server.ReceiveAsync(limit.Token)).Buffer;
            } while (said.Length == Guid.Length); // pings

            Assert.IsTrue(said.Length > 40);
        }
        finally
        {
            voice.RequestStop();
        }
    }

    [TestMethod]
    public async Task APacketWaitingForTheServerDoesNotSpinTheLoop()
    {
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)); // never answers: never ready
        var voice = new UDPVoiceHandler(Guid, (IPEndPoint)server.Client.LocalEndPoint);
        voice.Connect();
        try
        {
            Assert.IsTrue(voice.Send(Packet(40)));
            await Task.Delay(500);

            using var process = Process.GetCurrentProcess();
            var before = process.TotalProcessorTime;
            await Task.Delay(2000);
            process.Refresh();
            var used = process.TotalProcessorTime - before;

            Assert.IsTrue(used < TimeSpan.FromSeconds(1), $"CPU used in 2 s of waiting: {used}");
        }
        finally
        {
            voice.RequestStop();
        }
    }

    [TestMethod]
    public async Task WhatIsSaidWhileWaitingAfterAFailureIsNotSentLate()
    {
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var voice = new UDPVoiceHandler(Guid, (IPEndPoint)server.Client.LocalEndPoint);
        voice.Connect();
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var ping = await server.ReceiveAsync(limit.Token);
            await server.SendAsync(ping.Buffer, ping.RemoteEndPoint);
            Assert.IsTrue(await WaitFor(() => voice.Ready, TimeSpan.FromSeconds(3)), "not ready");

            Assert.IsTrue(voice.Send(Packet(65450))); // too long for a datagram
            Assert.IsTrue(await WaitFor(() => Lines(Failure) == 1, TimeSpan.FromSeconds(3)), "the send did not fail");
            Assert.IsTrue(voice.Send(Packet(40))); // during the pause

            using var listen = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try
            {
                while (true)
                {
                    var said = (await server.ReceiveAsync(listen.Token)).Buffer;
                    Assert.AreEqual(Guid.Length, said.Length, "old voice sent after the pause"); // only pings
                }
            }
            catch (OperationCanceledException)
            {
            }
        }
        finally
        {
            voice.RequestStop();
        }
    }

    [TestMethod]
    public async Task AStopAskedForBeforeTheThreadStartsIsNotLost()
    {
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var voice = new UDPVoiceHandler(Guid, (IPEndPoint)server.Client.LocalEndPoint);
        voice.RequestStop(); // as StopEncoding can, right after Connect and before the new thread runs
        voice.Connect();
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            try
            {
                await server.ReceiveAsync(limit.Token);
                Assert.Fail("the voice connection started anyway");
            }
            catch (OperationCanceledException)
            {
            }

            Assert.AreEqual(1, Lines(Stopped), "the thread is still there");
        }
        finally
        {
            voice.RequestStop();
        }
    }

    private static UDPVoicePacket Packet(ushort audio) => new()
    {
        AudioPart1Bytes = new byte[audio],
        AudioPart1Length = audio,
        Frequencies = [],
        Modulations = [],
        Encryptions = [],
        UnitId = 1,
        PacketNumber = 1
    };
}
