using HarmonyLib;
using RimWorld;
using RimworldStatistics.Core;
using RimworldStatistics.Metrics;
using RimworldStatistics.NewModOutcomes;
using RimworldStatistics.Patches.Metrics;
using Verse;

namespace RimworldStatistics.AlphaBiomes;

/// <summary>
/// Alpha Biomes: (1) records a SaveSnapshot of active player home maps located
/// in Alpha Biomes BiomeDefs, and (2) counts stone chunks genuinely placed by
/// player-owned AlphaBiomes.CompCoreSampleDrill.TryProducePortion.
/// </summary>
internal static class AlphaBiomesStatistics
{
    private const string DrillUnit = "mod.sarg.alphabiomes.core_drill";
    private const string DrillKey = DrillUnit + ".completed";

    [ThreadStatic] private static DrillScope? activeDrill;

    private sealed class DrillScope
    {
        internal required Thing Building { get; init; }
        internal required DrillScope? Parent { get; init; }
        internal readonly Dictionary<ThingDef, long> Produced = new();
    }

    private static readonly LiveFamily DrillFamily = new()
    {
        Name = DrillUnit,
        Revision = 1,
        Build = output => OptionalTransitionRecording.PutCount(output, "completed", DrillKey, withBreakdown: true),
    };

    internal static IReadOnlyList<ModMetricAdapterRegistration> Build() =>
    [
        new ModMetricAdapterRegistration(new ModMetricDescriptor
        {
            ProviderId = "rws.alpha_biomes",
            OwnerPackageId = AlphaBiomesRules.OwnerPackageId,
            FamilyId = "biomes",
            MetricName = "home_maps",
            Revision = 1,
            Category = MetricCategory.Colony,
            Unit = MetricUnit.Count,
            Source = MetricObservationSource.SaveSnapshot,
            Overall = OverallAggregation.Max,
            HasBreakdown = true,
            Selection = ColonySelection.ObservationMaxByBreakdown,
            RequiredPackages =
            [
                new ModPackageRequirement(AlphaBiomesRules.OwnerPackageId),
                new ModPackageRequirement(AlphaBiomesRules.FrameworkPackageId),
            ],
            LabelKey = "RWS_AlphaBiomes_HomeMaps",
            DescriptionKey = "RWS_AlphaBiomes_HomeMapsDesc",
        }, CaptureSnapshot: CaptureBiomes),
        new ModMetricAdapterRegistration(new ModMetricDescriptor
        {
            ProviderId = "rws.alpha_biomes_drill",
            OwnerPackageId = AlphaBiomesRules.OwnerPackageId,
            FamilyId = "core_drill",
            MetricName = "completed",
            Revision = 1,
            Category = MetricCategory.Work,
            Unit = MetricUnit.Count,
            Source = MetricObservationSource.Checkpoint,
            Overall = OverallAggregation.Sum,
            HasBreakdown = true,
            Selection = ColonySelection.Representative,
            RequiredPackages =
            [
                new ModPackageRequirement(AlphaBiomesRules.OwnerPackageId),
                new ModPackageRequirement(AlphaBiomesRules.FrameworkPackageId),
            ],
            LabelKey = "RWS_AlphaBiomes_CoreDrill",
            DescriptionKey = "RWS_AlphaBiomes_CoreDrillDesc",
        }, DrillFamily, InstallDrill),
    ];

    private static MetricEntry? CaptureBiomes()
    {
        var maps = Find.Maps;
        if (maps is null)
            return null;

        return AlphaBiomesRules.HomeBiomes(maps
            .Where(map => map is { IsPlayerHome: true, IsPocketMap: false } &&
                          map.Tile.Valid &&
                          map.Tile.Layer is { IsRootSurface: true })
            .Select(map => (map.uniqueID, map.Biome?.modContentPack?.PackageId, map.Biome?.defName)));
    }

    private static void InstallDrill(Harmony harmony)
    {
        var drill = OutcomeMetric.Bind("AlphaBiomes.CompCoreSampleDrill", "AlphaBiomes");
        if (!typeof(ThingComp).IsAssignableFrom(drill))
            throw new InvalidOperationException("AlphaBiomes.CompCoreSampleDrill type changed");

        var produce = OutcomeMetric.Method(drill, "TryProducePortion", typeof(void), typeof(float));
        var place = OptionalTransitionCallSite.ResolveGenPlaceTryPlaceThing();

        var patcher = new ScopedHarmonyPatcher(harmony);
        patcher.Patch(produce, typeof(AlphaBiomesStatistics),
            prefix: nameof(BeforeProduce), postfix: nameof(AfterProduce), finalizer: nameof(FinishProduce));
        patcher.Patch(place, typeof(AlphaBiomesStatistics), prefix: nameof(ObservePlacement));
    }

    private static bool CanObserveDrill() => OptionalTransitionCallSite.Observing(DrillUnit);

    private static void BeforeProduce(ThingComp __instance, out DrillScope? __state)
    {
        __state = null;
        if (!CanObserveDrill())
            return;

        try
        {
            if (__instance.parent is not { Spawned: true } building ||
                Faction.OfPlayerSilentFail is not { } player ||
                building.Faction != player)
                return;

            var scope = new DrillScope { Building = building, Parent = activeDrill };
            activeDrill = scope;
            __state = scope;
        }
        catch (Exception e)
        {
            __state = null;
            LiveMetrics.Fail(DrillUnit, e);
        }
    }

    /// <summary>
    /// Counts the quantity GenPlace actually places, not the source stack: a stack absorbed into an existing one is
    /// destroyed (stackCount == 0), while the placement callback reports the number that reached the map.
    /// </summary>
    private static void ObservePlacement(Thing __0, Map __2, ref Action<Thing, int>? __4)
    {
        if (!CanObserveDrill() || activeDrill is not { } scope || __0 is null || __2 is null ||
            !ReferenceEquals(scope.Building.Map, __2))
            return;

        var existing = __4;
        __4 = (thing, placed) =>
        {
            existing?.Invoke(thing, placed);
            if (placed <= 0 || !ReferenceEquals(thing, __0) || !ReferenceEquals(activeDrill, scope) ||
                thing.def is null)
                return;
            scope.Produced[thing.def] = scope.Produced.GetValueOrDefault(thing.def) + placed;
        };
    }

    private static void AfterProduce(bool __runOriginal, DrillScope? __state)
    {
        if (!__runOriginal || __state is null || __state.Produced.Count == 0 || !CanObserveDrill())
            return;

        try
        {
            foreach (var (def, count) in __state.Produced)
            {
                if (count <= 0)
                    continue;
                var key = OptionalTransitionRecording.QualifiedDefKey(def.modContentPack?.PackageId, def.defName);
                GameFacts.Record(DrillUnit, state =>
                    OptionalTransitionRecording.RecordCount(state, "completed", count, key: key, withBreakdown: true));
            }
        }
        catch (Exception e)
        {
            LiveMetrics.Fail(DrillUnit, e);
        }
    }

    private static void FinishProduce(DrillScope? __state)
    {
        if (__state is not null && ReferenceEquals(activeDrill, __state))
            activeDrill = __state.Parent;
    }
}
