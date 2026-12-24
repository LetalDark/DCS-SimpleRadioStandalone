using System;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Server;

/// <summary>
///     How many messages a connection may still send: it starts with <see cref="BurstSeconds" /> seconds' worth and
///     gets the rate back every second, up to that. Not thread safe: a connection is read by one thread at a time.
/// </summary>
internal sealed class MessageBudget
{
    internal const int BurstSeconds = 10;

    private long? _atMs;
    private double _left;

    /// <summary>Takes one message; false when there is none left.</summary>
    public bool TryTake(long nowMs, int perSecond)
    {
        double most = (long)perSecond * BurstSeconds;
        _left = _atMs.HasValue ? Math.Min(most, _left + Math.Max(0, nowMs - _atMs.Value) / 1000.0 * perSecond) : most;
        _atMs = nowMs;

        if (_left < 1) return false;

        _left--;
        return true;
    }
}
