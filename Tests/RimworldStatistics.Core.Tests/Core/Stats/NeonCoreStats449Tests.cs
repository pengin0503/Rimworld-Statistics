using System.Reflection;
using RimworldStatistics.Api;
using RimworldStatistics.Core.Tests.Common;

namespace RimworldStatistics.Core.Tests;

/// <summary>Regression coverage for #449: SDK host/provider validation and the documented Ranking restriction.</summary>
public sealed class NeonCoreStats449Tests
{
    private sealed class NegativeMinorHost : IStatisticsHost
    {
        public int ApiMajor => StatisticsApi.ApiVersionMajor;
        public int ApiMinor => -1;
        public ApiRegistrationResult Register(ApiMetricDefinition metric, Func<double?>? captureSnapshot = null)
            => ApiRegistrationResult.Accepted;
        public ApiRecordResult RecordEvent(string metricId, string uniqueEventId, double value = 1) => ApiRecordResult.Recorded;
        public ApiRecordResult RecordBreakdownEvent(string metricId, string uniqueEventId, string breakdownKey, double value = 1)
            => ApiRecordResult.Recorded;
    }

    private static ApiMetricDefinition Def(string name, string? dlc = null, string? display = null,
        params ApiPackageRequirement[] packages) => new()
    {
        ProviderId = "provider.one", OwnerPackageId = "owner.mod", FamilyId = "family",
        MetricName = name, RequiredDlc = dlc, OwnerDisplayName = display, RequiredPackages = packages,
    };

    [Fact]
    public void Resolve_FailsClosedForMissingDlcAndNullInventory()
    {
        var descriptor = TestShapes.CounterMetric(dlc: "Ludeon.RimWorld.Royalty");
        var installed = new[] { new ModPackageInfo(descriptor.OwnerPackageId, null) };

        Assert.Equal(ModProviderAvailability.MissingDlc, ModProviderDiscovery.Resolve(descriptor, installed).State);
        Assert.Equal(ModProviderAvailability.MissingDlc,
            ModProviderDiscovery.Resolve(descriptor, installed, null, new HashSet<string>(StringComparer.OrdinalIgnoreCase)).State);
        Assert.Equal(descriptor.RequiredDlc,
            ModProviderDiscovery.Resolve(descriptor, installed, null, new HashSet<string>(StringComparer.OrdinalIgnoreCase)).Detail);
        var active = new HashSet<string>(["LUDEON.RIMWORLD.ROYALTY"], StringComparer.OrdinalIgnoreCase);
        Assert.Equal(ModProviderAvailability.Available, ModProviderDiscovery.Resolve(descriptor, installed, null, active).State);
        Assert.Equal(ModProviderAvailability.InvalidDefinition, ModProviderDiscovery.Resolve(descriptor, null!).State);
    }

    [Fact]
    public void InstallHost_RejectsNegativeApiMinor()
    {
        // The SDK host is a process-wide singleton; isolate the static slot so this assertion cannot be masked by another test.
        var slot = typeof(StatisticsApi).GetField("host", BindingFlags.Static | BindingFlags.NonPublic)!;
        var previous = slot.GetValue(null);
        slot.SetValue(null, null);
        try
        {
            Assert.False(StatisticsApi.InstallHost(new NegativeMinorHost()));
            Assert.False(StatisticsApi.TryGetHost(StatisticsApi.ApiVersionMajor, 0, out _));
        }
        finally
        {
            slot.SetValue(null, previous);
        }
    }

    [Fact]
    public void Descriptor_RejectsImpossibleVersionRanges()
    {
        var owner = TestShapes.Owner;
        Assert.False((TestShapes.CounterMetric() with
        {
            RequiredPackages = [new ModPackageRequirement(owner, "2.0.0", "1.0.0")],
        }).IsValid());
        Assert.False((TestShapes.CounterMetric() with
        {
            RequiredPackages = [new ModPackageRequirement(owner, "1.0.0", "1.0.0")],
        }).IsValid());
        Assert.True((TestShapes.CounterMetric() with
        {
            RequiredPackages = [new ModPackageRequirement(owner, "1.0.0", "2.0.0")],
        }).IsValid());
    }

    [Theory]
    [InlineData(0, ApiRegistrationResult.Accepted)] // reordered dependencies describe the same family
    [InlineData(1, ApiRegistrationResult.Accepted)] // DLC package IDs are case-insensitive
    [InlineData(2, ApiRegistrationResult.ConflictingFamily)] // a different owner title is a real conflict
    public void SameUnitConflictCheck_IsOrderIndependentCaseInsensitiveAndChecksDisplayName(
        int variation, ApiRegistrationResult expected)
    {
        var first = Def("first", "Ludeon.RimWorld.Royalty", "Friendly Mod", new("a.mod"), new("b.mod"));
        var second = variation switch
        {
            0 => Def("second", "Ludeon.RimWorld.Royalty", "Friendly Mod", new("b.mod"), new("a.mod")),
            1 => Def("second", "ludeon.rimworld.royalty", "Friendly Mod", new("a.mod"), new("b.mod")),
            _ => Def("second", "Ludeon.RimWorld.Royalty", "Different Mod", new("a.mod"), new("b.mod")),
        };
        var registry = new ExternalSdkMetricRegistry();
        Assert.Equal(ApiRegistrationResult.Accepted, registry.Register(first, null));
        Assert.Equal(expected, registry.Register(second, null));
    }

    [Fact]
    public void MeanWithNoSamples_PropagatesFamilyPartial()
    {
        var d = Def("avg") with { EventMode = ApiEventMode.Mean, Overall = "Ratio" };
        var registry = new ExternalSdkMetricRegistry();
        Assert.Equal(ApiRegistrationResult.Accepted, registry.Register(d, null));
        var registered = Assert.Single(registry.Seal());
        var acc = LiveMetricAccumulator.StartNew([new FamilySpec(registered.Descriptor.AcquisitionId, 1)], 0);
        var state = acc.Family(registered.Descriptor.AcquisitionId)!;
        state.Acc(registered.ValueAccumulatorKey).Overflow = true;

        var output = new Dictionary<string, MetricEntry>();
        ExternalSdkMetricPolicy.Build(new FamilyOutputContext(state, 0, output), registered);
        var value = output[registered.Descriptor.StableKey].Values[MetricEntry.Scalar];
        Assert.True(value.Weakened);
    }

    [Fact]
    public void RankingIsAnOverallAggregationNotAUnit_AsDocumented()
    {
        Assert.False(Enum.IsDefined(typeof(MetricUnit), "Ranking"));
        Assert.True(Enum.IsDefined(typeof(OverallAggregation), "Ranking"));
    }
}
