# FIX4 progress — neon triage continuation (`fix/neon-recording`)

Base: `main` @ `2c246e2`. Issues: #434 (carried-over fix + stale test expectation), #435, #455. Issue bodies from
`~/workspace/rimworld-statistics/triage/issues.json`. Each claim was re-verified in the current code before editing;
the fixes are the smallest ones that address the brief's stated claims, with no other triage items and no
About.xml / publish.yml / release notes / CHANGELOG / Languages changes.

The exact test command from the brief fails in this sandbox before running any test (`NU1900`:
"Read-only file system" on the NuGet HTTP cache, promoted to an error by warnings-as-errors), so verification used
the same command with the established `-p:NuGetAudit=false` workaround:

```
DOTNET_ROOT=$HOME/.dotnet ~/.dotnet/dotnet test Tests/RimworldStatistics.Core.Tests -c Release -p:NuGetAudit=false
```

## #434 — import counting / completion bookkeeping — VERIFIED, FIXED (carried over)

The uncommitted fix from the previous session was kept as-is; it was not redone:

- `countedFailed` prevents a second `failed++` when `CommitCurrentFile` throws after an error observation was counted
  in the read loop.
- `LastScanUtc` is written with the injected `TimeProvider`, and only on a completed **full** scan.
- A cancelled run or a single-file re-check takes `session.QueueSave()` instead of `session.Mutate(...)`, so it no
  longer bumps `_changeSeq` and invalidates every cached view for a no-op.
- Regression tests in `NeonRecording434Tests.cs` (4 tests) cover all three points.

**Stale test expectation updated:** `ImportEngineSelectionTests.RunSingle_UnchangedSaveWritesNothing` asserted
`Assert.Equal(1, s.Revision - revision)` with the comment "only the last-scan time". That encodes the old behavior:
a single-file reload used to advance `LastScanUtc` through `Mutate`, and that mutation bumped the revision. The #434
fix deliberately removes that mutation (a single-file re-check is not a full scan and records nothing), so the
revision now stays unchanged. The assertion is now `Assert.Equal(revision, s.Revision)`; the production fix was
**not** weakened to satisfy the old expectation. The read/unchanged/replaced counts are unchanged.

Baseline run before the edit: 2551 total, 2536 passed, 14 skipped, 1 failed — this test only (`Expected: 1`,
`Actual: 0` at line 205). Final run: 0 failures.

## #435 — precomputed snapshot never retried after preemption — VERIFIED, FIXED

- Evidence in the current code: `PrecomputeSchedule.Next` records `_attempted = target` before the build starts;
  `StatisticsPrecomputer.Poll` swallows an `OperationCanceledException` from the finished job (treating it as a normal
  end) but never cleared `_attempted`. A foreground read calls `ProfileSession.PreemptCancellableViews()`, which
  cancels the *view's linked token*, not the precomputer's `_cts`; with an unchanged revision, `Next` then refused the
  same target forever. The claim holds.
- Fix: `PrecomputeSchedule.Retry()` clears only `_attempted` (the quiet-period tracking stays intact), and `Poll`
  calls it when the job ended by cancellation and `_cts.IsCancellationRequested == false` — i.e. a preemption, not an
  explicit `Stop()` (which already cancels `_cts` and calls `Reset()`). The next quiet period therefore retries the
  same target. Real build failures still mark the target as attempted and are reported once, as before.
- Regression test: `ProcessingResourceTests.Precomputer_RetriesTheSameTargetAfterAForegroundPreemption`. The build is
  held with a `TaskCompletionSource`, the main loop keeps polling while it runs, and it is finished with an
  `OperationCanceledException` carrying the build token while the stop token stays free; the same revision is not
  rebuilt during the fresh quiet period but is rebuilt once it elapses. Confirmed to fail against the unmodified
  `StatisticsPrecompute.cs` and to pass with the fix.

## #455 — live metrics do not resume after a load failure — VERIFIED, FIXED (game-facing)

- Evidence: `GameComponent_RimworldStatistics.LoadedGame()` assigned `identity` only at the `LiveStateReader.ReadIdentity`
  step. An exception before it (line 99–100 or earlier) left `identity == null`, and the catch's
  `if (identity is not null && LiveMetrics.Accumulator is null)` guard skipped `ResumeNumeric` entirely, so that
  session's live totals stayed stopped. The claim holds.
- Fix: the catch now resumes whenever `LiveMetrics.Accumulator is null`, regardless of identity. `ResumeNumeric` accepts
  a nullable identity: it always restores `LiveMetrics` from the save's checkpoint and only skips the
  `CheckpointMetrics.ToObservation` registration when no identity is available (an observation cannot be attributed
  without one). The normal load path is unchanged and still registers the recovered observation.
- Testability: this is game-facing Harmony/RimWorld code (the Core test project has no game assemblies), so no unit
  test was added for it. Verified by a clean solution build
  (`dotnet build RimworldStatistics.sln -c Release -p:UseNuGetRefs=true -p:NuGetAudit=false`: 0 warnings, 0 errors)
  and by the full Core suite. The other two sub-items listed in the issue body — probe/EndingRuntime reset leaks on
  returning to the main menu, and stale `ShrineProbe.StagedMaps` after a failed/disabled CaravanFamily — were
  re-verified as still present but are outside this brief's scoped claim ("live metrics do not resume after a load
  failure") and were deliberately left untouched to keep the fix minimal.

## Tests and verification

- Core suite: **2552 total, 2538 passed, 14 skipped (private/local-only fixtures), 0 failed** on the final run. One
  earlier run had the sole failure `PerformanceContractTests.RecordingIntoAnExistingCounterAllocatesNothing`; re-running
  once passed with 0 failures, confirming the known allocation flake (as the brief allowed).
- Against unmodified production code, the new #435 test failed as expected; with all fixes applied the suite is green.
- Solution build: succeeded, 0 warnings / 0 errors.

## Files changed

- `Source/RimworldStatistics.Core/Import/ImportEngine.cs` (carried-over #434 fix)
- `Source/RimworldStatistics.Core/Profiles/StatisticsPrecompute.cs` (#435)
- `Source/RimworldStatistics/GameComponent_RimworldStatistics.cs` (#455)
- `Tests/RimworldStatistics.Core.Tests/Core/Import/ImportEngineSelectionTests.cs` (#434 expectation)
- `Tests/RimworldStatistics.Core.Tests/Core/Import/NeonRecording434Tests.cs` (carried-over #434 tests)
- `Tests/RimworldStatistics.Core.Tests/Core/Profiles/ProcessingResourceTests.cs` (#435 regression test)
- `FIX4-PROGRESS.md` (this file)
