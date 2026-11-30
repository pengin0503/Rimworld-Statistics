using System.Globalization;

namespace RimworldStatistics.Core;

/// <summary>
/// Stable, player-facing identifiers for memo/tag validation problems (T2-E-1). The numeric value is the suffix of
/// <see cref="ColonyMemoCodes.Text"/>, so a code never changes once shipped. The 4xxx block belongs to colony metadata;
/// import problems use 1xxx (<see cref="ImportErrorCode"/>), profile diagnosis 2xxx (<see cref="ProfileDiagnosisCode"/>)
/// and audits 3xxx (<see cref="AuditReasonCode"/>).
/// </summary>
public enum ColonyMemoErrorCode
{
    /// <summary>No problem.</summary>
    None = 0,

    /// <summary>The colony key is blank; user metadata cannot be stored without a stable owner.</summary>
    InvalidKey = 4001,

    /// <summary>The colony key is longer than <see cref="ColonyMemoTags.MaxKeyLength"/>.</summary>
    KeyTooLong = 4002,

    /// <summary>The memo is longer than <see cref="ColonyMemoTags.MaxMemoLength"/>.</summary>
    MemoTooLong = 4003,

    /// <summary>A tag is blank, has surrounding whitespace or contains control characters.</summary>
    InvalidTag = 4004,

    /// <summary>A tag is longer than <see cref="ColonyMemoTags.MaxTagLength"/>.</summary>
    TagTooLong = 4005,

    /// <summary>More than <see cref="ColonyMemoTags.MaxTagCount"/> tags were supplied.</summary>
    TooManyTags = 4006,

    /// <summary>The same tag occurs twice (compared case-insensitively).</summary>
    DuplicateTag = 4007,
}

/// <summary>Maps memo/tag codes to their stable player-facing text, the way the other code families do.</summary>
public static class ColonyMemoCodes
{
    /// <summary>The stable code, e.g. <c>RWS-M4001</c>; empty for <see cref="ColonyMemoErrorCode.None"/>.</summary>
    public static string Text(this ColonyMemoErrorCode code)
        => code == ColonyMemoErrorCode.None ? "" : "RWS-M" + ((int)code).ToString("D4", CultureInfo.InvariantCulture);
}

/// <summary>One validation outcome. <see cref="Subject"/> is the bounded colony key, never memo or tag text.</summary>
public readonly record struct ColonyMemoValidation(ColonyMemoErrorCode Code, string Subject = "")
{
    public bool Ok => Code == ColonyMemoErrorCode.None;
    public string CodeText => Code.Text();
}

/// <summary>
/// UI-independent storage and validation of per-colony free-text memos and user tags (T2-E-1). Entries live in
/// <see cref="Profile.ColonyMemoTags"/> under the stable colony key (with alias lookup after merges) and are saved with
/// the profile. Every edit API is atomic: on a validation error the profile is unchanged. Values already on disk are
/// never trimmed, truncated or deduplicated here; <see cref="Validate"/> reports them instead, so a future build can
/// decide what to do with data it did not write.
/// </summary>
public static class ColonyMemoTags
{
    public const int MaxMemoLength = 2000;
    public const int MaxTagLength = 64;
    public const int MaxTagCount = 16;
    public const int MaxKeyLength = 256;

    /// <summary>Finds the entry for a canonical colony key, falling back to aliases in the given order.</summary>
    public static ColonyMemoEntry? Find(Profile profile, string key, IReadOnlyCollection<string>? aliasKeys = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (string.IsNullOrWhiteSpace(key))
            return null;
        foreach (var entry in profile.ColonyMemoTags)
            if (entry is not null && string.Equals(entry.Key, key, StringComparison.Ordinal))
                return entry;
        if (aliasKeys is null)
            return null;
        foreach (var alias in aliasKeys)
        {
            if (string.IsNullOrWhiteSpace(alias))
                continue;
            foreach (var entry in profile.ColonyMemoTags)
                if (entry is not null && string.Equals(entry.Key, alias, StringComparison.Ordinal))
                    return entry;
        }
        return null;
    }

    /// <summary>Sets (or clears with null/empty) the memo of one colony. Creates an entry only on success.</summary>
    public static ColonyMemoValidation SetMemo(Profile profile, string key, string? memo,
        IReadOnlyCollection<string>? aliasKeys = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (KeyError(key) is { } keyError)
            return new(keyError, key ?? "");
        if ((memo?.Length ?? 0) > MaxMemoLength)
            return new(ColonyMemoErrorCode.MemoTooLong, key);

        Resolve(profile, key, aliasKeys).Memo = memo ?? "";
        return default;
    }

    /// <summary>Replaces one colony's tags with a validated, duplicate-free copy of <paramref name="tags"/>.</summary>
    public static ColonyMemoValidation SetTags(Profile profile, string key, IReadOnlyCollection<string>? tags,
        IReadOnlyCollection<string>? aliasKeys = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (KeyError(key) is { } keyError)
            return new(keyError, key ?? "");
        var supplied = tags ?? Array.Empty<string>();
        if (supplied.Count > MaxTagCount)
            return new(ColonyMemoErrorCode.TooManyTags, key);
        if (TagSetError(supplied) is { } tagError)
            return new(tagError, key);

        Resolve(profile, key, aliasKeys).Tags = new List<string>(supplied);
        return default;
    }

    /// <summary>Adds one tag idempotently: an existing tag (case-insensitive) is a successful no-op.</summary>
    public static ColonyMemoValidation AddTag(Profile profile, string key, string tag,
        IReadOnlyCollection<string>? aliasKeys = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (KeyError(key) is { } keyError)
            return new(keyError, key ?? "");
        if (TagError(tag) is { } tagError)
            return new(tagError, key);

        var entry = Resolve(profile, key, aliasKeys);
        foreach (var existing in entry.Tags)
            if (string.Equals(existing, tag, StringComparison.OrdinalIgnoreCase))
                return default;
        if (entry.Tags.Count >= MaxTagCount)
            return new(ColonyMemoErrorCode.TooManyTags, key);
        entry.Tags.Add(tag);
        return default;
    }

    /// <summary>Removes a tag by case-insensitive equality; a missing tag is a successful no-op.</summary>
    public static ColonyMemoValidation RemoveTag(Profile profile, string key, string tag,
        IReadOnlyCollection<string>? aliasKeys = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (KeyError(key) is { } keyError)
            return new(keyError, key ?? "");
        if (Find(profile, key, aliasKeys) is { } entry)
            entry.Tags.RemoveAll(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase));
        return default;
    }

    /// <summary>
    /// Reports the first problem in stored metadata without changing anything. Data written by an older build can be
    /// over a current limit or contain duplicates; it stays on disk and is reported here instead of being clipped.
    /// </summary>
    public static ColonyMemoValidation Validate(Profile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        foreach (var entry in profile.ColonyMemoTags)
        {
            if (entry is null)
                continue;
            var subject = entry.Key ?? "";
            if (KeyError(entry.Key) is { } keyError)
                return new(keyError, subject);
            if ((entry.Memo?.Length ?? 0) > MaxMemoLength)
                return new(ColonyMemoErrorCode.MemoTooLong, subject);
            if (entry.Tags is { } tags)
            {
                if (tags.Count > MaxTagCount)
                    return new(ColonyMemoErrorCode.TooManyTags, subject);
                if (TagSetError(tags) is { } tagError)
                    return new(tagError, subject);
            }
        }
        return default;
    }

    private static ColonyMemoEntry Resolve(Profile profile, string key, IReadOnlyCollection<string>? aliasKeys)
    {
        if (Find(profile, key, aliasKeys) is { } existing)
            return existing;
        var created = new ColonyMemoEntry { Key = key };
        profile.ColonyMemoTags.Add(created);
        return created;
    }

    private static ColonyMemoErrorCode? KeyError(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return ColonyMemoErrorCode.InvalidKey;
        return key.Length > MaxKeyLength ? ColonyMemoErrorCode.KeyTooLong : null;
    }

    private static ColonyMemoErrorCode? TagError(string? tag)
    {
        if (tag is null || tag.Length > MaxTagLength)
            return tag is null ? ColonyMemoErrorCode.InvalidTag : ColonyMemoErrorCode.TagTooLong;
        if (string.IsNullOrWhiteSpace(tag) || tag != tag.Trim() || tag.Any(c => char.IsControl(c)))
            return ColonyMemoErrorCode.InvalidTag;
        return null;
    }

    private static ColonyMemoErrorCode? TagSetError(IEnumerable<string> tags)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in tags)
        {
            if (TagError(tag) is { } error)
                return error;
            if (!seen.Add(tag!))
                return ColonyMemoErrorCode.DuplicateTag;
        }
        return null;
    }
}
