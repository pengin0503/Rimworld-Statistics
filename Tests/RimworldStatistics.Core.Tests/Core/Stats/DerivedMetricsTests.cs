namespace RimworldStatistics.Core.Tests;

/// <summary>
/// Hand-computed expectations for the derived-metrics foundation. The numeric-verification convention is used throughout:
/// only finite results are accepted and fractional expectations are compared at nine decimal places.
/// </summary>
public sealed class DerivedMetricsTests
{
    private const int DayTicks = StatFormat.TicksPerDay;

    [Fact]
    public void Catalog_IsStableAndUsesOnlyAlreadyRecordedBasicInputs()
    {
        Assert.Equal(4, DerivedMetrics.Definitions.Count);
        Assert.Equal(
            ["derived.days_per_death", "derived.days_per_ending", "derived.deaths_per_raid", "derived.departures_per_day"],
            DerivedMetrics.Definitions.Select(d => d.Id).ToArray());

        foreach (var definition in DerivedMetrics.Definitions)
        {
            Assert.StartsWith(DerivedMetricIds.Prefix, definition.Id, StringComparison.Ordinal);
            Assert.True(BasicMetrics.Contains(definition.NumeratorKey));
            Assert.True(BasicMetrics.Contains(definition.DenominatorKey));
            Assert.NotEqual(definition.NumeratorKey, definition.DenominatorKey);
            Assert.False(string.IsNullOrWhiteSpace(definition.Description));
            Assert.Same(definition, DerivedMetrics.Find(definition.Id));
            Assert.True(DerivedMetrics.Contains(definition.Id));
        }

        Assert.Null(DerivedMetrics.Find(null));
        Assert.Null(DerivedMetrics.Find(""));
        Assert.Null(DerivedMetrics.Find("DERIVED.DAYS_PER_DEATH"));
        Assert.False(DerivedMetrics.Contains("derived.not_a_metric"));
    }

    [Fact]
    public void Divide_ZeroNumeratorIsAComputedZeroAndKeepsBothInputs()
    {
        var result = DerivedMetrics.Divide(0d, 4d);

        Assert.True(result.IsDefined);
        Assert.Equal(0d, result.Value);
        Assert.Equal(0d, result.ValueOrNull);
        Assert.Equal(DerivedUndefinedReason.None, result.UndefinedReason);
        Assert.Equal(0d, result.Numerator);
        Assert.Equal(4d, result.Denominator);
    }

    [Fact]
    public void Divide_ZeroMissingAndNegativeDenominatorsAreExplicitlyUndefined()
    {
        var zero = DerivedMetrics.Divide(3d, 0d);
        var missing = DerivedMetrics.Divide(3d, null);
        var negative = DerivedMetrics.Divide(3d, -2d);
        var missingNumerator = DerivedMetrics.Divide(null, 2d);
        var negativeNumerator = DerivedMetrics.Divide(-1d, 2d);

        Assert.Equal(DerivedUndefinedReason.ZeroDenominator, zero.UndefinedReason);
        Assert.Equal(DerivedUndefinedReason.MissingDenominator, missing.UndefinedReason);
        Assert.Equal(DerivedUndefinedReason.NegativeDenominator, negative.UndefinedReason);
        Assert.Equal(DerivedUndefinedReason.MissingNumerator, missingNumerator.UndefinedReason);
        Assert.Equal(DerivedUndefinedReason.NegativeNumerator, negativeNumerator.UndefinedReason);

        foreach (var result in new[] { zero, missing, negative, missingNumerator, negativeNumerator })
        {
            Assert.False(result.IsDefined);
            Assert.Null(result.ValueOrNull);
            Assert.Equal(0d, result.Value);
            Assert.Null(result.Numerator);
            Assert.Null(result.Denominator);
            Assert.False(double.IsNaN(result.Value) || double.IsInfinity(result.Value));
        }
    }

    [Fact]
    public void Divide_NonFiniteInputsAndOverflowNeverLeak()
    {
        var nanInput = DerivedMetrics.Divide(double.NaN, 2d);
        var infiniteDenominator = DerivedMetrics.Divide(2d, double.PositiveInfinity);
        var infiniteNumerator = DerivedMetrics.Divide(double.PositiveInfinity, 2d);
        var overflowingQuotient = DerivedMetrics.Divide(double.MaxValue, double.Epsilon);

        Assert.Equal(DerivedUndefinedReason.InvalidValue, nanInput.UndefinedReason);
        Assert.Equal(DerivedUndefinedReason.InvalidValue, infiniteDenominator.UndefinedReason);
        Assert.Equal(DerivedUndefinedReason.InvalidValue, infiniteNumerator.UndefinedReason);
        Assert.Equal(DerivedUndefinedReason.InvalidValue, overflowingQuotient.UndefinedReason);
        Assert.Equal(DerivedMetricResult.Undefined(DerivedUndefinedReason.InvalidValue), overflowingQuotient);
        Assert.Equal(DerivedUndefinedReason.InvalidValue, DerivedMetricResult.Undefined(DerivedUndefinedReason.None).UndefinedReason);
    }

    [Fact]
    public void Result_ConvertsToNumericValueWithoutTurningUndefinedIntoZero()
    {
        var defined = DerivedMetrics.Divide(1d, 8d).ToNumericValue();
        var undefined = DerivedMetrics.Divide(1d, 0d).ToNumericValue();

        Assert.Equal(0.125d, defined.Number);
        Assert.Equal(1d, defined.Numerator);
        Assert.Equal(8d, defined.Denominator);
        Assert.Equal(MetricCoverage.SnapshotOnly, defined.Coverage);
        Assert.True(defined.Known);

        Assert.Null(undefined.Number);
        Assert.Null(undefined.Numerator);
        Assert.Null(undefined.Denominator);
        Assert.Equal(MetricCoverage.Unknown, undefined.Coverage);
        Assert.False(undefined.Known);
    }

    [Fact]
    public void ColonyMetrics_MatchHandComputedQuotients()
    {
        // 5 days (300000 ticks), 2 deaths, 8 raids, 10 departures, 4 endings.
        var colony = Colony(ticks: 5 * DayTicks, killed: 2, raids: 8, departed: 10, endings: 4);

        var daysPerDeath = DerivedMetrics.Compute(DerivedMetricIds.DaysPerDeath, colony);
        var daysPerEnding = DerivedMetrics.Compute(DerivedMetricIds.DaysPerEnding, colony);
        var deathsPerRaid = DerivedMetrics.Compute(DerivedMetricIds.DeathsPerRaid, colony);
        var departuresPerDay = DerivedMetrics.Compute(DerivedMetricIds.DeparturesPerDay, colony);

        Assert.Equal(2.5d, Math.Round(daysPerDeath.Value, 9));                    // 5 / 2
        Assert.Equal(1.25d, Math.Round(daysPerEnding.Value, 9));                  // 5 / 4
        Assert.Equal(0.25d, Math.Round(deathsPerRaid.Value, 9));                  // 2 / 8
        Assert.Equal(2d, Math.Round(departuresPerDay.Value, 9));                  // 10 / 5
        Assert.Equal((5d, 2d), (daysPerDeath.Numerator, daysPerDeath.Denominator));
        Assert.Equal((5d, 4d), (daysPerEnding.Numerator, daysPerEnding.Denominator));
        Assert.Equal((2d, 8d), (deathsPerRaid.Numerator, deathsPerRaid.Denominator));
        Assert.Equal((10d, 5d), (departuresPerDay.Numerator, departuresPerDay.Denominator));
        Assert.All([daysPerDeath, daysPerEnding, deathsPerRaid, departuresPerDay],
            r => Assert.Equal(DerivedUndefinedReason.None, r.UndefinedReason));
    }

    [Fact]
    public void ColonyMetrics_FractionalResultsFollowTheNineDecimalConvention()
    {
        // 7 days, 3 deaths, 6 raids, 1 departure, 2 endings.
        var colony = Colony(ticks: 7 * DayTicks, killed: 3, raids: 6, departed: 1, endings: 2);

        Assert.Equal(2.333333333d, Math.Round(DerivedMetrics.Compute(DerivedMetricIds.DaysPerDeath, colony).Value, 9));
        Assert.Equal(3.5d, Math.Round(DerivedMetrics.Compute(DerivedMetricIds.DaysPerEnding, colony).Value, 9));
        Assert.Equal(0.5d, Math.Round(DerivedMetrics.Compute(DerivedMetricIds.DeathsPerRaid, colony).Value, 9));
        Assert.Equal(0.142857143d, Math.Round(DerivedMetrics.Compute(DerivedMetricIds.DeparturesPerDay, colony).Value, 9));
    }

    [Fact]
    public void ColonyMetrics_ZeroDenominatorsAreUndefinedPerMetric()
    {
        var empty = Colony(ticks: 0, killed: 0, raids: 0, departed: 0, endings: 0);

        Assert.Equal(DerivedUndefinedReason.ZeroDenominator, DerivedMetrics.Compute(DerivedMetricIds.DaysPerDeath, empty).UndefinedReason);
        Assert.Equal(DerivedUndefinedReason.ZeroDenominator, DerivedMetrics.Compute(DerivedMetricIds.DaysPerEnding, empty).UndefinedReason);
        Assert.Equal(DerivedUndefinedReason.ZeroDenominator, DerivedMetrics.Compute(DerivedMetricIds.DeathsPerRaid, empty).UndefinedReason);
        Assert.Equal(DerivedUndefinedReason.ZeroDenominator, DerivedMetrics.Compute(DerivedMetricIds.DeparturesPerDay, empty).UndefinedReason);
    }

    [Fact]
    public void ColonyMetrics_MissingRecordedInputsAreUndefinedPerMetric()
    {
        // No save or live point: days, deaths, raids and departures were never recorded; only endings are countable.
        var endingOnly = Colony(endings: 2, observed: false);

        Assert.Equal(DerivedUndefinedReason.MissingNumerator, DerivedMetrics.Compute(DerivedMetricIds.DaysPerDeath, endingOnly).UndefinedReason);
        Assert.Equal(DerivedUndefinedReason.MissingNumerator, DerivedMetrics.Compute(DerivedMetricIds.DaysPerEnding, endingOnly).UndefinedReason);
        Assert.Equal(DerivedUndefinedReason.MissingNumerator, DerivedMetrics.Compute(DerivedMetricIds.DeathsPerRaid, endingOnly).UndefinedReason);
        Assert.Equal(DerivedUndefinedReason.MissingNumerator, DerivedMetrics.Compute(DerivedMetricIds.DeparturesPerDay, endingOnly).UndefinedReason);

        // A live ending makes departures known even without an observed point, but days are still missing.
        var liveDepartures = Colony(departed: 9, endings: 1, observed: false,
            countedEndings: [new EndingEvent { Source = EndingSource.Live, Type = EndingType.Other, Ordinal = 0 }]);
        Assert.Equal(DerivedUndefinedReason.MissingDenominator,
            DerivedMetrics.Compute(DerivedMetricIds.DeparturesPerDay, liveDepartures).UndefinedReason);
    }

    [Fact]
    public void ColonyMetrics_ZeroNumeratorsWithKnownDenominatorsAreDefinedZero()
    {
        var colony = Colony(ticks: 6 * DayTicks, killed: 0, raids: 4, departed: 0, endings: 0);

        var deathsPerRaid = DerivedMetrics.Compute(DerivedMetricIds.DeathsPerRaid, colony);
        var departuresPerDay = DerivedMetrics.Compute(DerivedMetricIds.DeparturesPerDay, colony);

        Assert.True(deathsPerRaid.IsDefined);
        Assert.Equal(0d, deathsPerRaid.Value);
        Assert.True(departuresPerDay.IsDefined);
        Assert.Equal(0d, departuresPerDay.Value);
    }

    [Fact]
    public void OverallMetrics_UseQuotientsOfTotalsNotAveragesOfPerColonyRatios()
    {
        // A: 5 days / 1 death / 3 raids / 6 departures / 1 ending.
        // B: 10 days / 3 deaths / 7 raids / 4 departures / 3 endings.
        var a = Colony(key: "a", ticks: 5 * DayTicks, killed: 1, raids: 3, departed: 6, endings: 1);
        var b = Colony(key: "b", ticks: 10 * DayTicks, killed: 3, raids: 7, departed: 4, endings: 3);
        var stats = Overall(a, b);

        var daysPerDeath = DerivedMetrics.Compute(DerivedMetricIds.DaysPerDeath, stats);
        var daysPerEnding = DerivedMetrics.Compute(DerivedMetricIds.DaysPerEnding, stats);
        var deathsPerRaid = DerivedMetrics.Compute(DerivedMetricIds.DeathsPerRaid, stats);
        var departuresPerDay = DerivedMetrics.Compute(DerivedMetricIds.DeparturesPerDay, stats);

        Assert.Equal(3.75d, Math.Round(daysPerDeath.Value, 9));                   // (5 + 10) / (1 + 3)
        Assert.Equal(3.75d, Math.Round(daysPerEnding.Value, 9));                  // 15 / 4
        Assert.Equal(0.4d, Math.Round(deathsPerRaid.Value, 9));                   // 4 / 10
        Assert.Equal(0.666666667d, Math.Round(departuresPerDay.Value, 9));        // 10 / 15
        Assert.Equal((15d, 4d), (daysPerDeath.Numerator, daysPerDeath.Denominator));
        Assert.Equal((4d, 10d), (deathsPerRaid.Numerator, deathsPerRaid.Denominator));
        Assert.NotEqual((5d / 1d + 10d / 3d) / 2d, daysPerDeath.Value);
    }

    [Fact]
    public void OverallMetrics_EmptyOrZeroTotalsAreUndefined()
    {
        var empty = Overall();
        Assert.Equal(DerivedUndefinedReason.MissingNumerator,
            DerivedMetrics.Compute(DerivedMetricIds.DaysPerDeath, empty).UndefinedReason);
        Assert.Equal(DerivedUndefinedReason.MissingNumerator,
            DerivedMetrics.Compute(DerivedMetricIds.DeparturesPerDay, empty).UndefinedReason);

        var zero = Overall(Colony(ticks: 0, killed: 0, raids: 0, departed: 0, endings: 0));
        Assert.Equal(DerivedUndefinedReason.ZeroDenominator, DerivedMetrics.Compute(DerivedMetricIds.DaysPerDeath, zero).UndefinedReason);
        Assert.Equal(DerivedUndefinedReason.ZeroDenominator, DerivedMetrics.Compute(DerivedMetricIds.DeathsPerRaid, zero).UndefinedReason);
        Assert.Equal(DerivedUndefinedReason.ZeroDenominator, DerivedMetrics.Compute(DerivedMetricIds.DeparturesPerDay, zero).UndefinedReason);

        var noEndings = Overall(Colony(ticks: 10 * DayTicks, killed: 2, raids: 4, departed: 1, endings: 0));
        Assert.Equal(DerivedUndefinedReason.ZeroDenominator,
            DerivedMetrics.Compute(DerivedMetricIds.DaysPerEnding, noEndings).UndefinedReason);
    }

    [Fact]
    public void UnknownId_IsUndefinedAndReaderBasedComputeUsesTheDeclaredKeys()
    {
        var colony = Colony(ticks: 8 * DayTicks, killed: 2, raids: 4, departed: 12, endings: 2);

        Assert.Equal(DerivedUndefinedReason.UnknownMetric, DerivedMetrics.Compute("derived.missing", colony).UndefinedReason);
        Assert.Equal(DerivedUndefinedReason.UnknownMetric, DerivedMetrics.Compute("derived.missing", Overall(colony)).UndefinedReason);

        var definition = DerivedMetrics.Find(DerivedMetricIds.DeparturesPerDay)!;
        Assert.Equal(BasicMetrics.Departed, definition.NumeratorKey);
        Assert.Equal(BasicMetrics.Days, definition.DenominatorKey);
        var result = DerivedMetrics.Compute(definition,
            key => key == BasicMetrics.Departed ? 12d : key == BasicMetrics.Days ? 8d : null);
        Assert.Equal(1.5d, Math.Round(result.Value, 9));                          // 12 / 8
        Assert.Equal(DerivedMetricResult.Undefined(DerivedUndefinedReason.MissingNumerator),
            DerivedMetrics.Compute(definition, _ => null));
    }

    private static ColonyStats Colony(string key = "c", int ticks = 0, int killed = 0, int raids = 0,
        int departed = 0, int endings = 0, bool observed = true, IReadOnlyList<EndingEvent>? countedEndings = null)
    {
        var counts = new Dictionary<EndingType, int>();
        if (endings > 0)
            counts[EndingType.Other] = endings;
        return new ColonyStats
        {
            Key = key,
            HasObservedPoint = observed,
            MaxTicks = ticks,
            Killed = killed,
            Raids = raids,
            Departed = departed,
            EndingCounts = counts,
            CountedEndings = countedEndings ?? Array.Empty<EndingEvent>(),
            GameVersions = Array.Empty<string>(),
        };
    }

    private static StatsResult Overall(params ColonyStats[] colonies)
    {
        var endingsByType = new Dictionary<EndingType, int>();
        foreach (var colony in colonies)
            foreach (var (type, count) in colony.EndingCounts)
                endingsByType[type] = endingsByType.GetValueOrDefault(type) + count;
        return new StatsResult
        {
            ColonyCount = colonies.Length,
            TotalTicks = colonies.Sum(c => (long)c.MaxTicks),
            TotalDeparted = colonies.Sum(c => c.Departed),
            TotalEndings = colonies.Sum(c => c.EndingCounts.Values.Sum()),
            Raids = colonies.Sum(c => (long)c.Raids),
            Killed = colonies.Sum(c => c.Killed),
            EndingsByType = endingsByType,
            Colonies = colonies,
        };
    }
}
