using System.Text.Json;
using System.Text.Json.Serialization;

namespace RimworldStatistics.Core;

/// <summary>
/// User-owned memo and tags for one colony, stored in <see cref="Profile.ColonyMemoTags"/> under the stable colony key
/// used by <see cref="UserDecisions"/> (T2-E-1). Recording never creates or updates these entries; they are additive
/// metadata, absent from profiles written before this field existed.
/// </summary>
public sealed class ColonyMemoEntry
{
    /// <summary>"fp:&lt;hash&gt;", "fp:&lt;hash&gt;#n" or "id:&lt;campaignId&gt;", as assigned by <see cref="CampaignMatcher"/>.</summary>
    public string Key { get; set; } = "";

    /// <summary>Free-text memo. Read from disk verbatim: an over-long value is reported, never truncated.</summary>
    public string Memo { get; set; } = "";

    /// <summary>User tags. Read from disk verbatim: duplicates and over-long values are reported, never silently changed.</summary>
    public List<string> Tags { get; set; } = new();

    /// <summary>Fields of a newer minor version of the same schema, kept and written back unchanged.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}
