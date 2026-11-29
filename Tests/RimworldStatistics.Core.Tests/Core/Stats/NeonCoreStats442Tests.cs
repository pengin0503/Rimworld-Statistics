namespace RimworldStatistics.Core.Tests;

/// <summary>Regression coverage for #442: non-finite values and 32-bit overflow in the numeric pipeline.</summary>
public sealed class NeonCoreStats442Tests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static ColonyIdentity Id(string seed) => new()
    {
        SeedString = seed, PersistentRandomValue = 1, StartingTile = "1,0", GameStartAbsTick = 0, FirstWealthBits = 7,
        StartingPawnIds = new List<string> { "Thing_Human1" }, ModCampaignId = "cid-" + seed,
    };

    private static SaveObservation V1(string seed, int ticks) => new()
    {
        FileName = seed + ".rws", FileSize = 100, LastWriteUtc = T0, ReaderVersion = SaveReader.Version,
        Status = ObservationStatus.Ok, Identity = Id(seed), Values = { TicksGame = ticks },
    };

    private static MetricObservation Numeric(string key, ColonyIdentity id, int tick, string metricKey, MetricValue value) => new()
    {
        Source = MetricObservationSource.SaveFile, FormatVersion = SaveReader.Version, Key = key, Identity = id.Clone(),
        SaveTick = tick, ObservedUtc = T0,
        Metrics = { [metricKey] = MetricEntry.Of(MetricKeys.Revision(metricKey), value) },
    };

    private static ColonyStats Colony(string key) => new()
    {
        Key = key, HasObservedPoint = true, GameVersions = ["1.7.5011"], EndingCounts = new Dictionary<EndingType, int>(),
    };

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void RepresentativeNonFiniteValue_IsUnknown_NotAKnownReading(double bad)
    {
        var p = new Profile();
        p.SaveObservations.Add(V1("A", 60000));
        p.MetricObservations.Add(Numeric("num", Id("A"), 60000, MetricKeys.QuestSuccess,
            new MetricValue { Coverage = MetricCoverage.Complete, RealValue = bad }));
        var colonies = CampaignMatcher.BuildColonies(p);
        var view = MetricCalculator.BuildView(p, colonies, new StatsOptions());
        var row = view.Colonies.Single(c => c.Key == colonies[0].Key)
            .Rows.Single(r => r.Definition.Key == MetricKeys.QuestSuccess);

        Assert.False(row.Value.Known);
        Assert.Equal(MetricCoverage.Unknown, row.Value.Coverage);
        Assert.Null(row.Value.Number);
        Assert.Equal(0, row.Valid);
    }

    [Fact]
    public void NetWealthPerYear_UsesDoubleArithmetic_ForLargeSampleCounts()
    {
        // (100000 - 1) * 30000 overflows a signed int; the spanned years must still be positive.
        var rows = new Dictionary<string, IReadOnlyList<NumericRow>>(StringComparer.Ordinal)
        {
            ["c1"] =
            [
                new NumericRow
                {
                    Definition = MetricRegistry.Find(MetricKeys.WealthTotalNet)!,
                    Value = new NumericValue
                    {
                        Number = 1200, Coverage = MetricCoverage.Complete, SampleCount = 100_000,
                    },
                },
            ],
        };
        var row = MetricRankings.Build([Colony("c1")], rows)
            .Single(r => r.Definition.Key == MetricRankings.NetWealthPerYear);

        Assert.True(row.Value.Number is { } perYear && double.IsFinite(perYear) && perYear > 0);
        Assert.Equal(1, row.Valid);
    }

    [Fact]
    public void CrossColonySum_WithOverflowingTotal_IsUnknown()
    {
        var source = MetricRegistry.Find(RosterSnapshot.Passions)!;
        var derived = MetricRegistry.Find(CrossColonyCatalog.SumPrefix + RosterSnapshot.Passions)!;
        var rows = new Dictionary<string, IReadOnlyList<NumericRow>>(StringComparer.Ordinal)
        {
            ["a"] = [new NumericRow { Definition = source, Value = new NumericValue { Number = double.MaxValue, Coverage = MetricCoverage.Complete } }],
            ["b"] = [new NumericRow { Definition = source, Value = new NumericValue { Number = double.MaxValue, Coverage = MetricCoverage.Complete } }],
        };
        var row = CrossColonyAggregator.Build([derived], rows).Single();

        Assert.Equal(MetricCoverage.Unknown, row.Value.Coverage);
        Assert.Null(row.Value.Number);
        Assert.Equal(0, row.Valid);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void PutSum_WithNonFiniteResult_IsUnknown_NotNotReached(double bad)
    {
        var state = new FamilyState { SinceTick = 0, ThroughTick = 60000 };
        state.Acc("x").Sum = bad;
        var into = new Dictionary<string, MetricEntry>(StringComparer.Ordinal);
        new FamilyOutputContext(state, 60000, into).PutSum("x", "metric");

        var value = into["metric"].Values[MetricEntry.Scalar];
        Assert.Equal(MetricCoverage.Unknown, value.Coverage);
        Assert.Null(value.Number);
    }

    [Fact]
    public void PutSum_WithNonFiniteScale_IsUnknown()
    {
        var state = new FamilyState { SinceTick = 0, ThroughTick = 60000 };
        state.Acc("x").Sum = 12;
        var into = new Dictionary<string, MetricEntry>(StringComparer.Ordinal);
        new FamilyOutputContext(state, 60000, into).PutSum("x", "metric", double.PositiveInfinity);

        Assert.Equal(MetricCoverage.Unknown, into["metric"].Values[MetricEntry.Scalar].Coverage);
    }
}
