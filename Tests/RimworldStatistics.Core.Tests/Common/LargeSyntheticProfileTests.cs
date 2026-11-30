using System.Diagnostics;
using System.Text.Json;
using RimworldStatistics.Core.Tests.Fixtures;

namespace RimworldStatistics.Core.Tests.Common;

/// <summary>
/// T2-G-3 / Q2: a deterministic large synthetic profile exercises the real Core save/load/statistics paths. The default
/// shape is CI-sized; set RWS_LARGE_SYNTHETIC_BENCH=1 for the large shape (the opt-in used by the weekly benchmark jobs).
/// Like the other performance contracts, bounds are deliberately generous: completion, determinism and bounded growth
/// catch an accidental exponential path without making a busy runner flaky.
/// </summary>
[Trait("Category", "Contract")]
[Trait("Category", "Performance")]
public sealed class LargeSyntheticProfileTests
{
    private static readonly DateTime Now = new(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void LargeSyntheticProfileSurvivesSaveLoadAndStatisticsPaths()
    {
        var shape = Environment.GetEnvironmentVariable("RWS_LARGE_SYNTHETIC_BENCH") == "1"
            ? SyntheticProfileShape.Large
            : SyntheticProfileShape.Ci;
        var timer = Stopwatch.StartNew();
        var allocations = GC.GetAllocatedBytesForCurrentThread();

        var generated = SyntheticProfileGenerator.Generate(shape);
        Assert.Equal(shape.Colonies, generated.Colonies.Count);
        Assert.Equal(shape.Events, shape.Checkpoints * generated.Metrics.Count);
        Assert.Equal(shape.Checkpoints, generated.Profile.MetricObservations.Count(o
            => o.Source == MetricObservationSource.Checkpoint && !o.Conflicted));

        // Save/load: the same bytes through ProfileStore as the game writes on a successful save and reads at start-up.
        var bytes = ProfileJson.SerializeToUtf8Bytes(generated.Profile);
        Assert.Equal(generated.Fingerprint, SyntheticProfileGenerator.Fingerprint(bytes));
        Assert.Equal(generated.SerializedBytes, bytes.Length);
        using var dir = new TempDir();
        var store = new ProfileStore(dir.Path);
        store.Save(generated.Profile);
        var loaded = new ProfileStore(dir.Path).Load(Now);
        Assert.Equal(ProfileLoadSource.Primary, loaded.Source);
        Assert.False(loaded.ReadOnly);
        Assert.Equal(generated.Fingerprint, SyntheticProfileGenerator.Fingerprint(ProfileJson.SerializeToUtf8Bytes(loaded.Profile)));

        // Statistics: matching, calculation, the details view and both structured export presets over the loaded profile.
        var colonies = CampaignMatcher.BuildColonies(loaded.Profile);
        Assert.Equal(shape.Colonies, colonies.Count);
        var stats = StatsCalculator.Calculate(colonies, new StatsOptions());
        var definitions = MetricRegistry.Compose(loaded.Profile.ModMetricDescriptors, MetricDisplayPolicy.AllDetailsVisibleUnits);
        var numeric = MetricCalculator.BuildView(loaded.Profile, colonies, stats, definitions);
        Assert.Equal(shape.Colonies, numeric.Colonies.Count);
        var view = new StatsView { Colonies = colonies, Stats = stats, Numeric = numeric };
        var names = colonies.ToDictionary(c => c.Key ?? "", c => "visible-name-" + c.Key, StringComparer.Ordinal);
        var input = new StatisticsJsonSnapshotInput
        {
            View = view, Profile = loaded.Profile, GeneratedUtc = Now, ModVersion = "2.2.0-synthetic", ColonyNames = names,
        };
        var detailed = StatisticsJsonExport.Render(input, StatisticsJsonPreset.Detailed);
        var anonymous = StatisticsJsonExport.Render(input, StatisticsJsonPreset.Anonymous);
        Assert.Equal(detailed, StatisticsJsonExport.Render(input, StatisticsJsonPreset.Detailed));
        using (var document = JsonDocument.Parse(detailed))
            Assert.Equal(StatisticsJsonExport.SchemaVersion, document.RootElement.GetProperty("schemaVersion").GetInt32());
        Assert.Contains("visible-name-", detailed);
        Assert.DoesNotContain("visible-name-", anonymous);
        Assert.Contains("\"preset\": \"anonymous\"", anonymous);

        var elapsed = timer.Elapsed;
        var allocated = GC.GetAllocatedBytesForCurrentThread() - allocations;
        var fileBytes = new FileInfo(store.ProfilePath).Length;
        TestContext.Current.SendDiagnosticMessage(
            $"synthetic profile: {shape.Colonies} colonies, {shape.Checkpoints} checkpoints, {shape.Events} events, "
            + $"{bytes.Length / 1024} KiB serialized, {fileBytes / 1024} KiB on disk; "
            + $"save/load/view/export in {elapsed.TotalMilliseconds:F0} ms, {allocated / (1024 * 1024)} MiB allocated");

        // Generous ceilings: a runaway/exponential path is caught; a slow runner is not.
        Assert.True(bytes.Length < shape.Checkpoints * 64L * 1024, "checkpoint storage grew beyond a bounded per-save cost");
        Assert.True(allocated < shape.Events * 128L * 1024, "allocation grew beyond a bounded per-event cost");
        Assert.True(elapsed < TimeSpan.FromMinutes(5), "the synthetic profile run did not finish");
    }

    [Fact]
    public void GeneratorIsDeterministicForTheSameShape()
    {
        var shape = new SyntheticProfileShape(3, 5, 3, 0x12345678u);
        var first = SyntheticProfileGenerator.Generate(shape);
        var second = SyntheticProfileGenerator.Generate(shape);
        Assert.Equal(first.Fingerprint, second.Fingerprint);
        Assert.Equal(first.SerializedBytes, second.SerializedBytes);
        Assert.NotEqual(first.Fingerprint, SyntheticProfileGenerator.Generate(shape with { Seed = 0x12345679u }).Fingerprint);
        Assert.NotEqual(first.Fingerprint, SyntheticProfileGenerator.Generate(shape with { Colonies = 4 }).Fingerprint);
    }
}
