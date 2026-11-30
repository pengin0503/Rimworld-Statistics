# PR-5 progress — T2-E-1 colony memo & tags (Core only)

Repo: `/home/hatch/workspace/rimworld-statistics-v21`
Branch: `feat/v2.2-t2e1-memo-tags` (created from latest `main`, PR-4 merge `77b4b2a` — verified with `git log main`; branch initially pointed at that commit, no prior PR-5 work in the tree).
Base check: `git rev-parse HEAD main` both `77b4b2a8def44a262b16f92bab19fa26d4c9314a` at start.
Note: the older `DSH-PR5-PROGRESS.md` (2026-11-27) belongs to the **v2.1 T1-E UI** work, not this PR; it was not used as a resume point. This file is the task's PROGRESS.md.

## Step 1 — Survey (complete, written before coding)

Goal: map how colony/campaign data is modelled and persisted in `Source/RimworldStatistics.Core`, find existing memo/tag-like fields, and identify migration/versioning machinery exercised by the PR-1 fixtures — to avoid duplicating work.

### Model and ownership

- `Source/RimworldStatistics.Core/Model/Profile.cs`: `Profile` is the single persisted record file (`profile.json`). It owns `List<SaveObservation> SaveObservations`, `List<LiveCampaign> LiveCampaigns`, `List<EndingEvent> EndingEvents`, `UserDecisions`, `List<ColonyKeyEntry> ColonyKeys`, `ImportState`, `ModMetricDescriptors`, `List<MetricObservation> MetricObservations`. `CurrentSchemaVersion = 2` (schema 1 = pre-numeric-expansion, v2.1 and earlier files may be either); `Profile`, `UserDecisions`, `ColonyKeyEntry`, `ImportState` and `LiveCampaign` all carry `[JsonExtensionData]`.
- `Model/LiveCampaign.cs`: one **recorded campaign** (`CampaignId`, `Identity`, `Max`/`Latest` observations, `Display`, `GameVersions`) with extension data. Recording updates these objects (`Profiles/ProfileMutations.cs`); they are not stable user-owned containers.
- `Model/ColonyIdentity.cs`: fingerprint fields (`SeedString`, `PersistentRandomValue`, `StartingTile`, `GameStartAbsTick`, `FirstWealthBits`, `StartingPawnIds`) and `FingerprintHash()`; also has extension data.
- `Matching/Colony.cs` + `Matching/CampaignMatcher.cs`: a **colony is rebuilt, never stored**. `BuildColonies(Profile)` groups observations/live campaigns by campaign id and fingerprint and assigns a stable key: `"fp:<hash>"`, `"fp:<hash>#n"` or `"id:<campaignId>"`, with `AliasKeys` for merges/duplicate ledger entries. `ColonyKeys` is the persistent ledger that makes these keys stable across runs. `UserDecisions.ExcludedCampaignKeys` and `ManualMerges` are user-owned decisions stored **by colony key** in the profile, i.e. the exact ownership pattern for per-colony metadata.
- `Stats/ColonyPresentation.cs` / `Stats/ViewPreferences.cs`: an existing per-colony **display name** map (`ColonyDisplayNames`) keyed by canonical colony key with alias fallback; it is presentation/view state, kept outside `profile.json`, and is a useful precedent for key+alias lookup but not a memo or tag field. `ColonyHistoryFavorites` likewise resolves aliases. No free-text memo, notes, comment, tag or label field exists in the profile model or any record type (searched `Memo|Tags|Notes?|Label|Comment|DisplayName|CustomName` in Core model/backup/diagnostics/import; only MOD/unit display labels and the view-state display names exist).
- Conclusion on ownership: store memo/tags in the **profile**, keyed by the same stable colony key as user decisions (not inside `LiveCampaign`, which is recording-owned and can be split/merged/updated), and support alias lookup like `ColonyPresentation.TryGetCustomName`.

### Persistence, serialization and migration machinery

- `Model/ProfileJson.cs`: `System.Text.Json`, camelCase, enum strings, UTC ISO dates, `JavaScriptEncoder.Create(UnicodeRanges.All)` (so Japanese/unicode text is written as-is), `NumberHandling = AllowNamedFloatingPointLiterals`. `Deserialize` calls `Normalize(Profile)` which converts null lists to empty and drops null elements, and initializes nested objects; it never truncates strings. All profile writes in the repo go through `ProfileJson.SerializeTo` / `SerializeToUtf8Bytes` (Core `ProfileStore`, `ProfileSession`, `DataManagementTab`, backups), and every nested type has `[JsonExtensionData]`, so a field unknown to an older build is preserved verbatim on its next save.
- `Profiles/ProfileStore.cs`: loads primary then `.previous`/bak1..bak3; `SchemaVersionOf` treats a missing `schemaVersion` as 1; versions greater than `CurrentSchemaVersion` are read-only; lower versions are upgraded in memory (`profile.SchemaVersion = 2`) and the original bytes of a schema-1 source are copied once to `profile.v1.json` before the first write. Writes are atomic with three backups and a byte-level external-change check. `SameStatistics` compares JSON objects while ignoring only `importState`; the fast path depends on the serializer emitting `importState` immediately followed by `modMetricDescriptors`, so **a new top-level property must be declared after `MetricObservations`** (i.e. last) to keep that marker valid.
- `Backup/ProfileBackup.cs` validates a backup's manifest schema against `Profile.CurrentSchemaVersion` and deserializes with `ProfileJson`; no per-field migration exists.
- Error-code conventions (for validation findings): `ImportErrorCode` (1xxx → `RWS-E1001`), `ProfileDiagnosisCode` (2xxx → `RWS-D2001`), `AuditReasonCode` (3xxx → `RWS-A3001`), each with a `Codes.Text()` extension and stable enum values. The 4xxx block is free; use `RWS-M4xxx` for memo/tag validation.
- PR-1 fixtures: `Tests/.../Core/Profiles/MigrationRegressionTests.cs` has a full synthetic **schema-1** `V1Profile` with legacy unknown fields at every level (asserted byte-identical after re-save), tests for an old game save imported into a schema-1 profile, and a schema-1 backup restore. `ProfileStoreFuzzTests` covers malformed XML/JSON. No legacy fixture contains memo/tags (they did not exist), so "v2.1 → new format" is simply an absent field; the fixture can be reused unchanged and extended with assertions that memo/tags load empty.
- Positive forward-compatibility finding: because `Profile` has `[JsonExtensionData]`, a v2.1 build that loads a new profile keeps the unknown `colonyMemoTags` property and writes it back unchanged on re-save. This will be pinned by a test that simulates an older build with a test-only model (known fields + extension data). No "conservative format fallback" is needed.

### Planned conservative design (not yet implemented)

1. New model `ColonyMemoEntry` (`Key`, `Memo`, `Tags`, `[JsonExtensionData]`) and a new **last** top-level `Profile` property `List<ColonyMemoEntry> ColonyMemoTags` serialized as `colonyMemoTags`. No `CurrentSchemaVersion` bump: the new field is additive/optional, which is what preserves both directions of compatibility and keeps every existing fixture valid.
2. `ProfileJson.Normalize` initializes the new list/entries (missing → empty), preserving over-limit or duplicate user data from disk verbatim (no truncation, no dedupe on load).
3. UI-independent `ColonyMemoTags` API: lookup by canonical key with alias fallback; `SetMemo` / `SetTags` / `AddTag` / `RemoveTag` / `Validate`; validation returns stable `ColonyMemoErrorCode` values (`RWS-M4xxx`) and never mutates on failure. Limits (recorded as assumptions below) are applied only to new edits, never to data read from disk.
4. Core tests: save→load round trip (unicode included); v2.1-format/schema-1 fixture loads with empty memo/tags and re-saves losslessly; size/count/duplicate/empty/unicode edge cases; unrelated profile data untouched; older-build re-save preserves the new field.

### Assumptions (conservative readings of an ambiguous brief)

- "Per-colony (per-campaign/profile, matching the survey's ownership)" means the stable **`Colony.Key`** ledger used by `UserDecisions`, not a global profile-wide memo and not a `LiveCampaign` field (see survey conclusion).
- "No silent truncation of pre-existing data" means load/normalize keeps all stored characters/tags exactly; validation reports over-limit stored data rather than repairing it. Edit APIs reject over-limit new input atomically instead of clipping it.
- Limits: memo ≤ 2000 UTF-16 chars, tag ≤ 64 chars, ≤ 16 tags per colony, key ≤ 256 chars, no blank/control-character tags; duplicate tags compared case-insensitively (`OrdinalIgnoreCase`). These are bounded like `ViewPreferences` but enforced with error codes (no truncation), as the brief requires.
- "UI-independent" means no changes under `Source/RimworldStatistics`; no `About.xml`, publish.yml, release notes, CHANGELOG or Languages changes.

## Step 2 — Data model / storage / migration (complete)

Files changed:
- `Source/RimworldStatistics.Core/Model/ColonyMemoEntry.cs` (new): `Key`, `Memo`, `Tags`, `[JsonExtensionData]`; extension data follows the existing `ColonyKeyEntry`/`LiveCampaign` pattern.
- `Source/RimworldStatistics.Core/Model/Profile.cs`: new last top-level property `List<ColonyMemoEntry> ColonyMemoTags` → JSON `colonyMemoTags`; no schema-version bump (additive optional field). Being last preserves the `importState` → `modMetricDescriptors` byte-marker fast path in `ProfileStore.SameStatistics`.
- `Source/RimworldStatistics.Core/Model/ProfileJson.cs`: `Normalize` initializes `colonyMemoTags`, `key`, `memo`, `tags` to the same empty defaults as a new entry; stored values are copied verbatim (no clipping/dedupe/trim).
- `Source/RimworldStatistics.Core/ColonyMemoTags.cs` (new): UI-independent find/set APIs with canonical-key + alias lookup; atomic validation with `ColonyMemoErrorCode` 4001–4007 / `RWS-M4xxx` and constants (memo 2000, tag 64, tags 16, key 256). `AddTag` is idempotent for an existing case-insensitive tag; `Validate` reports stored over-limit/duplicate data without modifying it.

Result: `DOTNET_ROOT=$HOME/.dotnet ~/.dotnet/dotnet build Source/RimworldStatistics.Core -c Release --no-restore` — succeeded, 0 warnings / 0 errors.

## Step 3 — Core tests (complete)

File changed: `Tests/RimworldStatistics.Core.Tests/Core/Profiles/ColonyMemoTagsTests.cs` (new, 9 facts):
1. `MemoAndTags_RoundTripThroughProfileStore_AndUseCamelCaseJson` — save→load, unicode/Japanese memo, tags, empty memo, JSON shape, second save stable.
2. `V21FormatProfile_LoadsWithEmptyMemoTags_AndResavesLosslessly` — full v2.1-format schema-2 fixture with unknown legacy fields at every level; loads empty, resave keeps every value and legacy field.
3. `Schema1Fixture_LoadsWithEmptyMemoTags_AndResaveKeepsTheOriginalBytes` — PR-1-style schema-1 fixture, `profile.v1.json` byte copy, empty memo/tags.
4. `OlderBuild_Resave_PreservesUnknownMemoTagsField` — test-only older-build model with `[JsonExtensionData]`; unknown `colonyMemoTags` survives an old-build re-save verbatim.
5. `Limits_RejectNewEditsWithoutMutation_AndUseStableErrorCodes` — exact max allowed, +1 rejected, invalid key/tag/control char, too many tags; codes `RWS-M4003`/`RWS-M4006`; no mutation on failure; empty/null clear.
6. `DuplicateTags_AreRejectedOnSet_AndIgnoredOnAdd` — case-insensitive duplicates; idempotent add/remove.
7. `StoredOverLimitData_IsKeptVerbatim_AndReportedByValidate` — over-limit/duplicates from disk kept exactly and reported, not truncated.
8. `MemoEdits_LeaveAllUnrelatedProfileDataUntouched` — observations, live campaign, ending, decisions, colony keys, import state unchanged.
9. `AliasLookup_FindsEntryWrittenUnderAnotherColonyKey` — canonical/alias lookup without duplicate entries.

Result: `dotnet test Tests/RimworldStatistics.Core.Tests -c Release --filter FullyQualifiedName~ColonyMemoTagsTests` — 9 total, 9 passed, 0 failed, 0 skipped.

## Step 4 — Test run (complete)

Command: `DOTNET_ROOT=$HOME/.dotnet ~/.dotnet/dotnet test Tests/RimworldStatistics.Core.Tests -c Release` (full suite).
Result: **2587 total / 2573 passed / 0 failed / 14 skipped** (skips are the private-save/game-assembly tests that need local files, same as baseline). The known flake `PerformanceContractTests.RecordingIntoAnExistingCounterAllocatesNothing` did not fail. Core build in Release: 0 warnings / 0 errors.

## Step 4 — Test run (not started)

## Step 5 — Commit, patch and SUMMARY (complete)

All six files (five code/test files plus this progress file) are committed on `feat/v2.2-t2e1-memo-tags`, based on `main` at `77b4b2a`. No push, no PR. Deliverables live outside the repo at `~/workspace/rimworld-statistics/implementation.patch` (`git diff main..HEAD`) and `~/workspace/rimworld-statistics/SUMMARY.md` (design, survey, counts, files). `git diff --cached --check` reported no whitespace errors. No UI, About.xml, publish.yml, release notes, CHANGELOG or Languages file is included.
