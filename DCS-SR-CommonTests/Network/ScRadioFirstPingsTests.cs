using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Client;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Network;

// SC-Radio: el servidor ignora (pero contesta) un ping de voz que llega antes de tener al cliente en su lista; con un
// ping cada 15 s ese cliente no oia a nadie hasta el siguiente. Los primeros van seguidos.
[TestClass]
public class ScRadioFirstPingsTests
{
    [TestMethod]
    public async Task TheFirstVoicePingsGoEverySecondAndThenEveryFifteen()
    {
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var voice = new UDPVoiceHandler("abcdefghijklmnopqrstuv", (IPEndPoint)server.Client.LocalEndPoint);
        voice.Connect();
        try
        {
            // 5 s of pings; with 15 s between them only the first one would arrive in this time
            var pings = 0;
            var clock = Stopwatch.StartNew();
            while (pings < 6 && await Ping(server, TimeSpan.FromSeconds(12) - clock.Elapsed)) pings++;
            Assert.AreEqual(6, pings, "pings in the first seconds");

            // and the one after those is 15 s later (wide margins: this is not a stopwatch test)
            clock.Restart();
            Assert.IsTrue(await Ping(server, TimeSpan.FromSeconds(45)), "no more pings");
            Assert.IsTrue(clock.Elapsed > TimeSpan.FromSeconds(8), $"still pinging fast: {clock.Elapsed}");
        }
        finally
        {
            voice.RequestStop();
        }
    }

    // waits for a ping and answers it, as the server does
    private static async Task<bool> Ping(UdpClient server, TimeSpan timeout)
    {
        if (timeout <= TimeSpan.Zero) return false;
        using var limit = new CancellationTokenSource(timeout);
        try
        {
            var ping = await server.ReceiveAsync(limit.Token);
            Assert.AreEqual(22, ping.Buffer.Length);
            await server.SendAsync(ping.Buffer, ping.RemoteEndPoint);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
