using CpuPowerTempOverlay.Core;
using LibreHardwareMonitor.Hardware;

namespace CpuPowerTempOverlay;

internal sealed class LibreHardwareSensorReader : IDisposable
{
    private readonly Tm2424FanReader _fanReader = new();
    private readonly Computer _computer = new()
    {
        IsCpuEnabled = true,
    };
    private bool _isOpen;

    public CpuSensorReadResult ReadSnapshot()
    {
        var driverState = PawnIoDriverStatus.GetState();
        if (driverState != PawnIoDriverState.Ready)
        {
            return new CpuSensorReadResult(
                new SensorSnapshot(null, null),
                driverState,
                FanSensorSnapshot.DriverUnavailable);
        }

        EnsureOpen();

        var readings = new List<SensorReading>();
        foreach (var hardware in _computer.Hardware)
        {
            ReadHardware(hardware, readings);
        }

        return new CpuSensorReadResult(
            SensorAggregator.Aggregate(readings),
            driverState,
            _fanReader.Read());
    }

    public void Dispose()
    {
        _fanReader.Dispose();
        if (!_isOpen)
        {
            return;
        }

        _computer.Close();
        _isOpen = false;
    }

    private void EnsureOpen()
    {
        if (_isOpen)
        {
            return;
        }

        _computer.Open();
        _isOpen = true;
    }

    private static void ReadHardware(
        IHardware hardware,
        ICollection<SensorReading> readings)
    {
        hardware.Update();

        foreach (var sensor in hardware.Sensors)
        {
            if (!sensor.Value.HasValue)
            {
                continue;
            }

            var metric = sensor.SensorType switch
            {
                SensorType.Temperature => SensorMetric.Temperature,
                SensorType.Power => SensorMetric.Power,
                _ => (SensorMetric?)null,
            };

            if (metric.HasValue)
            {
                readings.Add(new SensorReading(sensor.Name, metric.Value, sensor.Value.Value));
            }
        }

        foreach (var subHardware in hardware.SubHardware)
        {
            ReadHardware(subHardware, readings);
        }
    }
}
