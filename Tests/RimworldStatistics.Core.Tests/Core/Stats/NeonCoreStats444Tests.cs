namespace RimworldStatistics.Core.Tests;

/// <summary>Regression coverage for #444: family outcomes, partial propagation, finite guards and safe casts.</summary>
public sealed class NeonCoreStats444Tests
{
    private static FamilyState State(int throughTick = 60_000) => new()
    {
        Revision = 1, SinceTick = 0, ThroughTick = throughTick, Continuous = true,
    };

    private static Dictionary<string, MetricEntry> Build(LiveFamily family, FamilyState state)
    {
        var into = new Dictionary<string, MetricEntry>(StringComparer.Ordinal);
        family.Build(new FamilyOutputContext(state, 60_000, into));
        return into;
    }

    private static MetricValue Scalar(Dictionary<string, MetricEntry> into, string key) => into[key].Values[MetricEntry.Scalar];

    [Fact]
    public void DuplicatePawnId_DoesNotPreventAWipedRaid()
    {
        var s = State();
        RaidFamily.Arrived(s, new RaidArrival { MapId = "m", PawnIds = ["raider", "raider"] }, 1_000);
        RaidFamily.MemberLost(s, "raider", RaidLoss.Killed, 2_000);
        var into = Build(RaidFamily.Family, s);

        Assert.Equal(1L, Scalar(into, RaidFamily.Wiped).IntegerValue);
        Assert.Equal(1L, Scalar(into, RaidFamily.PawnsMax).IntegerValue);
    }

    [Fact]
    public void TopCrop_WithNonFiniteOrOversizedAmounts_IsUnknownOrClamped()
    {
        var s = State();
        s.Acc("harvest").By = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["Rice"] = double.PositiveInfinity,
        };
        var bad = Scalar(Build(WorkFamily.Family, s), WorkFamily.TopCrop);
        Assert.Equal(MetricCoverage.Unknown, bad.Coverage);
        Assert.Null(bad.IntegerValue);

        var mixed = State();
        mixed.Acc("harvest").By = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["Rice"] = double.PositiveInfinity, ["Corn"] = 3,
        };
        var partial = Scalar(Build(WorkFamily.Family, mixed), WorkFamily.TopCrop);
        Assert.Equal(MetricCoverage.Partial, partial.Coverage);
        Assert.Equal(3L, partial.IntegerValue);

        var huge = State();
        huge.Acc("harvest").By = new Dictionary<string, double>(StringComparer.Ordinal) { ["Rice"] = double.MaxValue };
        Assert.Equal(long.MaxValue, Scalar(Build(WorkFamily.Family, huge), WorkFamily.TopCrop).IntegerValue);
    }

    [Fact]
    public void UnknownPartnerFaction_MakesThePartnerScalarPartial()
    {
        var s = State();
        TradeFamily.Traded(s, TradeFamily.OtherTrader, null,
            [new TradeLine { Def = "Steel", Count = 1, Total = 10, PlayerSells = true }]);
        var into = Build(TradeFamily.Family, s);

        Assert.Equal(MetricCoverage.Partial, Scalar(into, TradeFamily.PartnerFactionDefs).Coverage);
    }

    [Fact]
    public void NonFiniteYieldAndStayMeans_AreUnknown()
    {
        var food = State();
        food.Acc("grow_cell_ticks").Sum = double.PositiveInfinity;
        food.Acc("grow_harvest").N = 5;
        Assert.Equal(MetricCoverage.Unknown, Scalar(Build(FoodFamily.Family, food), FoodFamily.HarvestPerGrowingCell).Coverage);

        var medicine = State();
        var stay = medicine.Acc("hospital_stay");
        stay.Sum = double.PositiveInfinity;
        stay.N = 2;
        Assert.Equal(MetricCoverage.Unknown, Scalar(Build(MedicineFamily.Family, medicine), MedicineFamily.HospitalStayMean).Coverage);
    }

    [Fact]
    public void OversizedAccumulatorTotals_AreClampedInsteadOfWrapping()
    {
        var work = State();
        work.Acc("harvest").Sum = double.PositiveInfinity;
        Assert.Equal(0L, Scalar(Build(WorkFamily.Family, work), WorkFamily.HarvestUnits).IntegerValue);

        var health = State();
        health.Acc("kills_by_actor").By = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            [KillerSide.PlayerTrap.ToString()] = double.PositiveInfinity,
        };
        Assert.Equal(0L, Scalar(Build(HealthDeathFamily.Family, health), HealthDeathFamily.TrapKills).IntegerValue);

        var royalty = State();
        var title = royalty.Acc("title");
        title.Max = double.PositiveInfinity;
        title.N = (long)int.MaxValue + 5;
        var highest = Scalar(Build(RoyaltyFamily.Family, royalty), RoyaltyFamily.HighestTitle);
        Assert.Equal(0L, highest.IntegerValue);
        Assert.Equal(int.MaxValue, highest.SampleCount);
    }
}
