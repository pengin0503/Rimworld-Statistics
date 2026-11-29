# Fix 5 (UI) progress

Branch `fix/neon-ui`, created from `main` at `c9fde23`. Every item below was re-verified against the code in
this checkout before a change was made. Only the listed defects were changed; no refactoring, features,
About.xml, publish.yml, release notes, CHANGELOG or translation files were touched.

Legend: **verified** = the claim in the brief still holds in the current code; **fixed** = smallest change
that removes the observed defect; **skipped** = the claim does not hold, with the evidence below.

## #446 — coverage/verification classification

1. **Status vs row verification divergence — verified, fixed.** `MetricStatusClassifier.IsExperimental(NumericRow)`
   ignored `UnknownLegacy` and marked legacy-acquisition rows Experimental, while `Classify(MetricStatus)` returned
   Legacy for the same signal; the report used an independent rule again. Added one shared
   `MetricStatusClassifier.ClassifyVerification(definition, evidence)` with Legacy taking precedence and routed all
   three call sites through it (`MetricStatus.cs:104,122,142`, `DetailsUiPolicy.cs:57,75`,
   `ColonySummaryReport.cs:397`). `DetailsUiPolicy.Classify(NumericRow)` keeps the Experimental *visual marker* for
   legacy definitions whose rows have already been filtered, so the earlier UI behaviour is preserved. For
   non-ranking rows the now-unused legacy flag was replaced by `MetricEvidencePolicy.Combine(measuredEvidence)`, so
   an Experimental/Mixed aggregate no longer overrides measured colony rows and IndividualOnly metrics no longer
   inherit an aggregate's evidence. Ranking rows keep their aggregate evidence; the pre-existing
   `NumericRankingDependencyTests` (Legacy for UnknownLegacy) still passes.
2. **`MetricVisualState.Classify(definition, value)` missed `SinceTick` — verified, fixed** (`DetailsUiPolicy.cs:55`):
   a late-start value is now Partial, matching the status and row overloads.
3. **Report coverage count and lineage — verified, fixed.** `BuildCoverageSummary` counted only
   `Evidence == Experimental`, so unpublished acquisitions / provider metrics were not counted; it now uses the shared
   `IsExperimental(row)`. `LineageState` ignored `NumericColony.Lineage` when no detailed `ColonySaveLineage` was
   passed; it now falls back to it (`ColonySummaryReport.cs:165`).
4. **Interval coverage promoted to Complete — verified, fixed.** `CollectVerifiedIntervals` only looked for Partial
   facts, so a wealth-only interval built from two save/readpoint snapshots became Complete. An interval whose facts
   are all SnapshotOnly is now SnapshotOnly (`ColonyChronicle.cs:1404-1407`).
5. **`BreakdownLabelKey` "other" — SKIPPED.** The claim does not hold in this checkout:
   `LifetimeCumulative.cs:120` distinguishes trade "other" (`TradeFamily.OtherTrader` → `TradeKindOther`) from a
   global "other"; the global `RWS_Details_Other` is used only for `MembershipFamily.RouteOther`. The existing test
   `LifetimeCumulativeTests.BreakdownLabelKeys_RequireTheParentMetricContext` asserts exactly this distinction and
   passes. No change made.
   
   This is the only Core-testable item, so it is covered directly by unit tests: new `NeonUi446Tests` (6 tests:
   definition/value partial, shared verification rule, combined evidence, lineage fallback, report count) and
   `ColonyChronicleTests.WealthOnlyIntervalIsNotPromotedToComplete`. The new tests were checked against the
   unmodified production files: the checker regression fails there, and the Core tests cannot compile without the new
   shared classifier (the old code had no such rule).

## #464 — rate-unit button overlap / details layout

1. **By-value state dropped — verified, fixed.** `ControlRow` is a mutable struct: `DrawRateUnitButton(ControlRow)`
   took a copy, so its `Next` cursor was discarded and the button overlapped the following control. The method now
   takes `ref ControlRow`, and both call sites pass the live cursor (`RankingsTab.cs:141,193,379`).
2. **Header cache ignored `perColony` — verified, fixed** (`DetailsTab.cs`): added `headerPerColony` to the cache key so
   the "through" / "colonies" heading refreshes when the user switches between per-colony and overall views.
3. **Right-click opened one FloatMenu per draw — verified, fixed** (`DetailsTab.cs`): the menu now opens only on the
   `EventType.MouseDown` / right-button event inside the row and calls `ev.Use()`, following the existing IMGUI pattern
   in `ColoniesTab.cs`. The definition is resolved through the same `MetricLookup.Definition(view, key)` path as the
   drawn row, with `MetricRegistry.Find` as fallback.

## #465 — display-format changes leave stale cached text

**All four claims verified, fixed.** Day format and number grouping come from `Dialog_RimworldStatistics.DisplayOptions()`
and were not part of any UI cache key. Added `DisplayOptionsStamp` (`Dialog_RimworldStatistics.cs:591`) and included it in
the cache keys of `OverviewTab`, `ColoniesTab` (table cells and the save detail panel), `RankingsTab`, `DetailsTab`
(both `Inputs` constructions, including `ResetFilters` and the tip helpers), `ComparisonPanel`, `Dialog_MetricChart`
(text caches) and `Dialog_ColonyMetricHistory` (`historyNote` / `changeText`). A settings change now rebuilds the
formatted rows on the next draw. `OverviewTab.BuildFavorites` also formatted Days/RealPlayHours with a fixed "N1":
Days now goes through `Dialog_RimworldStatistics.DaysValueFromDays` (same years-and-days decision as the top card) and
hours through `DisplayFormat.Number(value, 1, grouping)` (`OverviewTab.cs:581`).

## #466 — picker search / English labels

1. **Recent entries ignore search — verified, fixed.** `MetricPickerDialog.RefreshRecent` and
   `ColonyPickerDialog.RefreshRecent` now filter the recent list with the current query (Core `SearchQuery` /
   `ColonyPresentation.MatchesSearch`), so a search that matches only non-recent metrics no longer shows a stale
   "Recent" section. Both also cache the bounded key array (`string[]?` + `SequenceEqual`) instead of building a
   joined signature string on every IMGUI event.
2. **Localized English labels not searchable — verified, fixed.** `SearchCandidates.ForMetric` now includes
   `ProviderMetricText.Label(source, EnglishText)` in the extra candidates, so typing the English provider metric
   name finds the row while a non-English language is active (`SearchCandidates.cs`).
3. **Kind-filtered chronicle message — verified, fixed.** `ResolveEmptyMessage` now receives `selectedKinds is not null`
   and returns "no filter matches" instead of the "no chronicle entries" warning, matching the other filter branches
   (`Dialog_ColonyChronicle.cs`).

## #467 — narrow / first-frame rendering

1. **Report tables clipped — verified, fixed.** The scroll view width is now
   `Math.Max(innerWidth, tablePlan.TotalWidth)` so wide metric tables scroll horizontally instead of being cut off
   (`Dialog_ColonySummaryReport.cs:741`).
2. **Coverage title under scrollbar — verified, fixed** (`CoverageTab.cs:213`): title width is
   `Math.Max(0f, rect.width - 16f)`, matching the scroll viewport.
3. **History X tick labels truncated — verified, fixed** (`Dialog_ColonyMetricHistory.cs:831-841`): each label gets a
   slot-derived width and `Truncate`, so years-and-days labels neither wrap into the row below nor overlap neighbours.
4. **Comparison controls overflow / reserved height — verified, fixed**: `DrawChangeControls` uses a `ControlRow` and
   its measured `Height`; `ChangeControlsHeight` reserves the same wrapped height in the layout pass.
5. **In-game chronicle button disabled on the first frame — verified, fixed**
   (`Dialog_RimworldStatistics.cs`): `GetView(statusSession)` is called before the status bar is drawn (also on the
   Import tab, which may otherwise skip it), so the cached view is current when the button reads it.

## P5 — translation checker fallback language

**Verified, fixed.** `check_translation_formats.py` used English as the DefInjected reference name even when English
had no DefInjected entries and the checker had silently fallen back to the first available language (in this repo,
ChineseSimplified). The reference name now tracks the selected reference language; Keyed messages still name English.
Added `test_fallback_reference_language_is_named_in_the_error`, which fails against the unmodified checker with
`differ from English` and passes now.

## Unit-testability

The game-facing fixes in #464, #465, #466 and #467 live in `Source/RimworldStatistics/UI` and depend on
`UnityEngine` / `Verse` assemblies that are not available to `Tests/RimworldStatistics.Core.Tests`. They cannot be
unit-tested in the Core test project; they are covered by the full solution build (with the NuGet package references
used locally) and by careful review. The helpers they call (`SearchQuery`, `ColonyPresentation`, `MetricLookup`)
already have Core coverage.

## Verification

- `DOTNET_ROOT=$HOME/.dotnet ~/.dotnet/dotnet test Tests/RimworldStatistics.Core.Tests -c Release -p:NuGetAudit=false`
  — **2558 total, 2544 passed, 14 skipped (optional private save / game-assembly tests), 0 failed**.
  (`NuGetAudit=false` avoids the local read-only NuGet HTTP cache `NU1900` warning being promoted to an error.)
- `python3 -m unittest discover -s tools/tests` — **24 tests, OK**.
- `DOTNET_ROOT=$HOME/.dotnet ~/.dotnet/dotnet build RimworldStatistics.sln -c Release -p:UseNuGetRefs=true -p:NuGetAudit=false`
  — **Build succeeded, 0 warnings, 0 errors** (includes the game UI project).
