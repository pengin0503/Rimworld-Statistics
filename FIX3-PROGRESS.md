# FIX3 progress — `fix/neon-core-stats`

Base: `main` @ `45779dc`. Issues: #442, #444, #445, #447, #448, #449 (bodies from
`~/workspace/rimworld-statistics/triage/issues.json`; #447–#449 also checked against `report-F.md`).
Each issue was re-verified in the current code **before** changing it. Only Core and the API assembly were
changed for behavior; the single game-adapter edit is DLC-inventory plumbing, noted under #449.

Test command (the `NuGetAudit=false` switch is needed in this sandbox to avoid NU1900 "Read-only file system"
being promoted to an error by warning-as-error):

```
DOTNET_ROOT=$HOME/.dotnet ~/.dotnet/dotnet test Tests/RimworldStatistics.Core.Tests -c Release -p:NuGetAudit=false
```

## #442 — non-finite guards and integer overflow — VERIFIED, FIXED

All four reported subclaims were reproduced against the current code.

- `MetricCalculator.MeasuredNumber` returned a finite-looking value for NaN/±∞ through the representative path;
  it now returns `null` for non-finite input. `NumericValue.From` maps non-finite `Number`/`Numerator`/`Denominator`
  to `NumericValue.Unknown`, so a single colony's NaN cannot poison the overall row (`Ratio` included).
  The `Aggregate` branch itself already routes every value through that guard; **no separate `Aggregate` edit was
  needed** (verified by the new per-colony regression tests, which failed before the guard and pass after).
- `MetricRankings.NetPerYear`: cast to `double` before multiplying (`(double)(v.SampleCount.Value - 1) *
  HistoryMetricReader.TicksPerPoint / TicksPerYear`), removing the int32 overflow for large `SampleCount`.
- `CrossColonyAggregator.Sum`: the accumulated `double` is now checked with `double.IsFinite`; an overflowing sum
  returns `Empty(...)` instead of `Infinity`.
- `FamilyOutputContext.PutSum`: a non-finite scaled sum now produces `MetricCoverage.Unknown` instead of a
  "known 0 / NotReached-looking" value.

Regression tests: `NeonCoreStats442Tests.cs` (8 tests). Each new assertion was confirmed to fail on the
unmodified sources before the fix.

## #444 — duplicate PawnId, overflow propagation, safe casts — VERIFIED, FIXED (with skipped subclaims)

- **Fixed:** `RaidFamily.Arrived` now de-duplicates `PawnIds` once and uses the unique list for `Size`, `Member`,
  the empty-raid check and wiped detection. Clamped `PawnsMax`/`KillsMax` casts.
- **Fixed:** `WorkFamily.PutTopOf` filters non-finite values and falls back to Unknown when none remain, propagates
  cap overflow to `partial`, and clamps the retained amount; harvest/mining/quality casts clamped.
- **Fixed:** `TradeFamily.PartnerFactionDefs` scalar now carries `partial` when the partner set overflowed or an
  `UnknownBucket` is present (verified hold).
- **Fixed:** finite guards in `FoodFamily.PutYield`, `MedicineFamily.PutStays`; clamped casts in
  `HealthDeathFamily`, `MedicineFamily`, `RoyaltyFamily`, `WorkFamily`.

**Skipped subclaims (claim re-verified as false / already-correct behavior):**
- `RaidFamily.ByFaction` scalar `partial` on `Factions` overflow, and `WorkFamily.Sown_*`,
  `HealthDeathFamily.KillsByVictimKind`, `HealthDeathFamily.DeathCauses` scalar `partial` on child overflow.
  Adding them broke `NumericTrackerOverflowTests.HealthDeath_CauseBreakdownFull_TheDeathTotalsStayExact` and
  `LifetimeCumulativeTests.Overflow_WeakensChildrenButNotMeasuredParent`: the parent totals are deliberately still
  exact, and only the breakdown children carry the cap. Those edits were reverted; the behavior is already
  covered by those existing tests.

Regression tests: `NeonCoreStats444Tests.cs` (5 tests).

## #445 — ranking/stats/aggregate consistency — VERIFIED, FIXED

- `FastestEnding` now counts colonies with endings (`Endings(c) > 0`) as `targets`, so zero-tick/save-trace endings
  no longer produce a false `Complete`.
- `TopScenario` returns `NumericValue.Unknown` when no colonies have a scenario, and uses
  `CrossColonyAggregator.TiedLabel`/`LabelKeys` for ties (capped at four plus `(+N)`).
- `devDepartures` uses `pairs.Where(g => g.All(e => e.DevMode))`, consistent with the normal-departure branch.
  A mixed dev/normal group must not inflate `LaunchedTotalAfter`; `maxLaunched` was correspondingly changed to
  iterate `countedEvents` (the regression this exposed is covered below).
- `MetricCalculator.Aggregate` Max/Min now retains **all** tied holders in `HolderKeys` (ordinal order), matching
  `CrossColonyAggregator.Extreme`.

Regression tests: `NeonCoreStats445Tests.cs` (5 tests). The mixed-group dev case initially failed
(`Departed_DevThenNormalRedo_UsesNormalValue`: 100 vs 1) and drove the `countedEvents` correction.

## #447 — ViewScope context and smart-group biome trust — VERIFIED, FIXED

- Both context-free overloads (`Contains(Colony)`, `Apply(IReadOnlyList<Colony>)`) now throw
  `InvalidOperationException` for smart groups and point callers to `Apply(Profile, ...)`. They previously used
  `startingBiomes: null` / `profile: null` and a fixed `new StatsOptions()`, silently excluding every
  `StartingBiome` member and ignoring `IncludeDevMode`. Manual-group behavior is unchanged (covered by a control test).
- `SmartGroupEvaluator.ResolveStartingBiomesByKey` now rejects quarantined entries, wrong revisions and
  Unknown/NotApplicable scalar or bucket coverage, matching `MetricCalculator.Entry`.
- `SmartGroupSpec.Id` throws `ArgumentOutOfRangeException` for an unknown `SmartGroupKind` instead of silently
  returning `"smart:permadeath"`.

Regression tests: `NeonCoreStats447Tests.cs` (4 tests; 3 failed before the fix, one control passed).

## #448 — hidden undated trace count — VERIFIED, FIXED (dead enum: documented, no API removal)

- `ColonyChronicleFilter.Apply` now counts only undated traces whose `SearchText` matches the active term when a
  day range and a search are combined (case-insensitive); without a search it still counts all of them.
- The existing multi-branch test expectation of `1` for query `"Drive"` was corrected to `0`: its only undated
  trace has `SearchText == "Ship"`, so the old expectation encoded the bug.
- Re-verified the `ReversedRange` subclaim: `ChronicleDayRange.Parse` always auto-swaps and returns `Valid` with
  `WasReversed = true`, so `ReversedRange` is indeed never produced. Removing the public enum member would be an
  unrelated API break and changes no behavior, so it was left in place and the auto-swap is pinned by a test.

Regression tests: `NeonCoreStats448Tests.cs` (6 tests).

## #449 — SDK/provider validation and doc error — VERIFIED, FIXED

- `StatisticsApi.InstallHost`: rejects negative `ApiMinor` (`>= 0` added).
- `ModMetricDescriptor.IsValid`: rejects impossible ranges (`MinVersion >= MaxVersionExclusive`).
- `ExternalSdkMetricRegistry`: same-`AcquisitionId` consistency now compares required packages as an
  order-independent set, DLC IDs case-insensitively, and actually compares `OwnerDisplayName`.
  `ExternalSdkMetricPolicy.Build` keeps `partial: partial` in the Mean zero-sample branch.
- `ModProviderDiscovery.Resolve`: guards `installedMods == null` (`InvalidDefinition`, no LINQ exception) and checks
  `RequiredDlc` against the supplied active-DLC set, failing closed with the new `MissingDlc` state when no inventory
  is supplied. The game adapter already checked `ModsConfig.IsActive` separately; one minimal edit in
  `Source/RimworldStatistics/Metrics/ModProviderAdapters.cs` passes the active DLC IDs into `Resolve` so that the new
  Core check cannot disable a DLC that is actually installed. This is plumbing only — the root cause was in Core;
  no UI/behavioral logic was moved.
- Doc: `docs/sdk/external-provider-api-v1.md:42` now says `Overall="Ranking"` (the actually prohibited member;
  `MetricUnit` has no `Ranking`), not `Unit="Ranking"`.

Regression tests: `NeonCoreStats449Tests.cs` (8 tests). Two existing expectations were aligned with the new
validation: the multi-branch chronicle hidden-trace count (#448), and `BreakdownEventRecording_...` where the
third metric of the same acquisition unit now declares the same `OwnerDisplayName` as its siblings.

## Full Core suite

- After #442: 2519 total / 2505 succeeded / 14 skipped / 0 failed.
- After #444: 2524 / 2510 / 14 / 0.
- After #445: 2529 / 2515 / 14 / 0.
- After #447: 2533 / 2518 / 14 / 1 — the sole failure was the known flake
  `PerformanceContractTests.RecordingIntoAnExistingCounterAllocatesNothing`, which passes in isolation.
- After #448 and #449 (final): **2547 total / 2533 succeeded / 14 skipped / 0 failed**.
