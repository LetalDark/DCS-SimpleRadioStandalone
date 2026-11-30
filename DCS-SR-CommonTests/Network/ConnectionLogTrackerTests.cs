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
        tracker.Close(session, Guid, "Pilot One");

        CollectionAssert.AreEqual(new[]
        {
            $"CONNECT, {Guid}, Pilot One, {Ip}",
            $"DISCONNECT, {Guid}, Pilot One, {Ip}, 125"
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
        tracker.Close(session, Guid, "Late Name");
        Assert.AreEqual($"DISCONNECT, {Guid}, Late Name, {Ip}, 60", _lines[1]);
    }

    [TestMethod]
    public void ClientThatLeavesWithoutANameGetsBothLinesWithAnEmptyName()
    {
        var tracker = NewTracker();
        var session = tracker.Open(Ip);

        tracker.Update(session, Guid, "---");
        _now = _now.AddSeconds(3);
        tracker.Close(session, Guid, "---");

        CollectionAssert.AreEqual(new[]
        {
            $"CONNECT, {Guid}, , {Ip}",
            $"DISCONNECT, {Guid}, , {Ip}, 3"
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
        tracker.Close(session, Guid, null);

        Assert.AreEqual($"DISCONNECT, {Guid}, Awacs 1, {Ip}, 0", _lines.Last());
    }

    [TestMethod]
    public void RenameIsLoggedOnlyWhenTheNameChanges()
    {
        var tracker = NewTracker();
        var session = tracker.Open(Ip);

        tracker.Update(session, Guid, "Old");
        tracker.Update(session, Guid, "New");
        tracker.Update(session, Guid, "New");
        tracker.Close(session, Guid, "New");

        CollectionAssert.AreEqual(new[]
        {
            $"CONNECT, {Guid}, Old, {Ip}",
            $"RENAME, {Guid}, New, {Ip}, Old",
            $"DISCONNECT, {Guid}, New, {Ip}, 0"
        }, _lines);
    }

    [TestMethod]
    public void SessionWithoutGuidIsNeverLogged()
    {
        var tracker = NewTracker();
        var session = tracker.Open(Ip);

        tracker.Update(session, null, "Nobody");
        tracker.Close(session, null, null);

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
        tracker.Close(session, Guid, "Pilot");

        Assert.AreEqual(2, _lines.Count);
        StringAssert.StartsWith(_lines[0], "CONNECT");
        StringAssert.StartsWith(_lines[1], "DISCONNECT");

        // A session that ends while the log is off writes nothing
        _enabled = false;
        var other = tracker.Open(Ip);
        tracker.Update(other, "OtherGuid", "Other");
        tracker.Close(other, "OtherGuid", "Other");
        Assert.AreEqual(2, _lines.Count);
    }

    [TestMethod]
    public void ClosingTwiceWritesOneDisconnect()
    {
        var tracker = NewTracker();
        var session = tracker.Open(Ip);

        tracker.Update(session, Guid, "Pilot");
        tracker.Close(session, Guid, "Pilot");
        tracker.Close(session, Guid, "Pilot");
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
            })).Append(Task.Run(() => tracker.Close(session, Guid, "Pilot"))).ToArray();
            Task.WaitAll(tasks);

            Assert.AreEqual(1, _lines.Count(l => l.StartsWith("CONNECT")), $"round {round}");
            Assert.AreEqual(1, _lines.Count(l => l.StartsWith("DISCONNECT")), $"round {round}");
            Assert.IsTrue(_lines.FindIndex(l => l.StartsWith("CONNECT")) <
                          _lines.FindIndex(l => l.StartsWith("DISCONNECT")), $"round {round}");
        }
    }
}
