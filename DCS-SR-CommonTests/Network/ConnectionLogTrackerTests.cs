using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Server.ConnectionLogging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Network;

[TestClass]
public class ConnectionLogTrackerTests
{
    private const string Guid = "AbCdEfGhIjKlMnOpQrStUv";
    private const string Ip = "203.0.113.5";

    private readonly List<string> _lines = new();
    private bool _enabled = true;
    private DateTime _now = new(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);

    private ConnectionLogTracker NewTracker()
    {
        return new ConnectionLogTracker(l =>
        {
            lock (_lines) _lines.Add(l);
        }, () => _enabled, () => _now);
    }

    [TestMethod]
    public void ConnectAndDisconnectHaveTheAgreedFormat()
    {
        var tracker = NewTracker();
        var session = tracker.Open(Ip);

        tracker.Update(session, Guid, "Pilot One");
        _now = _now.AddSeconds(125.9);
        tracker.Close(session, Guid, "Pilot One", ConnectionCloseReason.ClientClosed);

        CollectionAssert.AreEqual(new[]
        {
            $"CONNECT, {Guid}, Pilot One, {Ip}",
            $"DISCONNECT, {Guid}, Pilot One, {Ip}, 125, cierre"
        }, _lines);
    }

    [TestMethod]
    public void ConnectWaitsForTheNameAndTheTimeCountsFromTheSocket()
    {
        var tracker = NewTracker();
        var session = tracker.Open(Ip);

        // First message already identifies the client but it has no name yet
        tracker.Update(session, Guid, "---");
        tracker.Update(session, Guid, "");
        tracker.Update(session, Guid, null);
        Assert.AreEqual(0, _lines.Count);

        _now = _now.AddSeconds(10);
        tracker.Update(session, Guid, "Late Name");
        Assert.AreEqual(1, _lines.Count);
        Assert.AreEqual($"CONNECT, {Guid}, Late Name, {Ip}", _lines[0]);

        // Same name again: nothing new
        tracker.Update(session, Guid, "Late Name");
        Assert.AreEqual(1, _lines.Count);

        _now = _now.AddSeconds(50);
        tracker.Close(session, Guid, "Late Name", ConnectionCloseReason.ClientClosed);
        Assert.AreEqual($"DISCONNECT, {Guid}, Late Name, {Ip}, 60, cierre", _lines[1]);
    }

    [TestMethod]
    public void ClientThatLeavesWithoutANameGetsBothLinesWithAnEmptyName()
    {
        var tracker = NewTracker();
        var session = tracker.Open(Ip);

        tracker.Update(session, Guid, "---");
        _now = _now.AddSeconds(3);
        tracker.Close(session, Guid, "---", ConnectionCloseReason.ClientClosed);

        CollectionAssert.AreEqual(new[]
        {
            $"CONNECT, {Guid}, , {Ip}",
            $"DISCONNECT, {Guid}, , {Ip}, 3, cierre"
        }, _lines);
    }

    [TestMethod]
    public void DisconnectUsesTheLastKnownNameWhenTheServerAlreadyForgotIt()
    {
        var tracker = NewTracker();
        var session = tracker.Open(Ip);

        tracker.Update(session, Guid, "Awacs 1");
        // EAM disconnect resets the name to "---" before the socket closes
        tracker.Update(session, Guid, "---");
        tracker.Close(session, Guid, null, ConnectionCloseReason.ClientClosed);

        Assert.AreEqual($"DISCONNECT, {Guid}, Awacs 1, {Ip}, 0, cierre", _lines.Last());
    }

    [TestMethod]
    public void RenameIsLoggedOnlyWhenTheNameChanges()
    {
        var tracker = NewTracker();
        var session = tracker.Open(Ip);

        tracker.Update(session, Guid, "Old");
        tracker.Update(session, Guid, "New");
        tracker.Update(session, Guid, "New");
        tracker.Close(session, Guid, "New", ConnectionCloseReason.ClientClosed);

        CollectionAssert.AreEqual(new[]
        {
            $"CONNECT, {Guid}, Old, {Ip}",
            $"RENAME, {Guid}, New, {Ip}, Old",
            $"DISCONNECT, {Guid}, New, {Ip}, 0, cierre"
        }, _lines);
    }

    [TestMethod]
    public void SessionWithoutGuidIsNeverLogged()
    {
        var tracker = NewTracker();
        var session = tracker.Open(Ip);

        tracker.Update(session, null, "Nobody");
        tracker.Close(session, null, null, ConnectionCloseReason.ClientClosed);

        Assert.AreEqual(0, _lines.Count);
    }

    [TestMethod]
    public void NothingIsWrittenWhileDisabledAndEnablingCatchesUpWithoutAnOrphanDisconnect()
    {
        _enabled = false;
        var tracker = NewTracker();
        var session = tracker.Open(Ip);

        tracker.Update(session, Guid, "Pilot");
        Assert.AreEqual(0, _lines.Count);

        _enabled = true;
        tracker.Update(session, Guid, "Pilot");
        tracker.Close(session, Guid, "Pilot", ConnectionCloseReason.ClientClosed);

        Assert.AreEqual(2, _lines.Count);
        StringAssert.StartsWith(_lines[0], "CONNECT");
        StringAssert.StartsWith(_lines[1], "DISCONNECT");

        // A session that ends while the log is off writes nothing
        _enabled = false;
        var other = tracker.Open(Ip);
        tracker.Update(other, "OtherGuid", "Other");
        tracker.Close(other, "OtherGuid", "Other", ConnectionCloseReason.ClientClosed);
        Assert.AreEqual(2, _lines.Count);
    }

    [TestMethod]
    public void ClosingTwiceWritesOneDisconnect()
    {
        var tracker = NewTracker();
        var session = tracker.Open(Ip);

        tracker.Update(session, Guid, "Pilot");
        tracker.Close(session, Guid, "Pilot", ConnectionCloseReason.ClientClosed);
        tracker.Close(session, Guid, "Pilot", ConnectionCloseReason.ClientClosed);
        tracker.Update(session, Guid, "Changed after leaving");

        Assert.AreEqual(2, _lines.Count);
    }

    [TestMethod]
    public void ANameCannotWriteAFakeLineOrBreakTheFields()
    {
        var tracker = NewTracker();
        var session = tracker.Open(Ip);

        tracker.Update(session, Guid, "Evil\r\n2026-11-30 12:00:00.0000, CONNECT, fake, Admin, 1.2.3.4");

        Assert.AreEqual(1, _lines.Count);
        Assert.IsFalse(_lines[0].Contains('\n') || _lines[0].Contains('\r'));
        Assert.AreEqual(
            $"CONNECT, {Guid}, \"Evil  2026-11-30 12:00:00.0000, CONNECT, fake, Admin, 1.2.3.4\", {Ip}", _lines[0]);

        Assert.AreEqual("\"Say \"\"hi\"\"\"", ConnectionLogTracker.Field("Say \"hi\""));
        Assert.AreEqual("a b", ConnectionLogTracker.Field("a" + (char)0x2028 + "b"));
        Assert.AreEqual("a b", ConnectionLogTracker.Field("a" + (char)9 + "b"));
        Assert.AreEqual("", ConnectionLogTracker.Field(null));
    }

    [TestMethod]
    public void EveryReasonHasItsAgreedTextAsTheLastField()
    {
        var expected = new Dictionary<ConnectionCloseReason, string>
        {
            [ConnectionCloseReason.Kicked] = "expulsado",
            [ConnectionCloseReason.Banned] = "baneado",
            [ConnectionCloseReason.BannedIp] = "baneo-ip",
            [ConnectionCloseReason.RejectedBanned] = "rechazado-baneado",
            [ConnectionCloseReason.ClientClosed] = "cierre",
            [ConnectionCloseReason.Timeout] = "timeout",
            [ConnectionCloseReason.ServerStopped] = "servidor"
        };

        Assert.AreEqual(Enum.GetValues<ConnectionCloseReason>().Length, expected.Count);

        foreach (var pair in expected)
        {
            _lines.Clear();
            var tracker = NewTracker();
            var session = tracker.Open(Ip);
            tracker.Update(session, Guid, "Pilot");
            _now = _now.AddSeconds(7);
            tracker.Close(session, Guid, "Pilot", pair.Key);

            Assert.AreEqual($"DISCONNECT, {Guid}, Pilot, {Ip}, 7, {pair.Value}", _lines.Last());
        }
    }

    [TestMethod]
    public void TheReasonIsTheLastFieldSoOldReadersStillSplitTheFirstFiveTheSame()
    {
        var tracker = NewTracker();
        var session = tracker.Open(Ip);
        tracker.Update(session, Guid, "Two, Words");
        tracker.Close(session, Guid, "Two, Words", ConnectionCloseReason.Kicked);

        // the name keeps its quotes, and the reason comes after the seconds
        Assert.AreEqual($"DISCONNECT, {Guid}, \"Two, Words\", {Ip}, 0, expulsado", _lines.Last());
    }

    [TestMethod]
    public void EventLine()
    {
        NewTracker().Event("CONNECTION LOGGING ENABLED");

        Assert.AreEqual("EVENT, CONNECTION LOGGING ENABLED", _lines[0]);
    }

    [TestMethod]
    public void ConcurrentUpdatesAndCloseWriteExactlyOneConnectAndOneDisconnect()
    {
        for (var round = 0; round < 200; round++)
        {
            _lines.Clear();
            var tracker = NewTracker();
            var session = tracker.Open(Ip);

            var tasks = Enumerable.Range(0, 4).Select(i => Task.Run(() =>
            {
                for (var n = 0; n < 20; n++) tracker.Update(session, Guid, "Pilot");
            })).Append(Task.Run(() => tracker.Close(session, Guid, "Pilot", ConnectionCloseReason.ClientClosed))).ToArray();
            Task.WaitAll(tasks);

            Assert.AreEqual(1, _lines.Count(l => l.StartsWith("CONNECT")), $"round {round}");
            Assert.AreEqual(1, _lines.Count(l => l.StartsWith("DISCONNECT")), $"round {round}");
            Assert.IsTrue(_lines.FindIndex(l => l.StartsWith("CONNECT")) <
                          _lines.FindIndex(l => l.StartsWith("DISCONNECT")), $"round {round}");
        }
    }

    private void Visit(ConnectionLogTracker tracker, string ip, int number)
    {
        var session = tracker.Open(ip);
        tracker.Update(session, Guid, "Pilot " + number);
        tracker.Close(session, Guid, "Pilot " + number, ConnectionCloseReason.ClientClosed);
    }

    private int Count(string start) => _lines.Count(l => l.StartsWith(start));

    [TestMethod]
    public void AWholeGroupComingBackAtOnceFromOneAddressIsAllLogged()
    {
        var tracker = NewTracker();
        for (var i = 0; i < 60; i++) Visit(tracker, Ip, i);

        Assert.AreEqual(60, Count("CONNECT"));
        Assert.AreEqual(60, Count("DISCONNECT"));
        Assert.AreEqual(0, Count("EVENT"));
    }

    [TestMethod]
    public void ConnectingAndLeavingOverAndOverStopsBeingLoggedForThatAddressOnly()
    {
        var tracker = NewTracker();
        for (var i = 0; i < 5000; i++) Visit(tracker, Ip, i);

        Assert.AreEqual(ConnectionLogTracker.LinesAtOnce, Count("CONNECT"));
        Assert.AreEqual(Count("CONNECT"), Count("DISCONNECT"), "every CONNECT has its DISCONNECT");
        Assert.AreEqual(1, Count("EVENT"));

        Visit(tracker, "198.51.100.9", 0);
        Assert.AreEqual(ConnectionLogTracker.LinesAtOnce + 1, Count("CONNECT"));

        _now = _now.AddSeconds(10 / ConnectionLogTracker.LinesPerSecond);
        for (var i = 0; i < 50; i++) Visit(tracker, Ip, i);
        Assert.AreEqual(ConnectionLogTracker.LinesAtOnce + 11, Count("CONNECT"));
    }

    [TestMethod]
    public void ChangingNameOverAndOverIsLimitedAndTheLogCatchesUp()
    {
        var tracker = NewTracker();
        var session = tracker.Open(Ip);
        for (var i = 0; i < 5000; i++) tracker.Update(session, Guid, "Name " + i);

        Assert.AreEqual(1, Count("CONNECT"));
        Assert.AreEqual(ConnectionLogTracker.LinesAtOnce - 1, Count("RENAME"));
        var lastLogged = "Name " + (ConnectionLogTracker.LinesAtOnce - 1);

        _now = _now.AddMinutes(1);
        tracker.Update(session, Guid, "Name 4999");
        Assert.AreEqual($"RENAME, {Guid}, Name 4999, {Ip}, {lastLogged}", _lines.Last());

        tracker.Close(session, Guid, "Name 4999", ConnectionCloseReason.ClientClosed);
        Assert.AreEqual($"DISCONNECT, {Guid}, Name 4999, {Ip}, 60, cierre", _lines.Last());
    }
}
