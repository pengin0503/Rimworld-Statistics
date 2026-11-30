using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using RimworldStatistics.Core.Tests.Fixtures;

namespace RimworldStatistics.Core.Tests;

/// <summary>T2-E-1: per-colony memo/tags data model, storage round trip, migration and validation limits.</summary>
public sealed class ColonyMemoTagsTests
{
    private static readonly DateTime Now = new(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void MemoAndTags_RoundTripThroughProfileStore_AndUseCamelCaseJson()
    {
        using var dir = new TempDir();
        var store = new ProfileStore(dir.Path);
        const string memo = "殖民地的記録\n冬季に備えて — 「引用」 & <タグ>";
        var profile = new Profile();
        Assert.True(ColonyMemoTags.SetMemo(profile, "fp:0011", memo).Ok);
        Assert.True(ColonyMemoTags.SetTags(profile, "fp:0011", new[] { "食料", "defense", "優先" }).Ok);
        Assert.True(ColonyMemoTags.SetMemo(profile, "id:other", "").Ok);
        Assert.True(ColonyMemoTags.AddTag(profile, "id:other", "other").Ok);

        store.Save(profile);

        var node = JsonNode.Parse(File.ReadAllText(store.ProfilePath))!;
        var entries = node["colonyMemoTags"]!.AsArray();
        Assert.Equal(2, entries.Count);
        Assert.Equal("fp:0011", (string)entries[0]!["key"]!);
        Assert.Equal(memo, (string)entries[0]!["memo"]!);
        Assert.Equal(new[] { "食料", "defense", "優先" }, entries[0]!["tags"]!.AsArray().Select(t => (string)t!));
        Assert.Equal("", (string)entries[1]!["memo"]!);

        var loaded = new ProfileStore(dir.Path).Load(Now);
        Assert.Equal(2, loaded.Profile.ColonyMemoTags.Count);
        Assert.Equal(memo, ColonyMemoTags.Find(loaded.Profile, "fp:0011")!.Memo);
        Assert.Equal(new[] { "食料", "defense", "優先" }, ColonyMemoTags.Find(loaded.Profile, "fp:0011")!.Tags);
        Assert.Equal("", ColonyMemoTags.Find(loaded.Profile, "id:other")!.Memo);
        Assert.Equal(new[] { "other" }, ColonyMemoTags.Find(loaded.Profile, "id:other")!.Tags);
        Assert.True(ColonyMemoTags.Validate(loaded.Profile).Ok);

        // A second save/load of the same profile is stable (no duplicated or reordered entries).
        new ProfileStore(dir.Path).Save(loaded.Profile);
        var again = new ProfileStore(dir.Path).Load(Now);
        Assert.True(JsonNode.DeepEquals(node["colonyMemoTags"],
            JsonNode.Parse(File.ReadAllText(store.ProfilePath))!["colonyMemoTags"]));
        Assert.Equal(memo, ColonyMemoTags.Find(again.Profile, "fp:0011")!.Memo);
    }

    /// <summary>A full v2.1-format schema-2 profile, including unknown fields that the next save must keep byte-for-byte in value.</summary>
    private const string V21Profile = """
        {
          "schemaVersion": 2,
          "saveObservations": [ {
            "fileName": "v21.rws", "fileSize": 4096, "lastWriteUtc": "2025-04-05T06:07:08Z",
            "readerVersion": 3, "status": "ok", "gameVersion": "1.6.4566 rev607", "modCount": 2,
            "identity": { "seedString": "v21-seed", "startingTile": "100200,0", "legacyIdentityNote": "keep" },
            "values": { "ticksGame": 60000, "wealthLast": 18000.0, "legacyValueNote": 5 },
            "display": { "worldName": "旧世界", "legacyDisplayNote": true },
            "legacyObservationNote": "keep"
          } ],
          "liveCampaigns": [ { "campaignId": "v21-campaign", "identity": { "seedString": "v21-seed" },
            "max": { "ticksGame": 60000 }, "legacyCampaignNote": "keep" } ],
          "endingEvents": [ { "campaignId": "v21-campaign", "type": "ship", "ordinal": 0,
            "source": "live", "ticksGame": 600000, "legacyEndingNote": true } ],
          "userDecisions": { "excludedCampaignKeys": [ "fp:0011" ], "legacyDecisionNote": 9 },
          "colonyKeys": [ { "key": "fp:0011", "fingerprintHash": "0011", "legacyKeyNote": "keep" } ],
          "importState": { "lastScanUtc": "2025-04-07T00:00:00Z", "legacyImportNote": "keep" },
          "metricObservations": [],
          "legacyTopLevelNote": { "kept": true }
        }
        """;

    [Fact]
    public void V21FormatProfile_LoadsWithEmptyMemoTags_AndResavesLosslessly()
    {
        using var dir = new TempDir();
        var path = dir.File("profile.json");
        File.WriteAllText(path, V21Profile);
        var store = new ProfileStore(dir.Path);

        var loaded = store.Load(Now);
        Assert.Equal((ProfileLoadSource.Primary, false), (loaded.Source, loaded.ReadOnly));
        Assert.Equal(2, loaded.Profile.SchemaVersion);
        Assert.Empty(loaded.Profile.ColonyMemoTags);
        Assert.Null(ColonyMemoTags.Find(loaded.Profile, "fp:0011"));
        Assert.True(ColonyMemoTags.Validate(loaded.Profile).Ok);
        Assert.Equal(V21Profile, File.ReadAllText(path));   // load never writes

        store.Save(loaded.Profile);

        var written = JsonNode.Parse(File.ReadAllText(path))!;
        Assert.Equal(2, (int)written["schemaVersion"]!);
        Assert.Empty(written["colonyMemoTags"]!.AsArray());
        Assert.Equal("v21.rws", (string)written["saveObservations"]![0]!["fileName"]!);
        Assert.Equal("keep", (string)written["saveObservations"]![0]!["legacyObservationNote"]!);
        Assert.Equal("keep", (string)written["saveObservations"]![0]!["identity"]!["legacyIdentityNote"]!);
        Assert.Equal(5, (int)written["saveObservations"]![0]!["values"]!["legacyValueNote"]!);
        Assert.True((bool)written["saveObservations"]![0]!["display"]!["legacyDisplayNote"]!);
        Assert.Equal("keep", (string)written["liveCampaigns"]![0]!["legacyCampaignNote"]!);
        Assert.True((bool)written["endingEvents"]![0]!["legacyEndingNote"]!);
        Assert.Equal(9, (int)written["userDecisions"]!["legacyDecisionNote"]!);
        Assert.Equal("keep", (string)written["colonyKeys"]![0]!["legacyKeyNote"]!);
        Assert.Equal("keep", (string)written["importState"]!["legacyImportNote"]!);
        Assert.True((bool)written["legacyTopLevelNote"]!["kept"]!);

        var reopened = new ProfileStore(dir.Path).Load(Now);
        Assert.Empty(reopened.Profile.ColonyMemoTags);
        Assert.Equal("v21.rws", Assert.Single(reopened.Profile.SaveObservations).FileName);
        Assert.Equal("旧世界", Assert.Single(reopened.Profile.SaveObservations).Display.WorldName);
        Assert.Equal(new[] { "fp:0011" }, reopened.Profile.UserDecisions.ExcludedCampaignKeys);
    }

    [Fact]
    public void Schema1Fixture_LoadsWithEmptyMemoTags_AndResaveKeepsTheOriginalBytes()
    {
        using var dir = new TempDir();
        const string v1 = """
            {"schemaVersion":1,"saveObservations":[{"fileName":"a.rws","fileSize":10,
             "lastWriteUtc":"2026-11-01T00:00:00Z","readerVersion":3,"status":"ok",
             "identity":{"seedString":"s","startingTile":"1,0","firstWealthBits":1},"values":{"ticksGame":60000},
             "legacyObsNote":"keep"}],"liveCampaigns":[],"endingEvents":[],
             "legacyTopNote":{"kept":true}}
            """;
        File.WriteAllText(dir.File("profile.json"), v1);
        var store = new ProfileStore(dir.Path);

        var loaded = store.Load(Now);
        Assert.Equal(2, loaded.Profile.SchemaVersion);
        Assert.Empty(loaded.Profile.ColonyMemoTags);
        store.Save(loaded.Profile);

        Assert.Equal(v1, File.ReadAllText(dir.File(ProfileStore.V1CopyFileName)));
        var written = JsonNode.Parse(File.ReadAllText(store.ProfilePath))!;
        Assert.Equal(2, (int)written["schemaVersion"]!);
        Assert.Empty(written["colonyMemoTags"]!.AsArray());
        Assert.Equal("keep", (string)written["saveObservations"]![0]!["legacyObsNote"]!);
        Assert.True((bool)written["legacyTopNote"]!["kept"]!);
        Assert.Empty(new ProfileStore(dir.Path).Load(Now).Profile.ColonyMemoTags);
    }

    /// <summary>Minimal stand-in for a v2.1 build's Profile: it knows only schemaVersion and keeps every other field as raw JSON.</summary>
    private sealed class OlderBuildProfile
    {
        public int SchemaVersion { get; set; }

        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }
    }

    [Fact]
    public void OlderBuild_Resave_PreservesUnknownMemoTagsField()
    {
        using var dir = new TempDir();
        var store = new ProfileStore(dir.Path);
        var profile = new Profile();
        Assert.True(ColonyMemoTags.SetMemo(profile, "fp:0011", "旧メモ").Ok);
        Assert.True(ColonyMemoTags.AddTag(profile, "fp:0011", "大切").Ok);
        store.Save(profile);

        var original = JsonNode.Parse(File.ReadAllText(store.ProfilePath))!["colonyMemoTags"]!;

        // The older build has no colonyMemoTags property at all; its [JsonExtensionData] must carry the field through.
        var oldView = JsonSerializer.Deserialize<OlderBuildProfile>(File.ReadAllText(store.ProfilePath), ProfileJson.Options)!;
        Assert.Contains("colonyMemoTags", oldView.ExtensionData!.Keys);
        var resaved = JsonSerializer.Serialize(oldView, ProfileJson.Options);
        var preserved = JsonNode.Parse(resaved)!["colonyMemoTags"]!;

        Assert.True(JsonNode.DeepEquals(original, preserved));
        Assert.Equal("旧メモ", (string)preserved[0]!["memo"]!);
    }

    [Fact]
    public void Limits_RejectNewEditsWithoutMutation_AndUseStableErrorCodes()
    {
        var profile = new Profile();
        Assert.True(ColonyMemoTags.SetMemo(profile, "fp:0011", "initial").Ok);

        var tooLongMemo = new string('あ', ColonyMemoTags.MaxMemoLength + 1);
        var memoError = ColonyMemoTags.SetMemo(profile, "fp:0011", tooLongMemo);
        Assert.Equal((ColonyMemoErrorCode.MemoTooLong, "RWS-M4003"), (memoError.Code, memoError.CodeText));
        Assert.Equal("initial", ColonyMemoTags.Find(profile, "fp:0011")!.Memo);
        Assert.True(ColonyMemoTags.SetMemo(profile, "fp:0011", new string('あ', ColonyMemoTags.MaxMemoLength)).Ok);

        var tooLongTag = new string('t', ColonyMemoTags.MaxTagLength + 1);
        Assert.Equal(ColonyMemoErrorCode.TagTooLong,
            ColonyMemoTags.SetTags(profile, "fp:0011", new[] { tooLongTag }).Code);
        Assert.Equal(ColonyMemoErrorCode.InvalidTag,
            ColonyMemoTags.SetTags(profile, "fp:0011", new[] { " padded" }).Code);
        Assert.Equal(ColonyMemoErrorCode.InvalidTag,
            ColonyMemoTags.SetTags(profile, "fp:0011", new[] { "line\nbreak" }).Code);
        Assert.Equal(ColonyMemoErrorCode.InvalidKey, ColonyMemoTags.SetMemo(profile, "  ", "x").Code);
        Assert.Empty(ColonyMemoTags.Find(profile, "  ")?.Tags ?? new List<string>());

        var many = Enumerable.Range(0, ColonyMemoTags.MaxTagCount).Select(i => "tag" + i).ToArray();
        Assert.True(ColonyMemoTags.SetTags(profile, "fp:0011", many).Ok);
        Assert.Equal(ColonyMemoTags.MaxTagCount, ColonyMemoTags.Find(profile, "fp:0011")!.Tags.Count);
        var countError = ColonyMemoTags.AddTag(profile, "fp:0011", "one-too-many");
        Assert.Equal((ColonyMemoErrorCode.TooManyTags, "RWS-M4006"), (countError.Code, countError.CodeText));
        Assert.Equal(many, ColonyMemoTags.Find(profile, "fp:0011")!.Tags);

        Assert.True(ColonyMemoTags.SetTags(profile, "fp:0011", Array.Empty<string>()).Ok);
        Assert.Empty(ColonyMemoTags.Find(profile, "fp:0011")!.Tags);
        Assert.True(ColonyMemoTags.SetMemo(profile, "fp:0011", null).Ok);
        Assert.Equal("", ColonyMemoTags.Find(profile, "fp:0011")!.Memo);
    }

    [Fact]
    public void DuplicateTags_AreRejectedOnSet_AndIgnoredOnAdd()
    {
        var profile = new Profile();
        var error = ColonyMemoTags.SetTags(profile, "fp:0011", new[] { "Work", "home", "work" });
        Assert.Equal((ColonyMemoErrorCode.DuplicateTag, "RWS-M4007"), (error.Code, error.CodeText));
        Assert.Null(ColonyMemoTags.Find(profile, "fp:0011"));

        Assert.True(ColonyMemoTags.SetTags(profile, "fp:0011", new[] { "Work", "home" }).Ok);
        Assert.True(ColonyMemoTags.AddTag(profile, "fp:0011", "WORK").Ok);
        Assert.Equal(new[] { "Work", "home" }, ColonyMemoTags.Find(profile, "fp:0011")!.Tags);
        Assert.True(ColonyMemoTags.RemoveTag(profile, "fp:0011", "HOME").Ok);
        Assert.Equal(new[] { "Work" }, ColonyMemoTags.Find(profile, "fp:0011")!.Tags);
    }

    [Fact]
    public void StoredOverLimitData_IsKeptVerbatim_AndReportedByValidate()
    {
        using var dir = new TempDir();
        var store = new ProfileStore(dir.Path);
        var profile = new Profile();
        var longMemo = new string('X', ColonyMemoTags.MaxMemoLength + 5);
        var stored = new ColonyMemoEntry
        {
            Key = "fp:0011",
            Memo = longMemo,
            Tags = new List<string> { "dupe", "DUPE", new string('z', ColonyMemoTags.MaxTagLength + 1) },
        };
        profile.ColonyMemoTags.Add(stored);
        store.Save(profile);

        var loaded = new ProfileStore(dir.Path).Load(Now);
        var entry = Assert.Single(loaded.Profile.ColonyMemoTags);
        Assert.Equal(longMemo, entry.Memo);   // never truncated on load
        Assert.Equal(new[] { "dupe", "DUPE", new string('z', ColonyMemoTags.MaxTagLength + 1) }, entry.Tags);
        Assert.Equal(ColonyMemoErrorCode.MemoTooLong, ColonyMemoTags.Validate(loaded.Profile).Code);
        entry.Memo = "";
        Assert.Equal(ColonyMemoErrorCode.DuplicateTag, ColonyMemoTags.Validate(loaded.Profile).Code);
    }

    [Fact]
    public void MemoEdits_LeaveAllUnrelatedProfileDataUntouched()
    {
        using var dir = new TempDir();
        var store = new ProfileStore(dir.Path);
        var profile = new Profile();
        var observation = new SaveObservation
        {
            FileName = "a.rws", FileSize = 1234, LastWriteUtc = Now, ReaderVersion = 3,
            Status = ObservationStatus.Ok, GameVersion = "1.6.4566 rev607",
            Identity = new ColonyIdentity { SeedString = "s", StartingTile = "1,0" },
            Values = new ObservedValues { TicksGame = 60000 },
            Display = new DisplayInfo { WorldName = "旧世界" },
        };
        profile.SaveObservations.Add(observation);
        profile.LiveCampaigns.Add(new LiveCampaign { CampaignId = "c1", Identity = new ColonyIdentity { SeedString = "s" } });
        profile.EndingEvents.Add(new EndingEvent { CampaignId = "c1", Type = EndingType.Ship, Ordinal = 0, Source = EndingSource.Live });
        profile.UserDecisions.ExcludedCampaignKeys.Add("fp:0011");
        profile.ColonyKeys.Add(new ColonyKeyEntry { Key = "fp:0011", FingerprintHash = "0011" });
        profile.ImportState.LastScanUtc = Now;

        Assert.True(ColonyMemoTags.SetMemo(profile, "fp:0011", "memo").Ok);
        Assert.True(ColonyMemoTags.SetTags(profile, "fp:0022", new[] { "other" }).Ok);
        store.Save(profile);

        var loaded = new ProfileStore(dir.Path).Load(Now).Profile;
        var back = Assert.Single(loaded.SaveObservations);
        Assert.Equal(("a.rws", 1234L, ObservationStatus.Ok, "1.6.4566 rev607", 3, 60000),
            (back.FileName, back.FileSize, back.Status, back.GameVersion, back.ReaderVersion, back.Values.TicksGame));
        Assert.Equal(Now, back.LastWriteUtc);
        Assert.Equal(("s", "1,0"), (back.Identity.SeedString, back.Identity.StartingTile));
        Assert.Equal("旧世界", back.Display.WorldName);
        Assert.Equal("c1", Assert.Single(loaded.LiveCampaigns).CampaignId);
        Assert.Equal((EndingType.Ship, EndingSource.Live, 0),
            (Assert.Single(loaded.EndingEvents).Type, Assert.Single(loaded.EndingEvents).Source, Assert.Single(loaded.EndingEvents).Ordinal));
        Assert.Equal(new[] { "fp:0011" }, loaded.UserDecisions.ExcludedCampaignKeys);
        Assert.Equal(("fp:0011", "0011"), (Assert.Single(loaded.ColonyKeys).Key, Assert.Single(loaded.ColonyKeys).FingerprintHash));
        Assert.Equal(Now, loaded.ImportState.LastScanUtc);
        Assert.Equal("memo", ColonyMemoTags.Find(loaded, "fp:0011")!.Memo);
        Assert.Empty(ColonyMemoTags.Find(loaded, "fp:0011")!.Tags);
        Assert.Equal(new[] { "other" }, ColonyMemoTags.Find(loaded, "fp:0022")!.Tags);
    }

    [Fact]
    public void AliasLookup_FindsEntryWrittenUnderAnotherColonyKey()
    {
        var profile = new Profile();
        Assert.True(ColonyMemoTags.SetMemo(profile, "id:legacy", "via alias").Ok);
        var entry = ColonyMemoTags.Find(profile, "fp:0011", new[] { "id:new", "id:legacy" });
        Assert.NotNull(entry);
        Assert.Equal("via alias", entry.Memo);
        Assert.True(ColonyMemoTags.AddTag(profile, "fp:0011", "kept", new[] { "id:new", "id:legacy" }).Ok);
        Assert.Equal(new[] { "kept" }, Assert.Single(profile.ColonyMemoTags).Tags);
        Assert.Single(profile.ColonyMemoTags);   // no duplicate entry created for the alias
    }
}
