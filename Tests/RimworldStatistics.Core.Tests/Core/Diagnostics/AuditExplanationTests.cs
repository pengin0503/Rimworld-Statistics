namespace RimworldStatistics.Core.Tests.Diagnostics;

/// <summary>PR-4: the audit layer explains matcher / ending-ledger evidence without changing either behavior.</summary>
public sealed class AuditExplanationTests
{
    private static readonly DateTime T0 = new(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static List<string> Pawns(string ids)
        => ids.Split(',').Select(i => i.StartsWith("Thing_", StringComparison.Ordinal) ? i : "Thing_Human" + i).ToList();

    private static ColonyIdentity Id(string seed = "s", int prv = 7, string tile = "1,0", int start = 0,
        float wealth0 = 12560f, string pawns = "1", string? id = null)
        => new()
        {
            SeedString = seed,
            PersistentRandomValue = prv,
            StartingTile = tile,
            GameStartAbsTick = start,
            FirstWealthBits = BitConverter.SingleToUInt32Bits(wealth0),
            StartingPawnIds = Pawns(pawns),
            ModCampaignId = id,
        };

    private static LiveCampaign Live(string id, ColonyIdentity? identity = null)
        => new() { CampaignId = id, Identity = identity ?? Id() };

    private static Profile WithLive(params LiveCampaign[] live)
    {
        var profile = new Profile();
        profile.LiveCampaigns.AddRange(live);
        return profile;
    }

    private static void AssertCodes(AuditResult result, params AuditReasonCode[] expected)
        => Assert.Equal(expected, result.Reasons.Select(r => r.Code));

    // ---- Campaign match audit -------------------------------------------------

    [Fact]
    public void CleanMatch_IsFullyExplainedAndConfirmed()
    {
        var profile = WithLive(Live("g1", Id(pawns: "1,2,3")));
        var probe = Id(pawns: "2");

        var result = MatchAudit.AuditCampaignMatch(profile, probe);

        Assert.True(result.Ok);
        Assert.Equal(AuditVerdict.Confirmed, result.Verdict);
        Assert.Equal(100, result.Confidence);
        Assert.Empty(result.Reasons);
        Assert.Equal(new[]
        {
            new AuditCriterion(AuditCriterionKind.CampaignPresent, AuditOutcome.Passed, 1, 1, "live campaigns: 1"),
            new AuditCriterion(AuditCriterionKind.FingerprintComplete, AuditOutcome.Passed, 2, 2,
                "probe: complete; candidates with fingerprint: 1"),
            new AuditCriterion(AuditCriterionKind.FingerprintMatch, AuditOutcome.Passed, 3, 3,
                "candidates with same fingerprint: 1"),
            new AuditCriterion(AuditCriterionKind.StartingPawnSubset, AuditOutcome.Passed, 3, 3,
                "candidates with subset pawns: 1"),
            new AuditCriterion(AuditCriterionKind.UniqueMatch, AuditOutcome.Passed, 1, 1, "matching campaigns: 1"),
        }, result.Criteria);
        // The audit never decides the match: the unchanged matcher still returns g1.
        Assert.Equal("g1", CampaignMatcher.FindCampaignIdFor(profile, probe));
    }

    [Fact]
    public void NoLiveCampaign_YieldsMissingCampaignOnly()
    {
        var result = MatchAudit.AuditCampaignMatch(new Profile(), Id());

        Assert.False(result.Ok);
        Assert.Equal(AuditVerdict.Contradicted, result.Verdict);
        Assert.Equal(0, result.Confidence);
        AssertCodes(result, AuditReasonCode.MissingCampaign);
        Assert.Equal(5, result.Criteria.Count);
        Assert.Equal(AuditOutcome.Failed, result.Criteria[0].Outcome);
        Assert.All(result.Criteria.Skip(1), c => Assert.Equal(AuditOutcome.NotApplicable, c.Outcome));
    }

    [Fact]
    public void IncompleteProbeFingerprint_YieldsIncompleteFingerprintOnly()
    {
        var profile = WithLive(Live("g1"));
        var probe = Id();
        probe.FirstWealthBits = null;

        var result = MatchAudit.AuditCampaignMatch(profile, probe);

        Assert.Equal(AuditVerdict.Inconclusive, result.Verdict);
        Assert.Equal(33, result.Confidence);
        AssertCodes(result, AuditReasonCode.IncompleteFingerprint);
        Assert.Null(CampaignMatcher.FindCampaignIdFor(profile, probe));
    }

    [Fact]
    public void CandidateWithoutFingerprint_YieldsIncompleteFingerprintOnly()
    {
        var identity = Id();
        identity.FirstWealthBits = null;
        var result = MatchAudit.AuditCampaignMatch(WithLive(Live("g1", identity)), Id());

        AssertCodes(result, AuditReasonCode.IncompleteFingerprint);
        Assert.Equal(AuditReasonSeverity.Warning, result.Reasons[0].Severity);
        Assert.Equal("RWS-A3002", result.Reasons[0].CodeText);
    }

    [Fact]
    public void DifferentFingerprint_YieldsFingerprintMismatchOnly()
    {
        var profile = WithLive(Live("g1"));

        var result = MatchAudit.AuditCampaignMatch(profile, Id(wealth0: 40000f));

        Assert.Equal(AuditVerdict.Contradicted, result.Verdict);
        Assert.Equal(50, result.Confidence);
        AssertCodes(result, AuditReasonCode.FingerprintMismatch);
        Assert.Null(CampaignMatcher.FindCampaignIdFor(profile, Id(wealth0: 40000f)));
    }

    [Fact]
    public void NonSubsetPawns_YieldsStartingPawnMismatchOnly()
    {
        var profile = WithLive(Live("g1", Id(pawns: "1,2")));

        var result = MatchAudit.AuditCampaignMatch(profile, Id(pawns: "3,4"));

        Assert.Equal(AuditVerdict.Contradicted, result.Verdict);
        Assert.Equal(66, result.Confidence);
        AssertCodes(result, AuditReasonCode.StartingPawnMismatch);
    }

    [Fact]
    public void TwoMatchingCampaigns_YieldsAmbiguousMatchOnly_AndKeepsOrdinalTieBreak()
    {
        var profile = WithLive(Live("g2", Id(pawns: "1,2")), Live("g1", Id(pawns: "1,2")));
        var probe = Id(pawns: "2");

        var result = MatchAudit.AuditCampaignMatch(profile, probe);

        Assert.False(result.Ok);
        Assert.Equal(AuditVerdict.Inconclusive, result.Verdict);
        Assert.Equal(90, result.Confidence);
        AssertCodes(result, AuditReasonCode.AmbiguousMatch);
        Assert.Equal("RWS-A3005", result.Reasons[0].CodeText);
        Assert.Equal("g1", CampaignMatcher.FindCampaignIdFor(profile, probe));   // unchanged behavior
    }

    [Fact]
    public void MatchAudit_IsDeterministicAcrossCandidateOrder()
    {
        var a = MatchAudit.AuditCampaignMatch(
            WithLive(Live("g1", Id(pawns: "1,2")), Live("g2", Id(pawns: "1,2"))), Id(pawns: "2"));
        var b = MatchAudit.AuditCampaignMatch(
            WithLive(Live("g2", Id(pawns: "1,2")), Live("g1", Id(pawns: "1,2"))), Id(pawns: "2"));

        Assert.Equal(a.Verdict, b.Verdict);
        Assert.Equal(a.Confidence, b.Confidence);
        Assert.Equal(a.Criteria, b.Criteria);
        Assert.Equal(a.Reasons, b.Reasons);
    }

    [Fact]
    public void MatchAudit_DoesNotMutateTheProfile()
    {
        var profile = WithLive(Live("g1", Id(pawns: "1,2")));
        var before = ProfileJson.Serialize(profile);

        MatchAudit.AuditCampaignMatch(profile, Id(pawns: "2"));

        Assert.Equal(before, ProfileJson.Serialize(profile));
    }

    // ---- Ending ledger audit --------------------------------------------------

    private static EndingEvent Ship(int ordinal = 0, string campaign = "g1", DateTime? utc = null, int departed = 1,
        int total = 2, EndingSource source = EndingSource.Live)
        => new()
        {
            CampaignId = campaign,
            Type = EndingType.Ship,
            Ordinal = ordinal,
            Source = source,
            TicksGame = 1000,
            RealTimeUtc = utc ?? T0,
            Departed = departed,
            LaunchedTotalAfter = total,
            GameVersion = "1.7.4985 rev1269",
        };

    private static Profile WithLineage(EndingEvent ending, params LineageEntry[] lineage)
    {
        var profile = WithLive(Live(ending.CampaignId));
        profile.SaveObservations.Add(new SaveObservation
        {
            FileName = "save.rws",
            Status = ObservationStatus.Ok,
            LastWriteUtc = T0,
            Identity = new ColonyIdentity { ModCampaignId = ending.CampaignId, StartingPawnIds = Pawns("1") },
            Lineage = lineage.ToList(),
        });
        profile.EndingEvents.Add(ending);
        return profile;
    }

    [Fact]
    public void CleanEndingWithLineage_IsFullyExplainedAndConfirmed()
    {
        var ending = Ship();
        var profile = WithLineage(ending, new LineageEntry(EndingType.Ship, 0, 1000));

        var result = EndingLedgerAudit.AuditEnding(profile, ending);

        Assert.True(result.Ok);
        Assert.Equal(AuditVerdict.Confirmed, result.Verdict);
        Assert.Equal(100, result.Confidence);
        Assert.Empty(result.Reasons);
        Assert.Equal(new[]
        {
            new AuditCriterion(AuditCriterionKind.CampaignKnown, AuditOutcome.Passed, 3, 3, "campaign records: 2"),
            new AuditCriterion(AuditCriterionKind.LineageConsistent, AuditOutcome.Passed, 3, 3, "matching: 1; conflicting: 0"),
            new AuditCriterion(AuditCriterionKind.CountsValid, AuditOutcome.Passed, 2, 2,
                "departed: 1; party: none; launched total after: 2; source: Live"),
        }, result.Criteria);
    }

    [Fact]
    public void EndingBeforeNextSave_HasNoLineageCriterionButIsConfirmed()
    {
        var ending = Ship();
        var profile = WithLive(Live("g1"));
        profile.EndingEvents.Add(ending);

        var result = EndingLedgerAudit.AuditEnding(profile, ending);

        Assert.True(result.Ok);
        Assert.Equal(100, result.Confidence);
        Assert.Equal(AuditOutcome.NotApplicable, result.Criteria[1].Outcome);
        Assert.Empty(result.Reasons);
    }

    [Fact]
    public void UnknownEndingCampaign_YieldsMissingCampaignOnly()
    {
        var ending = Ship(campaign: "missing");
        var profile = WithLive(Live("g1"));
        profile.EndingEvents.Add(ending);

        var result = EndingLedgerAudit.AuditEnding(profile, ending);

        Assert.Equal(AuditVerdict.Contradicted, result.Verdict);
        Assert.Equal(0, result.Confidence);
        AssertCodes(result, AuditReasonCode.MissingCampaign);
        Assert.Equal("RWS-A3001", result.Reasons[0].CodeText);
        Assert.Equal("missing", result.Reasons[0].Subject);
        Assert.All(result.Criteria.Skip(1), c => Assert.Equal(AuditOutcome.NotApplicable, c.Outcome));
    }

    [Fact]
    public void LineageWithDifferentOrdinal_YieldsConflictingEndingOnly()
    {
        var ending = Ship(ordinal: 0);
        var profile = WithLineage(ending, new LineageEntry(EndingType.Ship, 1, 1000));

        var result = EndingLedgerAudit.AuditEnding(profile, ending);

        Assert.Equal(AuditVerdict.Contradicted, result.Verdict);
        Assert.Equal(62, result.Confidence);
        AssertCodes(result, AuditReasonCode.ConflictingEnding);
        Assert.Equal(AuditReasonSeverity.Error, result.Reasons[0].Severity);
    }

    [Fact]
    public void LineageWithoutThisEnding_YieldsMissingLineageEvidenceOnly()
    {
        var ending = Ship();
        var profile = WithLineage(ending, new LineageEntry(EndingType.VoidEmbraced, 0, 900));

        var result = EndingLedgerAudit.AuditEnding(profile, ending);

        Assert.Equal(AuditVerdict.Inconclusive, result.Verdict);
        Assert.Equal(62, result.Confidence);
        AssertCodes(result, AuditReasonCode.MissingLineageEvidence);
        Assert.Equal("RWS-A3007", result.Reasons[0].CodeText);
    }

    [Fact]
    public void NegativeParty_YieldsImpossibleCountsOnly()
    {
        var ending = Ship();
        ending.PartyAtEnding = -1;
        var profile = WithLineage(ending, new LineageEntry(EndingType.Ship, 0, 1000));

        var result = EndingLedgerAudit.AuditEnding(profile, ending);

        Assert.Equal(AuditVerdict.Contradicted, result.Verdict);
        Assert.Equal(75, result.Confidence);
        AssertCodes(result, AuditReasonCode.ImpossibleCounts);
    }

    [Fact]
    public void SeededTraceWithDepartures_YieldsImpossibleCountsOnly()
    {
        var ending = Ship(departed: 3, source: EndingSource.SeededTrace);
        var profile = WithLineage(ending, new LineageEntry(EndingType.Ship, 0, 1000));

        var result = EndingLedgerAudit.AuditEnding(profile, ending);

        AssertCodes(result, AuditReasonCode.ImpossibleCounts);
        Assert.Equal(75, result.Confidence);
    }

    [Fact]
    public void DuplicateEnding_IsLeftToProfileDiagnosis_NotReportedByTheAudit()
    {
        var ending = Ship();
        var profile = WithLineage(ending, new LineageEntry(EndingType.Ship, 0, 1000));
        profile.EndingEvents.Add(Ship());   // exact (campaign, type, ordinal, dev mode) duplicate

        var audit = EndingLedgerAudit.AuditEnding(profile, ending);
        var diagnosis = ProfileDiagnosis.Diagnose(profile);

        Assert.Empty(audit.Reasons);
        Assert.True(audit.Ok);
        Assert.Contains(diagnosis.Findings, f => f.Code == ProfileDiagnosisCode.DuplicateEnding);
    }

    [Fact]
    public void EndingAudit_DoesNotMutateTheProfile()
    {
        var ending = Ship();
        var profile = WithLineage(ending, new LineageEntry(EndingType.Ship, 0, 1000));
        var before = ProfileJson.Serialize(profile);

        EndingLedgerAudit.AuditEnding(profile, ending);

        Assert.Equal(before, ProfileJson.Serialize(profile));
    }

    // ---- Shared code contract -------------------------------------------------

    [Fact]
    public void CodesAreStableUniqueFormattedAndHaveFixedSeverity()
    {
        var codes = Enum.GetValues<AuditReasonCode>().Where(c => c != AuditReasonCode.None).ToArray();

        Assert.Equal(8, codes.Length);
        Assert.Equal(codes.Length, codes.Select(c => (int)c).Distinct().Count());
        foreach (var code in codes)
        {
            Assert.Matches("^RWS-A[0-9]{4}$", code.Text());
            Assert.Equal("RWS-A" + ((int)code).ToString("D4"), code.Text());
        }
        Assert.Equal("", AuditReasonCode.None.Text());
        Assert.Equal(AuditReasonSeverity.Error, AuditReasonCode.MissingCampaign.Severity());
        Assert.Equal(AuditReasonSeverity.Error, AuditReasonCode.ConflictingEnding.Severity());
        Assert.Equal(AuditReasonSeverity.Warning, AuditReasonCode.AmbiguousMatch.Severity());
    }

    [Fact]
    public void NullArgumentsThrow()
    {
        Assert.Throws<ArgumentNullException>(() => MatchAudit.AuditCampaignMatch(null!, Id()));
        Assert.Throws<ArgumentNullException>(() => MatchAudit.AuditCampaignMatch(new Profile(), null!));
        Assert.Throws<ArgumentNullException>(() => EndingLedgerAudit.AuditEnding(null!, Ship()));
        Assert.Throws<ArgumentNullException>(() => EndingLedgerAudit.AuditEnding(new Profile(), null!));
    }
}
