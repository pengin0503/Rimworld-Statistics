using System.Globalization;
using System.Text.Json;
using RimworldStatistics.Core.Tests.Fixtures;

namespace RimworldStatistics.Core.Tests;

/// <summary>
/// Schema, determinism, privacy-preset, parse and empty-profile contracts of the T2-F-1 structured JSON snapshot.
/// The planted values below are deliberately unlike any framework key so a leak cannot be a false negative.
/// </summary>
public sealed class StatisticsJsonExportTests
{
    private const string PlantedColonyName = "秘密の入植地 PlantedColonyName";
    private const string PlantedColonyKey = "fp:planted-key";
    private const string PlantedPawn = "PlantedPawnName-007";
    private const string PlantedMemo = "PlantedMemoText-42";
    private const string PlantedTag = "PlantedTagValue";
    private const string PlantedAlias = "PlantedAliasKey";
    private const string PlantedFaction = "PlantedFactionName";
    private const string PlantedWorld = "PlantedWorldName";
    private const string PlantedScenario = "PlantedScenarioName";
    private const string PlantedStoryteller = "PlantedStorytellerName";
    private const string PlantedBreakdown = "PlantedBreakdownLabel";
    private const string PlantedModVersion = "PlantedModVersion-2.2";
    private const string PlantedFilePath = "/home/hatch/private/planted-save.rws";

    private static readonly string[] PlantedStrings =
    [
        PlantedColonyName, PlantedColonyKey, PlantedPawn, PlantedMemo, PlantedTag, PlantedAlias,
        PlantedFaction, PlantedWorld, PlantedScenario, PlantedStoryteller, PlantedBreakdown, PlantedModVersion,
    ];

    [Fact]
    public void Schema_And_Version_Are_Present_With_Stable_Field_Names()
    {
        var json = StatisticsJsonExport.Render(Input(), StatisticsJsonPreset.Detailed);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        Assert.Equal(StatisticsJsonExport.SchemaName, root.GetProperty("schema").GetString());
        Assert.Equal(StatisticsJsonExport.SchemaVersion, root.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("detailed", root.GetProperty("preset").GetString());
        foreach (var field in new[] { "schema", "schemaVersion", "preset", "generatedUtc", "modVersion", "profile", "overall", "colonies" })
            Assert.True(root.TryGetProperty(field, out _), field);

        var overall = root.GetProperty("overall");
        foreach (var key in BasicMetrics.Keys)
            Assert.True(overall.GetProperty("basicMetrics").TryGetProperty(key, out _), key);
        foreach (var definition in DerivedMetrics.Definitions)
            Assert.True(overall.GetProperty("derivedMetrics").TryGetProperty(definition.Id, out _), definition.Id);
        Assert.Equal("2026-11-30T01:02:03.0000000Z", root.GetProperty("generatedUtc").GetString());
    }

    [Fact]
    public void Same_Input_Produces_Byte_Identical_Output_In_Any_Culture()
    {
        var input = Input();
        var first = StatisticsJsonExport.Render(input, StatisticsJsonPreset.Detailed);
        var second = StatisticsJsonExport.Render(input, StatisticsJsonPreset.Detailed);
        Assert.Equal(first, second);
        Assert.Equal(StatisticsJsonExport.Render(input, StatisticsJsonPreset.Anonymous),
            StatisticsJsonExport.Render(input, StatisticsJsonPreset.Anonymous));

        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            Assert.Equal(first, StatisticsJsonExport.Render(input, StatisticsJsonPreset.Detailed));
            Assert.Equal(StatisticsJsonExport.Render(input, StatisticsJsonPreset.Anonymous),
                StatisticsJsonExport.Render(input, StatisticsJsonPreset.Anonymous));
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void Anonymous_Removes_Every_Planted_Identifying_String_And_Keeps_The_Structure()
    {
        var detailed = StatisticsJsonExport.Render(Input(), StatisticsJsonPreset.Detailed);
        var anonymous = StatisticsJsonExport.Render(Input(), StatisticsJsonPreset.Anonymous);

        foreach (var planted in PlantedStrings)
        {
            Assert.Contains(planted, detailed);
            Assert.DoesNotContain(planted, anonymous);
        }
        Assert.DoesNotContain(PlantedFilePath, anonymous);
        Assert.DoesNotContain(PlantedFilePath, detailed);   // save file paths are never part of the snapshot
        Assert.Contains("\"colony-0001\"", anonymous);
        Assert.Contains("\"memo-0001\"", anonymous);
        Assert.Contains("\"anonymous\"", anonymous);

        using var detailedDocument = JsonDocument.Parse(detailed);
        using var anonymousDocument = JsonDocument.Parse(anonymous);
        Assert.Equal(PropertyNames(detailedDocument.RootElement), PropertyNames(anonymousDocument.RootElement));
        Assert.Equal(JsonValueKind.Null, anonymousDocument.RootElement.GetProperty("colonies")[0]
            .GetProperty("name").ValueKind);
        Assert.Equal(JsonValueKind.Array, anonymousDocument.RootElement.GetProperty("colonies")[0]
            .GetProperty("startingPawnIds").ValueKind);
        Assert.Empty(anonymousDocument.RootElement.GetProperty("colonies")[0]
            .GetProperty("startingPawnIds").EnumerateArray());
        Assert.Empty(anonymousDocument.RootElement.GetProperty("profile").GetProperty("colonyMemoEntries")[0]
            .GetProperty("tags").EnumerateArray());
    }

    [Fact]
    public void Output_RoundTrips_Through_The_Json_Parser_With_Finite_Values()
    {
        foreach (var preset in new[] { StatisticsJsonPreset.Detailed, StatisticsJsonPreset.Anonymous })
        {
            var json = StatisticsJsonExport.Render(Input(), preset);
            using var document = JsonDocument.Parse(json);
            var overall = document.RootElement.GetProperty("overall");

            Assert.Equal(5d, overall.GetProperty("basicMetrics").GetProperty(BasicMetrics.Days).GetDouble(), 9);
            Assert.Equal(2.5d, overall.GetProperty("derivedMetrics").GetProperty(DerivedMetricIds.DaysPerDeath).GetDouble(), 9);
            Assert.Equal(1, overall.GetProperty("colonyCount").GetInt32());
            Assert.Equal(2, overall.GetProperty("missingObservations").GetInt32());

            var colony = document.RootElement.GetProperty("colonies")[0];
            Assert.Equal(5d, colony.GetProperty("basicMetrics").GetProperty(BasicMetrics.Days).GetDouble(), 9);
            Assert.Equal(2.5d, colony.GetProperty("derivedMetrics").GetProperty(DerivedMetricIds.DaysPerDeath).GetDouble(), 9);
            Assert.All(document.RootElement.GetProperty("overall").GetProperty("numeric").EnumerateArray(),
                row => Assert.True(row.GetProperty("value").ValueKind is JsonValueKind.Number or JsonValueKind.Null));
        }
    }

    [Fact]
    public void Empty_Profile_Exports_A_Valid_Empty_Snapshot()
    {
        var input = new StatisticsJsonSnapshotInput
        {
            View = new StatsView
            {
                Colonies = [],
                Stats = new StatsResult { ColonyCount = 0, Colonies = [], EndingsByType = new Dictionary<EndingType, int>() },
                Numeric = NumericView.Empty,
            },
            Profile = new Profile(),
        };

        var json = StatisticsJsonExport.Render(input, StatisticsJsonPreset.Detailed);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("generatedUtc").ValueKind);
        Assert.Empty(root.GetProperty("colonies").EnumerateArray());
        Assert.Empty(root.GetProperty("profile").GetProperty("colonyMemoEntries").EnumerateArray());
        Assert.Empty(root.GetProperty("overall").GetProperty("numeric").EnumerateArray());
        Assert.Equal(0, root.GetProperty("overall").GetProperty("colonyCount").GetInt32());
        Assert.All(root.GetProperty("overall").GetProperty("basicMetrics").EnumerateObject(),
            metric => Assert.Equal(JsonValueKind.Null, metric.Value.ValueKind));
        Assert.All(root.GetProperty("overall").GetProperty("derivedMetrics").EnumerateObject(),
            metric => Assert.Equal(JsonValueKind.Null, metric.Value.ValueKind));
    }

    [Fact]
    public void Write_Creates_One_Atomic_File_Per_Preset()
    {
        using var root = new TempDir();
        var input = Input();
        var detailed = StatisticsJsonExport.Write(input, StatisticsJsonPreset.Detailed, root.Path);
        var anonymous = StatisticsJsonExport.Write(input, StatisticsJsonPreset.Anonymous, root.Path);

        Assert.Equal("statistics-snapshot-detailed.json", Path.GetFileName(detailed));
        Assert.Equal("statistics-snapshot-anonymous.json", Path.GetFileName(anonymous));
        Assert.Equal(StatisticsJsonExport.Render(input, StatisticsJsonPreset.Detailed), File.ReadAllText(detailed));
        Assert.Equal(StatisticsJsonExport.Render(input, StatisticsJsonPreset.Anonymous), File.ReadAllText(anonymous));
        Assert.Equal(2, Directory.GetFiles(root.Path).Length);
    }

    private static List<string> PropertyNames(JsonElement element)
    {
        var names = new List<string>();
        Visit(element);
        names.Sort(StringComparer.Ordinal);
        return names;

        void Visit(JsonElement current)
        {
            switch (current.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var property in current.EnumerateObject())
                    {
                        names.Add(property.Name);
                        Visit(property.Value);
                    }
                    break;
                case JsonValueKind.Array:
                    foreach (var item in current.EnumerateArray())
                        Visit(item);
                    break;
            }
        }
    }

    private static StatisticsJsonSnapshotInput Input()
    {
        var profile = new Profile();
        profile.SaveObservations.Add(new SaveObservation { FileName = PlantedFilePath, Status = ObservationStatus.Ok });
        profile.ColonyMemoTags.Add(new ColonyMemoEntry
        {
            Key = PlantedColonyKey, Memo = PlantedMemo, Tags = [PlantedTag, "second-tag"],
        });

        var colony = new Colony { Key = PlantedColonyKey };
        colony.StartingPawnUnion.Add(PlantedPawn);
        var endingCounts = new Dictionary<EndingType, int> { [EndingType.RoyalAscent] = 4 };
        var stats = new ColonyStats
        {
            Key = PlantedColonyKey, AliasKeys = [PlantedAlias],
            FactionName = PlantedFaction, WorldName = PlantedWorld, Scenario = PlantedScenario,
            Storyteller = PlantedStoryteller, Difficulty = "rough", Permadeath = true,
            HasObservedPoint = true, MaxTicks = 5 * StatFormat.TicksPerDay, Killed = 2, Raids = 8,
            Departed = 10, EndingCounts = endingCounts, GameVersions = ["1.7.0"], SaveCount = 3,
            LastPlayedUtc = new DateTime(2026, 11, 30, 0, 30, 0, DateTimeKind.Utc),
        };
        var definition = MetricRegistry.Find(MetricKeys.QuestSuccess)!;
        var measured = new NumericRow
        {
            Definition = definition, Breakdown = PlantedBreakdown,
            Value = new NumericValue { Number = 7, Coverage = MetricCoverage.Partial },
            Targets = 1, Valid = 1,
        };
        var view = new StatsView
        {
            Colonies = [colony],
            Stats = new StatsResult
            {
                ColonyCount = 1, Colonies = [stats], EndingsByType = endingCounts,
                TotalTicks = 5 * StatFormat.TicksPerDay, TotalEndings = 4, TotalDeparted = 10,
                Raids = 8, Killed = 2, MaxPopulation = 3,
            },
            MissingObservations = 2,
            Numeric = new NumericView { Colonies = [], Overall = [measured] },
        };

        return new StatisticsJsonSnapshotInput
        {
            View = view,
            Profile = profile,
            ColonyNames = new Dictionary<string, string> { [PlantedColonyKey] = PlantedColonyName },
            GeneratedUtc = new DateTime(2026, 11, 30, 1, 2, 3, DateTimeKind.Utc),
            ModVersion = PlantedModVersion,
        };
    }
}
