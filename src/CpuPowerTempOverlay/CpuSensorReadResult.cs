using CpuPowerTempOverlay.Core;

namespace CpuPowerTempOverlay;

internal sealed record CpuSensorReadResult(
    SensorSnapshot Snapshot,
    PawnIoDriverState DriverState,
    FanSensorSnapshot Fans);
