namespace DynamicIsland.Services;

/// <summary>At most <c>burst</c> at once and <c>perSecond</c> after that: a paired phone or a hook gone wild can't
/// bury the island in work.</summary>
public sealed class TokenBucket(double perSecond, double burst)
{
    double _tokens = burst;
    DateTime _last = DateTime.MinValue;

    public bool Take(DateTime now)
    {
        if (_last != DateTime.MinValue) _tokens = Math.Min(burst, _tokens + (now - _last).TotalSeconds * perSecond);
        _last = now;
        if (_tokens < 1) return false;
        _tokens--;
        return true;
    }
}
