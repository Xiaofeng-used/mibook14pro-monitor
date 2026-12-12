using CpuPowerTempOverlay.Core;

var tests = new (string Name, Action Run)[]
{
    ("core max sensor wins over package temperature", CoreMaxWinsOverPackage),
    ("highest individual core temperature is selected", HighestIndividualCoreIsSelected),
    ("invalid and distance readings are ignored", InvalidAndDistanceReadingsAreIgnored),
    ("CPU package power wins over other power readings", PackagePowerWins),
    ("PPT power is used as a fallback", PptPowerIsFallback),
    ("zero-valued CPU sensors are treated as unavailable", ZeroValuesAreUnavailable),
    ("temperature rise is displayed immediately", TemperatureRiseIsImmediate),
    ("temperature drop is smoothed", TemperatureDropIsSmoothed),
    ("temperature smoothing is independent of refresh interval", TemperatureSmoothingUsesElapsedTime),
    ("missing temperature resets smoothing", MissingTemperatureResetsSmoothing),
    ("history keeps no more than five minutes", HistoryKeepsFiveMinutes),
    ("history keeps points exactly on the cutoff", HistoryKeepsCutoffPoint),
};

var failures = 0;
foreach (var test in tests)
{
    try
    {
        test.Run();
        Console.WriteLine($"PASS: {test.Name}");
    }
    catch (Exception exception)
    {
        failures++;
        Console.Error.WriteLine($"FAIL: {test.Name}: {exception.Message}");
    }
}

return failures == 0 ? 0 : 1;

static void CoreMaxWinsOverPackage()
{
    var snapshot = Aggregate(
        ("CPU Core Max", SensorMetric.Temperature, 78.5),
        ("CPU Package", SensorMetric.Temperature, 91.0));

    Equal(78.5, snapshot.MaxCoreTemperatureCelsius);
}

static void HighestIndividualCoreIsSelected()
{
    var snapshot = Aggregate(
        ("CPU Core #1", SensorMetric.Temperature, 62.0),
        ("CPU Core #2", SensorMetric.Temperature, 73.25),
        ("CPU Core #3", SensorMetric.Temperature, 68.0),
        ("CPU Package", SensorMetric.Temperature, 80.0));

    Equal(73.25, snapshot.MaxCoreTemperatureCelsius);
}

static void InvalidAndDistanceReadingsAreIgnored()
{
    var snapshot = Aggregate(
        ("CPU Core #1 Distance to TjMax", SensorMetric.Temperature, 30.0),
        ("CPU Core #2", SensorMetric.Temperature, double.NaN),
        ("CPU Package", SensorMetric.Temperature, 76.0));

    Equal(76.0, snapshot.MaxCoreTemperatureCelsius);
}

static void PackagePowerWins()
{
    var snapshot = Aggregate(
        ("CPU Package", SensorMetric.Power, 88.4),
        ("CPU PPT", SensorMetric.Power, 120.0),
        ("CPU Cores", SensorMetric.Power, 70.0));

    Equal(88.4, snapshot.CpuPackagePowerWatts);
}

static void PptPowerIsFallback()
{
    var snapshot = Aggregate(
        ("CPU PPT", SensorMetric.Power, 105.75),
        ("CPU Cores", SensorMetric.Power, 64.0));

    Equal(105.75, snapshot.CpuPackagePowerWatts);
}

static void ZeroValuesAreUnavailable()
{
    var snapshot = Aggregate(
        ("CPU Core Max", SensorMetric.Temperature, 0.0),
        ("CPU Package", SensorMetric.Power, 0.0));

    Null(snapshot.MaxCoreTemperatureCelsius);
    Null(snapshot.CpuPackagePowerWatts);
}

static void TemperatureRiseIsImmediate()
{
    var filter = new FastRiseTemperatureFilter();

    Equal(60.0, filter.Update(60.0, TimeSpan.FromSeconds(1)));
    Equal(82.0, filter.Update(82.0, TimeSpan.FromSeconds(1)));
}

static void TemperatureDropIsSmoothed()
{
    var filter = new FastRiseTemperatureFilter();

    Equal(80.0, filter.Update(80.0, TimeSpan.FromSeconds(1)));
    Equal(76.0, filter.Update(60.0, TimeSpan.FromSeconds(1)));
}

static void TemperatureSmoothingUsesElapsedTime()
{
    var oneSecondSteps = new FastRiseTemperatureFilter();
    var twoSecondStep = new FastRiseTemperatureFilter();
    oneSecondSteps.Update(80.0, TimeSpan.FromSeconds(1));
    twoSecondStep.Update(80.0, TimeSpan.FromSeconds(1));

    oneSecondSteps.Update(60.0, TimeSpan.FromSeconds(1));
    var afterTwoOneSecondSteps = oneSecondSteps.Update(60.0, TimeSpan.FromSeconds(1));
    var afterOneTwoSecondStep = twoSecondStep.Update(60.0, TimeSpan.FromSeconds(2));

    Equal(afterTwoOneSecondSteps!.Value, afterOneTwoSecondStep);
}

static void MissingTemperatureResetsSmoothing()
{
    var filter = new FastRiseTemperatureFilter();
    filter.Update(80.0, TimeSpan.FromSeconds(1));

    Null(filter.Update(null, TimeSpan.FromSeconds(1)));
    Equal(60.0, filter.Update(60.0, TimeSpan.FromSeconds(1)));
}

static void HistoryKeepsFiveMinutes()
{
    var history = new SensorHistoryBuffer(TimeSpan.FromMinutes(5));
    var start = new DateTimeOffset(2026, 8, 20, 8, 0, 0, TimeSpan.Zero);
    history.Add(new SensorHistoryPoint(start, 50.0, 20.0));
    history.Add(new SensorHistoryPoint(start.AddMinutes(4), 70.0, 60.0));

    var points = history.Add(new SensorHistoryPoint(start.AddMinutes(5).AddMilliseconds(1), 65.0, 45.0));

    EqualInt(2, points.Count);
    EqualTimestamp(start.AddMinutes(4), points[0].Timestamp);
}

static void HistoryKeepsCutoffPoint()
{
    var history = new SensorHistoryBuffer(TimeSpan.FromMinutes(5));
    var start = new DateTimeOffset(2026, 8, 20, 8, 0, 0, TimeSpan.Zero);
    history.Add(new SensorHistoryPoint(start, 50.0, 20.0));

    var points = history.Add(new SensorHistoryPoint(start.AddMinutes(5), 70.0, 60.0));

    EqualInt(2, points.Count);
}

static SensorSnapshot Aggregate(params (string Name, SensorMetric Metric, double Value)[] values)
{
    return SensorAggregator.Aggregate(
        values.Select(value => new SensorReading(value.Name, value.Metric, value.Value)));
}

static void Equal(double expected, double? actual)
{
    if (!actual.HasValue || Math.Abs(expected - actual.Value) > 0.001)
    {
        throw new InvalidOperationException($"Expected {expected}, got {actual?.ToString() ?? "null"}.");
    }
}

static void EqualInt(int expected, int actual)
{
    if (expected != actual)
    {
        throw new InvalidOperationException($"Expected {expected}, got {actual}.");
    }
}

static void EqualTimestamp(DateTimeOffset expected, DateTimeOffset actual)
{
    if (expected != actual)
    {
        throw new InvalidOperationException($"Expected {expected:O}, got {actual:O}.");
    }
}

static void Null(double? actual)
{
    if (actual.HasValue)
    {
        throw new InvalidOperationException($"Expected null, got {actual.Value}.");
    }
}
