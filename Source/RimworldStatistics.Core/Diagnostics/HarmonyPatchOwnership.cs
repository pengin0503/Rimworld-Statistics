namespace RimworldStatistics.Core;

/// <summary>
/// One Harmony owner id this MOD declares. This is static data: nothing here loads Harmony, a game assembly or a patch.
/// The game side still installs the hooks; this record only lets Core check that the ids it would use are consistent and
/// that an inventory of patches observed elsewhere can be classified without guessing (T2-G-3 / Q7).
/// </summary>
/// <param name="HarmonyId">The exact string passed to <c>new Harmony(...)</c> on the game side.</param>
/// <param name="Scope">Stable name of the acquisition scope that owns the patch set.</param>
/// <param name="PackageId">Package whose content the scope reads; the MOD itself for unscoped patches.</param>
/// <param name="IsOptional">True when the scope is installed only while its optional MOD is present.</param>
public sealed record HarmonyOwnerDeclaration(string HarmonyId, string Scope, string PackageId, bool IsOptional);

/// <summary>A self-consistency problem in a declared Harmony owner manifest.</summary>
public sealed record HarmonyManifestIssue(string HarmonyId, string Problem);

/// <summary>
/// One patch reported by an inventory gathered outside Core (the game runtime is needed to gather it; that part is
/// deliberately not implemented here). Owner package ids may be null when the observer cannot attribute a patch.
/// </summary>
public sealed record ObservedHarmonyPatch(string HarmonyId, string PatchClass, string Target, string? OwnerPackageId);

public enum HarmonyConflictKind
{
    /// <summary>An id in our reserved namespace is in use but was never declared by this MOD.</summary>
    UndeclaredIdInOurNamespace,

    /// <summary>A patch carrying one of our ids claims a different owner package.</summary>
    ForeignOwnerOnOurId,

    /// <summary>One id is claimed by two or more different owner packages: unpatching by id would cross MODs.</summary>
    SharedIdBetweenOwners,
}

/// <summary>A classified collision; neither the inventory nor the classification patches or unpatches anything.</summary>
public sealed record HarmonyConflict(HarmonyConflictKind Kind, string HarmonyId, string PatchClass, string Detail);

/// <summary>
/// Core-side manifest and conflict classifier for this MOD's Harmony owner ids. The id list below is the read-only
/// mirror of the game-side <c>new Harmony(...)</c> call sites (verified by a Core test that scans the source tree when
/// the checkout is present). Keep this class free of Harmony references: it runs in Core tests without game assemblies.
/// </summary>
public static class HarmonyPatchOwnership
{
    /// <summary>The package id of this MOD, also the main (unscoped) Harmony id.</summary>
    public const string MainPackageId = "pengin0503.rimworldstatistics";

    /// <summary>All ids used by this MOD start with this reserved prefix.</summary>
    public const string IdPrefix = "pengin0503.";

    /// <summary>The single unscoped owner used for the always-on [HarmonyPatch] classes.</summary>
    public const string MainHarmonyId = MainPackageId;

    /// <summary>
    /// Every Harmony owner id the game side declares. Scoped ids keep optional collectors independent: one failed
    /// optional target can be rolled back without touching the main owner or another MOD's integration.
    /// </summary>
    public static IReadOnlyList<HarmonyOwnerDeclaration> Declared { get; } =
    [
        new(MainHarmonyId, "core", MainPackageId, IsOptional: false),
        new("pengin0503.rws.hospitalityaddon.visits", "hospitality.visits", "Orion.Hospitality", IsOptional: true),
        new("pengin0503.rws.hospitality.departures", "hospitality.departures", "Orion.Hospitality", IsOptional: true),
        new("pengin0503.rws.hospitality.trade", "hospitality.trade", "Orion.Hospitality", IsOptional: true),
        new("pengin0503.rws.hospitalityaddon.recruits", "hospitality.recruits", "Orion.Hospitality", IsOptional: true),
        new("pengin0503.rws.recruitmentaddon", "recruitment", "pengin0503.recruitment", IsOptional: true),
        new("pengin0503.rws.smartapparel.swaps", "smartapparel.swaps", "pengin0503.smartapparelupgrade", IsOptional: true),
        new("pengin0503.rws.smartappareladdon", "smartapparel.orders", "pengin0503.smartapparelupgrade", IsOptional: true),
        new("pengin0503.rws.vte.bank", "vte.bank", "VanillaExpanded.VanillaTradingExpanded", IsOptional: true),
        new("pengin0503.rws.vte.contract", "vte.contract", "VanillaExpanded.VanillaTradingExpanded", IsOptional: true),
    ];

    /// <summary>
    /// Checks a manifest without a game: ids must be namespaced and unique, scopes unique, the single core owner must
    /// use <see cref="MainHarmonyId"/>, and optional owners must name a package other than this MOD's own.
    /// </summary>
    public static IReadOnlyList<HarmonyManifestIssue> Validate(IEnumerable<HarmonyOwnerDeclaration> declarations)
    {
        ArgumentNullException.ThrowIfNull(declarations);
        var issues = new List<HarmonyManifestIssue>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var scopes = new HashSet<string>(StringComparer.Ordinal);
        var coreCount = 0;
        foreach (var declaration in declarations)
        {
            if (declaration is null)
            {
                issues.Add(new HarmonyManifestIssue("", "null declaration"));
                continue;
            }
            var id = declaration.HarmonyId ?? "";
            if (!id.StartsWith(IdPrefix, StringComparison.Ordinal))
                issues.Add(new HarmonyManifestIssue(id, "id is outside our reserved namespace"));
            if (id.Length == 0 || !ids.Add(id))
                issues.Add(new HarmonyManifestIssue(id, "empty or duplicate Harmony id"));
            var scope = declaration.Scope ?? "";
            if (scope.Length == 0 || !scopes.Add(scope))
                issues.Add(new HarmonyManifestIssue(id, "empty or duplicate scope"));
            var package = declaration.PackageId ?? "";
            if (package.Length == 0)
                issues.Add(new HarmonyManifestIssue(id, "empty owner package id"));
            if (declaration.IsOptional && string.Equals(package, MainPackageId, StringComparison.OrdinalIgnoreCase))
                issues.Add(new HarmonyManifestIssue(id, "optional scope claims this MOD's own package"));
            if (!declaration.IsOptional)
            {
                coreCount++;
                if (!string.Equals(id, MainHarmonyId, StringComparison.Ordinal))
                    issues.Add(new HarmonyManifestIssue(id, "the unscoped owner must use the main Harmony id"));
            }
        }
        if (coreCount != 1)
            issues.Add(new HarmonyManifestIssue(MainHarmonyId, $"expected exactly one unscoped owner, found {coreCount}"));
        return issues;
    }

    /// <summary>
    /// Classifies an externally supplied patch inventory against <see cref="Declared"/>. Id reuse across owners and a
    /// foreign owner on one of our ids are conflicts; a new id under our prefix is a manifest drift signal. Missing
    /// optional ids are not conflicts: their MODs may simply be absent. Results are ordered deterministically.
    /// </summary>
    public static IReadOnlyList<HarmonyConflict> Classify(IEnumerable<ObservedHarmonyPatch> observed)
    {
        ArgumentNullException.ThrowIfNull(observed);
        var declared = Declared.ToDictionary(d => d.HarmonyId, StringComparer.Ordinal);
        var ownersById = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var conflicts = new List<HarmonyConflict>();
        foreach (var patch in observed)
        {
            if (patch is null)
                continue;
            var id = patch.HarmonyId ?? "";
            var owner = patch.OwnerPackageId ?? "";
            if (!ownersById.TryGetValue(id, out var owners))
                ownersById.Add(id, owners = new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            if (owner.Length > 0)
                owners.Add(owner);

            if (id.StartsWith(IdPrefix, StringComparison.Ordinal) && !declared.ContainsKey(id))
                conflicts.Add(new HarmonyConflict(HarmonyConflictKind.UndeclaredIdInOurNamespace, id, patch.PatchClass ?? "",
                    "id appears in the observed inventory but not in the manifest"));
            if (declared.TryGetValue(id, out var ours)
                && owner.Length > 0
                && !string.Equals(owner, ours.PackageId, StringComparison.OrdinalIgnoreCase))
                conflicts.Add(new HarmonyConflict(HarmonyConflictKind.ForeignOwnerOnOurId, id, patch.PatchClass ?? "",
                    "observed owner " + owner + " differs from declared owner " + ours.PackageId));
        }
        foreach (var (id, owners) in ownersById)
            if (owners.Count > 1)
                conflicts.Add(new HarmonyConflict(HarmonyConflictKind.SharedIdBetweenOwners, id, "",
                    "id claimed by " + string.Join(", ", owners.OrderBy(o => o, StringComparer.Ordinal))));
        return conflicts.OrderBy(c => c.HarmonyId, StringComparer.Ordinal)
            .ThenBy(c => c.Kind).ThenBy(c => c.PatchClass, StringComparer.Ordinal).ToArray();
    }
}
