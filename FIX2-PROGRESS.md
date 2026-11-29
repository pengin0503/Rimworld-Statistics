# FIX2 progress — neon triage fix PR-2 (data/numbers: #458, #473, #471, #472)

Branch `fix/neon-data-458-473-471-472` from main @ `e919c88`. Each issue was re-verified against the code on this base before editing. All four issues held and were fixed; no issue was skipped. Some individual sub-claims were already partly addressed (noted under #458 and #473). Only the smallest fixes described below were made; no other triage items, enhancements, About.xml/publish.yml/release notes/CHANGELOG/Languages were touched.

## #458 (data) — VERIFIED, FIXED

- Evidence: `CaravanReturnMetricPatch` (`Patches/Metrics/CaravanMetricPatches.cs:88-102`) and `CallForAidMetricPatch` (`Patches/Metrics/TradeMetricPatches.cs:119-129`) recorded in a Prefix, so another MOD's `return false` or a target exception still counted the event. `AbandonMetricPatch` / `SettleEmptyMetricPatch` / `SettleExistingMetricPatch` (`CaravanMetricPatches.cs:220-259`) recorded on any call without `__runOriginal` or a state transition. `CountdownEndedPatch` already consumed a `QuestEndingRecorded` flag (`Patches/EndingPatches.cs:112-118`), but `LoadedGame()` (`GameComponent_RimworldStatistics.cs:93`) reset that flag; a save/reload inside the 7.2 s royal-ascent countdown therefore let `ShowCreditsPatch` resolve `EndingType.Other` and record the same ending twice.
- Fix: the four caravan hooks are now Postfixes with `__runOriginal` plus a state transition (caravan consumed and a player settlement on its tile; `Map.IsPlayerHome` flipped; `settlement.Destroyed`; goodwill decreased for the paid aid request). For the reload case, `CreditsContext.RestoreQuestEndingRecorded()` restores the flag on load only when a quest (royal-ascent) countdown is running and the save lineage already contains `EndingType.RoyalAscent`; the existing consume/`.MarkAlreadyRecorded()` path then suppresses the duplicate while leaving later ship or unrelated endings recordable.
- Tests: the caravan/aid patches live in the game-facing assembly and depend on Harmony and live game objects, so they cannot be unit-tested in the Core test project; they are covered by the solution build (below) and existing suite. The Core-side part has a new regression test `EndingLedgerTests.Context_RestoredQuestEndingFlag_SuppressesDuplicateOtherAfterReload` (reset → restore → consume → no duplicate `Other` → later `Other` still records).

## #473 (data) — VERIFIED, FIXED

- Evidence: `OutcomeMetric.Patch/Transpile` (`IntegratedMods/NewModOutcomes/Source/OutcomeMetric.cs:75-102`) called `harmony.Unpatch` with possibly null `DeclaredMethod` results in its catch, masking the original failure. `WorldDominationStage2Outcomes.cs:95-107,246-262`, `GravshipStage2Outcomes.cs:98-112`, `GravshipOutcomes.cs:95-100` and `CasinoOutcomes.cs:39-44` used manual unpatch rollback that could leave a partial patch set. `HospitalityPurchases.cs:23-40,74` bound by type name without verifying the owning assembly, dereferenced `__0.actor` unchecked, and patched via raw Harmony. `VteBankStatistics.cs:35-64` and `VteContractStatistics.cs:54-105` lacked assembly verification; their four `||`-short-circuited `Register` calls could accept the first metrics and then return before any hook was connected.
- Re-verification nuance: the two VTE adapters already used `ScopedHarmonyPatcher` for their hook installation, so the "not using ScopedHarmonyPatcher / residual patches" part of the claim did not hold there; the unverified assembly binding, missing `patcher.Rollback()` in `VteContractStatistics`, and partial registration behaviour did hold and are fixed. No sub-item was skipped.
- Fix: all listed patch applications now go through `ScopedHarmonyPatcher` (which resolves patch methods null-safely and rolls back only the patches it added); the manual unpatch code is gone. Legacy SDK adapters verify `Assembly.GetName().Name` (and that the related types come from the same assembly), `HospitalityPurchases.Before` uses `__0?.actor`, and both VTE adapters register all four metrics before deciding whether to connect hooks, so a failed registration cannot leave an older subset registered with no hooks.
- Tests: all of this code is in the game-facing assembly (Harmony + optional MOD assemblies) and cannot be unit-tested in the Core suite; build plus existing tests are the verification. A `PatchTargetCheck` run over the built DLL against the generated 1.7 reference index reports the same four pre-existing "unsupported [HarmonyPatch] form" findings as the baseline (optional MOD indexes are not available locally); no new signature failures.

## #471 (numbers) — VERIFIED, FIXED

- Evidence: `WorldDominationStage2Outcomes.AfterClashTickVictory` (`:288-302`) recorded a player victory whenever the caller faction was not the player, ignoring the `ref bool` eighth argument of `NpcRaidKillGoodwillUtility.TryRewardFromSnapshot`; an already-rewarded or early-returned call counted as another win. `AlphaBiomesStatistics.AfterPlace` (`:137-151`) added `Math.Max(1, __0.stackCount)`; when the produced stack was absorbed into an existing stack `__0` is destroyed with `stackCount == 0`, so a multi-item placement counted as one, and it checked neither `__runOriginal` nor the destination map.
- Fix: a Prefix captures the reward bool before the call (`BeforeClashTickVictory`, `bool __7` → `__state`) and the Postfix records only on a false → true transition. Alpha Biomes now wraps `GenPlace.TryPlaceThing`'s `placedAction` in a Prefix that accumulates the *actual* placed quantity, only for the active drill's thing on its own map; `AfterProduce` still gates the recording on `__runOriginal` and the observing gates. The old `Math.Max(1, stackCount)` postfix is removed.
- Tests: both hooks are game-facing Harmony patches and are not unit-testable in Core; verified by the solution build and existing tests.

## #472 (numbers) — VERIFIED, FIXED

- Evidence: `AfterPlayLogAdd` (RimTalk `:114-154`), `AfterSpawnHatchedPawn` (VqeDroneFactory `:227-234`), `AfterLordSpawned` (HospitalityArrival `:65-87`), `AfterVisitEnd`/`AfterPawnLost` (HospitalityDeparture `:110-151`), `AfterDriveCreated` (RecruitmentSource `:86-104`) and `AfterOrder` (SauOrderHook `:88-111`) could record with `__runOriginal == false`; several also lacked the recording / Playing / Scribe gates, and RecruitmentSource discarded the exception detail in its catch. `PopularOutcomes.cs:54-68,118-119,147-163`, `FishCatchOutcomes.cs:50-58`, `WorldCampaignOutcomes.cs:64-65,79-87` and `VisitOutcomes.cs:123-127` recorded without `try/catch` + `LiveMetrics.Fail`, so a statistics failure could interrupt game processing (including the `GenSpawn.Spawn` replacement helpers).
- Fix: added `__runOriginal` checks to each listed hook; filled in the missing `MetricGates.IsRecording` / `ProgramState.Playing` / `Scribe.mode == Inactive` gates; RecruitmentSource now logs the exception type/message before marking the event invalid. Wrapped each listed recording block in `try/catch (Exception e) { LiveMetrics.Fail(unit, e); }`; in the transpiler replacement helpers the game's own `GenSpawn.Spawn` still runs outside the catch and is always returned, so only statistics failures are isolated.
- Re-verification nuance: RimTalk, VqeDroneFactory and HospitalityDeparture already had observation gates; only the missing `__runOriginal` checks needed adding there. Nothing was skipped.
- Tests: all hooks are in the game-facing assembly with optional MOD targets and cannot be unit-tested in Core; verified by the solution build and existing tests.

## Tests and verification

- `DOTNET_ROOT=$HOME/.dotnet ~/.dotnet/dotnet test Tests/RimworldStatistics.Core.Tests -c Release` (with `-p:NuGetAudit=false` to work around a read-only NuGet HTTP cache in this environment): total 2511, passed 2497, skipped 14 (private/local-only fixtures), failed 0. The brief's known flake `PerformanceContractTests.RecordingIntoAnExistingCounterAllocatesNothing` did not fire.
- `DOTNET_ROOT=$HOME/.dotnet ~/.dotnet/dotnet build RimworldStatistics.sln -c Release -p:UseNuGetRefs=true -p:NuGetAudit=false`: build succeeded, 0 warnings / 0 errors (NuGet reference assemblies are used because no local game installation is available).
- `tools/PatchTargetCheck` over `1.7/Assemblies/RimworldStatistics.dll` with a generated reference index: 151 patch targets checked; only the four pre-existing optional-MOD index findings remain.

## Files changed

- `Source/RimworldStatistics.Core/Endings/CreditsContext.cs`
- `Source/RimworldStatistics/GameComponent_RimworldStatistics.cs`
- `Source/RimworldStatistics/Patches/EndingPatches.cs`
- `Source/RimworldStatistics/Patches/Metrics/CaravanMetricPatches.cs`
- `Source/RimworldStatistics/Patches/Metrics/TradeMetricPatches.cs`
- `Source/RimworldStatistics/IntegratedMods/NewModOutcomes/Source/OutcomeMetric.cs`
- `Source/RimworldStatistics/IntegratedMods/NewModOutcomes/Source/CasinoOutcomes.cs`
- `Source/RimworldStatistics/IntegratedMods/NewModOutcomes/Source/GravshipOutcomes.cs`
- `Source/RimworldStatistics/IntegratedMods/NewModOutcomes/Source/VisitOutcomes.cs`
- `Source/RimworldStatistics/IntegratedMods/Stage2ModOutcomes/Source/WorldDominationStage2Outcomes.cs`
- `Source/RimworldStatistics/IntegratedMods/Stage2ModOutcomes/Source/GravshipStage2Outcomes.cs`
- `Source/RimworldStatistics/IntegratedMods/Hospitality/Source/HospitalityPurchases.cs`
- `Source/RimworldStatistics/IntegratedMods/Hospitality/Source/HospitalityArrival.cs`
- `Source/RimworldStatistics/IntegratedMods/Hospitality/Source/HospitalityDeparture.cs`
- `Source/RimworldStatistics/IntegratedMods/Recruitment/Source/RecruitmentSource.cs`
- `Source/RimworldStatistics/IntegratedMods/RimTalk/Source/RimTalkStatistics.cs`
- `Source/RimworldStatistics/IntegratedMods/SmartApparelUpgrade/Source/SauOrderHook.cs`
- `Source/RimworldStatistics/IntegratedMods/VqeDroneFactory/Source/VqeDroneFactoryStatistics.cs`
- `Source/RimworldStatistics/IntegratedMods/PopularModOutcomes/Source/PopularOutcomes.cs`
- `Source/RimworldStatistics/IntegratedMods/PopularModOutcomes/Source/FishCatchOutcomes.cs`
- `Source/RimworldStatistics/IntegratedMods/WorldCampaigns/Source/WorldCampaignOutcomes.cs`
- `Source/RimworldStatistics/IntegratedMods/AlphaBiomes/Source/AlphaBiomesStatistics.cs`
- `Source/RimworldStatistics/IntegratedMods/VanillaTradingExpanded/Source/VteBankStatistics.cs`
- `Source/RimworldStatistics/IntegratedMods/VanillaTradingExpanded/Source/VteContractStatistics.cs`
- `Tests/RimworldStatistics.Core.Tests/Core/Stats/EndingLedgerTests.cs`
- `FIX2-PROGRESS.md` (this file)
