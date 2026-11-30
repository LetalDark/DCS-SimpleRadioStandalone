using System.Net;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Server;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Tests.Network;

[TestClass]
public class BannedIpListTests
{
    private static readonly IPAddress A = IPAddress.Parse("192.0.2.10");
    private static readonly IPAddress B = IPAddress.Parse("198.51.100.7");

    [TestMethod]
    public void AddThenContains()
    {
        var list = new BannedIpList();

        Assert.IsFalse(list.Contains(A));
        Assert.IsTrue(list.Add(A));
        Assert.IsFalse(list.Add(A));
        Assert.IsTrue(list.Contains(A));
        Assert.IsFalse(list.Contains(B));
    }

    [TestMethod]
    public void RemoveOnlyWhenPresent()
    {
        var list = new BannedIpList();
        list.Add(A);

        Assert.IsFalse(list.Remove(B));
        Assert.IsTrue(list.Remove(A));
        Assert.IsFalse(list.Remove(A));
        Assert.IsFalse(list.Contains(A));
    }

    [TestMethod]
    public void ReplaceSwapsTheWholeSet()
    {
        var list = new BannedIpList();
        list.Add(A);

        list.Replace(new[] { B });

        Assert.IsFalse(list.Contains(A));
        Assert.IsTrue(list.Contains(B));
        Assert.AreEqual(1, list.Snapshot().Count);
    }

    [TestMethod]
    public void SnapshotIsNotAffectedByLaterChanges()
    {
        var list = new BannedIpList();
        list.Add(A);

        var snapshot = list.Snapshot();
        list.Add(B);
        list.Remove(A);

        Assert.AreEqual(1, snapshot.Count);
        Assert.AreEqual(A, snapshot[0]);
    }

    [TestMethod]
    public void IPv6IsSupported()
    {
        var list = new BannedIpList();
        var v6 = IPAddress.Parse("2001:db8::1");

        list.Add(v6);

        Assert.IsTrue(list.Contains(IPAddress.Parse("2001:DB8:0:0:0:0:0:1")));
        Assert.IsFalse(list.Contains(null));
    }
}
