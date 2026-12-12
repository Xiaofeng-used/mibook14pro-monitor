using System.Text.RegularExpressions;

namespace CpuPowerTempOverlay.Core;

public static partial class SensorAggregator
{
    public static SensorSnapshot Aggregate(IEnumerable<SensorReading> readings)
    {
        ArgumentNullException.ThrowIfNull(readings);

        var validReadings = readings
            .Where(reading => double.IsFinite(reading.Value) && reading.Value > 0)
            .ToArray();

        return new SensorSnapshot(
            SelectValue(validReadings, SensorMetric.Temperature, TemperaturePriority),
            SelectValue(validReadings, SensorMetric.Power, PowerPriority));
    }

    private static double? SelectValue(
        IEnumerable<SensorReading> readings,
        SensorMetric metric,
        Func<string, int?> prioritySelector)
    {
        var candidates = readings
            .Where(reading => reading.Metric == metric)
            .Select(reading => new { reading.Value, Priority = prioritySelector(reading.Name) })
            .Where(candidate => candidate.Priority.HasValue)
            .ToArray();

        if (candidates.Length == 0)
        {
            return null;
        }

        var bestPriority = candidates.Min(candidate => candidate.Priority!.Value);
        return candidates
            .Where(candidate => candidate.Priority == bestPriority)
            .Max(candidate => candidate.Value);
    }

    private static int? TemperaturePriority(string name)
    {
        if (name.Contains("Distance", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (name.Contains("Core Max", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        if (IndividualCoreName().IsMatch(name))
        {
            return 1;
        }

        if (name.Contains("Core", StringComparison.OrdinalIgnoreCase)
            && !name.Contains("Average", StringComparison.OrdinalIgnoreCase))
        {
            return 2;
        }

        if (name.Contains("Package", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Tctl", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Tdie", StringComparison.OrdinalIgnoreCase))
        {
            return 3;
        }

        return 4;
    }

    private static int? PowerPriority(string name)
    {
        if (name.Equals("CPU Package", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        if (name.Contains("Package", StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        if (name.Contains("PPT", StringComparison.OrdinalIgnoreCase))
        {
            return 2;
        }

        if (name.Contains("Core", StringComparison.OrdinalIgnoreCase))
        {
            return 3;
        }

        return 4;
    }

    [GeneratedRegex(@"(?:CPU\s+)?Core\s+#?\d+\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IndividualCoreName();
}
