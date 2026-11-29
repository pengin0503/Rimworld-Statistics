using System.Text;
using System.Text.Json.Nodes;
using RimworldStatistics.Core.Tests.Fixtures;

namespace RimworldStatistics.Core.Tests;

/// <summary>
/// Q4: regression fixtures for the two migrations still supported by the production code —
/// a schema-1 <c>profile.json</c> (numeric expansion design §2) and a save written by an older game version.
/// Neither fixture is a real player's data; both are synthetic and checked in as test code.
/// </summary>
public sealed class MigrationRegressionTests
{
    private static readonly DateTime Now = new(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// A schema-1 profile fixture: every v1 record family carries content, plus unknown fields whose bytes must survive
    /// the first schema-2 write. There are no <c>metricObservations</c> or <c>modMetricDescriptors</c> fields: schema 2
    /// added them, so a v1 file has none.
    /// </summary>
    private const string V1Profile = """
        {
          "schemaVersion": 1,
          "saveObservations": [ {
            "fileName": "legacy.rws",
            "fileSize": 4096,
            "lastWriteUtc": "2025-04-05T06:07:08Z",
            "readerVersion": 3,
            "status": "ok",
            "gameVersion": "1.6.4566 rev607",
            "modCount": 2,
            "identity": {
              "seedString": "legacy-seed", "persistentRandomValue": 123456789, "startingTile": "100200,0",
              "gameStartAbsTick": 1000, "firstWealthBits": 1065353216, "startingPawnIds": [ "Thing_Human1" ],
              "legacyIdentityNote": "keep"
            },
            "values": {
              "ticksGame": 60000, "realPlayTime": 1234.5, "numRaidsEnemy": 2, "numThreatsQueued": 1,
              "colonistsKilled": 3, "colonistsLaunched": 0, "greatestPopulation": 7,
              "wealthMax": 20000.0, "wealthLast": 18000.0, "wealthPoints": 3, "legacyValueNote": 5
            },
            "endingTraces": [ "ship" ],
            "explainedTraces": [ "royalAscent" ],
            "lineage": [ { "type": "ship", "ordinal": 0, "ticksGame": 59000 } ],
            "display": {
              "factionName": "旧共同体", "worldName": "旧世界", "scenario": "不時着", "storyteller": "Cassandra",
              "difficulty": "Rough", "permadeath": true, "legacyDisplayNote": true
            },
            "permanentTales": [ { "kind": "marriage", "id": 7, "ticksGame": 1234 } ],
            "permanentTalesDroppedThroughTick": 5000,
            "legacyObservationNote": "keep"
          } ],
          "liveCampaigns": [ {
            "campaignId": "legacy-campaign",
            "identity": { "seedString": "legacy-seed" },
            "max": { "ticksGame": 60000 },
            "latest": { "ticksGame": 60000 },
            "display": { "worldName": "旧世界" },
            "lastSavedUtc": "2025-04-05T06:07:08Z",
            "gameVersions": [ "1.5.4104 rev435", "1.6.4566 rev607" ],
            "legacyCampaignNote": "keep"
          } ],
          "endingEvents": [ {
            "campaignId": "legacy-campaign", "type": "ship", "ordinal": 0, "source": "live",
            "ticksGame": 600000, "realTimeUtc": "2025-04-06T00:00:00Z", "departed": 3, "legacyEndingNote": true
          } ],
          "userDecisions": {
            "excludedCampaignKeys": [ "fp:0011" ], "manualMerges": [ [ "fp:aa", "fp:bb" ] ],
            "manualSplits": [ [ "fp:cc", "fp:dd" ] ], "legacyDecisionNote": 9
          },
          "colonyKeys": [ {
            "key": "fp:0011", "fingerprintHash": "0011", "startingPawnIds": [ "Thing_Human1" ], "legacyKeyNote": "keep"
          } ],
          "importState": { "lastScanUtc": "2025-04-07T00:00:00Z", "legacyImportNote": "keep" },
          "legacyTopLevelNote": { "kept": true }
        }
        """;

    private static void AssertV1DataSurvived(Profile p)
    {
        var o = Assert.Single(p.SaveObservations);
        Assert.Equal(("legacy.rws", 4096L, ObservationStatus.Ok, "1.6.4566 rev607", 2),
            (o.FileName, o.FileSize, o.Status, o.GameVersion, o.ModCount));
        Assert.Equal(new DateTime(2025, 4, 5, 6, 7, 8, DateTimeKind.Utc), o.LastWriteUtc);
        Assert.Equal(3, o.ReaderVersion);
        Assert.Equal(("legacy-seed", 123456789, "100200,0", 1000, 1065353216u),
            (o.Identity.SeedString, o.Identity.PersistentRandomValue, o.Identity.StartingTile,
             o.Identity.GameStartAbsTick, o.Identity.FirstWealthBits));
        Assert.Equal(new[] { "Thing_Human1" }, o.Identity.StartingPawnIds);
        Assert.Equal((60000, 1234.5, 2, 1, 3, 0, 7, 20000.0, 18000.0, 3),
            (o.Values.TicksGame, o.Values.RealPlayTime, o.Values.NumRaidsEnemy, o.Values.NumThreatsQueued,
             o.Values.ColonistsKilled, o.Values.ColonistsLaunched, o.Values.GreatestPopulation,
             o.Values.WealthMax, o.Values.WealthLast, o.Values.WealthPoints));
        Assert.Equal(new[] { EndingType.Ship }, o.EndingTraces);
        Assert.Equal(new[] { EndingType.RoyalAscent }, o.ExplainedTraces);
        Assert.Equal(new[] { new LineageEntry(EndingType.Ship, 0, 59000) }, o.Lineage);
        Assert.Equal(("旧共同体", "旧世界", "不時着", "Cassandra", "Rough", true),
            (o.Display.FactionName, o.Display.WorldName, o.Display.Scenario, o.Display.Storyteller,
             o.Display.Difficulty, o.Display.Permadeath));
        Assert.Equal(new[] { new PermanentTaleFact(PermanentTaleKind.Marriage, 7, 1234) }, o.PermanentTales);
        Assert.Equal(5000, o.PermanentTalesDroppedThroughTick);

        var c = Assert.Single(p.LiveCampaigns);
        Assert.Equal("legacy-campaign", c.CampaignId);
        Assert.Equal("legacy-seed", c.Identity.SeedString);
        Assert.Equal((60000, 60000), (c.Max.TicksGame, c.Latest.TicksGame));
        Assert.Equal("旧世界", c.Display.WorldName);
        Assert.Equal(new[] { "1.5.4104 rev435", "1.6.4566 rev607" }, c.GameVersions);

        var e = Assert.Single(p.EndingEvents);
        Assert.Equal(("legacy-campaign", EndingType.Ship, 0, EndingSource.Live, 600000, 3),
            (e.CampaignId, e.Type, e.Ordinal, e.Source, e.TicksGame, e.Departed));
        Assert.Equal(new DateTime(2025, 4, 6, 0, 0, 0, DateTimeKind.Utc), e.RealTimeUtc);
        Assert.Equal(new[] { "fp:0011" }, p.UserDecisions.ExcludedCampaignKeys);
        Assert.Equal(new[] { "fp:aa", "fp:bb" }, Assert.Single(p.UserDecisions.ManualMerges));
        Assert.Equal(new[] { "fp:cc", "fp:dd" }, Assert.Single(p.UserDecisions.ManualSplits));
        var key = Assert.Single(p.ColonyKeys);
        Assert.Equal(("fp:0011", "0011"), (key.Key, key.FingerprintHash));
        Assert.Equal(new[] { "Thing_Human1" }, key.StartingPawnIds);
        Assert.Equal(new DateTime(2025, 4, 7, 0, 0, 0, DateTimeKind.Utc), p.ImportState.LastScanUtc);
        Assert.Empty(p.MetricObservations);   // schema 1 predates numeric observations
    }

    [Fact]
    public void Schema1Profile_LoadsIntoSchema2_AndResaveKeepsEveryLegacyRecord()
    {
        using var dir = new TempDir();
        var path = dir.File("profile.json");
        File.WriteAllText(path, V1Profile);
        var store = new ProfileStore(dir.Path);

        var loaded = store.Load(Now);
        Assert.Equal((ProfileLoadSource.Primary, false), (loaded.Source, loaded.ReadOnly));
        Assert.Equal(2, loaded.Profile.SchemaVersion);   // in-memory upgrade; the file is untouched until a write
        Assert.Equal(V1Profile, File.ReadAllText(path));
        Assert.False(File.Exists(dir.File(ProfileStore.V1CopyFileName)));
        AssertV1DataSurvived(loaded.Profile);

        store.Save(loaded.Profile);

        Assert.Equal(V1Profile, File.ReadAllText(dir.File(ProfileStore.V1CopyFileName)));
        var written = JsonNode.Parse(File.ReadAllText(path))!;
        Assert.Equal(2, (int)written["schemaVersion"]!);
        Assert.True((bool)written["legacyTopLevelNote"]!["kept"]!);
        var so = written["saveObservations"]![0]!;
        Assert.Equal("keep", (string)so["legacyObservationNote"]!);
        Assert.Equal("keep", (string)so["identity"]!["legacyIdentityNote"]!);
        Assert.Equal(5, (int)so["values"]!["legacyValueNote"]!);
        Assert.True((bool)so["display"]!["legacyDisplayNote"]!);
        Assert.Equal("keep", (string)written["liveCampaigns"]![0]!["legacyCampaignNote"]!);
        Assert.True((bool)written["endingEvents"]![0]!["legacyEndingNote"]!);
        Assert.Equal(9, (int)written["userDecisions"]!["legacyDecisionNote"]!);
        Assert.Equal("keep", (string)written["colonyKeys"]![0]!["legacyKeyNote"]!);
        Assert.Equal("keep", (string)written["importState"]!["legacyImportNote"]!);

        var reopened = new ProfileStore(dir.Path).Load(Now);
        Assert.Equal((ProfileLoadSource.Primary, false), (reopened.Source, reopened.ReadOnly));
        AssertV1DataSurvived(reopened.Profile);
    }

    [Fact]
    public void OlderGameSave_ImportsIntoSchema1Profile_AndSurvivesSchema2Resave()
    {
        using var dir = new TempDir();
        var saves = dir.File("saves");
        Directory.CreateDirectory(saves);
        File.WriteAllBytes(Path.Combine(saves, "old.rws"), new SaveXmlBuilder()
            .Meta("1.5.4104 rev435", mods: 2)
            .Info(realPlay: 600f, tile: "221529", pawns: "Thing_Human1,Thing_Human2")
            .Tick(ticksGame: 120000, start: 1000)
            .World(seed: "legacy-seed", prv: 42)
            .Scenario("不時着").Storyteller("Cassandra", "Rough")
            .Stats(raids: 2, threats: 1, killed: 3, launched: 0, greatestPop: 7)
            .WealthTotal(1000f, 2000f, 1500f)
            .Build());
        var profile = dir.File("profile");
        Directory.CreateDirectory(profile);
        const string oldProfile = """
            { "schemaVersion": 1, "saveObservations": [], "liveCampaigns": [], "endingEvents": [],
              "userDecisions": { "excludedCampaignKeys": [], "manualMerges": [], "manualSplits": [] },
              "colonyKeys": [], "importState": { "lastScanUtc": "2025-04-01T00:00:00Z" } }
            """;
        File.WriteAllText(Path.Combine(profile, "profile.json"), oldProfile);

        var session = new ProfileSession(new ProfileStore(profile), () => Now);
        var result = new ImportEngine(new SaveReader()).Run(saves, session, null, CancellationToken.None);
        session.Flush();

        Assert.Equal((1, 0), (result.Read, result.Failed));
        var imported = Assert.Single(session.Read(p => p.SaveObservations));
        Assert.Equal(ObservationStatus.Ok, imported.Status);
        Assert.Equal("1.5.4104 rev435", imported.GameVersion);
        Assert.Equal(("legacy-seed", "221529,0", 42, 120000, 1000, 2, 7),
            (imported.Identity.SeedString, imported.Identity.StartingTile, imported.Identity.PersistentRandomValue,
             imported.Values.TicksGame, imported.Identity.GameStartAbsTick,
             imported.Values.NumRaidsEnemy, imported.Values.GreatestPopulation));
        Assert.Equal("legacy-seed", session.Read(p => p.MetricObservations.Single().Identity.SeedString));

        var written = JsonNode.Parse(File.ReadAllText(Path.Combine(profile, "profile.json")))!;
        Assert.Equal(2, (int)written["schemaVersion"]!);
        Assert.Equal(oldProfile, File.ReadAllText(Path.Combine(profile, ProfileStore.V1CopyFileName)));
        Assert.Equal("old.rws", (string)written["saveObservations"]![0]!["fileName"]!);
        Assert.Single(written["metricObservations"]!.AsArray());

        var reopened = new ProfileSession(new ProfileStore(profile), () => Now);
        var again = Assert.Single(reopened.Read(p => p.SaveObservations));
        Assert.Equal((imported.FileName, imported.GameVersion, imported.Values.TicksGame, imported.Identity.FingerprintHash()),
            (again.FileName, again.GameVersion, again.Values.TicksGame, again.Identity.FingerprintHash()));
        Assert.Single(reopened.Read(p => p.MetricObservations));
    }

    [Fact]
    public void Schema1Backup_RestoresAndMigratesToSchema2WithoutLosingRecords()
    {
        using var backups = new TempDir();
        using var data = new TempDir();
        const string v1 = """
            {"schemaVersion":1,"saveObservations":[{"fileName":"a.rws","fileSize":10,
             "lastWriteUtc":"2026-11-01T00:00:00Z","readerVersion":3,"status":"ok",
             "identity":{"seedString":"s","startingTile":"1,0","firstWealthBits":1},"values":{"ticksGame":60000}}],
             "liveCampaigns":[],"endingEvents":[]}
            """;

        var info = ProfileBackup.Create(new BackupSource(Encoding.UTF8.GetBytes(v1), null, null),
            backups.Path, new BackupMetadata(Now, "2.1.0", "legacy schema 1"));
        var validation = ProfileBackup.Validate(info.Path, Profile.CurrentSchemaVersion);
        Assert.True(validation.Ok);
        Assert.Equal(1, validation.Manifest!.ProfileSchemaVersion);

        // Restore puts back the exact old bytes; Load then performs the in-memory schema upgrade.
        ProfileBackup.Restore(info.Path, data.Path);
        Assert.Equal(v1, File.ReadAllText(Path.Combine(data.Path, "profile.json")));
        var store = new ProfileStore(data.Path);
        var loaded = store.Load(Now);
        Assert.Equal((ProfileLoadSource.Primary, false), (loaded.Source, loaded.ReadOnly));
        Assert.Equal(2, loaded.Profile.SchemaVersion);
        var observation = Assert.Single(loaded.Profile.SaveObservations);
        Assert.Equal(("a.rws", 3, 60000), (observation.FileName, observation.ReaderVersion, observation.Values.TicksGame));

        loaded.Profile.ImportState.LastScanUtc = Now;
        store.Save(loaded.Profile);
        Assert.Equal(v1, File.ReadAllText(Path.Combine(data.Path, ProfileStore.V1CopyFileName)));
        var written = JsonNode.Parse(File.ReadAllText(store.ProfilePath))!;
        Assert.Equal(2, (int)written["schemaVersion"]!);
        Assert.Equal("a.rws", (string)written["saveObservations"]![0]!["fileName"]!);
        var reopened = new ProfileStore(data.Path).Load(Now);
        Assert.Equal("a.rws", Assert.Single(reopened.Profile.SaveObservations).FileName);
    }
}
