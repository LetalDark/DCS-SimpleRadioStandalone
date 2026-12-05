using System;
using System.Collections.Generic;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Utils;

[TestClass]
public class ScRadioTopmostKeeperTests
{
    private bool _should = true;
    private int _asserts;
    private readonly List<(TimeSpan Delay, Action Action)> _pending = new();

    private ScRadioTopmostKeeper Create() =>
        new(() => _should, () => _asserts++, (delay, action) => _pending.Add((delay, action)));

    private void FireAll()
    {
        var due = _pending.ToArray();
        _pending.Clear();
        foreach (var p in due) p.Action();
    }

    [TestMethod]
    public void Foreground_change_asserts_now_and_schedules_two_repeats_within_a_second()
    {
        var keeper = Create();

        keeper.OnForegroundChanged();

        Assert.AreEqual(1, _asserts);
        Assert.AreEqual(2, _pending.Count);
        foreach (var p in _pending) Assert.IsTrue(p.Delay > TimeSpan.Zero && p.Delay <= TimeSpan.FromSeconds(1));

        FireAll();
        Assert.AreEqual(3, _asserts);
    }

    [TestMethod]
    public void Nothing_without_a_foreground_change()
    {
        Create();
        Assert.AreEqual(0, _asserts);
        Assert.AreEqual(0, _pending.Count);
    }

    [TestMethod]
    public void Not_always_on_top_or_not_visible_never_asserts()
    {
        var keeper = Create();
        _should = false;

        keeper.OnForegroundChanged();
        FireAll();

        Assert.AreEqual(0, _asserts);
    }

    [TestMethod]
    public void Turning_always_on_top_off_between_repeats_stops_the_repeats()
    {
        var keeper = Create();
        keeper.OnForegroundChanged();
        Assert.AreEqual(1, _asserts);

        _should = false;
        FireAll();

        Assert.AreEqual(1, _asserts);
    }

    [TestMethod]
    public void A_new_change_cancels_the_pending_repeats_of_the_previous_one()
    {
        var keeper = Create();
        keeper.OnForegroundChanged();
        var first = _pending.ToArray();
        _pending.Clear();

        keeper.OnForegroundChanged(); // 2 asserts so far
        foreach (var p in first) p.Action(); // las del primero ya no hacen nada
        Assert.AreEqual(2, _asserts);

        FireAll(); // las del segundo si
        Assert.AreEqual(4, _asserts);
    }

    [TestMethod]
    public void Stop_cancels_everything_pending()
    {
        var keeper = Create();
        keeper.OnForegroundChanged();
        keeper.Stop();

        FireAll();

        Assert.AreEqual(1, _asserts);
    }
}
