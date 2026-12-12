namespace CpuPowerTempOverlay.Core;

public sealed class SensorHistoryBuffer
{
    private readonly List<SensorHistoryPoint> _points = [];
    private readonly TimeSpan _retention;

    public SensorHistoryBuffer(TimeSpan retention)
    {
        if (retention <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(retention));
        }

        _retention = retention;
    }

    public IReadOnlyList<SensorHistoryPoint> Add(SensorHistoryPoint point)
    {
        if (_points.Count > 0 && point.Timestamp < _points[^1].Timestamp)
        {
            point = point with { Timestamp = _points[^1].Timestamp };
        }

        _points.Add(point);
        Prune(point.Timestamp);
        return _points.ToArray();
    }

    public IReadOnlyList<SensorHistoryPoint> Snapshot(DateTimeOffset now)
    {
        Prune(now);
        return _points.ToArray();
    }

    private void Prune(DateTimeOffset now)
    {
        var cutoff = now - _retention;
        var expiredCount = 0;
        while (expiredCount < _points.Count && _points[expiredCount].Timestamp < cutoff)
        {
            expiredCount++;
        }

        if (expiredCount > 0)
        {
            _points.RemoveRange(0, expiredCount);
        }
    }
}
