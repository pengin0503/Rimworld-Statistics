namespace RimworldStatistics.Core.Tests;

/// <summary>Regression tests for the coverage/verification classification triage (#446).</summary>
public sealed class NeonUi446Tests
{
    private static MetricDefinition Definition => MetricRegistry.Find(MetricKeys.QuestSuccess)!;

    private static NumericRow Row(MetricDefinition definition, MetricCoverage coverage = MetricCoverage.Complete,
        MetricEvidence evidence = MetricEvidence.Verified, int? sinceTick = null)
        => new()
        {
            Definition = definition,
            Value = new NumericValue { Number = 3, Coverage = coverage, Evidence = evidence, SinceTick = sinceTick },
            Targets = 1,
            Valid = 1,
        };

    private static StatsView View(MetricDefinition definition, NumericRow[] rows, NumericRow? overall)
        => new()
        {
            Colonies = [],
            Stats = new StatsResult
            {
                Colonies = rows.Select((r, i) => new ColonyStats
                {
                    Key = "c" + i, GameVersions = [], EndingCounts = new Dictionary<EndingType, int>(),
                }).ToArray(),
                EndingsByType = new Dictionary<EndingType, int>(),
            },
            Numeric = new NumericView
            {
                Colonies = rows.Select((r, i) => new NumericColony { Key = "c" + i, Rows = [r] }).ToArray(),
                Overall = overall is null ? [] : [overall],
            },
        };

    [Fact]
    public void DefinitionAndValueClassificationUsesLateStartLikeEveryOtherOverload()
    {
        var definition = Definition;
        Assert.Equal(MetricVisualKind.Partial,
            MetricVisualState.Classify(definition, Row(definition, sinceTick: 12_000).Value));
        Assert.Equal(MetricVisualKind.Complete,
            MetricVisualState.Classify(definition, Row(definition).Value));
    }

    [Fact]
    public void StatusAndRowFiltersShareOneVerificationRule()
    {
        var legacy = Definition with { Acquisition = "health_death" };
        var legacyRow = Row(legacy, evidence: MetricEvidence.UnknownLegacy);
        Assert.Equal(MetricVerification.Legacy, MetricStatusClassifier.ClassifyVerification(legacy, legacyRow.Value.Evidence));
        Assert.False(MetricStatusClassifier.IsExperimental(legacyRow));
        Assert.Equal(MetricVerification.Legacy, Assert.Single(MetricStatusClassifier.Classify(
            View(legacy, [legacyRow], null), _ => UnitRecordingState.NotRequired)).Verification);

        var experimentalRow = Row(legacy, evidence: MetricEvidence.Experimental);
        Assert.Equal(MetricVerification.Experimental,
            MetricStatusClassifier.ClassifyVerification(legacy, experimentalRow.Value.Evidence));
        Assert.True(MetricStatusClassifier.IsExperimental(experimentalRow));

        var provider = Definition with { ProviderId = "provider" };
        var providerRow = Row(provider, evidence: MetricEvidence.UnknownLegacy);
        Assert.Equal(MetricVerification.Experimental,
            MetricStatusClassifier.ClassifyVerification(provider, providerRow.Value.Evidence));
        Assert.True(MetricStatusClassifier.IsExperimental(providerRow));
    }

    [Fact]
    public void IndividualOnlyStatusCombinesMeasuredRowsInsteadOfTrustingAnAggregate()
    {
        var definition = Definition with { Overall = OverallAggregation.IndividualOnly };
        var view = View(definition,
            [Row(definition), Row(definition)],
            Row(definition, evidence: MetricEvidence.Experimental));
        Assert.Equal(MetricVerification.Standard, Assert.Single(MetricStatusClassifier.Classify(
            view, _ => UnitRecordingState.NotRequired)).Verification);
    }

    [Fact]
    public void ReportUsesTheNumericColonysCheckpointLineageWhenNoDetailedOneIsPassed()
    {
        var definition = Definition;
        var view = new StatsView
        {
            Colonies = [],
            Stats = new StatsResult
            {
                Colonies = [new ColonyStats
                {
                    Key = "c0", GameVersions = [], EndingCounts = new Dictionary<EndingType, int>(),
                }],
                EndingsByType = new Dictionary<EndingType, int>(),
            },
            Numeric = new NumericView
            {
                Overall = [],
                Colonies = [new NumericColony { Key = "c0", Lineage = CheckpointLineage.Linear, Rows = [Row(definition)] }],
            },
        };
        var report = ColonySummaryReport.Build(view, "c0");
        Assert.NotNull(report);
        Assert.Equal(CheckpointLineage.Linear, report.Overview.LineageState);
    }

    [Fact]
    public void ReportCoverageCountsAnyExperimentalRuleNotOnlyExperimentalEvidence()
    {
        var definition = Definition with { ProviderId = "provider" };
        var view = View(definition, [Row(definition, evidence: MetricEvidence.UnknownLegacy)], null);
        var report = ColonySummaryReport.Build(view, "c0");
        Assert.NotNull(report);
        Assert.Equal(1, report.Coverage.ExperimentalCount);
    }
}
