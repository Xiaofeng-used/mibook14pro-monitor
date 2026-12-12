namespace CpuPowerTempOverlay.Core;

public sealed record SensorSnapshot(
    double? MaxCoreTemperatureCelsius,
    double? CpuPackagePowerWatts);
