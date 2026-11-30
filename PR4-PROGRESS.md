# PR-4 progress: T2-A-2 CampaignMatcher / EndingLedger audit (Core)

Branch: `feat/v2.2-t2a2-audit` (created from main `931fb03`, v2.1.0 + Phase 0 PR-1..PR-3
+ Neon fixes #476–#480). Scope: UI-independent Core audit/explanation layer + Core tests.
No UI, About.xml version, publish.yml, release notes, CHANGELOG or Languages changes.
The audit is a **new read-only layer**: it changes no matching outcome, threshold,
ledger write or existing profile format.

## 1. Survey of existing machinery (done before coding)

### CampaignMatcher — what exists
- `Source/RimworldStatistics.Core/Matching/CampaignMatcher.cs`
  - `SameColony` (`:9-16`): the exact decision criteria — both identities need a
    fingerprint (`ColonyIdentity.HasFingerprint`, `Model/ColonyIdentity.cs:31-32`),
    equal `FingerprintHash()` (SHA-256 prefix, cached, `:34-69`), and starting-pawn
    sets in a subset relation either way (`:373-410`).
  - `FindCampaignIdFor` (`:18-23`): filters `profile.LiveCampaigns` by `SameColony`,
    then `OrderBy(campaignId, Ordinal).FirstOrDefault()` — the ambiguity tie-break is
    deterministic and **not** an error today.
  - `BuildColonies` / `BuildColoniesCancellable` (`:26-81`): grouping by campaign id
    (`:100-143`), then fingerprint + pawn subset (`:145-189`), ending attachment
    (`:327-344`), stable key minting / collision numbering (`:191-318`), manual merges
    (`:346-371`) and trace/lineage reconciliation (`:46-79`). It may append to
    `Profile.ColonyKeys` — it is a mutating rebuild, not an explanation API.
  - `Colony` (`Matching/Colony.cs`): rebuilt view with keys, aliases, observations,
    live records, endings, recovered endings, traces and user decisions.
- `Source/RimworldStatistics.Core/Profiles/ProfileSession.cs:766` uses the cancellable
  rebuild; `GameComponent_RimworldStatistics.cs:106` uses `FindCampaignIdFor` to stamp
  the campaign id on live observations. No other production caller.
- Tests: `Tests/.../Core/Stats/CampaignMatcherTests.cs` (17 cases) pin every criterion,
  ordering, key collision and alias/decision behavior. These stay unmodified.

### EndingLedger — what exists
- `Source/RimworldStatistics.Core/Endings/EndingLedger.cs`
  - `Record` (`:22-42`): ordinal = count of same-type entries already in the save's
    `lineage`; appends the `LineageEntry` and returns the `EndingEvent`.
  - `SeedTraces` (`:45-57`): 0th, `SeededTrace` records with 0 departures for trace
    types missing from lineage. `ExcerptOf` (`:59-71`) truncates credits text.
  - `EndingSignal` (`:10`) carries type, departed, excerpt and an optional confirmed
    `Party`; `CreditsContext.cs` resolves the hook signal.
- `Source/RimworldStatistics.Core/Profiles/ProfileMutations.cs:120-146`: `UpsertEnding`
  deduplicates on `(CampaignId, Type, Ordinal, DevMode)` and merges the larger counts.
- `Source/RimworldStatistics.Core/Reading/EndingTraces.cs`: `Detect`, `Explains` (type
  groups), `Representative`, `Unexplained`, `FirstTraceUtc` — reconciliation evidence.
  `CampaignMatcher.cs:46-79` and `ColonyChronicle.cs:871-979` already consume it.
- Tests: `Tests/.../Core/Stats/EndingLedgerTests.cs` (16 cases) pin ordinal reuse,
  seeded traces, excerpting and `CreditsContext`. These stay unmodified.

### Existing diagnostics / codes / "confidence" — what exists
- PR-3 `Diagnostics/ProfileDiagnosis.cs`: `ProfileDiagnosis.Diagnose` → sealed result,
  `ProfileFinding` records, ordered `ProfileFindingSeverity`, stable `ProfileDiagnosisCode`
  values 2001–2008 with `RWS-D####` text (`ProfileDiagnosisCodes.Text`), lazy empty
  result, ordinal sort, tolerant of null collections, no LINQ in loops. This is the
  pattern to follow; **duplicate ending records are already diagnosed as D2007**, and
  duplicate colony keys as D2006 — the audit must not re-report those.
- `Import/ImportErrorCodes.cs` (1xxx / `RWS-E####`) and `ImportProblems.cs`: classified
  save-read problems per `SaveObservation.ErrorCode` (`:21-22`); a failed save is
  already explained, so the audit does not duplicate import error reporting.
- `Stats/ColonySaveLineage.cs:19-39`: `SaveLineageParentState` explains checkpoint
  parentage (`MissingParent`, `InvalidOrConflictedParent`, `SelfConflicted`), already
  shown in the lineage UI and diagnosed as a profile issue in PR-3's survey. Not copied.
- `Model/PartialReason.cs` + `PartialReasonClassifier`: priority order and reason
  classification for Partial metrics; a pattern for ordered enum semantics only.
- `Stats/MetricEvidence.cs`: capture proof quality (`UnknownLegacy`/`Experimental`/
  `Verified`/`Mixed`) for metric values, unrelated to match confidence.
- `Diagnostics/DiagnosticSummaryBuilder.cs`: anonymous aggregate counts (colonies,
  endings, failed saves, stopped units), no per-decision verdict/reason codes.
- **No existing API** returns a per-campaign-match or per-ending-ledger-entry
  explanation, criterion outcome, confidence or machine-readable reason code.
  No `Audit*` type exists in Core (`grep` over `Source/RimworldStatistics.Core`).

### Candidate verdicts
| Candidate | Already covered? | Decision |
| --- | --- | --- |
| SameColony criteria explanation (fingerprint, pawn subset) | Criteria exist as bool logic only; no explanation data | **Implement** a re-evaluation layer that mirrors (never changes) them |
| Multiple matching campaigns | Deterministic `OrderBy(id).FirstOrDefault()` already resolves it; no explanation | **Implement** `AmbiguousMatch` explanation only (no behavior change) |
| Missing campaign / unknown id | `AttachEndings` silently creates an `id:` colony; no reason code | **Implement** audit reason (no behavior change) |
| Duplicate ending / duplicate colony key | PR-3 `D2007` / `D2006` | **Do not implement** (no duplicate diagnosis) |
| Failed/unidentifiable save explanation | `ImportErrorCode` (`RWS-E1xxx`) | **Do not implement** |
| Checkpoint parent conflicts | `ColonySaveLineage.SaveLineageParentState` | **Do not implement** |
| Ending trace explanation | `EndingTraces.Explains` / `Unexplained`, consumed by matcher & chronicle | **Reuse** as evidence; no second classifier |
| Colony-key assignment explanation | Deterministic in `AssignKeys`; not part of a match decision or ledger entry | Out of scope for PR-4 (a later view PR can reuse this result shape) |

## 2. Design decisions / assumptions (recorded before coding)

- Assumption: "campaign match decision" means `CampaignMatcher.FindCampaignIdFor`
  (the decision consumed by live recording); "ending-ledger entry" means one
  `EndingEvent` in `Profile.EndingEvents`. `BuildColonies` is deliberately not
  re-explained here because it is a mutating rebuild and would need a different result
  shape; no matching behavior changes.
- New file `Source/RimworldStatistics.Core/Diagnostics/MatchAudit.cs` in the existing
  `RimworldStatistics.Core` namespace, with `MatchAudit.AuditCampaignMatch(Profile,
  ColonyIdentity)` and `EndingLedgerAudit.AuditEnding(Profile, EndingEvent)`.
- Result shape follows PR-3: sealed `AuditResult` (verdict, confidence, ordered criteria,
  ordered reasons, `Ok`), `readonly record struct` criterion/reason items (as elsewhere
  in Core: `LineageEntry`, `ProfileCapacity`, `CsvField`), stable enum codes in a new
  3xxx block with `RWS-A####` text to avoid colliding with `RWS-E1xxx` / `RWS-D2xxx`.
- Verdicts: `Confirmed` (all applicable criteria passed), `Inconclusive` (only
  Warning/Info reasons), `Contradicted` (at least one Error reason). Confidence is a
  deterministic integer percentage = 100 × earned weight ÷ applicable weight (0 when
  nothing is applicable); ambiguous matches stay Inconclusive, never Contradicted.
- Ending lineage criterion is evaluated only when the campaign has save observations
  carrying lineage entries. A live ending before the next save legitimately has no
  save lineage, so that criterion is `NotApplicable`, not a false failure.
- Pure/read-only: no mutation, no file IO, no LINQ in scan loops, shared static empty
  reason array, deterministic fixed criterion/reason order, tolerant of null collections.
- Duplicate ending detection stays solely in `ProfileDiagnosis` (D2007); an ending
  audit reports only conflicts with *save lineage* and impossible counts.

## 3. Implementation / verification log

### Step 1 — survey (done)
Survey of `CampaignMatcher`, `EndingLedger`, existing diagnostics/codes and PR-3 patterns
recorded in sections 1–2 above, before any production code was written. No pre-existing
audit/explanation API or confidence score exists; duplicate ledger records and import
failures are already diagnosed elsewhere and are deliberately not duplicated.

### Step 2 — Core audit API (done)
Files changed: `Source/RimworldStatistics.Core/Diagnostics/MatchAudit.cs` (new).
- `AuditVerdict` (`Confirmed`/`Inconclusive`/`Contradicted`), `AuditOutcome`
  (`Passed`/`Failed`/`NotApplicable`), `AuditCriterionKind` (8 stable criteria),
  `AuditReasonSeverity` (ordered like `ProfileFindingSeverity`).
- `AuditReasonCode` in the 3xxx block, `AuditCodes.Text()` → `RWS-A####`, fixed
  `Severity()`: `MissingCampaign` 3001, `IncompleteFingerprint` 3002,
  `FingerprintMismatch` 3003, `StartingPawnMismatch` 3004, `AmbiguousMatch` 3005,
  `ConflictingEnding` 3006, `MissingLineageEvidence` 3007, `ImpossibleCounts` 3008.
- `AuditCriterion` / `AuditReason` readonly record structs and sealed `AuditResult`
  (verdict, deterministic confidence percentage, ordered criteria and reasons, `Ok`).
- `MatchAudit.AuditCampaignMatch(Profile, ColonyIdentity)` mirrors `SameColony` /
  `FindCampaignIdFor` (fingerprint completeness, ordinal hash equality, pawn subset,
  uniqueness) without calling or changing the matcher.
- `EndingLedgerAudit.AuditEnding(Profile, EndingEvent)` checks campaign existence,
  save-lineage (type, ordinal) consistency and bounded ledger counts; lineage is
  `NotApplicable` until a save with lineage exists. Duplicate endings stay D2007.
- Internal `AuditBuilder`: fixed criterion order, lazy reason list with shared static
  empty array, no LINQ in scan loops, bounded reason subjects, no profile mutation.
- Fix applied during verification: any lineage entry counts as lineage evidence (not
  only entries of the ending's own type); error reasons dominate warning reasons in
  the verdict.

### Step 3 — Core tests (done)
Files changed: `Tests/RimworldStatistics.Core.Tests/Core/Diagnostics/AuditExplanationTests.cs`
(new, 20 tests): clean match/ledger fully explained and confirmed; one planted defect
per code with exact reason-code sequences and confidence; audit determinism across
candidate order; no profile mutation; unchanged `FindCampaignIdFor` result including
the ambiguous tie-break; duplicate-ending case left to `ProfileDiagnosis`; code-format
and null-argument contracts. Existing matcher/ledger tests were not modified.
`DOTNET_ROOT=$HOME/.dotnet ~/.dotnet/dotnet test Tests/RimworldStatistics.Core.Tests -c Release
-p:NuGetAudit=false --filter FullyQualifiedName~AuditExplanationTests` → 20 passed, 0 failed.
(The `-p:NuGetAudit=false` property is needed only because the sandbox's NuGet HTTP
cache is read-only; it does not change test or production behavior.)

### Step 4 — full suite (done)
`DOTNET_ROOT=$HOME/.dotnet NUGET_HTTP_CACHE_PATH=/tmp/rws-nuget-cache ~/.dotnet/dotnet test
Tests/RimworldStatistics.Core.Tests -c Release` → 2578 total, 2564 succeeded, 14 skipped
(private-input tests), 0 failed. The known `PerformanceContractTests.RecordingIntoAnExistingCounterAllocatesNothing`
flake did not occur. `NUGET_HTTP_CACHE_PATH` redirects NuGet's vulnerability cache away from
the sandbox's read-only home path; it changes no test or production behavior. Baseline before
this PR was 2558 / 2544 / 14 — exactly the 20 new audit tests were added. Existing
`CampaignMatcherTests` and `EndingLedgerTests` are unmodified and pass.

### Step 5 — deliverables / commit (done)
Files in repo committed on `feat/v2.2-t2a2-audit`:
- `Source/RimworldStatistics.Core/Diagnostics/MatchAudit.cs`
- `Tests/RimworldStatistics.Core.Tests/Core/Diagnostics/AuditExplanationTests.cs`
- `PR4-PROGRESS.md`
No UI, About.xml, publish.yml, release notes, CHANGELOG or Languages file was touched.
`implementation.patch` and `SUMMARY.md` are written to `~/workspace/rimworld-statistics/`
(outside the repo). No push and no PR.
