using System.Text.Json.Nodes;
using RimworldStatistics.Core.Tests.Fixtures;

namespace RimworldStatistics.Core.Tests;

/// <summary>
/// Q15 for the profile reader: wrong JSON types, overflowing numbers, deep nesting and truncated/empty files must be
/// treated as an unreadable primary (set aside, empty profile) rather than escaping as an unhandled exception.
/// </summary>
public sealed class ProfileStoreFuzzTests
{
    private static readonly DateTime Now = new(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc);

    public static TheoryData<string> MalformedProfiles => new()
    {
        "",
        "  \r\n\t ",
        """{ "schemaVersion": 1, "saveObservations": "not-an-array" }""",
        """{ "schemaVersion": 1, "saveObservations": [ 42 ] }""",
        """{ "schemaVersion": 1, "saveObservations": [ { "identity": { "startingPawnIds": "not-an-array" } } ] }""",
        """{ "schemaVersion": 1, "importState": [] }""",
        """{ "schemaVersion": 1, "userDecisions": { "excludedCampaignKeys": 5 } }""",
        """{ "schemaVersion": 1, "saveObservations": [ { "fileSize": 1e999 } ] }""",
        """{ "schemaVersion": "one" }""",
        """{ "schemaVersion": 99999999999999999999 }""",
        """{ "schemaVersion": 1, "saveObservations": [""",
        string.Concat(Enumerable.Repeat("{\"a\":", 100)) + "1" + new string('}', 100),
    };

    [Theory]
    [MemberData(nameof(MalformedProfiles))]
    public void MalformedPrimary_IsSetAsideAndStartsEmpty_WithoutThrowing(string json)
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("profile.json"), json);
        var store = new ProfileStore(dir.Path);

        var loaded = store.Load(Now);

        Assert.Equal(ProfileLoadSource.Empty, loaded.Source);
        Assert.NotNull(loaded.CorruptFileRenamedTo);
        Assert.False(loaded.ReadOnly);
        Assert.NotNull(loaded.Profile);
        Assert.Empty(loaded.Profile.SaveObservations);
        Assert.Empty(loaded.Profile.MetricObservations);

        // A fresh empty profile can still be written after the bad file was set aside.
        store.Save(new Profile());
        Assert.Equal(2, (int)JsonNode.Parse(File.ReadAllText(store.ProfilePath))!["schemaVersion"]!);
    }

    [Fact]
    public void WrongTypedMetrics_AreQuarantinedInsteadOfThrowing()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("profile.json"),
            """{ "schemaVersion": 1, "metricObservations": [ { "source": "saveFile", "metrics": "not-an-object" } ] }""");
        var store = new ProfileStore(dir.Path);

        var loaded = store.Load(Now);

        Assert.Equal(ProfileLoadSource.Primary, loaded.Source);
        Assert.False(loaded.ReadOnly);
        Assert.True(Assert.Single(loaded.Profile.MetricObservations).IsQuarantined);
        store.Save(loaded.Profile);   // the set-aside observation is written back, not lost
        Assert.Single(JsonNode.Parse(File.ReadAllText(store.ProfilePath))!["metricObservations"]!.AsArray());
    }

    [Fact]
    public void WrongTypedPrimary_FallsBackToTheBackupAndKeepsItsData()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("profile.json"), """{ "schemaVersion": 1, "saveObservations": "oops" }""");
        File.WriteAllText(dir.File("profile.json.bak1"), """
            { "schemaVersion": 2, "saveObservations": [ { "fileName": "good.rws", "status": "ok" } ] }
            """);

        var store = new ProfileStore(dir.Path);
        var loaded = store.Load(Now);

        Assert.Equal(ProfileLoadSource.Backup1, loaded.Source);
        Assert.False(loaded.ReadOnly);
        Assert.Equal("good.rws", Assert.Single(loaded.Profile.SaveObservations).FileName);
        Assert.NotNull(loaded.CorruptFileRenamedTo);
    }
}
