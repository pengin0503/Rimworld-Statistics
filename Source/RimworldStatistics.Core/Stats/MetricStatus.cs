namespace RimworldStatistics.Core;

public enum MetricVerification
{
    Standard,
    Experimental,
    Legacy,
}

public enum UnitRecordingState
{
    Recording,
    NotSelected,
    DlcMissing,
    TargetModMissing,
    TargetIncompatible,
    Failed,
    NotRequired,
}

/// <summary>Coverage is evidence about existing observations, not proof that a collector is accurate.</summary>
public sealed record MetricStatus(
    MetricDefinition Definition, MetricAvailability Availability, bool PeriodIncomplete,
    MetricVerification Verification, UnitRecordingState Recording,
    int Measured, int Targets, IReadOnlyList<string> MissingColonyKeys);

public static class MetricStatusClassifier
{
    /// <summary>Summarize existing cached readings. Acquisition status is supplied by the game layer.</summary>
    public static IReadOnlyList<MetricStatus> Classify(
        StatsView view, Func<string, UnitRecordingState> unitState)
    {
        ArgumentNullException.ThrowIfNull(unitState);
        var definitions = view.Numeric.Overall.Select(r => r.Definition)
            .Concat(view.Numeric.Colonies.SelectMany(c => c.Rows).Select(r => r.Definition))
            .DistinctBy(d => d.Key, StringComparer.Ordinal)
            .OrderBy(d => d.Key, StringComparer.Ordinal)
            .ToArray();

        var overall = new Dictionary<string, NumericRow>(view.Numeric.Overall.Count, StringComparer.Ordinal);
        foreach (var r in view.Numeric.Overall)
            overall.TryAdd(r.Definition.Key, r);
        var counted = view.Numeric.Colonies.Where(c => !c.Excluded && !c.OutOfScope).ToArray();
        var rowsByColony = counted.Select(c =>
        {
            var dict = new Dictionary<string, NumericRow>(c.Rows.Count, StringComparer.Ordinal);
            foreach (var r in c.Rows)
                dict.TryAdd(r.Definition.Key, r);
            return (c.Key, Rows: dict);
        }).ToArray();
        var recordingByUnit = new Dictionary<string, UnitRecordingState>(StringComparer.Ordinal);
        var results = new List<MetricStatus>(definitions.Length);

        foreach (var definition in definitions)
        {
            overall.TryGetValue(definition.Key, out var aggregate);
            var missing = new List<string>();
            var measured = 0;
            var targets = 0;
            var partial = false;
            var evidence = aggregate?.Value.Evidence ?? MetricEvidence.UnknownLegacy;
            if (definition.Overall == OverallAggregation.Ranking && aggregate is not null)
            {
                // Derived rows have no individual colony record; their count is already computed by Core.
                measured = aggregate.Valid;
                targets = aggregate.Targets;
                partial = MetricAvailabilityPolicy.IsPeriodIncomplete(aggregate);
            }
            else
            {
                var measuredEvidence = new List<MetricEvidence>();
                foreach (var c in rowsByColony)
                {
                    var row = c.Rows.GetValueOrDefault(definition.Key);
                    if (row?.Value.Coverage == MetricCoverage.NotApplicable)
                        continue;
                    targets++;
                    if (row is not null && row.Value.Known && (row.Value.Number is not { } number || double.IsFinite(number)))
                    {
                        measured++;
                        if (MetricAvailabilityPolicy.IsPeriodIncomplete(row))
                        {
                            partial = true;
                            missing.Add(c.Key);
                        }
                        measuredEvidence.Add(row.Value.Evidence);
                    }
                    else
                    {
                        missing.Add(c.Key);
                    }
                }
                // Individual-only outputs have no aggregate row: combine the measured colonies conservatively
                // instead of letting the last Experimental/Mixed row win, or leaving an aggregate value behind.
                if (measuredEvidence.Count > 0)
                    evidence = MetricEvidencePolicy.Combine(measuredEvidence);
            }

            var availability = targets == 0 ? MetricAvailability.NoApplicableColonies
                : measured == 0 ? MetricAvailability.NoMeasuredColonies
                : measured < targets ? MetricAvailability.SomeMeasuredColonies
                : MetricAvailability.AllMeasuredColonies;

            var verification = ClassifyVerification(definition, evidence);

            var recording = UnitRecordingState.NotRequired;
            if (definition.Acquisition is { } unit && !recordingByUnit.TryGetValue(unit, out recording))
                recordingByUnit[unit] = recording = unitState(unit);

            results.Add(new MetricStatus(definition, availability, partial, verification,
                recording, measured, targets, missing));
        }

        return results;
    }

    /// <summary>
    /// The single verification rule shared by the tab status list, the row visual state and the report coverage.
    /// Legacy evidence wins over the other signals: an old save keeps its legacy label even when a provider now
    /// supplies that metric, while newer Experimental/Mixed evidence still marks an unverified acquisition.
    /// </summary>
    public static MetricVerification ClassifyVerification(MetricDefinition definition, MetricEvidence evidence)
        => definition.Acquisition is not null && evidence == MetricEvidence.UnknownLegacy
            ? MetricVerification.Legacy
            : definition.ProviderId is not null || definition.Acquisition is not null && !definition.Published
                || evidence is MetricEvidence.Experimental or MetricEvidence.Mixed
                ? MetricVerification.Experimental
                : MetricVerification.Standard;

    public static bool IsPartial(MetricStatus status)
        => status.Availability == MetricAvailability.SomeMeasuredColonies
            || status.PeriodIncomplete;

    public static bool HasMeasuredNumber(NumericRow row) => MetricDisplayPolicy.HasMeasuredNumber(row);

    public static bool IsPartial(NumericRow row)
        => row.Value.Coverage == MetricCoverage.Partial
            || MetricAvailabilityPolicy.Classify(row) == MetricAvailability.SomeMeasuredColonies
            || MetricAvailabilityPolicy.IsPeriodIncomplete(row);

    public static bool IsExperimental(NumericRow row)
        => ClassifyVerification(row.Definition, row.Value.Evidence) == MetricVerification.Experimental;
}
