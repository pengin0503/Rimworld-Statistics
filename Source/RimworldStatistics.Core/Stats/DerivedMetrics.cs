namespace RimworldStatistics.Core;

/// <summary>
/// Why a derived quotient has no value. A missing input, a zero/negative denominator, or a non-finite arithmetic result
/// is always reported here instead of a NaN or an infinity reaching a caller.
/// </summary>
public enum DerivedUndefinedReason
{
    None = 0,
    UnknownMetric,
    MissingNumerator,
    MissingDenominator,
    ZeroDenominator,
    NegativeDenominator,
    NegativeNumerator,
    InvalidValue,
}

/// <summary>
/// The result of one derived metric: either a finite value together with the two inputs used, or an explicit undefined
/// result with its reason. <see cref="Value"/> is 0 and both inputs are null when undefined; use <see cref="IsDefined"/>
/// (or <see cref="ValueOrNull"/>) to tell a computed zero from an undefined result. Immutable, allocation-free to build.
/// </summary>
public readonly record struct DerivedMetricResult
{
    private DerivedMetricResult(bool isDefined, double value, double? numerator, double? denominator, DerivedUndefinedReason undefinedReason)
    {
        IsDefined = isDefined;
        Value = value;
        Numerator = numerator;
        Denominator = denominator;
        UndefinedReason = undefinedReason;
    }

    public bool IsDefined { get; }
    public double Value { get; }
    public double? Numerator { get; }
    public double? Denominator { get; }
    public DerivedUndefinedReason UndefinedReason { get; }

    /// <summary>The computed value, or null when undefined; never NaN or infinity.</summary>
    public double? ValueOrNull => IsDefined ? Value : null;

    public static DerivedMetricResult Defined(double value, double numerator, double denominator)
        => double.IsFinite(value) && double.IsFinite(numerator) && double.IsFinite(denominator)
            ? new DerivedMetricResult(true, value, numerator, denominator, DerivedUndefinedReason.None)
            : Undefined(DerivedUndefinedReason.InvalidValue);

    public static DerivedMetricResult Undefined(DerivedUndefinedReason reason)
        => new(false, 0d, null, null,
            reason == DerivedUndefinedReason.None ? DerivedUndefinedReason.InvalidValue : reason);

    /// <summary>
    /// The same result as a read-only numeric value. Derived inputs come from representative recorded aggregates, so a
    /// defined quotient is <see cref="MetricCoverage.SnapshotOnly"/>; an undefined one is <see cref="MetricCoverage.Unknown"/>
    /// and keeps no number, exactly like an unrecorded reading.
    /// </summary>
    public NumericValue ToNumericValue()
        => IsDefined
            ? new NumericValue
            {
                Number = Value, Numerator = Numerator, Denominator = Denominator,
                Coverage = MetricCoverage.SnapshotOnly,
            }
            : new NumericValue { Coverage = MetricCoverage.Unknown };
}

/// <summary>Stable, machine-readable ids of the derived metrics; a key is never reused for another definition.</summary>
public static class DerivedMetricIds
{
    public const string Prefix = "derived.";
    public const string DaysPerDeath = Prefix + "days_per_death";
    public const string DaysPerEnding = Prefix + "days_per_ending";
    public const string DeathsPerRaid = Prefix + "deaths_per_raid";
    public const string DeparturesPerDay = Prefix + "departures_per_day";
}

/// <summary>
/// One quotient computed on read. <see cref="NumeratorKey"/> and <see cref="DenominatorKey"/> are existing
/// <see cref="BasicMetrics"/> keys, so no new statistic is recorded and no saved definition changes.
/// </summary>
public sealed record DerivedMetricDefinition
{
    public required string Id { get; init; }
    public required string NumeratorKey { get; init; }
    public required string DenominatorKey { get; init; }
    public required string Description { get; init; }
    public required MetricUnit Unit { get; init; }
}

/// <summary>
/// Ratio / efficiency / play-pace foundation: pure quotients of statistics that are already recorded. Each definition
/// names both inputs and each result says why it is undefined. All four metrics were absent from Core and UI (see
/// PR6-PROGRESS.md's survey); per-day additive rates, wealth per colonist, raids/deaths per year, kills-to-deaths and
/// cross-colony extrema already exist elsewhere and are deliberately not duplicated here.
/// </summary>
public static class DerivedMetrics
{
    /// <summary>Display order; stable ids in ordinal order.</summary>
    public static readonly IReadOnlyList<DerivedMetricDefinition> Definitions =
    [
        new()
        {
            Id = DerivedMetricIds.DaysPerDeath, NumeratorKey = BasicMetrics.Days, DenominatorKey = BasicMetrics.Killed,
            Unit = MetricUnit.Days,
            Description = "Recorded colony days divided by recorded colonist deaths; days per death (deaths need not be raid deaths).",
        },
        new()
        {
            Id = DerivedMetricIds.DaysPerEnding, NumeratorKey = BasicMetrics.Days, DenominatorKey = BasicMetrics.Endings,
            Unit = MetricUnit.Days,
            Description = "Recorded colony days divided by counted endings; average lifespan per ending, not the fastest ending.",
        },
        new()
        {
            Id = DerivedMetricIds.DeathsPerRaid, NumeratorKey = BasicMetrics.Killed, DenominatorKey = BasicMetrics.Raids,
            Unit = MetricUnit.Count,
            Description = "Recorded colonist deaths divided by recorded enemy raids; a related-counter quotient, not deaths caused by raids.",
        },
        new()
        {
            Id = DerivedMetricIds.DeparturesPerDay, NumeratorKey = BasicMetrics.Departed, DenominatorKey = BasicMetrics.Days,
            Unit = MetricUnit.Count,
            Description = "Recorded departures divided by recorded colony days (60000 ticks per day); a play-pace rate.",
        },
    ];

    public static DerivedMetricDefinition? Find(string? id)
    {
        if (string.IsNullOrEmpty(id))
            return null;
        for (var i = 0; i < Definitions.Count; i++)
            if (string.Equals(Definitions[i].Id, id, StringComparison.Ordinal))
                return Definitions[i];
        return null;
    }

    public static bool Contains(string? id) => Find(id) is not null;

    /// <summary>Computes a metric from one colony's basic statistics (an unknown id is undefined, not an exception).</summary>
    public static DerivedMetricResult Compute(string? id, ColonyStats colony)
    {
        ArgumentNullException.ThrowIfNull(colony);
        var definition = Find(id);
        return definition is null
            ? DerivedMetricResult.Undefined(DerivedUndefinedReason.UnknownMetric)
            : Divide(BasicMetrics.Value(colony, definition.NumeratorKey), BasicMetrics.Value(colony, definition.DenominatorKey));
    }

    /// <summary>
    /// Computes a metric from all-colonies basic statistics. The denominator is the overall recorded value, never the
    /// average of per-colony quotients (numeric expansion design §3).
    /// </summary>
    public static DerivedMetricResult Compute(string? id, StatsResult stats)
    {
        ArgumentNullException.ThrowIfNull(stats);
        var definition = Find(id);
        return definition is null
            ? DerivedMetricResult.Undefined(DerivedUndefinedReason.UnknownMetric)
            : Divide(BasicMetrics.OverallValue(stats, definition.NumeratorKey), BasicMetrics.OverallValue(stats, definition.DenominatorKey));
    }

    /// <summary>Computes a definition against any recorded-value reader, without allocating an intermediate collection.</summary>
    public static DerivedMetricResult Compute(DerivedMetricDefinition definition, Func<string, double?> read)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(read);
        return Divide(read(definition.NumeratorKey), read(definition.DenominatorKey));
    }

    /// <summary>
    /// The single quotient rule behind every metric. A zero numerator is a defined zero; a missing, zero or negative
    /// denominator is undefined; non-finite inputs and non-finite quotients never escape as results.
    /// </summary>
    public static DerivedMetricResult Divide(double? numerator, double? denominator)
    {
        if (numerator is not { } n)
            return DerivedMetricResult.Undefined(DerivedUndefinedReason.MissingNumerator);
        if (!double.IsFinite(n))
            return DerivedMetricResult.Undefined(DerivedUndefinedReason.InvalidValue);
        if (n < 0)
            return DerivedMetricResult.Undefined(DerivedUndefinedReason.NegativeNumerator);
        if (denominator is not { } d)
            return DerivedMetricResult.Undefined(DerivedUndefinedReason.MissingDenominator);
        if (!double.IsFinite(d))
            return DerivedMetricResult.Undefined(DerivedUndefinedReason.InvalidValue);
        if (d == 0)
            return DerivedMetricResult.Undefined(DerivedUndefinedReason.ZeroDenominator);
        if (d < 0)
            return DerivedMetricResult.Undefined(DerivedUndefinedReason.NegativeDenominator);
        var quotient = n / d;
        return double.IsFinite(quotient)
            ? DerivedMetricResult.Defined(quotient, n, d)
            : DerivedMetricResult.Undefined(DerivedUndefinedReason.InvalidValue);
    }
}
