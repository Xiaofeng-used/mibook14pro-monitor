namespace CpuPowerTempOverlay;

internal sealed record FanSensorSnapshot(
    int? LeftRpm,
    int? RightRpm,
    FanReadState State,
    string? Detail = null)
{
    public int? MaximumRpm => (LeftRpm, RightRpm) switch
    {
        (int left, int right) => Math.Max(left, right),
        (int left, null) => left,
        (null, int right) => right,
        _ => null,
    };

    public static FanSensorSnapshot DriverUnavailable { get; } =
        new(null, null, FanReadState.DriverUnavailable);
}

internal enum FanReadState
{
    Ready,
    UnsupportedMachine,
    DriverUnavailable,
    ModuleRejected,
    ReadFailed,
}
