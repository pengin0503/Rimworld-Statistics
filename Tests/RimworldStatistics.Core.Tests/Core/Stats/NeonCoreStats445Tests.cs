namespace RimworldStatistics.Core.Tests;

/// <summary>Regression coverage for #445: ranking targets, scenario ties, dev departures and extreme holders.</summary>
public sealed class NeonCoreStats445Tests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static ColonyIdentity Id(string seed) => new()
    {
        SeedString = seed, PersistentRandomValue = 1, StartingTile = "1,0", GameStartAbsTick = 0, FirstWealthBits = 7,
        StartingPawnIds = new List<string> { "Thing_Human1" }, ModCampaignId = "cid-" + seed,
    };

    private static SaveObservation V1(string seed, int ticks, string scenario = "Crashlanded") => new()
    {
        FileName = seed + ".rws", FileSize = 100, LastWriteUtc = T0, ReaderVersion = SaveReader.Version,
        Status = ObservationStatus.Ok, Identity = Id(seed), Values = { TicksGame = ticks },
        Display = { Scenario = scenario },
    };

    private static EndingEvent Ending(string seed, EndingType type, int ticks, EndingSource source = EndingSource.Live)
        => new() { CampaignId = "cid-" + seed, Type = type, Ordinal = 0, Source = source, TicksGame = ticks };

    private static MetricObservation Numeric(string key, ColonyIdentity id, int tick, string metricKey, double value)
    {
        var o = new MetricObservation
        {
            Source = MetricObservationSource.SaveFile, FormatVersion = SaveReader.Version, Key = key, Identity = id.Clone(),
            SaveTick = tick, ObservedUtc = T0,
        };
        o.Metrics[metricKey] = MetricEntry.Of(MetricKeys.Revision(metricKey),
            new MetricValue { Coverage = MetricCoverage.Complete, RealValue = value });
        return o;
    }

    private static NumericRow R(Profile p, string key)
    {
        var colonies = CampaignMatcher.BuildColonies(p);
        return MetricCalculator.BuildView(p, colonies, new StatsOptions()).Overall.Single(r => r.Definition.Key == key);
    }

    private static string KeyOf(Profile p, string seed)
        => CampaignMatcher.BuildColonies(p).Single(c => c.Observations.Any(o => o.Identity.SeedString == seed)).Key;

    [Fact]
    public void FastestEnding_CountsColoniesWithUnmeasurableEndingsAsTargets()
    {
        var p = new Profile();
        p.SaveObservations.Add(V1("A", 700_000));
        p.SaveObservations.Add(V1("B", 700_000));
        p.SaveObservations.Add(V1("C", 700_000));
        p.EndingEvents.Add(Ending("A", EndingType.Ship, 600_000));
        p.EndingEvents.Add(Ending("B", EndingType.Ship, 300_000, EndingSource.SeededTrace));
        p.EndingEvents.Add(Ending("C", EndingType.Ship, 0));
        var row = R(p, MetricRankings.FastestEnding);

        Assert.Equal(10d, row.Value.Number);
        Assert.Equal((3, 1), (row.Targets, row.Valid));
        Assert.Equal(MetricCoverage.Partial, row.Value.Coverage);
    }

    [Fact]
    public void TopScenario_WithNoColonies_IsUnknownRatherThanZero()
    {
        var row = MetricRankings.Build([], new Dictionary<string, IReadOnlyList<NumericRow>>(StringComparer.Ordinal))
            .Single(r => r.Definition.Key == MetricRankings.TopScenario);

        Assert.Equal(MetricCoverage.Unknown, row.Value.Coverage);
        Assert.Null(row.Value.Number);
        Assert.False(row.Value.Known);
    }

    [Fact]
    public void TopScenario_TiesAreNamedWithTheSharedCounterAndExposedAsKeys()
    {
        var p = new Profile();
        for (var i = 0; i < 5; i++)
        {
            var seed = "S" + i;
            p.SaveObservations.Add(V1(seed, 700_000, "Scenario" + i));
            p.EndingEvents.Add(Ending(seed, EndingType.Ship, 600_000));
        }
        var row = R(p, MetricRankings.TopScenario);

        Assert.Equal(5, row.Value.LabelKeys!.Count);
        Assert.Equal(5, row.Value.LabelKeys.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(CrossColonyAggregator.TiedLabel(row.Value.LabelKeys!, k => k), row.Value.Label);
        Assert.Contains(" (+1)", row.Value.Label);
    }

    [Fact]
    public void Departed_DevOff_DoesNotSubtractADevelopmentRecordOfAMixedGroup()
    {
        var c = new Colony { Key = "k" };
        c.Observations.Add(new SaveObservation
        {
            FileName = "a.rws", LastWriteUtc = T0, Status = ObservationStatus.Ok,
            Values = new ObservedValues { TicksGame = 1, ColonistsLaunched = 7 },
        });
        EndingEvent E(EndingType type, bool dev, int departed) => new()
        {
            CampaignId = "g1", Type = type, Ordinal = 0, DevMode = dev, Departed = departed,
        };
        c.Endings.Add(E(EndingType.Ship, true, 6));
        c.Endings.Add(E(EndingType.Ship, false, 1));   // same (type, ordinal): counted normally, its dev peer is not a separate departure
        c.Endings.Add(E(EndingType.RoyalAscent, true, 3));

        Assert.Equal(4, StatsCalculator.CalculateColony(c, new StatsOptions()).Departed);   // max(7 − 3, 1)
    }

    [Fact]
    public void MaxAggregation_KeepsEveryTiedHolder()
    {
        var p = new Profile();
        p.SaveObservations.Add(V1("A", 60_000));
        p.SaveObservations.Add(V1("B", 60_000));
        p.MetricObservations.Add(Numeric("ka", Id("A"), 60_000, MetricKeys.PrisonersPeak, 5));
        p.MetricObservations.Add(Numeric("kb", Id("B"), 60_000, MetricKeys.PrisonersPeak, 5));
        var row = R(p, MetricKeys.PrisonersPeak);
        var keys = new[] { KeyOf(p, "A"), KeyOf(p, "B") }.Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(keys, row.Value.HolderKeys);
        Assert.Equal(keys[0], row.Value.ColonyKey);
        Assert.Equal(5d, row.Value.Number);
    }
}
