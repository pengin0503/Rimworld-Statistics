using System.Globalization;

namespace RimworldStatistics.Core;

/// <summary>Overall outcome of an audit. Only an Error reason makes it <see cref="Contradicted"/>;
/// <see cref="Inconclusive"/> means something could not be fully confirmed, not that data was damaged.</summary>
public enum AuditVerdict
{
    Confirmed,
    Inconclusive,
    Contradicted,
}

/// <summary>State of one evaluated criterion. <see cref="NotApplicable"/> criteria are still returned so the
/// result explains the whole decision, but they do not affect the confidence percentage.</summary>
public enum AuditOutcome
{
    Passed,
    Failed,
    NotApplicable,
}

/// <summary>Stable identifiers for the criteria an audit may evaluate.</summary>
public enum AuditCriterionKind
{
    CampaignPresent = 1,
    FingerprintComplete = 2,
    FingerprintMatch = 3,
    StartingPawnSubset = 4,
    UniqueMatch = 5,
    CampaignKnown = 6,
    LineageConsistent = 7,
    CountsValid = 8,
}

/// <summary>Urgency of a reason, ordered like <see cref="ProfileFindingSeverity"/>.</summary>
public enum AuditReasonSeverity
{
    Info = 0,
    Warning = 1,
    Error = 2,
}

/// <summary>
/// Stable machine-readable reasons for an audit (T2-A-2). The numeric value is the suffix of
/// <see cref="AuditCodes.Text"/>, so a code never changes once shipped. The 3xxx block belongs to audits;
/// import problems use 1xxx (<see cref="ImportErrorCode"/>) and profile diagnosis 2xxx
/// (<see cref="ProfileDiagnosisCode"/>). Problems already diagnosed by those APIs are intentionally absent.
/// </summary>
public enum AuditReasonCode
{
    None = 0,

    /// <summary>No live campaign to match, or an ending refers to a campaign absent from the profile's records.</summary>
    MissingCampaign = 3001,

    /// <summary>The probe or every candidate has an incomplete colony fingerprint.</summary>
    IncompleteFingerprint = 3002,

    /// <summary>No candidate has the probe's fingerprint hash.</summary>
    FingerprintMismatch = 3003,

    /// <summary>A fingerprint matched, but the starting-pawn sets are not in a subset relation.</summary>
    StartingPawnMismatch = 3004,

    /// <summary>More than one campaign satisfies every match criterion; the existing ordinal id tie-break applies.</summary>
    AmbiguousMatch = 3005,

    /// <summary>Save lineage records this ending type at a different ordinal.</summary>
    ConflictingEnding = 3006,

    /// <summary>Lineage data exists for this campaign but has no entry for this ending.</summary>
    MissingLineageEvidence = 3007,

    /// <summary>Negative ledger counts, or a seeded trace that claims departures.</summary>
    ImpossibleCounts = 3008,
}

/// <summary>Maps audit codes to stable player-facing text and severity, the way
/// <see cref="ImportErrorCodes"/> and <see cref="ProfileDiagnosisCodes"/> do.</summary>
public static class AuditCodes
{
    /// <summary>The stable code, e.g. <c>RWS-A3001</c>; empty for <see cref="AuditReasonCode.None"/>.</summary>
    public static string Text(this AuditReasonCode code)
        => code == AuditReasonCode.None ? "" : "RWS-A" + ((int)code).ToString("D4", CultureInfo.InvariantCulture);

    /// <summary>The fixed severity of a reason code; a single source of truth for the verdict.</summary>
    public static AuditReasonSeverity Severity(this AuditReasonCode code) => code switch
    {
        AuditReasonCode.IncompleteFingerprint or AuditReasonCode.AmbiguousMatch or AuditReasonCode.MissingLineageEvidence
            => AuditReasonSeverity.Warning,
        AuditReasonCode.None => AuditReasonSeverity.Info,
        _ => AuditReasonSeverity.Error,
    };
}

/// <summary>One criterion's outcome and contribution to the confidence percentage.
/// <paramref name="Detail"/> is a bounded, identifier-only explanation (counts and states), never user text or a path.</summary>
public readonly record struct AuditCriterion(
    AuditCriterionKind Criterion,
    AuditOutcome Outcome,
    int Weight,
    int Contribution,
    string Detail);

/// <summary>One reason for the verdict. <paramref name="Subject"/> is a bounded campaign identifier.</summary>
public readonly record struct AuditReason(AuditReasonCode Code, string Subject = "")
{
    /// <summary>The stable text of <see cref="Code"/>.</summary>
    public string CodeText => Code.Text();

    /// <summary>The fixed urgency of <see cref="Code"/>.</summary>
    public AuditReasonSeverity Severity => Code.Severity();
}

/// <summary>The structured explanation of one audit decision. Criteria and reasons are in fixed order;
/// <see cref="Ok"/> is true only for a fully confirmed decision.</summary>
public sealed record AuditResult(
    AuditVerdict Verdict,
    int Confidence,
    IReadOnlyList<AuditCriterion> Criteria,
    IReadOnlyList<AuditReason> Reasons)
{
    public bool Ok => Verdict == AuditVerdict.Confirmed;
}

/// <summary>Accumulates criteria in a fixed order; no allocation until a reason is actually found and no LINQ.</summary>
internal sealed class AuditBuilder
{
    private static readonly AuditReason[] NoReasons = Array.Empty<AuditReason>();

    private readonly List<AuditCriterion> _criteria;
    private List<AuditReason>? _reasons;
    private int _earned;
    private int _applicable;
    private bool _hasErrorReason;

    internal AuditBuilder(int capacity) => _criteria = new List<AuditCriterion>(capacity);

    internal void Add(AuditCriterionKind kind, AuditOutcome outcome, int weight, string detail)
    {
        var contribution = outcome == AuditOutcome.Passed ? weight : 0;
        _criteria.Add(new AuditCriterion(kind, outcome, weight, contribution, detail));
        if (outcome != AuditOutcome.NotApplicable)
            _applicable += weight;
        _earned += contribution;
    }

    internal void Skip(AuditCriterionKind kind, int weight)
        => Add(kind, AuditOutcome.NotApplicable, weight, "not evaluated");

    internal void Reason(AuditReasonCode code, string subject = "")
    {
        (_reasons ??= new List<AuditReason>(2)).Add(new AuditReason(code, Bound(subject)));
        if (code.Severity() == AuditReasonSeverity.Error)
            _hasErrorReason = true;
    }

    internal AuditResult Build()
    {
        AuditVerdict verdict;
        if (_hasErrorReason)
            verdict = AuditVerdict.Contradicted;
        else if ((_reasons is { Count: > 0 }) || _earned < _applicable)
            verdict = AuditVerdict.Inconclusive;
        else
            verdict = AuditVerdict.Confirmed;
        var confidence = _applicable == 0 ? 0 : (int)((100L * _earned) / _applicable);
        return new AuditResult(verdict, confidence, _criteria, _reasons is null ? NoReasons : _reasons);
    }

    /// <summary>Bound identifiers from a damaged profile so one bad record cannot produce a huge reason subject.</summary>
    private static string Bound(string? value)
    {
        const int MaxLength = 80;
        var text = value ?? "";
        return text.Length > MaxLength ? string.Concat(text.AsSpan(0, MaxLength), "...") : text;
    }
}

/// <summary>
/// Explains <see cref="CampaignMatcher.FindCampaignIdFor"/> without calling it or changing its result: the same
/// fingerprint, hash and starting-pawn-subset criteria are re-evaluated and reported, including the deterministic
/// tie-break when several campaigns match. Read-only and allocation-light; no LINQ in the scan loop.
/// </summary>
public static class MatchAudit
{
    private const int WeightCampaignPresent = 1;
    private const int WeightFingerprintComplete = 2;
    private const int WeightFingerprintMatch = 3;
    private const int WeightStartingPawnSubset = 3;
    private const int WeightUniqueMatch = 1;

    /// <summary>Explains the campaign id <see cref="CampaignMatcher.FindCampaignIdFor"/> would return for
    /// <paramref name="identity"/>, or why no unique id can be established.</summary>
    public static AuditResult AuditCampaignMatch(Profile profile, ColonyIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(identity);

        var audit = new AuditBuilder(5);
        var campaigns = profile.LiveCampaigns;
        var count = campaigns?.Count ?? 0;
        if (count == 0)
        {
            audit.Add(AuditCriterionKind.CampaignPresent, AuditOutcome.Failed, WeightCampaignPresent, "live campaigns: 0");
            audit.Reason(AuditReasonCode.MissingCampaign);
            audit.Skip(AuditCriterionKind.FingerprintComplete, WeightFingerprintComplete);
            audit.Skip(AuditCriterionKind.FingerprintMatch, WeightFingerprintMatch);
            audit.Skip(AuditCriterionKind.StartingPawnSubset, WeightStartingPawnSubset);
            audit.Skip(AuditCriterionKind.UniqueMatch, WeightUniqueMatch);
            return audit.Build();
        }

        audit.Add(AuditCriterionKind.CampaignPresent, AuditOutcome.Passed, WeightCampaignPresent,
            "live campaigns: " + count.ToString(CultureInfo.InvariantCulture));

        var probeHash = identity.FingerprintHash();
        var withFingerprint = 0;
        for (var i = 0; i < count; i++)
        {
            var candidate = campaigns![i];
            if (candidate?.Identity?.FingerprintHash() is not null)
                withFingerprint++;
        }
        if (probeHash is null || withFingerprint == 0)
        {
            audit.Add(AuditCriterionKind.FingerprintComplete, AuditOutcome.Failed, WeightFingerprintComplete,
                "probe: " + (probeHash is null ? "incomplete" : "complete") + "; candidates with fingerprint: "
                + withFingerprint.ToString(CultureInfo.InvariantCulture));
            audit.Reason(AuditReasonCode.IncompleteFingerprint);
            audit.Skip(AuditCriterionKind.FingerprintMatch, WeightFingerprintMatch);
            audit.Skip(AuditCriterionKind.StartingPawnSubset, WeightStartingPawnSubset);
            audit.Skip(AuditCriterionKind.UniqueMatch, WeightUniqueMatch);
            return audit.Build();
        }

        audit.Add(AuditCriterionKind.FingerprintComplete, AuditOutcome.Passed, WeightFingerprintComplete,
            "probe: complete; candidates with fingerprint: " + withFingerprint.ToString(CultureInfo.InvariantCulture));

        var sameHash = 0;
        var matches = 0;
        for (var i = 0; i < count; i++)
        {
            var candidate = campaigns![i];
            var candidateIdentity = candidate?.Identity;
            if (candidateIdentity?.FingerprintHash() is not { } hash || !string.Equals(hash, probeHash, StringComparison.Ordinal))
                continue;
            sameHash++;
            if (SubsetEitherWay(candidateIdentity.StartingPawnIds, identity.StartingPawnIds))
                matches++;
        }

        if (sameHash == 0)
        {
            audit.Add(AuditCriterionKind.FingerprintMatch, AuditOutcome.Failed, WeightFingerprintMatch,
                "candidates with same fingerprint: 0");
            audit.Reason(AuditReasonCode.FingerprintMismatch);
            audit.Skip(AuditCriterionKind.StartingPawnSubset, WeightStartingPawnSubset);
            audit.Skip(AuditCriterionKind.UniqueMatch, WeightUniqueMatch);
            return audit.Build();
        }

        audit.Add(AuditCriterionKind.FingerprintMatch, AuditOutcome.Passed, WeightFingerprintMatch,
            "candidates with same fingerprint: " + sameHash.ToString(CultureInfo.InvariantCulture));

        if (matches == 0)
        {
            audit.Add(AuditCriterionKind.StartingPawnSubset, AuditOutcome.Failed, WeightStartingPawnSubset,
                "candidates with subset pawns: 0");
            audit.Reason(AuditReasonCode.StartingPawnMismatch);
            audit.Skip(AuditCriterionKind.UniqueMatch, WeightUniqueMatch);
            return audit.Build();
        }

        audit.Add(AuditCriterionKind.StartingPawnSubset, AuditOutcome.Passed, WeightStartingPawnSubset,
            "candidates with subset pawns: " + matches.ToString(CultureInfo.InvariantCulture));

        if (matches > 1)
        {
            audit.Add(AuditCriterionKind.UniqueMatch, AuditOutcome.Failed, WeightUniqueMatch,
                "matching campaigns: " + matches.ToString(CultureInfo.InvariantCulture));
            audit.Reason(AuditReasonCode.AmbiguousMatch);
        }
        else
        {
            audit.Add(AuditCriterionKind.UniqueMatch, AuditOutcome.Passed, WeightUniqueMatch, "matching campaigns: 1");
        }
        return audit.Build();
    }

    /// <summary>The same ordinal subset relation as <see cref="CampaignMatcher.SameColony"/>, null-safe for
    /// damaged data and without the HashSet allocations of the matcher's grouping path.</summary>
    private static bool SubsetEitherWay(List<string>? a, List<string>? b)
    {
        var left = a ?? EmptyPawns;
        var right = b ?? EmptyPawns;
        var leftInRight = ContainsAll(left, right);
        return leftInRight || ContainsAll(right, left);
    }

    private static bool ContainsAll(List<string> needle, List<string> haystack)
    {
        for (var i = 0; i < needle.Count; i++)
        {
            var value = needle[i];
            var found = false;
            for (var j = 0; j < haystack.Count; j++)
            {
                if (!string.Equals(value, haystack[j], StringComparison.Ordinal))
                    continue;
                found = true;
                break;
            }
            if (!found)
                return false;
        }
        return true;
    }

    private static readonly List<string> EmptyPawns = new();
}

/// <summary>
/// Explains one recorded <see cref="EndingEvent"/> against the campaign records and the save lineage that
/// back it. Duplicate ledger records remain PR-3's <see cref="ProfileDiagnosisCode.DuplicateEnding"/>, and
/// save-read failures remain <see cref="ImportErrorCode"/>; neither is reported a second time here.
/// </summary>
public static class EndingLedgerAudit
{
    private const int WeightCampaignKnown = 3;
    private const int WeightLineageConsistent = 3;
    private const int WeightCountsValid = 2;

    /// <summary>Audits <paramref name="ending"/> against <paramref name="profile"/> without changing either.</summary>
    public static AuditResult AuditEnding(Profile profile, EndingEvent ending)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(ending);

        var audit = new AuditBuilder(4);
        var campaign = ending.CampaignId ?? "";
        var live = profile.LiveCampaigns;
        var saves = profile.SaveObservations;
        var records = 0;
        if (live is not null)
            for (var i = 0; i < live.Count; i++)
                if (string.Equals(live[i]?.CampaignId, campaign, StringComparison.Ordinal))
                    records++;
        if (saves is not null)
            for (var i = 0; i < saves.Count; i++)
                if (string.Equals(saves[i]?.Identity?.ModCampaignId, campaign, StringComparison.Ordinal))
                    records++;

        if (records == 0)
        {
            audit.Add(AuditCriterionKind.CampaignKnown, AuditOutcome.Failed, WeightCampaignKnown, "campaign records: 0");
            audit.Reason(AuditReasonCode.MissingCampaign, campaign);
            audit.Skip(AuditCriterionKind.LineageConsistent, WeightLineageConsistent);
            audit.Skip(AuditCriterionKind.CountsValid, WeightCountsValid);
            return audit.Build();
        }

        audit.Add(AuditCriterionKind.CampaignKnown, AuditOutcome.Passed, WeightCampaignKnown,
            "campaign records: " + records.ToString(CultureInfo.InvariantCulture));

        var lineageSeen = false;
        var matching = 0;
        var conflicting = 0;
        if (saves is not null)
            for (var i = 0; i < saves.Count; i++)
            {
                var save = saves[i];
                if (save is null || !string.Equals(save.Identity?.ModCampaignId, campaign, StringComparison.Ordinal))
                    continue;
                var lineage = save.Lineage;
                if (lineage is null)
                    continue;
                for (var j = 0; j < lineage.Count; j++)
                {
                    // Any entry is evidence that the save carried a lineage; the type is what we compare.
                    lineageSeen = true;
                    var entry = lineage[j];
                    if (entry.Type != ending.Type)
                        continue;
                    if (entry.Ordinal == ending.Ordinal)
                        matching++;
                    else
                        conflicting++;
                }
            }

        if (!lineageSeen)
        {
            // A live ending has no save lineage until the next save is read; that is not a defect.
            audit.Skip(AuditCriterionKind.LineageConsistent, WeightLineageConsistent);
        }
        else if (conflicting > 0)
        {
            audit.Add(AuditCriterionKind.LineageConsistent, AuditOutcome.Failed, WeightLineageConsistent,
                "matching: " + matching.ToString(CultureInfo.InvariantCulture) + "; conflicting: "
                + conflicting.ToString(CultureInfo.InvariantCulture));
            audit.Reason(AuditReasonCode.ConflictingEnding, campaign);
        }
        else if (matching == 0)
        {
            audit.Add(AuditCriterionKind.LineageConsistent, AuditOutcome.Failed, WeightLineageConsistent,
                "matching: 0; conflicting: 0");
            audit.Reason(AuditReasonCode.MissingLineageEvidence, campaign);
        }
        else
        {
            audit.Add(AuditCriterionKind.LineageConsistent, AuditOutcome.Passed, WeightLineageConsistent,
                "matching: " + matching.ToString(CultureInfo.InvariantCulture) + "; conflicting: 0");
        }

        var party = ending.PartyAtEnding;
        var countsValid = ending.Ordinal >= 0 && ending.Departed >= 0 && ending.LaunchedTotalAfter >= 0
            && (party is null || party >= 0)
            && !(ending.Source == EndingSource.SeededTrace && ending.Departed != 0);
        audit.Add(AuditCriterionKind.CountsValid, countsValid ? AuditOutcome.Passed : AuditOutcome.Failed,
            WeightCountsValid,
            "departed: " + ending.Departed.ToString(CultureInfo.InvariantCulture)
            + "; party: " + (party?.ToString(CultureInfo.InvariantCulture) ?? "none")
            + "; launched total after: " + ending.LaunchedTotalAfter.ToString(CultureInfo.InvariantCulture)
            + "; source: " + ending.Source);
        if (!countsValid)
            audit.Reason(AuditReasonCode.ImpossibleCounts, campaign);

        return audit.Build();
    }
}
