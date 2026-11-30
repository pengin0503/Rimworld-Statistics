# PR7-PROGRESS.md (task progress file for PR-7 / T2-F-1)

## Setup / base

- Brief: Phase 1 PR-7 of `v2.2-tier2-implementation-plan.md` (structured JSON export + anonymous/detailed presets,
  Core only); pen's Phase 1 go-ahead 2026-11-30.
- Checked `git log main`: main head is `2f6dace`, the merge of PR-6 / T2-E-2 (`727c5f8`). The requested branch
  `feat/v2.2-t2f1-json-export` already existed locally, checked out at that exact commit with a clean working tree;
  no new branch was created. No `PR7-PROGRESS.md` existed, so work starts at step 1 (no steps to resume).
- Branch stays local: no push, no PR. Deliverables (`implementation.patch`, `SUMMARY.md`) go to
  `~/workspace/rimworld-statistics/`, not the repo.

## Step 1 — Survey first (before coding, 2026-11-30)

### 1a. Existing export machinery in `Source/RimworldStatistics.Core/Export/`

- `StatisticsExport.Write(...)` writes exactly `TotalFileCount = 7` files into a directory, via staging + atomic
  directory move: `summary.csv`, `colony_metrics.csv`, `colonies.csv`, `rankings.csv`, `endings.csv`,
  `colony_metric_history.csv` (all through `CsvWriter`), plus `manifest.json`.
  - CSV columns contain colony keys/names, world/scenario/storyteller/faction names, save counts, UTC stamps and
    `BasicMetrics.Keys` values. `CsvWriter` formats numbers with `double.ToString("R", CultureInfo.InvariantCulture)`
    and integers with `CultureInfo.InvariantCulture`; non-finite numbers become empty cells.
  - `BuildSummaryTable` / `RenderMarkdown` / `RenderTsv` reuse one `ExportTable` for CSV and clipboard buttons.
  - Optional history series and a `Profile` may be passed in; histories are computed only by
    `MetricCalculator.BuildColonyChartHistoriesCore` (no second computation path).
- `ColonyReportHtmlExport`: full standalone/offline HTML colony report, filenames sanitized by `SanitizeFileName`
  and written atomically. `ColonyChronicleExport`: Markdown and HTML chronicle exports, sharing the HTML section
  renderer with the report. Neither touches JSON.
- `ColonyReportHtmlExport.BuildExportFileName` / `StatisticsExport.DefaultDirectoryName` introduce UTC stamps and
  Guids in **file names only**, never inside export documents.

### 1b. JSON paths that already exist (none is a statistics snapshot export)

- `StatisticsExport.Write` writes `manifest.json`: anonymous object `{ createdUtc, modVersion, scope, language,
  rows, columns }` serialized with `ProfileJson.Options`. It has **no** schema-version field, no presets and no
  statistics snapshot; changing it would change an existing export format (forbidden by the brief). Leave untouched.
- `ProfileJson` (profile.json codec, camelCase + enum strings + UTC), `CheckpointJson` (save-embedded checkpoint,
  has its own `formatVersion` 1), `BackupManifest` (`Format`), `ColonySaveLineage`/`CheckpointSaveSession` and
  diagnostics are persistence/telemetry formats, not report exports.
- No JSON statistics export, no export-path schema version and no export preset concept were found. **Decision:**
  this PR adds a new, independent structured JSON snapshot exporter; it does not duplicate or replace any existing
  JSON path, and does not modify `manifest.json`, CSV, HTML or Markdown output.

### 1c. Existing anonymous/free-text handling (reuse the approach, not a new sanitizer family)

- `DiagnosticSummaryBuilder` already produces a strictly PII-free plain-text diagnostic summary. Its contract
  forbids paths, filenames, colony/faction/world/scenario names, campaign IDs, colony keys, hashes, exception text,
  third-party package IDs and secrets. It uses a **whitelist** (`SanitizeVersionToken`, `SanitizeIdentifier`,
  `SanitizeStoppedNames`) and emits only counts and bounded code identifiers. The new Anonymous preset follows
  that whitelist philosophy: identifying values are absent/hashed by construction rather than blacklisted.

### 1d. Error codes

- Established families: import `ImportErrorCode` 1xxx, `ProfileDiagnosisCode` 2xxx, `AuditReasonCode` 3xxx,
  `ColonyMemoErrorCode` 4xxx. Export has no error-code family and no failure code in any writer (errors are
  exceptions or I/O status). **Assumption:** do not invent a fifth code family; the new exporter is a pure function
  plus a file writer and uses argument exceptions, matching the rest of `Export/`.

### 1e. PR-5 / PR-6 integration points

- PR-5 (`ColonyMemoEntry`, `ColonyMemoTags`): per-colony `Memo` (free text) and `Tags` (user entered) live in
  `Profile.ColonyMemoTags` under the stable colony key. Both are identifying/user-entered for this PR.
- PR-6 (`DerivedMetrics`): four stable derived ids computed on read by the single `DerivedMetrics.Compute(...)`
  path from `BasicMetrics` inputs. PR6-PROGRESS explicitly deferred "export exposure" to a later PR, so this PR
  is that exposure. **Assumption:** include derived values in the new snapshot only through `DerivedMetrics.Compute`
  (no second quotient implementation); basic values use the existing `BasicMetrics.Value/OverallValue`.
- Existing export surfaces computed values (`summary.csv` `value`, per-colony `value`), so including computed basic
  and derived readings in the new snapshot matches the established pattern rather than inventing one.

### 1f. Scope and conservatism decisions (recorded before coding)

- Schema: new top-level `schemaVersion: 1` plus a stable `schema` name; camelCase fixed field names, fixed key order,
  arrays sorted with `StringComparer.Ordinal`, no Guids or clocks inside the document (an optional injected
  `generatedUtc` is the only time value and is part of the input, so repeat calls are byte-identical).
- Numbers: finite values written with `"R"` + `CultureInfo.InvariantCulture` via `Utf8JsonWriter.WriteRawValue`;
  non-finite and undefined values are `null`, never `NaN`/`Infinity` strings.
- Presets: identical field structure. Detailed carries names, colony keys, memo text and tags. Anonymous keeps the
  same keys with `null`/empty values for every free-text or identifying string; colony keys become sequential
  opaque pseudonyms (`colony-0001`, ...) assigned in ordinal sorted order. Pseudonyms are position-based, not
  content hashes, so no user string can leak through a hash or be brute-forced from the document.
- File paths/save filenames/pawn ids are never written by either preset; only counts are exported for those areas.
- No UI, About.xml, publish.yml, release notes, CHANGELOG, Languages or existing export-format changes.

## Step 2 — Implementation (completed 2026-11-30, before tests)

- Added `Source/RimworldStatistics.Core/Export/StatisticsJsonExport.cs` (new file, no project-file changes):
  - `StatisticsJsonPreset { Detailed, Anonymous }`; `StatisticsJsonSnapshotInput` (StatsView, optional Profile,
    optional injected generatedUtc/ModVersion/ColonyNames map).
  - `Render(...)` (pure, UTF-8 no BOM) and `Write(...)` (atomic fixed file name, no Guid/timestamp in the document).
  - Schema `rimworld-statistics.snapshot` / `schemaVersion: 1`; fixed key order; ordinal-sorted arrays; `"R"` +
    `CultureInfo.InvariantCulture` numbers via `WriteRawValue`; non-finite and undefined values are JSON null.
  - One writer for both presets; only values differ: Anonymous maps colony keys to position-based `colony-NNNN`
    (`memo-NNNN` for memo-only keys) and writes null/empty for names, factions, world/scenario/storyteller/difficulty,
    aliases, pawns, memos, tags and numeric breakdown labels. No save file names or paths are read at all.
  - Basic figures use `BasicMetrics.Value/OverallValue`; derived figures use only `DerivedMetrics.Compute(...)` (PR-6).
- Verification: `DOTNET_ROOT=$HOME/.dotnet ~/.dotnet/dotnet build Source/RimworldStatistics.Core -c Release`
  succeeded (0 warnings, 0 errors) after adding `System.Text.Unicode` and fixing one named argument.
- No existing export file, UI, About.xml, Languages, changelog or release file was modified.

## Step 3 — Tests (completed 2026-11-30)

- Added `Tests/RimworldStatistics.Core.Tests/Core/Export/StatisticsJsonExportTests.cs` (new file) with six tests:
  schema/version + stable fields; byte-identical output for identical input in `de-DE` and the default culture;
  preset difference with 12 planted identifying strings (colony/pawn/memo/tag/alias/faction/world/scenario/storyteller/
  breakdown/mod-version strings and a planted colony key) absent from Anonymous and present in Detailed, plus recursive
  property-name equality of both documents; JSON round-trip via `JsonDocument` with finite values; empty profile;
  atomic file write per preset.
- Additional privacy assumption: `modVersion` is also nulled in Anonymous, so no caller-supplied version string can
  leak either. Save file names/paths are never read by the exporter, so they are absent from both presets.
- Targeted run `--filter-class RimworldStatistics.Core.Tests.StatisticsJsonExportTests`: 6 total, 6 passed, 0 failed.

## Step 4 — Verification (completed 2026-11-30)

- `DOTNET_ROOT=$HOME/.dotnet ~/.dotnet/dotnet test Tests/RimworldStatistics.Core.Tests -c Release --nologo`:
  **total 2606, succeeded 2592, failed 0, skipped 14** (pre-existing private-save/game-assembly tests skipped;
  the known flake `PerformanceContractTests.RecordingIntoAnExistingCounterAllocatesNothing` passed this run).
- `DOTNET_ROOT=$HOME/.dotnet ~/.dotnet/dotnet build Source/RimworldStatistics.Core -c Release`: 0 warnings, 0 errors.
- Final changes are limited to the three new files above; no existing source, UI, version, release, changelog or
  language file was modified. All three were committed on `feat/v2.2-t2f1-json-export`; no push, no PR.
- Deliverable-path constraint (recorded 2026-11-30): the brief asks for `implementation.patch` and `SUMMARY.md` in
  `~/workspace/rimworld-statistics/`, but that directory is read-only for this session (`touch`/redirection/`write` all
  fail with "Read-only file system"; sandbox escalation has no approval channel). Conservative fallback per the DSH
  standard's "deliverables are files in the working directory": both files are written untracked into the working
  directory root (`~/workspace/rimworld-statistics-v21/`) and are deliberately **not** committed. The committed tree
  is unchanged by this fallback.
