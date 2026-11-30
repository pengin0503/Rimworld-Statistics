# PR8-PROGRESS.md — T2-G-3 large-scale synthetic benchmark / Harmony conflict self-check

Repo: `~/workspace/rimworld-statistics-v21`. Branch: `feat/v2.2-t2g3-bench-selfcheck`.
Base verified before starting: `main` = `ce778f0` (Merge pull request #484, PR-7 / T2-F-1), and `git diff main..HEAD` was empty on the pre-existing local branch, so the branch was already at the correct base. No `PR8-PROGRESS.md` existed; this is a fresh run, not a resume.

`PROGRESS.md` convention from the brief is implemented with this file, as in PR-1..PR-7.

## Assumptions (conservative interpretations)

- "CI-safe" means the default xUnit run stays a few seconds: the normal test exercises a medium synthetic profile, and the genuinely large profile is opt-in via the `RWS_LARGE_SYNTHETIC_BENCH=1` environment variable (mirrors the opt-in `tools/*Benchmark` steps in `.github/workflows/numeric-verification.yml`, which run only on `workflow_dispatch`/`schedule`).
- Q7's "Core-testable subset" is the static ownership/manifest consistency and collision-classification logic, not any code that calls Harmony: game-side code under `Source/RimworldStatistics` is explicitly out of scope. Curated manifest data reflects the IDs found in the game-side source during this survey (read-only).
- No release/version/UI files are touched; no game assemblies or Harmony DLL are needed by the new tests.

## Step 1 — Feasibility survey (BEFORE coding)

### Q2: large-scale synthetic benchmark / smoke test — VERDICT: FEASIBLE (CI-safe subset)

Evidence from the current codebase:

- `Tests/RimworldStatistics.Core.Tests/Common/StatisticsTestKit.cs` already builds deterministic game sessions (`GameSession`, `TestShapes`, `TestProfile`) that exercise recording, save-checkpoint creation and profile import without a game installation. `PerformanceContractTests.cs` already uses this kit for 100k recorded events / 200 saves with generous wall-clock bounds (60–120 s), traits `[Trait("Category", "Contract")] [Trait("Category", "Performance")]`, and allocation ratios instead of tight timing assertions.
- `tools/ProfileBenchmark/Program.cs` already generates synthetic multi-colony profiles (12 colonies, up to 3000 saves) and shows serialization/import costs are measurable game-independently. A test-sized generator can reuse the same shapes at smaller scale and deterministically.
- Load/save/statistics paths available in Core with no game runtime: `ProfileMutations`, `ProfileJson`, `ProfileStore.Save`/`Load`, `CampaignMatcher.BuildColonies`, `StatsCalculator.Calculate`, `MetricCalculator.BuildView`, `StatisticsJsonExport.Render` (PR-7).
- CI shape: `numeric-verification.yml` runs the whole Core suite on every PR/push; all `tools/*Benchmark` steps are gated to `workflow_dispatch || schedule`. Following that pattern, the new test keeps its default profile small/fast and enables the large profile only when `RWS_LARGE_SYNTHETIC_BENCH=1` is set (opt-in job), with generous non-flaky bounds (completion, determinism, bounded growth) rather than tight timings.

Conclusion: implement a deterministic generator + large-profile smoke test in the Core test project; no production Core change is needed for Q2.

### Q7: Harmony conflict self-check — VERDICT: PARTIALLY FEASIBLE (static/Core subset only)

Evidence:

- Harmony patching is game-side only: `Source/RimworldStatistics/PatchRunner.cs`, `Metrics/ScopedHarmonyPatcher.cs`, `Metrics/MetricAdapters.cs`, `RimworldStatisticsMod.cs` (`HarmonyId = "pengin0503.rimworldstatistics"`) and the `[HarmonyPatch]` classes under `Source/RimworldStatistics/Patches/` and `IntegratedMods/*/Source/`. Core (`Source/RimworldStatistics.Core`) has no Harmony reference and the Core test project has no Harmony DLL (the opt-in `IntegratedAdapterContractTests` skips unless `RWS_HARMONY_DLL` is set by a developer).
- Strong static validation already exists: `tools/PatchTargetCheck` (target/method/signature validation against reference metadata indexes), `tools/check_patches.sh` and `tools/PatchTargetCheckSelfTest/run.sh`, all called in CI's "Static Harmony patch targets and self-test" step. Q7 must not duplicate that checker.
- What is *not* present: a single Core-side manifest of this mod's Harmony owner IDs and a conflict classifier. The game side currently declares 10 `new Harmony(...)` call sites with 9 distinct IDs: the main `pengin0503.rimworldstatistics` plus scoped IDs for hospitality/hospitalityaddon/recruitmentaddon/smartapparel/smartappareladdon/vte bank/contract (see survey output recorded below). No static guard detects a reused/non-namespaced ID or a collision between our own scoped patches, and no Core logic exists to classify an externally observed patch inventory.
- Genuinely game-runtime-only (DEFERRED, reason: requires a live RimWorld + Harmony runtime and game-side code, both out of scope for this PR): enumerating actually applied patches with `Harmony.GetPatchInfo`, detecting another loaded MOD patching the same method at runtime, deciding priority/rollback, and exposing a conflict warning in the UI/diagnostics view.

Conclusion: implement a small Core `HarmonyPatchOwnership` manifest + validation/collision-classification API and Core tests. It checks consistency of our own declared Harmony IDs (namespace, uniqueness, distinctness from the main ID, non-empty owners/targets) and classifies conflicts against a supplied observed inventory; it does not patch, load Harmony, or read the running game. A test cross-checks the manifest against the game-side source text (read-only) when the repo checkout is available.

## Progress log

### Step 1 — Feasibility survey — COMPLETED
- Verified base = `main` `ce778f0` (post PR-7), branch at that commit, clean tree.
- Read plan `~/workspace/rimworld-statistics/v2.2-tier2-implementation-plan.md`, brief `brief-pr8-t2g-bench.md`, CI workflow, Core test kit, performance contracts, benchmark tools, patch tooling and all game-side Harmony ID call sites (read-only).
- Verdicts recorded above; assumptions recorded above. No files changed yet.
- Test results: none yet (survey only).

### Step 2 — Implementation of the feasible subset — IN PROGRESS
- Q7 (Core subset only): added `Source/RimworldStatistics.Core/Diagnostics/HarmonyPatchOwnership.cs` — a read-only manifest of the 10 Harmony owner ids this MOD declares (main `pengin0503.rimworldstatistics` + 9 scoped ids from the source survey), `Validate` for namespace/uniqueness/scope/core-owner/package consistency, and `Classify` for an externally supplied observed patch inventory (undeclared id in our namespace, foreign owner on our id, id shared between owners). No Harmony/game reference; no game-side file changed. Added `Tests/.../Core/Diagnostics/HarmonyPatchOwnershipTests.cs` with 5 tests, including a source-tree drift check that compares the manifest to every `new Harmony("...")` / `HarmonyId = "..."` call site when a checkout is available.
- Q2: added test-only `Tests/.../Common/SyntheticProfileGenerator.cs` (fixed xorshift32 seed, fixed ticks/ids, multi-colony checkpoint chains via the existing `TestProfile`/`GameSession` kit) and `Tests/.../Common/LargeSyntheticProfileTests.cs` (2 tests). The default CI shape is 16 colonies × 24 saves × 4 metrics; `RWS_LARGE_SYNTHETIC_BENCH=1` selects 96 × 120 × 8. The smoke test runs serialization, `ProfileStore.Save`/`Load`, colony matching, `StatsCalculator`, `MetricCalculator`, both PR-7 JSON export presets, determinism checks and generous hang/growth ceilings.
- Deliberately deferred (recorded in the survey): Harmony runtime inventory capture, runtime conflict resolution, UI diagnostics; the large benchmark is opt-in like the weekly `tools/*Benchmark` CI steps.
- Test results: pending (Release Core suite not run yet).

### Step 3 — Tests — COMPLETED
- Required command `DOTNET_ROOT=$HOME/.dotnet ~/.dotnet/dotnet test Tests/RimworldStatistics.Core.Tests -c Release`:
  - First full run: 2613 total / 2598 passed / 14 skipped / 1 failed, the sole failure being the known flake
    `PerformanceContractTests.RecordingIntoAnExistingCounterAllocatesNothing` (1456 bytes instead of 0) — explicitly
    ignorable per the brief when it is the only failure.
  - Re-run of the exact command: **2613 total / 2599 passed / 14 skipped / 0 failed** (the flake passed). All 7 new
    tests (5 Harmony ownership + 2 synthetic profile) pass; the source-drift check runs against the checkout rather than skipping.
- Opt-in large benchmark (`RWS_LARGE_SYNTHETIC_BENCH=1`, filtered class): 96 colonies, 11,520 checkpoints, 92,160 events,
  73,987 KiB serialized and on disk, save/load/view/export ~10.1 s, ~2076 MiB allocated; all generous ceilings satisfied
  in ~13.5 s wall clock. Default CI shape stays at a few seconds.
- One transient `dotnet test` MTP handshake failure occurred before the first successful build/test cycle; a re-run and
  all subsequent runs (including the exact required command) completed normally.
- No game-side, About.xml, publish.yml, release-notes, CHANGELOG or Languages file was modified.

### Step 4 — Deliverables and commit — IN PROGRESS
- Assumption/fallback: `~/workspace/rimworld-statistics/` is a read-only mount in this session (bash `touch` and both
  `write` attempts, including a sandbox escalation, are denied). As in PR-7, `implementation.patch` (`git diff main..HEAD`)
  and `SUMMARY.md` are written untracked in the working-directory root and are **not** committed; the brief's requested
  directory cannot be written to.
- Step completed: branch contains one commit with the 5 files below; no push and no PR. `implementation.patch` is
  `git diff main..HEAD` and `SUMMARY.md` records verdicts, evidence, deferred work, test counts and files changed.

### Files changed in the commit
- `Source/RimworldStatistics.Core/Diagnostics/HarmonyPatchOwnership.cs` (new Core manifest + validator + classifier)
- `Tests/RimworldStatistics.Core.Tests/Core/Diagnostics/HarmonyPatchOwnershipTests.cs` (5 tests)
- `Tests/RimworldStatistics.Core.Tests/Common/SyntheticProfileGenerator.cs` (deterministic generator, test-only)
- `Tests/RimworldStatistics.Core.Tests/Common/LargeSyntheticProfileTests.cs` (2 smoke tests)
- `PR8-PROGRESS.md` (this file)
