# PR6-PROGRESS.md (TASK_DONE progress file for PR-6 / T2-E-2)

## Setup / base

- Brief basis: Phase 1 PR-6 of `v2.2-tier2-implementation-plan.md`; pen's Phase 1 go-ahead 2026-11-30.
- Checked `git log main`: main head is `244c0b0` (merge of PR-5 / T2-E-1 `dc2d1dd`). The requested branch
  `feat/v2.2-t2e2-derived-metrics` already existed locally, clean and with `main` as its merge base;
  no new branch was created and no previous `PR6-PROGRESS.md` existed, so work starts at step 1.
- Assumption (conservative): "derived metrics" are computed on read from already-recorded values, never persisted;
  they are deliberately NOT added to `MetricRegistry`/translations/export formats, because this PR is a calculation
  foundation only (UI and export exposure come later). No existing statistic, definition, revision or save format changes.

## Step 1 — Survey first (2026-11-30, before coding)

### 1a. Existing aggregate statistics (Core/Stats and related)

- `StatsCalculator.Calculate/ColonyStats/StatsResult`: per-colony maxima of ticks, real play, enemy raids, queued threats,
  colonist deaths (`ColonistsKilled`), departures (`ColonistsLaunched` adjusted by counted endings), greatest population,
  wealth peak/latest, ending counts by (type, ordinal) with dev-mode filter and traces; totals across counted colonies.
- `BasicMetrics.Value/OverallValue`: presentation-facing reads of those aggregates plus `days = ticks / 60000` and
  `real_play_hours = seconds / 3600`; all-colonies uses sums (greatest population uses max). No ratios.
- Numeric ledger (`MetricRegistry`, `MetricValue`, `MetricCalculator.NumericValue/NumericRow`, `MetricObservation`):
  stored values are integers/finite reals with optional `Numerator`, `Denominator`, `SampleCount`, `SinceTick`,
  `ThroughTick`, `Coverage`, evidence and revision. `MetricValue.IsWellFormed` rejects non-finite reals/numerators/denominators.
- Live families (`LiveFamily`, `FamilyOps`, `Stats/Families/*`) record event totals, means, extremes, durations and rates
  into checkpoints; `HistoryMetricReader` summarizes saved history series.

### 1b. Ratios / efficiencies already derived (do not duplicate)

- `Stats/MetricRates.PerDay`: additive checkpoint live totals divided by their own recorded interval (`SinceTick..ThroughTick`,
  >= 1 day), returning `null` outside those rules. Used by `Comparison`, `LeaderboardBuilder`, `MetricScatterPlot`, and
  UI `MetricText.PerDay`; `Stats/RateUnits.cs` converts a per-day rate to per-year (60 days) or per-real-hour (3.6 days).
- `Stats/MetricRankings`: `ranking.wealth.per_colonist` (R-009, same-index Wealth_Total ÷ FreeColonists max),
  `ranking.wealth.net_per_year` (R-010, summed net ÷ summed years), `ranking.kills_to_colonist_deaths`
  (R-012, shared-interval hostile kills ÷ deaths by raids), split rankings and extremes.
- `Reading/HistoryMetricReader.MaxRatio`: `wealth.buildings.max_share` (H-019, same-index Buildings ÷ Total max).
  `PutMean`/`PutShare`-style family helpers create other means and rates from recorded samples.
- `Reading/SaveReader.Metrics`: `defense.raids_per_year` and `population.deaths_per_year` from vanilla counters ÷
  game years; `Reading/RetainedQuestMetricReader`: quest success rate and duration mean/min/max; `Reading/RosterSnapshot`:
  animal nutrition per day; families derive success/repelled rates, mean gaps/durations, harvest per cell-day, tend quality.
- `Stats/HistoryChange`: delta and relative change with explicit `HistoryRatioIssue.ZeroBase/Unit/Overflow` (never 0% or ∞).
- `Stats/CrossColonyCatalog` + `DerivedMetricGroups`: `cross.max.* / cross.min.* / cross.top.* / cross.sum.*` comparison rows.
- `Stats/ColonySummaryReport.ClassifyValueKind` classifies existing `*.mean`, `*_per_year`, `Overall == Ratio`, `*_rate`
  results; it does not compute new quotients.
- UI-side (read-only): `UI/MetricText`, `UI/DetailsTab` (shows numerator/denominator of a stored ratio),
  `UI/Dialog_ColonyMetricHistory` (percentage change), `UI/RankingsTab`, `UI/Dialog_MetricScatterPlot`,
  `UI/ComparisonPanel` only render the Core results above. `SavedStateMetricReader.AnimalNutritionPerDay`
  and DBH capacity-per-day read game values; they do not derive from recorded statistics. No independent UI quotient was found.

### 1c. Gaps that qualify for this PR (inputs already recorded, derivation not found anywhere)

All candidates are built only from `BasicMetrics` inputs (already recorded by every colony) and computed on read:

1. `derived.deaths_per_raid` — `basic.killed` ÷ `basic.raids` (colony's recorded colonist deaths ÷ recorded enemy raids).
   Related-counter quotient; not the R-012 kills/deaths ranking (different numerator and different interval rule).
2. `derived.days_per_death` — `basic.days` ÷ `basic.killed` (recorded colony days ÷ recorded colonist deaths).
   Efficiency-style quotient; `population.deaths_per_year` is the inverse rate from the vanilla counter and is not this.
3. `derived.departures_per_day` — `basic.departed` ÷ `basic.days` (recorded departures ÷ recorded colony days).
   Play-pace rate; departures are not a per-day metric anywhere.
4. `derived.days_per_ending` — `basic.days` ÷ `basic.endings` (recorded colony days ÷ counted endings).
   Play-pace rate; R-007 fastest ending is a different definition (measured time of one ending, not lifespan/ending count).

`wealth per colonist`, `raids/deaths per year`, `per-day additive totals`, and cross-colony sums/extremes were explicitly
excluded as already derived. No per-colonist metric is added here: the only recorded per-colonist quotient already exists
as `MetricKeys.WealthPerColonistMax`.

### 1d. Numeric-verification conventions to follow

- `.github/workflows/numeric-verification.yml` gates `Source/**`, `Tests/**`; CI runs all Core xUnit cases in Release.
- Full precision `double` in computation and storage; hand-computed expectations in numeric tests are compared at
  9 decimal places (`Assert.Equal(expected, Math.Round(actual, 9))`, e.g. `NumericEconomyTests`, `NumericWorldEventsTests`).
  Presentation rounding is separate (`StatFormat.Group` / `ColonyChronicleFilter`: `MidpointRounding.AwayFromZero`,
  invariant culture; `DisplayFormat` chooses 0/1/2 decimals). No new rounding rule is introduced here.
- Constants: 1 day = `StatFormat.TicksPerDay` = 60,000 ticks; 1 year = 60 days (`StatFormat.DaysPerYear`).
- Finite checks before/after arithmetic; missing or unusable inputs are `null`/`MetricCoverage.Unknown`, a known 0 ÷ 0
  is distinct from an unmeasured value (`NumericValue.NotReached`/`Known`); no NaN or Infinity may escape.
- Stable string keys in `MetricKeys`/`BasicMetrics` style; never reuse a key for a changed definition.
- Existing aggregate definitions and recorded data format are untouched.

**Step 1 result:** survey written before coding. No files changed yet (test baseline running separately).

## Step 2 — Derived-metrics foundation (done)

- Added `Source/RimworldStatistics.Core/Stats/DerivedMetrics.cs`: `DerivedUndefinedReason`, immutable
  `DerivedMetricResult` (defined value + numerator/denominator, or explicit reason; never NaN/Infinity; conversion to
  `NumericValue` uses SnapshotOnly/Unknown), `DerivedMetricIds` (four stable ids), `DerivedMetricDefinition`
  (id + existing `basic.*` numerator/denominator keys + description + unit), and `DerivedMetrics` with the ordered
  catalog plus `Find/Contains`, per-colony and all-colonies `Compute`, a reader-based `Compute`, and the shared `Divide`.
- No existing file was modified; no registry/translation/save-format changes.

## Step 3 — Core tests (done)

- Added `Tests/RimworldStatistics.Core.Tests/Core/Stats/DerivedMetricsTests.cs` (13 cases): catalog stability and declared
  inputs; zero numerator as a computed zero; zero/missing/negative denominators and numerators; non-finite inputs and
  overflow (NaN/Infinity never leak); `NumericValue` conversion coverage; hand-computed per-colony values for all four
  metrics (exact and 9-decimal fractional cases); zero denominators and missing inputs per metric; defined zero numerators;
  all-colonies ratio-of-totals (explicitly not the mean of per-colony quotients); empty/zero overall totals; unknown ids.
- Existing stats tests were not modified.
- `DOTNET_ROOT=$HOME/.dotnet ~/.dotnet/dotnet test Tests/RimworldStatistics.Core.Tests -c Release --filter "FullyQualifiedName~DerivedMetricsTests"`:
  13 passed, 0 failed.
- Full suite (same command without filter): **2600 total, 2586 passed, 14 skipped, 0 failed** (exit 0). A baseline run before
  the change had 2587 total with only `PerformanceContractTests.RecordingIntoAnExistingCounterAllocatesNothing` failing
  (the documented flake); the final full run had no failures.

## Step 4 — Scope check and commit (done)

- Scope check: only three new files (this progress file, `Stats/DerivedMetrics.cs`, `DerivedMetricsTests.cs`); no UI code,
  About.xml, publish.yml, release notes, CHANGELOG, Languages files, registry, translations or data formats were touched.
- Committed on `feat/v2.2-t2e2-derived-metrics` (from main `244c0b0`), no push and no PR opened.

## Step 5 — Deliverables (blocked by sandbox)

- `implementation.patch` and `SUMMARY.md` could NOT be written to `~/workspace/rimworld-statistics/`: the directory is
  mounted read-only under this session's `workspace-write` policy, shell and write tools both deny it, and escalation to
  `danger-full-access` cannot be approved (no approval channel). Same blocker as PR-5.
- The committed diff is available in-repo via `git diff main..HEAD` (`d1cb601`); the summary content is reported in the
  final chat message so the caller can materialize both files outside the sandbox.
