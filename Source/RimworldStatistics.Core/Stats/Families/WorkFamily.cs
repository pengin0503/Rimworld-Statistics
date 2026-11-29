using System.Globalization;

namespace RimworldStatistics.Core;

/// <summary>One product stack of a finished bill (RecordsUtility.Notify_BillDone).</summary>
public sealed class CraftedThing
{
    public required string Def { get; init; }
    public required int Count { get; init; }

    /// <summary>QualityCategory name, or null for a product without quality.</summary>
    public string? Quality { get; init; }

    public double UnitMarketValue { get; init; }
    public bool Meal { get; init; }
    public bool Art { get; init; }
}

/// <summary>
/// Phase C · work (crop loss W-021/N2-F-005/N2-F-009 retired; other retained work ledgers W-001…W-015, W-017, W-018, W-023, N1-A-009, N2-F-001…N2-F-003, N2-F-011,
/// N2-F-012, N3-W-001…N3-W-005, N4-R-004; evidence #work). Units are stack counts. Sowing and harvested
/// yield are retained independently; retired crop-death cohort tracking is not collected.
/// </summary>
public static class WorkFamily
{
    public const string Name = "work";

    public const string HarvestUnits = "work.harvest.units";
    public const string MiningUnits = "work.mining.units";
    public const string CraftedUnits = "work.crafting.units";
    public const string Constructions = "work.construction.count";
    public const string BestQuality = "work.crafting.best_quality";
    public const string QualityBreakdown = "work.crafting.quality";
    public const string ConstructionMaterials = "work.construction.material_units";
    public const string Deconstructions = "work.deconstruction.count";
    public const string ConstructionFailures = "work.construction.failures";
    public const string Legendary = "work.crafting.quality.legendary";
    public const string Masterwork = "work.crafting.quality.masterwork";
    public const string BestPrice = "work.crafting.best_price";
    public const string Sculptures = "work.crafting.sculptures";
    public const string Sown_ = "work.crops.sown";
    public const string HarvestFailures = "work.harvest.failures";
    public const string MealsByDef = "work.cooking.by_def";
    public const string UniqueCraftedDefs = "work.crafting.unique_defs";
    public const string PodsLaunched_ = "transport.pods.launched";
    public const string DailyPeak = "work.crafting.daily_peak";
    public const string SownDefs = "work.crops.sown_defs";
    public const string HarvestByCrop = "work.harvest.by_crop";
    public const string TopCrop = "work.harvest.top_crop";
    public const string HarvestYearPeak = "work.harvest.year_peak";
    public const string BestCrafter = "work.crafting.best_worker";
    public const string BestHarvester = "work.harvest.best_worker";
    public const string BestBuilder = "work.construction.best_worker";
    public const string BestCook = "work.cooking.best_worker";
    public const string BestMiner = "work.mining.best_worker";
    public const string Repairs = "work.repair.completed";

    public const string NoQuality = "none";

    /// <summary>RimWorld.QualityCategory, worst to best.</summary>
    public static readonly IReadOnlyList<string> Qualities = new[] { "Awful", "Poor", "Normal", "Good", "Excellent", "Masterwork", "Legendary" };

    // Revision 1 is retained so existing counters for sow/harvest/other retained work metrics continue uninterrupted.
    // Legacy crop-loss accumulator keys are never emitted as public outputs.
    public static LiveFamily Family { get; } = new()
    {
        Name = Name, Revision = 1, Build = Build, Started = ColonyWorkAttribution.Started,
    };

    private const string Harvest = "harvest";            // Sum; By crop
    private const string HarvestByWorker = "harvest_by_worker";
    private const string HarvestByYear = "harvest_by_year";
    private const string Fails = "harvest_failed";
    private const string Mine = "mining";
    private const string MineByWorker = "mining_by_worker";
    private const string Craft = "crafting";             // N; By quality
    private const string CraftDefs = "crafted_defs";
    private const string CraftByWorker = "crafting_by_worker";
    private const string CraftByDay = "crafting_by_day";
    private const string Price = "unit_price";
    private const string Art = "art";
    private const string Meals = "meals";
    private const string CookByWorker = "cooking_by_worker";
    private const string Build_ = "construction";        // N; By material
    private const string BuildByWorker = "construction_by_worker";
    private const string Deconstruct = "deconstructed";
    private const string BuildFail = "construction_failed";
    private const string Sow = "sown";                   // N; By crop (distinct crops)
    private const string Pods = "pods";
    private const string Repair = "repairs";

    private static string Period(int tick, int ticks) => (tick / ticks).ToString(CultureInfo.InvariantCulture);

    /// <summary>A player worker's main harvest (QuestManager.Notify_PlantHarvested), of the plant the worker's job targets.</summary>
    public static void Harvested(FamilyState s, string workerId, string? plantId, string? cropDef, int units, int tick)
    {
        if (units <= 0)
            return;
        var a = s.Acc(Harvest);
        a.Sum = (a.Sum ?? 0) + units;
        s.CountBy(Harvest, cropDef ?? MetricKeys.UnknownBucket, units);
        s.CountBy(HarvestByWorker, workerId, units);
        s.CountBy(HarvestByYear, Period(tick, StatFormat.TicksPerDay * StatFormat.DaysPerYear), units);
    }

    public static void HarvestFailed(FamilyState s) => s.Count(Fails);

    public static void Mined(FamilyState s, string workerId, string def, int units)
    {
        if (units <= 0)
            return;
        var a = s.Acc(Mine);
        a.Sum = (a.Sum ?? 0) + units;
        s.CountBy(MineByWorker, workerId, units);
    }

    public static void Crafted(FamilyState s, string workerId, IEnumerable<CraftedThing> products, int tick)
    {
        foreach (var p in products)
        {
            if (p.Count <= 0)
                continue;
            s.Count(Craft, p.Count);
            s.CountBy(Craft, p.Quality ?? NoQuality, p.Count);
            s.Distinct(CraftDefs, p.Def);
            s.CountBy(CraftByWorker, workerId, p.Count);
            s.CountBy(CraftByDay, Period(tick, StatFormat.TicksPerDay), p.Count);
            s.Observe(Price, p.UnitMarketValue);
            if (p.Art)
                s.Count(Art, p.Count);
            if (p.Meal)
            {
                s.Count(Meals, p.Count);
                s.CountBy(Meals, p.Def, p.Count);
                s.CountBy(CookByWorker, workerId, p.Count);
            }
        }
    }

    /// <summary>A frame of the player was completed into a building, with the materials it held.</summary>
    public static void Constructed(FamilyState s, string? workerId, IReadOnlyDictionary<string, int> materials)
    {
        s.Count(Build_);
        foreach (var (def, n) in materials)
            if (n > 0)
                s.CountBy(Build_, def, n);
        if (workerId != null)
            s.CountBy(BuildByWorker, workerId);
    }

    public static void ConstructionFailed(FamilyState s) => s.Count(BuildFail);
    public static void Deconstructed(FamilyState s) => s.Count(Deconstruct);
    public static void Repaired(FamilyState s) => s.Count(Repair);

    public static void PodsLaunched(FamilyState s, int pods)
    {
        if (pods > 0)
            s.Count(Pods, pods);
    }

    public static void Sown(FamilyState s, string cropDef)
    {
        s.Count(Sow);
        s.CountBy(Sow, cropDef);
    }

    private static void Build(FamilyOutputContext c)
    {
        var s = c.State;
        var harvest = s.Peek(Harvest);
        c.Put(HarvestUnits, c.Value(integer: UtcTime.ClampToInt64(harvest?.Sum ?? 0)));
        c.PutBreakdown(HarvestByCrop, c.Counts(harvest), c.Value(integer: UtcTime.ClampToInt64(harvest?.Sum ?? 0), partial: harvest?.Overflow == true));
        var crops = harvest?.By?.Where(kv => kv.Key != MetricKeys.UnknownBucket).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        PutTopOf(c, crops, harvest?.Overflow == true, TopCrop);
        c.PutTop(HarvestByWorker, BestHarvester);
        c.PutCompletePeriodPeak(HarvestByYear, HarvestYearPeak, StatFormat.TicksPerDay * StatFormat.DaysPerYear);
        c.PutCount(Fails, HarvestFailures);
        c.Put(MiningUnits, c.Value(integer: UtcTime.ClampToInt64(s.Peek(Mine)?.Sum ?? 0)));
        c.PutTop(MineByWorker, BestMiner);

        var craft = s.Peek(Craft);
        c.Put(CraftedUnits, c.Value(integer: craft?.N ?? 0));
        c.PutBreakdown(QualityBreakdown, c.Counts(craft), c.Value(integer: craft?.N ?? 0, partial: craft?.Overflow == true));
        long Q(string q) => craft?.By != null && craft.By.TryGetValue(q, out var v) ? UtcTime.ClampToInt64(v) : 0;
        c.Put(Legendary, c.Value(integer: Q("Legendary")));
        c.Put(Masterwork, c.Value(integer: Q("Masterwork")));
        var best = Qualities.Select((q, i) => (q, i)).Where(x => Q(x.q) > 0).Select(x => (int?)x.i).Max();
        if (best is { } bi)
            c.PutBreakdown(BestQuality, new Dictionary<string, MetricValue> { [Qualities[bi]] = c.Value(integer: bi) }, c.Value(integer: bi));
        else
            c.Put(BestQuality, c.Value(coverage: MetricCoverage.NotApplicable));
        c.PutExtreme(Price, BestPrice, max: true);
        c.PutCount(Art, Sculptures);
        c.PutDistinct(CraftDefs, UniqueCraftedDefs);
        c.PutTop(CraftByWorker, BestCrafter);
        c.PutCompletePeriodPeak(CraftByDay, DailyPeak, StatFormat.TicksPerDay);
        var meals = s.Peek(Meals);
        c.PutBreakdown(MealsByDef, c.Counts(meals), c.Value(integer: meals?.N ?? 0, partial: meals?.Overflow == true));
        c.PutTop(CookByWorker, BestCook);

        var build = s.Peek(Build_);
        c.Put(Constructions, c.Value(integer: build?.N ?? 0));
        // The scalar is the material units of all types, the total the parent row has always shown; storing it gives the row
        // the family's measured range and coverage (#330). It is not a count of constructions (that is Constructions).
        var materials = c.Counts(build);
        c.PutBreakdown(ConstructionMaterials, materials,
            c.Value(integer: materials.Values.Sum(v => v.IntegerValue ?? 0), partial: build?.Overflow == true));
        c.PutTop(BuildByWorker, BestBuilder);
        c.PutCount(BuildFail, ConstructionFailures);
        c.PutCount(Deconstruct, Deconstructions);
        c.PutCount(Repair, Repairs);
        c.PutCount(Pods, PodsLaunched_);

        var sow = s.Peek(Sow);
        c.PutBreakdown(Sown_, c.Counts(sow), c.Value(integer: sow?.N ?? 0));
        c.Put(SownDefs, c.Value(integer: sow?.By?.Count ?? 0, partial: sow?.Overflow == true));

        // What colony workers did (harvests, mining, bills, sowing); construction and the rest are attributed to the building.
        ColonyWorkAttribution.WeakenMixed(c, HarvestUnits, HarvestByCrop, TopCrop, BestHarvester, HarvestYearPeak, HarvestFailures,
            MiningUnits, BestMiner, CraftedUnits, QualityBreakdown, Legendary, Masterwork, BestQuality, BestPrice, Sculptures,
            UniqueCraftedDefs, BestCrafter, DailyPeak, MealsByDef, BestCook, Sown_, SownDefs);
    }

    private static void PutTopOf(FamilyOutputContext c, Dictionary<string, double>? by, bool overflow, string key)
    {
        if (by is not { Count: > 0 })
        {
            c.Put(key, c.Value(coverage: MetricCoverage.NotApplicable));
            return;
        }
        var measured = by.Where(kv => double.IsFinite(kv.Value))
            .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        if (measured.Count == 0)
        {
            c.Put(key, c.Value(coverage: MetricCoverage.Unknown));
            return;
        }
        var partial = overflow || measured.Count != by.Count;
        var best = measured.Values.Max();
        var amount = UtcTime.ClampToInt64(Math.Round(best));
        var holders = measured.Where(kv => kv.Value == best).Select(kv => kv.Key).Order(StringComparer.Ordinal)
            .ToDictionary(k => k, _ => c.Value(integer: amount, partial: partial), StringComparer.Ordinal);
        c.PutBreakdown(key, holders, c.Value(integer: amount, partial: partial));
    }
}
