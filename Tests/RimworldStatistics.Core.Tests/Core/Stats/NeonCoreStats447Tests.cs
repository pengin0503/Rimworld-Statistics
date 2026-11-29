using System.Text.Json;

namespace RimworldStatistics.Core.Tests;

/// <summary>Regression coverage for #447: smart-group scope context and trusted starting-biome entries.</summary>
public sealed class NeonCoreStats447Tests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void ContextFreeOverloads_RejectSmartGroupsThatNeedProfileContext()
    {
        var colony = new Colony { Key = "a" };
        foreach (var spec in new[]
                 {
                     new SmartGroupSpec(SmartGroupKind.StartingBiome, "Forest"),
                     new SmartGroupSpec(SmartGroupKind.EndingReached),
                 })
        {
            var scope = ViewScope.ForSmartGroup(spec);
            Assert.Contains("Apply(Profile", Assert.Throws<InvalidOperationException>(() => scope.Contains(colony)).Message);
            Assert.Contains("Apply(Profile", Assert.Throws<InvalidOperationException>(() => scope.Apply([colony])).Message);
        }
    }

    [Fact]
    public void ManualGroupSimpleOverloads_StillWork()
    {
        var colony = new Colony { Key = "a" };
        var scope = ViewScope.ForGroup(new ColonyGroup { Id = "g", Name = "G", ColonyKeys = ["a"] });
        Assert.True(scope.Contains(colony));
        scope.Apply([colony]);
        Assert.False(colony.OutOfScope);
    }

    [Fact]
    public void UnknownSmartGroupKind_DoesNotSilentlyBecomePermadeath()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SmartGroupSpec((SmartGroupKind)999).Id);
    }

    [Fact]
    public void StartingBiomeScope_IgnoresQuarantinedObsoleteAndUnknownEntries()
    {
        var p = new Profile();
        SaveObservation Save(string seed) => new()
        {
            FileName = seed + ".rws", FileSize = 100, LastWriteUtc = T0, ReaderVersion = SaveReader.Version,
            Status = ObservationStatus.Ok,
            Identity = new ColonyIdentity
            {
                SeedString = seed, StartingTile = "1,0", PersistentRandomValue = 1, FirstWealthBits = 1,
                StartingPawnIds = ["Thing_Human1"], ModCampaignId = "camp-" + seed,
            },
            Values = { TicksGame = 60_000 },
        };

        MetricObservation Snapshot(SaveObservation save, Action<MetricEntry>? mutate = null)
        {
            var o = new MetricObservation
            {
                Source = MetricObservationSource.SaveSnapshot, FormatVersion = SaveReader.Version,
                Key = save.FileName + ":snap", Identity = save.Identity.Clone(), SaveTick = 60_000, ObservedUtc = T0,
            };
            foreach (var (key, entry) in ColonyStartSnapshot.Build("Forest"))
            {
                if (key == ColonyStartSnapshot.Biome)
                    mutate?.Invoke(entry);
                o.Metrics[key] = entry;
            }
            return o;
        }

        foreach (var seed in new[] { "A", "B", "C", "D" })
            p.SaveObservations.Add(Save(seed));
        p.MetricObservations.Add(Snapshot(p.SaveObservations[0]));
        p.MetricObservations.Add(Snapshot(p.SaveObservations[1], e => e.Quarantined = JsonDocument.Parse("{}").RootElement.Clone()));
        p.MetricObservations.Add(Snapshot(p.SaveObservations[2], e => e.Revision++));
        p.MetricObservations.Add(Snapshot(p.SaveObservations[3], e => e.Values[MetricEntry.Scalar].Coverage = MetricCoverage.Unknown));

        var colonies = CampaignMatcher.BuildColonies(p);
        ViewScope.ForSmartGroup(new SmartGroupSpec(SmartGroupKind.StartingBiome, "Forest"))
            .Apply(p, colonies, new StatsOptions());
        var inScope = colonies.Where(c => !c.OutOfScope).Select(c => c.Observations[0].Identity.SeedString).ToArray();

        Assert.Equal(["A"], inScope);
    }
}
