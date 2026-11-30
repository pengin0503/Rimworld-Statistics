using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;

namespace RimworldStatistics.Core;

/// <summary>Privacy preset of a structured statistics snapshot. Both presets write the same fields and ordering.</summary>
public enum StatisticsJsonPreset
{
    /// <summary>Full snapshot: names, stable keys, memos and tags are written as recorded.</summary>
    Detailed,

    /// <summary>
    /// Same structure with every identifying or user-entered string removed: colony keys become position-based
    /// pseudonyms, names/memos/tags/aliases/pawn ids/breakdown labels are null or empty, and no file paths are read.
    /// </summary>
    Anonymous,
}

/// <summary>
/// Inputs of one JSON snapshot. It is UI-independent: names are supplied as a plain key-to-text map, and all figures
/// come from an already-built <see cref="StatsView"/>. Nothing here is re-computed from a profile's save observations.
/// </summary>
public sealed record StatisticsJsonSnapshotInput
{
    public required StatsView View { get; init; }

    /// <summary>Optional PR-5 memo/tag source. Only its <see cref="ColonyMemoEntry"/> list is read.</summary>
    public Profile? Profile { get; init; }

    /// <summary>Optional generation stamp; part of the input, so identical inputs always render identical bytes.</summary>
    public DateTime? GeneratedUtc { get; init; }

    public string? ModVersion { get; init; }

    /// <summary>Player-facing colony names (the same map the CSV/HTML exports receive as <c>ExportText.ColonyNames</c>).</summary>
    public IReadOnlyDictionary<string, string>? ColonyNames { get; init; }
}

/// <summary>
/// Versioned, deterministic JSON export of a colony/profile statistics snapshot (T2-F-1). This is a new export path:
/// it does not alter the CSV/HTML/Markdown exports or the CSV bundle's <c>manifest.json</c>. All numbers are finite
/// invariant-culture literals (or null), arrays are ordered, and the two presets share one writer so their structure
/// cannot drift. Derived figures use the single <see cref="DerivedMetrics"/> computation path from PR-6.
/// </summary>
public static class StatisticsJsonExport
{
    /// <summary>Stable identifier of the document shape; a reader must reject other values.</summary>
    public const string SchemaName = "rimworld-statistics.snapshot";

    /// <summary>Bumped only when a field is added, removed or changes meaning. Schema 1 is the first published shape.</summary>
    public const int SchemaVersion = 1;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Indented = true,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        IndentCharacter = ' ',
        IndentSize = 2,
        NewLine = "\n",
    };

    /// <summary>Renders the snapshot as UTF-8 JSON text (no byte order mark, no trailing newline).</summary>
    public static string Render(StatisticsJsonSnapshotInput input, StatisticsJsonPreset preset)
    {
        ArgumentNullException.ThrowIfNull(input);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            WriteDocument(writer, input, preset == StatisticsJsonPreset.Anonymous);
        }
        return Utf8NoBom.GetString(buffer.WrittenSpan);
    }

    /// <summary>Writes <c>statistics-snapshot-detailed.json</c> or <c>statistics-snapshot-anonymous.json</c> atomically.</summary>
    public static string Write(StatisticsJsonSnapshotInput input, StatisticsJsonPreset preset, string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        var json = Render(input, preset);
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "statistics-snapshot-" +
            (preset == StatisticsJsonPreset.Anonymous ? "anonymous" : "detailed") + ".json");
        AtomicFile.Create(path, stream =>
        {
            using var writer = new StreamWriter(stream, Utf8NoBom, bufferSize: 4096, leaveOpen: true);
            writer.Write(json);
            writer.Flush();
        });
        return path;
    }

    private static void WriteDocument(Utf8JsonWriter w, StatisticsJsonSnapshotInput input, bool anonymous)
    {
        var view = input.View;
        var colonies = view.Stats.Colonies.OrderBy(c => c.Key ?? "", StringComparer.Ordinal).ToArray();
        var pseudonyms = PseudonymsFor(colonies.Select(c => c.Key ?? ""));
        var memoEntries = (input.Profile?.ColonyMemoTags ?? [])
            .Where(e => e is not null)
            .OrderBy(e => e.Key ?? "", StringComparer.Ordinal)
            .ToArray();
        var memoPseudonyms = PseudonymsFor(memoEntries.Select(e => e.Key ?? ""), "memo");
        var pawnIdsByKey = view.Colonies
            .Where(c => c is not null && !string.IsNullOrEmpty(c.Key))
            .GroupBy(c => c.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key,
                g => g.SelectMany(c => c.StartingPawnUnion).Where(id => !string.IsNullOrEmpty(id))
                    .Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToArray(),
                StringComparer.Ordinal);

        w.WriteStartObject();
        w.WriteString("schema", SchemaName);
        w.WriteNumber("schemaVersion", SchemaVersion);
        w.WriteString("preset", anonymous ? "anonymous" : "detailed");
        String(w, "generatedUtc", input.GeneratedUtc is { } stamp
            ? UtcTime.ToUtc(stamp).ToString("O", Inv)
            : null);
        String(w, "modVersion", anonymous ? null : DiagnosticSummaryBuilder.SanitizeVersionToken(input.ModVersion));

        w.WritePropertyName("profile");
        w.WriteStartObject();
        w.WriteNumber("schemaVersion", input.Profile?.SchemaVersion ?? 0);
        w.WritePropertyName("colonyMemoEntries");
        w.WriteStartArray();
        var memoIndex = 0;
        foreach (var entry in memoEntries)
        {
            var key = entry.Key ?? "";
            w.WriteStartObject();
            w.WriteString("key", anonymous
                ? memoPseudonyms.GetValueOrDefault(key, "memo-" + (memoIndex + 1).ToString("D4", Inv))
                : key);
            String(w, "memo", anonymous ? null : entry.Memo);
            WriteStrings(w, "tags", anonymous ? Array.Empty<string>() : entry.Tags.Where(tag => !string.IsNullOrEmpty(tag))
                .Distinct(StringComparer.Ordinal).OrderBy(tag => tag, StringComparer.Ordinal).ToArray());
            w.WriteEndObject();
            memoIndex++;
        }
        w.WriteEndArray();
        w.WriteEndObject();

        w.WritePropertyName("overall");
        w.WriteStartObject();
        w.WriteNumber("colonyCount", view.Stats.ColonyCount);
        w.WriteNumber("excludedColonyCount", view.Stats.ExcludedColonyCount);
        w.WriteNumber("outOfScopeColonyCount", view.Stats.OutOfScopeColonyCount);
        w.WriteNumber("missingObservations", view.MissingObservations);
        WriteBasicMetrics(w, view.Stats, colony: null);
        WriteDerivedMetrics(w, view.Stats, colony: null);
        WriteEndings(w, view.Stats.EndingsByType);
        w.WritePropertyName("numeric");
        w.WriteStartArray();
        foreach (var row in Flatten(view.Numeric.Overall)
                     .OrderBy(r => r.Definition.Key ?? "", StringComparer.Ordinal)
                     .ThenBy(r => r.Breakdown ?? "", StringComparer.Ordinal))
        {
            w.WriteStartObject();
            w.WriteString("metricKey", row.Definition.Key ?? "");
            String(w, "breakdown", anonymous ? null : row.Breakdown);
            Number(w, "value", row.Value.Number);
            w.WriteString("coverage", row.Value.Coverage.ToString());
            w.WriteString("evidence", row.Value.Evidence.ToString());
            w.WriteNumber("targets", row.Targets);
            w.WriteNumber("valid", row.Valid);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();

        w.WritePropertyName("colonies");
        w.WriteStartArray();
        foreach (var colony in colonies)
        {
            var key = colony.Key ?? "";
            w.WriteStartObject();
            w.WriteString("key", anonymous ? pseudonyms.GetValueOrDefault(key, "") : key);
            String(w, "name", anonymous ? null : NameFor(input.ColonyNames, key));
            String(w, "factionName", anonymous ? null : colony.FactionName);
            String(w, "worldName", anonymous ? null : colony.WorldName);
            String(w, "scenario", anonymous ? null : colony.Scenario);
            String(w, "storyteller", anonymous ? null : colony.Storyteller);
            String(w, "difficulty", anonymous ? null : colony.Difficulty);
            if (colony.Permadeath is { } permadeath)
                w.WriteBoolean("permadeath", permadeath);
            else
                w.WriteNull("permadeath");
            w.WriteBoolean("excluded", colony.Excluded);
            w.WriteBoolean("outOfScope", colony.OutOfScope);
            String(w, "lastPlayedUtc", colony.LastPlayedUtc is { } played
                ? UtcTime.ToUtc(played).ToString("O", Inv)
                : null);
            WriteStrings(w, "gameVersions", colony.GameVersions.Where(v => !string.IsNullOrEmpty(v))
                .Distinct(StringComparer.Ordinal).OrderBy(v => v, StringComparer.Ordinal).ToArray());
            WriteStrings(w, "aliasKeys", anonymous
                ? colony.AliasKeys.Where(a => pseudonyms.ContainsKey(a ?? ""))
                    .Select(a => pseudonyms[a ?? ""]).Distinct(StringComparer.Ordinal)
                    .OrderBy(a => a, StringComparer.Ordinal).ToArray()
                : colony.AliasKeys.Where(a => !string.IsNullOrEmpty(a)).Distinct(StringComparer.Ordinal)
                    .OrderBy(a => a, StringComparer.Ordinal).ToArray());
            WriteStrings(w, "startingPawnIds", anonymous ? Array.Empty<string>() :
                pawnIdsByKey.GetValueOrDefault(key, Array.Empty<string>()));
            WriteBasicMetrics(w, null, colony);
            WriteDerivedMetrics(w, null, colony);
            WriteEndings(w, colony.EndingCounts);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
        w.Flush();
    }

    private static Dictionary<string, string> PseudonymsFor(IEnumerable<string> keys, string prefix = "colony")
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var ordered = keys.Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal);
        var index = 0;
        foreach (var key in ordered)
            map[key] = prefix + "-" + (++index).ToString("D4", Inv);
        return map;
    }

    private static string? NameFor(IReadOnlyDictionary<string, string>? names, string key)
        => names is not null && names.TryGetValue(key, out var name) ? name : null;

    private static void WriteBasicMetrics(Utf8JsonWriter w, StatsResult? stats, ColonyStats? colony)
    {
        w.WritePropertyName("basicMetrics");
        w.WriteStartObject();
        foreach (var key in BasicMetrics.Keys)
            Number(w, key, stats is not null ? BasicMetrics.OverallValue(stats, key) : BasicMetrics.Value(colony!, key));
        w.WriteEndObject();
    }

    private static void WriteDerivedMetrics(Utf8JsonWriter w, StatsResult? stats, ColonyStats? colony)
    {
        w.WritePropertyName("derivedMetrics");
        w.WriteStartObject();
        foreach (var definition in DerivedMetrics.Definitions)
        {
            var result = stats is not null
                ? DerivedMetrics.Compute(definition.Id, stats)
                : DerivedMetrics.Compute(definition.Id, colony!);
            Number(w, definition.Id, result.ValueOrNull);
        }
        w.WriteEndObject();
    }

    private static void WriteEndings(Utf8JsonWriter w, IReadOnlyDictionary<EndingType, int> counts)
    {
        w.WritePropertyName("endings");
        w.WriteStartArray();
        foreach (var (type, count) in counts.OrderBy(pair => pair.Key.ToString(), StringComparer.Ordinal))
        {
            w.WriteStartObject();
            w.WriteString("type", type.ToString());
            w.WriteNumber("count", count);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    private static IEnumerable<NumericRow> Flatten(IEnumerable<NumericRow> rows)
    {
        foreach (var row in rows)
        {
            yield return row;
            foreach (var child in Flatten(row.Breakdowns))
                yield return child;
        }
    }

    private static void String(Utf8JsonWriter w, string name, string? value)
    {
        if (value is null)
            w.WriteNull(name);
        else
            w.WriteString(name, value);
    }

    private static void WriteStrings(Utf8JsonWriter w, string name, IEnumerable<string> values)
    {
        w.WritePropertyName(name);
        w.WriteStartArray();
        foreach (var value in values)
            w.WriteStringValue(value ?? "");
        w.WriteEndArray();
    }

    /// <summary>
    /// Writes a finite number with an explicit invariant-culture "R" literal. Undefined, NaN and infinity values are
    /// null so the document is valid JSON with no culture-dependent decimal separators.
    /// </summary>
    private static void Number(Utf8JsonWriter w, string name, double? value)
    {
        if (value is not { } number || !double.IsFinite(number))
        {
            w.WriteNull(name);
            return;
        }
        w.WritePropertyName(name);
        w.WriteRawValue(number.ToString("R", Inv), skipInputValidation: true);
    }
}
