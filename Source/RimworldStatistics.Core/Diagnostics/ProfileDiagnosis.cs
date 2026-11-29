using System.Globalization;

namespace RimworldStatistics.Core;

/// <summary>How urgent a profile self-diagnosis finding is (higher is worse), mirroring the ordered priority of
/// <see cref="PartialReason"/> rather than introducing a UI colour.</summary>
public enum ProfileFindingSeverity
{
    Info = 0,
    Warning = 1,
    Error = 2,
}

/// <summary>
/// Stable, machine-readable codes for profile self-diagnosis findings (S13). The numeric value is the suffix of the
/// displayed code (<see cref="ProfileDiagnosisCodes.Text"/>), so a code never changes once shipped. The 2xxx block is
/// reserved for profile diagnosis; import problems use the 1xxx block (<see cref="ImportErrorCode"/>).
/// </summary>
public enum ProfileDiagnosisCode
{
    /// <summary>No finding.</summary>
    None = 0,

    // Structural inconsistency inside an otherwise loadable profile. Whole-file damage and its recovery belong to
    // ProfileStore / ProfileBackup and are deliberately not diagnosed a second time here.

    /// <summary>A metric observation was read from unparseable JSON and is kept verbatim.</summary>
    QuarantinedObservation = 2001,

    /// <summary>A metric entry was read from unparseable JSON and is kept verbatim.</summary>
    QuarantinedMetricEntry = 2002,

    /// <summary>More than one observation claims the same source, campaign and key.</summary>
    DuplicateObservationKey = 2003,

    // Orphaned references to MOD definitions. Dangling checkpoint parent/snapshot links are already diagnosed by
    // ColonySaveLineage (SaveLineageParentState.MissingParent / InvalidOrConflictedParent and UnprovenNodeCount).

    /// <summary>A stored mod.* metric has neither a persisted descriptor nor a built-in catalog definition.</summary>
    MissingModDescriptor = 2004,

    /// <summary>A stored descriptor's owner package is not in the supplied installed-mod set.</summary>
    OrphanedModDescriptor = 2005,

    // Inconsistent ledgers and counters.

    /// <summary>The persistent colony-key ledger holds the same key more than once.</summary>
    DuplicateColonyKey = 2006,

    /// <summary>The ending ledger holds the same (campaign, type, ordinal, dev mode) record more than once.</summary>
    DuplicateEnding = 2007,

    /// <summary>A compaction counter claims to represent zero original samples.</summary>
    InvalidCompactionCount = 2008,
}

/// <summary>Maps diagnosis codes to their stable player-facing text, the way <see cref="ImportErrorCodes"/> does.</summary>
public static class ProfileDiagnosisCodes
{
    /// <summary>The player-facing code, e.g. <c>RWS-D2001</c>; empty for <see cref="ProfileDiagnosisCode.None"/>.</summary>
    public static string Text(this ProfileDiagnosisCode code)
        => code == ProfileDiagnosisCode.None ? "" : "RWS-D" + ((int)code).ToString("D4", CultureInfo.InvariantCulture);
}

/// <summary>One problem found in a profile. <paramref name="Subject"/> is a bounded, stable identifier (metric key,
/// campaign id, ledger key), never user text or a file path. <paramref name="Count"/> is the number of occurrences
/// behind the finding, except for the duplicate codes where it is the number of extra occurrences beyond the first.</summary>
public sealed record ProfileFinding(
    ProfileDiagnosisCode Code,
    ProfileFindingSeverity Severity,
    string Subject,
    int Count = 1)
{
    /// <summary>The stable text of <see cref="Code"/>.</summary>
    public string CodeText => Code.Text();
}

/// <summary>The outcome of a profile self-diagnosis; <see cref="Ok"/> means the profile needs no attention.</summary>
public sealed record ProfileDiagnosisResult(IReadOnlyList<ProfileFinding> Findings)
{
    /// <summary>The shared, immutable healthy result (no findings).</summary>
    public static ProfileDiagnosisResult Empty { get; } = new(Array.Empty<ProfileFinding>());

    /// <summary>True when the profile produced no findings.</summary>
    public bool Ok => Findings.Count == 0;
}

/// <summary>
/// UI-independent self-diagnosis of an in-memory profile (S13). It reports only what is not already diagnosed by
/// <see cref="ProfileStore"/> (file damage, external changes, the size limit), by the backup validators or by
/// <see cref="ColonySaveLineage"/> (checkpoint parent/snapshot links): detailed structural inconsistencies, orphaned
/// MOD references and inconsistent ledgers/counters. It never writes files, never mutates the profile and never throws
/// because of malformed data that was already deserialized.
/// </summary>
public static class ProfileDiagnosis
{
    private const string ModKeyPrefix = "mod.";

    // In-tree integrations (e.g. Dubs Bad Hygiene) write mod.* metric keys but are part of the shipped catalog, not
    // persisted descriptors. They are already explained, so a stored key is only orphaned when neither source knows it.
    private static readonly HashSet<string> KnownStoredMetricKeys = KnownStoredKeys();

    private static readonly Comparison<ProfileFinding> FindingOrder = static (a, b) =>
    {
        var byCode = ((int)a.Code).CompareTo((int)b.Code);
        if (byCode != 0)
            return byCode;
        var bySubject = string.CompareOrdinal(a.Subject, b.Subject);
        return bySubject != 0 ? bySubject : a.Count.CompareTo(b.Count);
    };

    /// <summary>
    /// Diagnoses <paramref name="profile"/> without changing it. Supplying <paramref name="installedPackageIds"/> enables
    /// the orphaned-MOD-descriptor check: every descriptor whose owner is absent from that set is reported, including
    /// when the set is empty. With a null inventory the API cannot know which MODs are present, so that check is skipped
    /// rather than guessed. Package ids are compared case-insensitively, as in <see cref="ModProviderDiscovery"/>.
    /// </summary>
    public static ProfileDiagnosisResult Diagnose(Profile profile, IReadOnlySet<string>? installedPackageIds = null)
    {
        ArgumentNullException.ThrowIfNull(profile);

        List<ProfileFinding>? findings = null;
        var observations = profile.MetricObservations;
        var descriptors = profile.ModMetricDescriptors;
        var colonyKeys = profile.ColonyKeys;
        var endings = profile.EndingEvents;
        var observationCount = observations?.Count ?? 0;
        var descriptorCount = descriptors?.Count ?? 0;

        // Only build the inventory set when there is a descriptor to compare it with.
        HashSet<string>? installed = null;
        if (descriptorCount > 0 && installedPackageIds is not null)
        {
            installed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var id in installedPackageIds)
                if (!string.IsNullOrWhiteSpace(id))
                    installed.Add(id.Trim());
        }

        Dictionary<(MetricObservationSource Source, string Campaign, string Key), int>? identities = null;
        HashSet<string>? modKeys = null;
        var quarantinedObservations = 0;
        var quarantinedEntries = 0;

        // Item-level structure, observation identities and mod metric keys.
        for (var i = 0; i < observationCount; i++)
        {
            var obs = observations![i];
            if (obs is null)
                continue;
            if (obs.IsQuarantined)
            {
                quarantinedObservations++;
                continue;
            }

            var key = obs.Key ?? "";
            var campaign = obs.Identity?.ModCampaignId ?? "";
            if (key.Length > 0)
            {
                identities ??= new();
                var identity = (Source: obs.Source, Campaign: campaign, Key: key);
                identities.TryGetValue(identity, out var seen);
                identities[identity] = seen + 1;
            }

            if (obs.CompactedObservationCount is <= 0)
                Add(ref findings, ProfileDiagnosisCode.InvalidCompactionCount, ProfileFindingSeverity.Warning,
                    Subject("CompactedObservationCount:", key));
            if (obs.CompactedSampleCounts is { } sampleCounts)
                foreach (var (metricKey, count) in sampleCounts)
                    if (count <= 0)
                        Add(ref findings, ProfileDiagnosisCode.InvalidCompactionCount, ProfileFindingSeverity.Warning,
                            Subject("CompactedSampleCounts:", metricKey ?? ""));

            var metrics = obs.Metrics;
            if (metrics is null)
                continue;
            foreach (var (metricKey, entry) in metrics)
            {
                if (entry is null or { IsQuarantined: true })
                {
                    quarantinedEntries++;
                    continue;
                }
                if (metricKey is not null && metricKey.StartsWith(ModKeyPrefix, StringComparison.Ordinal))
                    (modKeys ??= new(StringComparer.Ordinal)).Add(metricKey);
            }
        }

        HashSet<string>? descriptorKeys = null;
        Dictionary<string, int>? orphanOwners = null;
        for (var i = 0; i < descriptorCount; i++)
        {
            var descriptor = descriptors![i];
            if (descriptor is null)
                continue;
            // Like ProfileMutations, guard before touching StableKey. Damaged JSON can put null into the
            // non-nullable key fields; skip only descriptors that cannot form a key so the remaining ones
            // still explain their stored mod.* metrics. A new finding code for these is deliberately not
            // added: diagnosis stays tolerant of malformed items instead of growing a new vocabulary.
            if (string.IsNullOrEmpty(descriptor.OwnerPackageId) || string.IsNullOrEmpty(descriptor.FamilyId)
                || string.IsNullOrEmpty(descriptor.MetricName))
                continue;
            (descriptorKeys ??= new(StringComparer.Ordinal)).Add(descriptor.StableKey);
            if (installed is not null && descriptor.OwnerPackageId is { Length: > 0 } owner && !installed.Contains(owner))
            {
                orphanOwners ??= new(StringComparer.OrdinalIgnoreCase);
                orphanOwners.TryGetValue(owner, out var seen);
                orphanOwners[owner] = seen + 1;
            }
        }

        if (quarantinedObservations > 0)
            Add(ref findings, ProfileDiagnosisCode.QuarantinedObservation, ProfileFindingSeverity.Warning,
                "metricObservations", quarantinedObservations);
        if (quarantinedEntries > 0)
            Add(ref findings, ProfileDiagnosisCode.QuarantinedMetricEntry, ProfileFindingSeverity.Warning,
                "metrics", quarantinedEntries);

        if (identities is not null)
            foreach (var (identity, times) in identities)
                if (times > 1)
                    Add(ref findings, ProfileDiagnosisCode.DuplicateObservationKey, ProfileFindingSeverity.Error,
                        Subject(identity.Source + "|" + identity.Campaign + "|", identity.Key), times - 1);

        if (modKeys is not null)
            foreach (var key in modKeys)
                if ((descriptorKeys is null || !descriptorKeys.Contains(key)) && !KnownStoredMetricKeys.Contains(key))
                    Add(ref findings, ProfileDiagnosisCode.MissingModDescriptor, ProfileFindingSeverity.Warning,
                        Subject("", key));

        if (orphanOwners is not null)
            foreach (var (owner, times) in orphanOwners)
                Add(ref findings, ProfileDiagnosisCode.OrphanedModDescriptor, ProfileFindingSeverity.Info,
                    Subject("owner:", owner), times);

        var colonyKeyCount = colonyKeys?.Count ?? 0;
        Dictionary<string, int>? seenColonyKeys = null;
        for (var i = 0; i < colonyKeyCount; i++)
        {
            var key = colonyKeys![i]?.Key;
            if (string.IsNullOrEmpty(key))
                continue;
            seenColonyKeys ??= new(StringComparer.Ordinal);
            seenColonyKeys.TryGetValue(key, out var seen);
            seenColonyKeys[key] = seen + 1;
        }
        if (seenColonyKeys is not null)
            foreach (var (key, times) in seenColonyKeys)
                if (times > 1)
                    Add(ref findings, ProfileDiagnosisCode.DuplicateColonyKey, ProfileFindingSeverity.Warning,
                        Subject("", key), times - 1);

        var endingCount = endings?.Count ?? 0;
        Dictionary<(string Campaign, EndingType Type, int Ordinal, bool DevMode), int>? seenEndings = null;
        for (var i = 0; i < endingCount; i++)
        {
            var ev = endings![i];
            if (ev is null)
                continue;
            seenEndings ??= new();
            var identity = (Campaign: ev.CampaignId ?? "", ev.Type, ev.Ordinal, ev.DevMode);
            seenEndings.TryGetValue(identity, out var seen);
            seenEndings[identity] = seen + 1;
        }
        if (seenEndings is not null)
            foreach (var (identity, times) in seenEndings)
                if (times > 1)
                    Add(ref findings, ProfileDiagnosisCode.DuplicateEnding, ProfileFindingSeverity.Warning,
                        Subject(identity.Campaign + "|" + identity.Type + "|" + identity.Ordinal.ToString(CultureInfo.InvariantCulture) + "|",
                            identity.DevMode ? "dev" : "normal"),
                        times - 1);

        if (findings is null)
            return ProfileDiagnosisResult.Empty;
        findings.Sort(FindingOrder);
        return new ProfileDiagnosisResult(findings.AsReadOnly());
    }

    private static void Add(ref List<ProfileFinding>? findings, ProfileDiagnosisCode code,
        ProfileFindingSeverity severity, string subject, int count = 1)
        => (findings ??= new List<ProfileFinding>()).Add(new ProfileFinding(code, severity, subject, count));

    private static HashSet<string> KnownStoredKeys()
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var definition in MetricRegistry.ImplementedCatalog)
            if (!string.IsNullOrEmpty(definition.StoredKey))
                keys.Add(definition.StoredKey);
        return keys;
    }

    // Subjects are identifiers from the record file, not user text, but a damaged file can hold an arbitrarily long
    // key; bound the whole subject (prefix included) so a diagnosis of a corrupt profile stays usable.
    private static string Subject(string prefix, string id)
    {
        const int MaxLength = 160;
        var text = string.Concat(prefix, id);
        return text.Length > MaxLength ? string.Concat(text.AsSpan(0, MaxLength), "...") : text;
    }
}
