using System.Text.RegularExpressions;

namespace RimworldStatistics.Core.Tests.Diagnostics;

/// <summary>
/// Core-only part of the Harmony conflict self-check (T2-G-3 / Q7): manifest consistency and collision classification.
/// Gathering the real patch inventory needs a running game and Harmony; that remains game-side work and is not tested here.
/// </summary>
[Trait("Category", "Contract")]
public sealed class HarmonyPatchOwnershipTests
{
    [Fact]
    public void DeclaredOwnersAreInternallyConsistent()
        => Assert.Empty(HarmonyPatchOwnership.Validate(HarmonyPatchOwnership.Declared));

    [Fact]
    public void ValidationRejectsDriverProblems()
    {
        var bad = new[]
        {
            new HarmonyOwnerDeclaration("other.mod.patch", "core", HarmonyPatchOwnership.MainPackageId, false),
            new HarmonyOwnerDeclaration("pengin0503.rws.scope", "", "", true),
            new HarmonyOwnerDeclaration("pengin0503.rws.scope", "scope", HarmonyPatchOwnership.MainPackageId, true),
            new HarmonyOwnerDeclaration("pengin0503.rimworldstatistics", "also-core", "other.mod", false),
            new HarmonyOwnerDeclaration("pengin0503.rws.scope", "scope", "other.mod", true),
        };
        var issues = HarmonyPatchOwnership.Validate(bad).Select(i => i.Problem).ToArray();
        Assert.Contains("id is outside our reserved namespace", issues);
        Assert.Contains("empty or duplicate scope", issues);
        Assert.Contains("empty owner package id", issues);
        Assert.Contains("optional scope claims this MOD's own package", issues);
        Assert.Contains("the unscoped owner must use the main Harmony id", issues);
        Assert.Contains("empty or duplicate Harmony id", issues);
        Assert.Contains("expected exactly one unscoped owner, found 2", issues);
    }

    [Fact]
    public void ClassificationFlagsForeignOwnersSharedIdsAndUndeclaredNamespacedIds()
    {
        var observed = new[]
        {
            new ObservedHarmonyPatch(HarmonyPatchOwnership.MainHarmonyId, "OurSavePatch", "Game:Save", HarmonyPatchOwnership.MainPackageId),
            new ObservedHarmonyPatch(HarmonyPatchOwnership.MainHarmonyId, "ForeignPatch", "Game:Save", "other.mod"),
            new ObservedHarmonyPatch("pengin0503.rws.vte.bank", "BankPatch", "Bank:Deposit", "VanillaExpanded.VanillaTradingExpanded"),
            new ObservedHarmonyPatch("pengin0503.rws.not_declared", "NewPatch", "Game:Save", HarmonyPatchOwnership.MainPackageId),
            new ObservedHarmonyPatch("other.mod.patches", "ForeignOnly", "Game:Save", "other.mod"),
            // Re-seeing the same patch is normal (several methods carry one Harmony id).
            new ObservedHarmonyPatch(HarmonyPatchOwnership.MainHarmonyId, "OurSavePatch", "Game:Load", HarmonyPatchOwnership.MainPackageId),
        };
        var conflicts = HarmonyPatchOwnership.Classify(observed);
        Assert.Equal(3, conflicts.Count);
        Assert.Equal(HarmonyConflictKind.ForeignOwnerOnOurId,
            Assert.Single(conflicts, c => c.PatchClass == "ForeignPatch").Kind);
        Assert.Equal(HarmonyConflictKind.UndeclaredIdInOurNamespace,
            Assert.Single(conflicts, c => c.PatchClass == "NewPatch").Kind);
        var shared = Assert.Single(conflicts, c => c.Kind == HarmonyConflictKind.SharedIdBetweenOwners);
        Assert.Equal(HarmonyPatchOwnership.MainHarmonyId, shared.HarmonyId);
        Assert.Contains("other.mod", shared.Detail);
    }

    [Fact]
    public void ClassificationIgnoresUnrelatedIdsAndAbsentOptionalScopes()
    {
        var observed = new[]
        {
            new ObservedHarmonyPatch("other.mod.patches", "A", "Game:Save", "other.mod"),
            new ObservedHarmonyPatch("another.mod.patches", "B", "Game:Save", "another.mod"),
            new ObservedHarmonyPatch("pengin0503.rws.hospitality.trade", "C", "Trade:Complete", "Orion.Hospitality"),
        };
        Assert.Empty(HarmonyPatchOwnership.Classify(observed));
        Assert.Empty(HarmonyPatchOwnership.Classify([]));
    }

    [Fact]
    public void ManifestMirrorsEveryGameSideHarmonyIdCallSite()
    {
        var root = RepositoryRoot();
        if (root is null)
            Assert.Skip("Source tree not present next to the test binaries; manifest drift needs a checkout.");
        var source = Path.Combine(root!, "Source", "RimworldStatistics");
        var pattern = new Regex("new\\s+(?:HarmonyLib\\.)?Harmony\\(\\s*\"([^\"]+)\"|HarmonyId\\s*=\\s*\"([^\"]+)\"",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories))
            foreach (Match match in pattern.Matches(File.ReadAllText(file)))
                used.Add(match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value);
        Assert.NotEmpty(used);
        Assert.Equal(HarmonyPatchOwnership.Declared.Select(d => d.HarmonyId).OrderBy(id => id, StringComparer.Ordinal),
            used.OrderBy(id => id, StringComparer.Ordinal));
    }

    private static string? RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && dir is not null; i++, dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "RimworldStatistics.sln"))
                && Directory.Exists(Path.Combine(dir.FullName, "Source", "RimworldStatistics")))
                return dir.FullName;
        return null;
    }
}
