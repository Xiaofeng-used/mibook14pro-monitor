namespace CpuPowerTempOverlay.Core;

public sealed record SensorReading(string Name, SensorMetric Metric, double Value);

