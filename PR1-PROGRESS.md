# PR-1 (T2-G-1) progress — migration regression tests + corrupted-XML fuzzing

Branch: `feat/v2.2-t2g1-migration-fuzz` (from main `7c90fc9`, v2.1.0).
Scope from the brief / Phase 0 plan: survey first, add Core Q4 (migration) and Q15 (corrupted input) tests,
change production code **only** when a new test exposes a real bug, do not touch release/UI/language files.

## Survey (before coding) — what already exists

### 1. Migration / version-upgrade code in `Source/RimworldStatistics.Core`

**Profile file (`profile.json`) schema 1 → 2**

- `Model/Profile.cs`: `Profile.CurrentSchemaVersion = 2` ("2: numeric observations", numeric expansion design §2).
  `Profile.SchemaVersion` defaults to 2.
- `Profiles/ProfileStore.cs`:
  - `Load(DateTime utcNow)` tries primary, `.previous`, `.bak1`…`.bak3`; `SchemaVersionOf` (internal) reads the
    top-level integer `schemaVersion`; a missing field means **schema 1** (as v1 wrote it).
  - `version > 2` → `ProfileLoadSource.NewerSchema`, `ReadOnly = true`, file left untouched.
  - `version < 2` → remembers the source path/bytes; the in-memory profile gets `SchemaVersion = 2`.
    The very first `Save` copies the old file byte-for-byte to `profile.v1.json` (`ProtectV1Source`,
    `V1CopyFileName`) before writing schema 2; an existing copy is never overwritten, and a changed source aborts the write.
  - `TryDeserialize` swallows `JsonException`, `NotSupportedException`, `InvalidOperationException`, `FormatException`;
    an unparsable primary is renamed to `profile.json.corrupt-<UTC stamp>` and the next backup is used.
  - `Save`/`SaveSerialized`/`SaveCanonical` use atomic replace + 3 rotated backups and byte-exact external-change checks.
- `Model/ProfileJson.cs`: `Deserialize` normalizes legacy data (null lists → empty, null elements dropped, null nested
  objects created, negative `PermanentTalesDroppedThroughTick` cleared). `[JsonExtensionData]` on `Profile`,
  `UserDecisions`, `ColonyKeyEntry`, `ImportState`, and observation/metric types preserves unknown fields on re-save.
  The v1 → v2 migration adds no new data: v1 profiles simply have no `metricObservations`.
- `Backup/ProfileBackup.cs` + `Backup/BackupManifest.cs`: ZIP backups store `profileSchemaVersion`;
  `Validate`/`Inspect` reject a mismatch with the actual file and a schema newer than `Profile.CurrentSchemaVersion`.

**Save-file / reader version handling**

- `Reading/SaveVersionGate.cs`: one positive-list gate. Current 1.7 section schema admitted only for "1.7";
  counter defaults and timed outputs admitted for "1.5", "1.6", "1.7"; unknown/malformed/future versions answer false
  to every question (1.7-only sections skipped).
- `Reading/SaveReader.cs`: `Version = 22`, comment documents each version's new output. `ReadDetailed(string)` and
  `ReadDetailed(Stream, …)` never throw: `ReadStream` wraps the whole parse in try/catch and turns any exception into a
  `SaveObservation` with `ObservationStatus.Error`; a bad root becomes "not a savegame"; `Failed()` records the exception
  type/message. `ReadUnlessCancelled` retries exactly once only for `ChangedDuringRead`.
- `Reading/RecordsCodec.cs`: `Decode` throws `FormatException`/`InvalidDataException`; `TryDecodeLimited` returns false
  for bad/oversized series. `Reading/RawInflate.cs` rejects truncated/malformed deflate with `InvalidDataException`
  (rather than `DeflateStream`'s silent truncation).
- `Import/ImportProblems.cs`: `Classify` maps Error reasons to `Damaged` (Xml/InvalidData/Format/Overflow/TickAnomaly),
  `NotASave`, `Unreadable`, `ChangedDuringRead`, `MissingIdentity` (Unidentifiable), `Unexpected`.

### 2. Existing fixtures and old-format tests in `Tests/RimworldStatistics.Core.Tests`

- `Fixtures/SaveXmlBuilder.cs`: fluent synthetic `.rws` builder (`Meta`, `Info`, `Tick`/`TickRaw`, `World`, `Scenario`,
  `Storyteller`, `Stats`, `WealthTotal`/`WealthTotalRaw`/`WealthTotalDeflate`, `Recorder`, `Quest`, `Component`,
  `Maps`, `Unknown`, `Minimal()`), `Build()` returns UTF-8 XML bytes. `Fixtures/TempDir.cs` gives isolated directories;
  `Fixtures/TestProfileBuilders.cs` builds in-memory profiles/checkpoints.
- No checked-in older-format on-disk save/profile fixtures: real saves are **opt-in** via `RWSTATS_REAL_SAVES_DIR`
  (`Core/Reading/NumericRealSavesTests.cs`) and `RWS_PRIVATE_POST14_[A-E]` / chart-history env paths. Synthetic
  fixtures are built in code with `SaveXmlBuilder`.
- Migration regression tests that already exist (**do not duplicate**):
  - `Core/Stats/NumericProfileTests.cs`: `V1Body`/`V1WithoutSchema`/`V1Explicit` schema-1 JSON fixtures;
    `V1Profile_LoadsUnchanged_AndFirstWriteIsSchema2WithProtectedCopy` (fields kept, `profile.v1.json` written once,
    schemaVersion 2 on write), `V1Copy_IsWrittenOnce_AndNeverOverwritten`, `V1Copy_WriteFailure_DefersTheSchema2Write`,
    `V1Copy_AfterRecoveryFromBackup_ProtectsTheBackupThatWasRead`, `V1Copy_PrimaryReplacedByAnotherSession_WritesNothing`,
    `NewProfile_WritesSchema2_WithoutV1Copy`, `V2_UnknownFieldsAndBrokenValues_RoundTrip_WithoutDroppingOtherMetrics`,
    `V1Profile_HasEmptyMetricObservations_AndNullListsAreNormalized`.
  - `Common/SaveLineageContractTests.cs`: `AnOldProfileWithoutNumericRecordsOpensAndTakesNewModRecords`
    (schemaVersion 1 profile, no numeric records, new mod checkpoint imported).
  - `Core/Profiles/CheckpointArchiveTests.cs`: `OptionalMod_ArchiveCorruptionAndOldSchemaV1Upgrade_HandledSafely`
    (schemaVersion 1 profile + archive corruption).
  - `Core/Reading/SaveVersionGateTests.cs`: version → gate-question matrix, positive-list rules.
  - `Core/Reading/SaveReaderTests.cs`: `Read_AbsentElements_UseGameDefaults` (1.5 defaults), `Read_BasicSections`
    (1.6), `Read_TruncatedFile_IsError`, `Read_MalformedRecordsPayload_IsError`, `Read_NotASave_IsError`.
  - `Core/Profiles/ProfileStoreTests.cs`, `Core/AuditBoundaryAndConcurrencyTests.cs`: corrupt primary fallback,
    all-corrupt empty start, read-only newer schema, unreadable primary, BOM and same-text edits,
    `SchemaVersionOf` malformed-JSON cases.

### 3. Existing corrupted/malformed-input handling tests (**do not duplicate**)

- `Core/Reading/TickAnomalyTests.cs`: non-integer/negative/absurd `ticksGame`, `gameStartAbsTick`.
- `Core/Reading/NumericSaveReaderTests.cs`: invalid wealth series, malformed quest fields, truncated-file hash handling,
  oversized/invalid recorder series.
- `Core/Reading/HistoricFactionBackfillTests.cs`, `HistoricalHomeMapBackfillTests.cs`,
  `HistoricalResearchStateReaderTests.cs`: malformed/duplicate/huge historical fields degrade to Unknown/Partial
  without suppressing unrelated metrics.
- `Core/Reading/SaveReaderRetryTests.cs`: retry classification and cancellation seams.
- `Core/Profiles/ModelJsonTests.cs`, `Core/Stats/NumericProfileTests.cs`: non-finite numbers, quarantined metrics,
  unknown fields round-trip.

### Gaps identified for this PR (survey conclusion)

- **Q4**: the existing v1 tests use one small JSON body and assert only a few fields. There is no disk-fixture test
  that a *rich* legacy v1 profile (all v1 record families + unknown fields) loads, migrates to schema 2, is re-saved,
  and reloads with **all** data intact. There is also no checked-in synthetic test that an **older-game-format save**
  (1.5/1.6, which the reader still supports with counter defaults/timed outputs) imported into a profile survives
  the load → migrate → re-save → reload path; the only multi-version checks are opt-in real saves.
- **Q15**: field-level malformed values are covered, but there is no table-driven "fuzz-style" suite over *structural*
  XML corruption (empty input, XML declaration only, wrong/mismatched roots, elements in wrong places/types, DTD,
  absurd numeric values in unrelated fields) through the public `SaveReader` stream/path entry points, nor over
  malformed `ProfileStore.Load` JSON variants (wrong JSON types for known fields, empty file, huge numbers).
  These should assert a failure/Partial result and *no unhandled exception*.

### Survey cross-check (three independent read-only passes)

- Other version constants in Core: `SaveReader.Version = 22` (reader-output revision stored in
  `SaveObservation.ReaderVersion` and `MetricObservation.FormatVersion`), `MetricCheckpoint.CurrentFormatVersion = 1`,
  backup ZIP `Format = 1`, `BackupManifest.Kind` additive in v2.1. `ProfileMutations.NeedsRead` re-reads a save once
  after a reader-version bump; `UpsertMetricObservation` backfills `ModSetHash`; archive rows lacking
  `archivedMetrics` are read from extension data.
- A **schema-1 backup ZIP** is accepted by `ProfileBackup.Validate`/`Inspect` and restored byte-for-byte, after which
  `ProfileStore.Load` performs the schema upgrade. `ProfileBackupTests.Make` always defaults to schema 2 and only
  schema 3 rejection is tested, so this end-to-end path had no test.
- `SaveReader` uses `DtdProcessing.Prohibit` and `CheckCharacters = false`; `ReadStream` catches every exception except
  cancellation, which guarantees a `SaveObservation` result. `ReadRecorderChartVerified` and
  `RecordsCodec.TryDecodeLimited`/`RawInflate.Inflate` have narrower catch filters and were left to their existing
  tests (no new test exposed a bug there).
- Wrong JSON types in `metricObservations` are handled by `MetricObservationsConverter`: one bad observation is
  quarantined and written back unchanged, so this input is *graceful*, not a corrupt-primary fallback. The new test
  asserts that exact behavior instead of demanding an empty profile.

## Implementation log

### Tests added (all in `Tests/RimworldStatistics.Core.Tests`)

- `Core/Profiles/MigrationRegressionTests.cs` — three Q4 regression tests:
  1. `Schema1Profile_LoadsIntoSchema2_AndResaveKeepsEveryLegacyRecord`: on-disk rich schema-1 JSON fixture with all
     v1 record families and unknown fields at each `[JsonExtensionData]` level; load → in-memory schema 2 → re-save →
     reopen; checks every legacy value, the byte-identical `profile.v1.json` rollback copy, schemaVersion 2, and
     preservation of all unknown fields.
  2. `OlderGameSave_ImportsIntoSchema1Profile_AndSurvivesSchema2Resave`: synthetic 1.5 save fixture imported into a
     v1 profile through `ImportEngine`/`ProfileSession`; asserts identity/values/numeric observation survive disk
     re-save and reload, including the v1 rollback copy.
  3. `Schema1Backup_RestoresAndMigratesToSchema2WithoutLosingRecords`: schema-1 ZIP backup → validate → restore →
     load → save → reload.
- `Core/Reading/SaveReaderFuzzTests.cs` — Q15: table-driven empty/whitespace/declaration-only/DTD/unclosed/mismatched
  root XML plus a text-instead-of-children root and a namespaced root; a child element inside a scalar field;
  `gameStartAbsTick` beyond `int`; absurd counter and non-finite real-play values; an empty file through the path
  overload. Asserts a classifiable failure (`ImportProblems.Classify`) and no unhandled exception.
- `Core/Profiles/ProfileStoreFuzzTests.cs` — Q15: table-driven wrong JSON types, overflowing `schemaVersion` and
  numbers, truncation, empty/whitespace files, >64-level nesting; plus quarantined malformed metrics and fallback
  to a good backup when the primary has the wrong type.

### Production code

**None.** Every new test passed against the existing implementation; no file under `Source/` was modified.
The one initial test assumption that proved wrong (a wrong JSON type for `metrics` is quarantined by the codec rather
than rejecting the whole primary) was corrected in the test, not in production code.

### Test results

- New-test runs (`dotnet test Tests/RimworldStatistics.Core.Tests -c Release --filter ...`):
  migration 3/3 passed; fuzz 26/26 passed.
- Full Core suite (`DOTNET_ROOT=$HOME/.dotnet PATH=$HOME/.dotnet:$PATH ~/.dotnet/dotnet test
  Tests/RimworldStatistics.Core.Tests -c Release`): **passed** — total 2493, succeeded 2479, skipped 14
  (all opt-in tests requiring private/local saves or game assemblies), failed 0. The known flake
  `PerformanceContractTests.RecordingIntoAnExistingCounterAllocatesNothing` passed in this run.

### Scope check

Only `PR1-PROGRESS.md` and three new test files were added. No production source, `About.xml`, `publish.yml`,
release notes, `CHANGELOG`, UI source or language file was touched.
