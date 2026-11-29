# FIX1 progress — neon triage fix PR-1 (P1 + P4)

Branch `fix/neon-crash-p1-p4` from main @ `d8b22dd`. Both claims were re-verified against the current code; both held and were fixed. No item was skipped.

## P1 (high, crash) — VERIFIED, FIXED

- Evidence: `ModMetricDescriptor.StableKey` (`Source/RimworldStatistics.Core/Stats/ModMetricDescriptor.cs:35-37`) calls `ToLowerInvariant()` on `OwnerPackageId`, `FamilyId` and `MetricName`. Deserialization of a damaged profile can write null into these non-nullable `init` properties. `ProfileDiagnosis.Diagnose` (`Source/RimworldStatistics.Core/Diagnostics/ProfileDiagnosis.cs:193-198`) only checked `descriptor is null` before adding `descriptor.StableKey` to `descriptorKeys`, so `Diagnose` could throw `NullReferenceException`, violating its documented "never throws because of malformed data" contract.
- Fix: guard the three key fields with `string.IsNullOrEmpty` before touching `StableKey`, skipping only descriptors that cannot form a key. `ProfileMutations.RememberModMetrics` (`Source/RimworldStatistics.Core/Profiles/ProfileMutations.cs:17-20`) and the SDK/registry call sites guard with `IsValid()` first; that pattern was considered, but full `IsValid()` would also skip descriptors whose keys are usable but whose unrelated fields (e.g. revision) are invalid, creating false `MissingModDescriptor` findings for their stored metrics. Emitting a new finding code for invalid descriptors was also considered and rejected: it would expand the stable diagnosis vocabulary beyond a crash fix, while diagnosis elsewhere (null descriptors, null collections, quarantined items) stays tolerant without new codes.
- Regression test: `ProfileDiagnosisTests.DescriptorWithNullKeyFields_DoesNotThrowAndYieldsMissingModDescriptor` — with all three key fields null, diagnosis returns exactly one `MissingModDescriptor` warning for `mod.example.mod.production.widgets` (and no invented orphan-owner finding) instead of throwing.
- Verification: `ProfileDiagnosisTests` 17/17 passed; full Core suite result below.

## P4 (medium, crash) — VERIFIED, FIXED

- Evidence: `tools/check_steam_readme_sync.py:47-48` guarded only an absent element (`harmony_url is not None`), not an existing-but-empty one. ElementTree yields `.text is None` for `<steamWorkshopUrl />` and `re.search(pattern, None)` raises `TypeError: expected string or bytes-like object`; reproduced locally before the fix.
- Fix: read `.text` into `harmony_text` (None when the element is absent) and pass `harmony_text or ""` to `re.search`, so a missing id produces the intended `ValueError("About.xml must declare ...")`.
- Regression test: `SteamReadmeSyncTests.test_empty_harmony_workshop_url_fails_with_value_error` copies the real surfaces into a temp tree, replaces the Harmony URL with an empty element, and asserts the expected `ValueError`.
- Verification: Python suite result below.

## Tests

- `DOTNET_ROOT=$HOME/.dotnet ~/.dotnet/dotnet test Tests/RimworldStatistics.Core.Tests -c Release`: total 2510, succeeded 2495, skipped 14 (private/local-only fixtures), failed 1 — the brief's known flake `PerformanceContractTests.RecordingIntoAnExistingCounterAllocatesNothing` as the sole failure; rerun in isolation passed 1/1.
- `python3 -m unittest discover -s tools/tests`: Ran 23 tests, OK.

## Files changed

- `Source/RimworldStatistics.Core/Diagnostics/ProfileDiagnosis.cs`
- `Tests/RimworldStatistics.Core.Tests/Core/Diagnostics/ProfileDiagnosisTests.cs`
- `tools/check_steam_readme_sync.py`
- `tools/tests/test_lang_guards.py`
- `FIX1-PROGRESS.md` (this file)
