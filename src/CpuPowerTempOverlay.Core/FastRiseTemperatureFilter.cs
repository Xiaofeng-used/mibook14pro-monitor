namespace CpuPowerTempOverlay.Core;

public sealed class FastRiseTemperatureFilter
{
    private const double CoolingFactorPerSecond = 0.2;

    private double? _displayedTemperature;

    public double? Update(double? measuredTemperature, TimeSpan elapsed)
    {
        if (!measuredTemperature.HasValue
            || !double.IsFinite(measuredTemperature.Value)
            || measuredTemperature.Value <= 0)
        {
            _displayedTemperature = null;
            return null;
        }

        if (!_displayedTemperature.HasValue
            || measuredTemperature.Value >= _displayedTemperature.Value)
        {
            _displayedTemperature = measuredTemperature.Value;
            return _displayedTemperature;
        }

        var elapsedSeconds = Math.Max(0, elapsed.TotalSeconds);
        var coolingFactor = 1 - Math.Pow(1 - CoolingFactorPerSecond, elapsedSeconds);
        _displayedTemperature += (measuredTemperature.Value - _displayedTemperature.Value) * coolingFactor;
        return _displayedTemperature;
    }
}
