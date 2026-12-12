namespace CpuPowerTempOverlay.Core;

public sealed record SensorHistoryPoint(
    DateTimeOffset Timestamp,
    double? MaxCoreTemperatureCelsius,
    double? CpuPackagePowerWatts);
