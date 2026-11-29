# PR-3 progress: T2-A-1 profile self-diagnosis (Core)

Branch: `feat/v2.2-t2a1-profile-diagnosis` (from main `b1fc37f`, v2.1.0 + PR-1/PR-2).
Scope: S13 profile health diagnosis as a UI-independent Core API + Core tests. No UI,
no About.xml version, no publish.yml / release notes / CHANGELOG / Languages changes.
The diagnosis is a *new layer*: it never re-implements an existing warning.

## 1. Survey of existing machinery (done before coding)

T1-B landed as commit `2e32cbc` ("v2.1 T1-B: anomaly visibility & safe recovery"),
with related restore/accuracy work in `46f6c84` / `1bc0e3f` / `42761c9`. The release
summary is in `docs/releases/v2.1.0.md:13,37`.

### Profile size / 256 MB limit — already covered
- `Source/RimworldStatistics.Core/Profiles/ProfileStore.cs:190` — `MaxProfileFileBytes =
  256L * 1024 * 1024`; oversized primary is skipped and makes the session read-only
  (`ProfileStore.cs:119-124, 196-202`).
- `Source/RimworldStatistics.Core/Profiles/ProfileCapacity.cs` — pure
  `ProfileCapacity.ForSize(long)` → `ProfileCapacityLevel { Normal, Approaching,
  Critical, OverLimit }` with 75%/90% byte thresholds and `IsWarning` (`:4-40`).
- UI: `Source/RimworldStatistics/UI/ProfileStatusMonitor.cs:10-88` polls the size on a
  worker; `UI/DataManagementTab.cs:175-193` renders MB / percent / 256 MB cap;
  `UI/Dialog_RimworldStatistics.cs:320-328` sets the tab badge at ≥90%.
- Tests: `Tests/.../Profiles/ProfileCapacityTests.cs`.

### Cloud-sync / external change — already covered
- `ProfileStore.cs:19-32, 57-59, 386-441`: `ProfileExternalChange` and byte-for-byte
  `CheckExternalChange()` (same-length edits included; IO errors → `Unknown`/`Missing`).
- `Profiles/ProfileSession.cs:106-115` exposes it under the session lock; polled by
  `UI/ProfileStatusMonitor.cs:66-75`, rendered at `UI/DataManagementTab.cs:190-191`,
  contributes to the badge at `Dialog_RimworldStatistics.cs:327`.
- Tests: `Tests/.../Profiles/ProfileExternalChangeTests.cs`.

### Tab warning badges — already covered
- `UI/Dialog_RimworldStatistics.cs:186-195, 316-328`: `" (!)"` on the Data/Import tab
  when `ReadOnly`, `CorruptFileRenamedTo != null`, `IsChangedExternally`, or
  `IsCriticalCapacity`. (Chart lineage badges in `UI/Dialog_ColonySaveLineage.cs`
  are annotations, not profile health.)

### SDK / bucket-limit / failed-unit warnings — already covered
- `Stats/ExternalSdkMetricPolicy.cs:181-185` (`BreakdownBucketCap = 64`) fails closed to
  Partial; `Source/RimworldStatistics/Metrics/ExternalSdkHost.cs:102-136` logs
  `WarningOnce` for bucket/dedup caps.
- `DiagnosticSummaryBuilder.cs:14-32, 330-357` counts core/optional units by
  `UnitRecordingState`, stopped provider units and patch classes, and emits them in the
  anonymous summary; `UI/DiagnosticsPanel.cs:156-164, 234-252, 325-401` renders failed
  units/patches and chart-cache saturation. No new diagnosis needed here.

### Interactive recovery for corruption — already covered
- `ProfileStore.Load` (`ProfileStore.cs:90-188`) tries primary → `.previous` → bak1..3;
  invalid UTF-8 / missing schema / deserialize failure sets aside the primary as
  `profile.json.corrupt-<UTC>` (`:196-237`); newer schema → `ReadOnly`.
- `Backup/BackupManifest.cs:26-31` (`BackupProblem`), `Backup/ProfileBackup.cs:74-89,
  141-155, 157-227` (validate / newest valid / inspect), `Profiles/RetryableLoad.cs`.
- UI: `UI/DataManagementTab.cs:207-213, 215-235, 267-286` guided restore with preview;
  `UI/ProfileService.cs:121-178, 240-258` restore + load-problem logging.

### Structured result / code conventions to follow (T1-H and friends)
- `Import/ImportErrorCodes.cs` + `Import/ImportProblems.cs`: `enum ImportErrorCode` with
  *explicit stable numeric values* 1001-1007, `Text()` → `RWS-E1001`, and classifiers
  returning nullable enums / records.
- `Model/PartialReason.cs`: enum + explicit priority comparer (no generic Severity type).
- `Profiles/ProfileCapacity.cs`, `Stats/ModProviderDiscovery.cs:3-22`,
  `Backup/BackupManifest.cs:26-50`: sealed records / readonly record structs with
  `Ok` / `IsWarning` helpers; `DiagnosticSummaryBuilder.cs` keeps all exported text PII-free.
- The only existing "profile health" report is the anonymous `DiagnosticSummaryBuilder`
  (`Core/Diagnostics/DiagnosticSummaryBuilder.cs:111-395`): it counts failed saves,
  quarantined observations, conflicted checkpoints and descriptor counts, but produces
  **no health verdict, codes or severities**, and is not exposed as a diagnosis API.

### Candidate category verdicts

| Candidate | Status today | Decision |
| --- | --- | --- |
| (a) Structural corruption / inconsistency of stored data | Coarse file damage handled at load (`ProfileStore`, `ProfileBackup.Validate`); per-entry quarantine in `Model/ProfileJson.cs:81-146` and `Model/MetricObservation.cs:163-242` silently repairs/corrects. Checkpoint lineage links are already diagnosed by `Stats/ColonySaveLineage.cs:28-32,272,427-441,575` (`SaveLineageParentState.MissingParent` / `InvalidOrConflictedParent`, `UnprovenNodeCount`) and surfaced in `Stats/ColonySummaryReport.cs:48,168` + `UI/Dialog_ColonySaveLineage.cs:386-389`. **No structured in-memory check for quarantined records or duplicated observation identities.** | **Implement only those two gaps.** Whole-file corruption/recovery belongs to `ProfileStore`, and dangling checkpoint links belong to the lineage diagnosis — do not copy either. |
| (b) Orphaned references (mods no longer present) | `Profile.cs:52-53` deliberately keeps descriptors forever; `Stats/MetricRegistry.cs:286-296` and `Profiles/ProfileMutations.SnapshotCompaction.cs:243-249` silently tolerate unknown keys/providers; only a bare `persisted_mod_descriptors` count reaches the summary (`DiagnosticSummaryBuilder.cs:70,258,328`). `UnitRecordingState.TargetModMissing` is live acquisition, not stored data. Caveat: in-tree integrations (e.g. DBH, `Stats/DbhStatistics.cs:8-11`) write `mod.*` keys from `MetricRegistry.ImplementedCatalog` without persisted descriptors, so they are **not** orphans. | **Implement**: mod metric keys known neither to the persisted descriptor catalog nor to the built-in catalog, and descriptors whose owner package is absent from a supplied installed-mod set. |
| (c) Capacity pressure | Profile-file size is fully covered end-to-end (`ProfileCapacity` → status monitor → line + tab badge). Backup growth is silently bounded by `Backup/BackupRetention.cs:9-68` (20 files / 2 GiB) and has no diagnostic field. | **Do not implement.** Profile-file capacity would duplicate an existing warning; backup growth is file-store retention telemetry, not an inconsistency inside a profile, and is left for a later PR. |
| (d) Inconsistent counters / ledgers | `CompactedObservationCount` / `CompactedSampleCounts` (`Model/MetricObservation.cs:86-97`) are written by `Profiles/ProfileMutations.SnapshotCompaction.cs:177-179` and consumed with `?? 1` defaults (`Stats/MetricCalculator.cs:290`, `MetricCalculator.ChartHistory.cs:253`), never validated. `ColonyKeys` / `EndingEvents` dedup invariants (`Profiles/ProfileMutations.cs:120-146`, `Matching/CampaignMatcher.cs:197-318`) are never checked after load. `HistoryChangeIssue.CounterGap` is about game counters between checkpoints, not profile storage. | **Implement** duplicate key/ending ledger checks and nonsensical compaction counters. |

## 2. Design decisions

- New file `Source/RimworldStatistics.Core/Diagnostics/ProfileDiagnosis.cs`, namespace
  `RimworldStatistics.Core`, so it is usable without the game/UI assemblies.
- `ProfileDiagnosis.Diagnose(Profile, IReadOnlySet<string>? installedPackageIds = null)`
  returns a sealed `ProfileDiagnosisResult` with an ordered `IReadOnlyList<ProfileFinding>`.
  Each finding has a stable `ProfileDiagnosisCode` (explicit numbers, `RWS-D####` via
  `ProfileDiagnosisCodes.Text()` following `ImportErrorCodes`), a `ProfileFindingSeverity`
  (`Info`/`Warning`/`Error` ordered like `PartialReason` priority), a subject identifier and
  a count. `Ok` is true for an empty finding list.
- Pure and read-only: never mutates the profile, never touches files, never throws on
  malformed-but-deserialized data; null collections are tolerated as empty (as
  `ProfileJson.Normalize` does). No LINQ in the scan loops; a single lazily created result
  list and the static empty result keep healthy profiles allocation-light. Findings are
  sorted by (code, subject, count) with ordinal comparison, so output is deterministic.
- The installed-package set is optional: with `null` the API cannot know which MODs are
  present, so the "owner MOD missing" check is skipped rather than guessed; an explicitly
  empty set means every stored descriptor's owner is missing. Built-in catalog keys are
  treated as explained even without a persisted descriptor.
- File loading, backup validation and the 256 MB limit stay in `ProfileStore` /
  `ProfileBackup` / `ProfileCapacity`; this PR adds no second copy of them.

## 3. Implementation / verification log

Implemented (Core + Core tests only; no UI, version, release, changelog or language file touched):

- `Source/RimworldStatistics.Core/Diagnostics/ProfileDiagnosis.cs` (new): `ProfileDiagnosis.Diagnose(Profile,
  IReadOnlySet<string>? installedPackageIds = null)` → `ProfileDiagnosisResult` (`Ok`, ordered
  `IReadOnlyList<ProfileFinding>`). Each finding has a stable `ProfileDiagnosisCode` (2xxx block,
  `RWS-D####` via `ProfileDiagnosisCodes.Text()`, following T1-H's `ImportErrorCodes`), an ordered
  `ProfileFindingSeverity`, a bounded identifier subject and an occurrence count. Eight codes cover:
  - structural inconsistency: `QuarantinedObservation` (2001, Warning), `QuarantinedMetricEntry`
    (2002, Warning), `DuplicateObservationKey` (2003, Error);
  - orphaned references: `MissingModDescriptor` (2004, Warning; built-in catalog keys are excluded),
    `OrphanedModDescriptor` (2005, Info, only when an installed-package inventory is supplied);
  - inconsistent ledgers/counters: `DuplicateColonyKey` (2006, Warning), `DuplicateEnding`
    (2007, Warning), `InvalidCompactionCount` (2008, Warning).
  Dangling checkpoint links are deliberately **not** re-diagnosed: `ColonySaveLineage` already
  reports them as `MissingParent` / `InvalidOrConflictedParent` / unproven saves.
  The scan is read-only, tolerates null collections, uses no LINQ in its loops, allocates the
  findings list only when something is found (shared static `Empty` otherwise), and sorts findings
  by (code, subject, count) with ordinal comparison for deterministic output.
- `Tests/RimworldStatistics.Core.Tests/Core/Diagnostics/ProfileDiagnosisTests.cs` (new): 16 tests —
  healthy profile yields no findings, null/empty collections, one planted defect per code with exact
  code/severity/subject/count checks, a built-in DBH key with no persisted descriptor is not an
  orphan, an explicitly empty installed inventory orphans every descriptor, deterministic ordering
  across mutation order, no profile mutation, and stable unique code formatting.
- `Tests/RimworldStatistics.Core.Tests/Fixtures/TestProfileBuilders.cs`: extended the PR-1 fixture
  helpers with `ModDescriptor`, `SaveSnapshotMetrics` and a `DiagnosisProfile()` healthy baseline.

Verification:

- `DOTNET_ROOT=$HOME/.dotnet ~/.dotnet/dotnet test Tests/RimworldStatistics.Core.Tests -c Release
  --filter FullyQualifiedName~ProfileDiagnosisTests` → 16 passed, 0 failed.
- `DOTNET_ROOT=$HOME/.dotnet ~/.dotnet/dotnet test Tests/RimworldStatistics.Core.Tests -c Release`
  → 2509 total, 2495 succeeded, 14 skipped (private-input tests), 0 failed. The known
  `PerformanceContractTests.RecordingIntoAnExistingCounterAllocatesNothing` flake did not occur.

Production behavior changes: none. `ProfileDiagnosis` is additive, is not called anywhere yet, and
changes no existing save/load path; UI exposure is deliberately left for the post-device-check PR.
