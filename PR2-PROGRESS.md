# PR-2 progress: T2-G-2 language / terminology guards

Branch: `feat/v2.2-t2g2-lang-guards` (from main `7b4b094`, v2.1.0 + PR-1).
Scope: Q1 automatable language checks, Q17/Q22 if cheap. No UI, no `Languages/`, no
About.xml version, no publish.yml / release notes / CHANGELOG changes. Fixing real
translation errors is explicitly out of scope; this PR only adds checks.

## 1. Survey of existing checks (done before coding)

### `tools/check_translation_formats.py` (called by `tools/check_keys.sh`)

- Requires all 12 language folders (`ChineseSimplified`, `ChineseTraditional`, `English`,
  `French`, `German`, `Japanese`, `Korean`, `Portuguese`, `PortugueseBrazilian`, `Russian`,
  `Spanish`, `SpanishLatin`) to exist.
- Keyed: parses every `Keyed/*.xml`; rejects duplicate/nested/empty elements; requires
  exactly the English key set in every language; compares the **multiset of `{N}`
  placeholders per key** against English; rejects `▁` and U+FFFD.
- DefInjected: parses `DefInjected/**/*.xml`; requires the same path-qualified key set as
  English; rejects `▁` and U+FFFD. **It does not compare `{N}` placeholders here.**
- Data check on the current tree: the only format-specifier form present in any English
  string is `{N}` (222 keys); no `%s`, named braces, `{{`, or HTML tags occur.
- Verdict: **format-specifier mismatch across languages and Keyed placeholder
  inconsistency are already covered. Do not re-implement.**

### `tools/check_keys.sh`

- Extracts every `"RWS_…"` key used in `Source/RimworldStatistics` and
  `Source/RimworldStatistics.Core` plus 8 legacy addon keys, then requires each language's
  Keyed union to have exactly that set (no missing, unused, or duplicate keys).
- Runs `check_translation_formats.py`, `check_mod_source_labels.py` and
  `check_mod_provider_names.py` at the end.
- Verdict: **key coverage/duplication already covered.**

### `tools/translation/` (all files)

| File | What it covers | CI-runnable? |
| --- | --- | --- |
| `README.md` | Documents the workflow and points to the handoff doc with per-language official terms. | n/a |
| `build_vanilla_glossary.py` | Builds English→language TSV glossaries into git-ignored `.cache/` from a local RimWorld install or a private R2 mirror (Ludeon content is never committed). | No — needs game files / R2 credentials absent from CI. |
| `glossary.py` | Interactive `search` / `core` / `count` lookups against that `.cache`; prints information, never asserts or fails. | No — lookup tool, not a guard. |
| `show_keys.py` | Prints keys by English position with optional other languages. | No — display tool. |
| `apply_patch.py` | When applying a `{key: text}` JSON patch, checks key existence, empty/badly-trimmed values, `{N}` multiset vs English, XML round-trip. Per-patch, not repo-wide. | Only as part of a manual apply. |
| `derive_variant.py` | Rules/OpenCC drafting of regional variants; prints draft for manual review. | No — drafting tool. |
| `apply_chunk.sh` | Checks one work block is complete for the 10 retranslated languages, applies patches, then runs `check_keys.sh`. | Manual translation workflow. |
| `progress.json`, `work/*.json` | Status and hand-over data, not checks. | n/a |
| No file in `tools/translation/` asserts terminology consistency across the shipped `Languages/` XML in CI. | | |

### `.github/workflows/numeric-verification.yml` (translation-related steps)

- `Static packaging/hook guards and Python tool unit tests`: embedded-integration audit,
  player-faction access, `py_compile`, `unittest discover -s tools/tests`, PrivateSaveProbe tests.
- `Core unit tests (no game launch)`.
- `Translation key consistency`: `bash tools/check_keys.sh` → key coverage + Keyed format
  contract + source-label / provider-name checks.
- `CSV export header and version consistency`: `check_export_headers.py` +
  `check_version_consistency.py`.
- `Package and validate production and harness ZIPs`: `check_sdk_package.py --verify-contents`.
- Verdict: no glossary/terminology guard, no Steam description sync guard. Path filters
  cover `Languages/**`, `tools/**`, `README.md`, `docs/releases/**` but **not**
  `docs/steam-workshop.md`.

### Q17 / Q22 (Steam & README sync) survey

- `tools/check_version_consistency.py` checks only that both README version markers
  (`**Mod Version**` and `**MODバージョン**`) exist and equal `About/About.xml`'s
  `modVersion`. It does **not** compare README content with the Steam BBCode description
  or with release notes.
- `.github/workflows/sync-release-notes.yml` copies each `docs/releases/v*.md` into an
  **already published** GitHub release. It does not verify that the notes, README and
  Steam description agree on advertised facts.
- `docs/steam-workshop.md` holds both JA and EN BBCode drafts (PublishedFileId
  `3837802361`). README.md holds JA and EN sections with the same machine-checkable facts
  (game version, required mod id, 12 languages, 322 + 132 = 454 metrics, 450+).
- Verdict: **Q22's content sync is not covered; add a minimal check.**

## 2. Gap decisions

| Q1 item | Decision |
| --- | --- |
| Format-specifier mismatch across languages | Already covered by `check_translation_formats.py` for the only specifier form in the data (`{N}`), in all 12 languages. **No implementation.** |
| Placeholder inconsistency (Keyed) | Already covered by the same script (per-key counter vs English) and by `apply_patch.py`. **No implementation.** |
| Placeholder inconsistency (DefInjected) | **Gap**: the existing script checks DefInjected keys and stray tokens but never compares `{N}` sets. Current English DefInjected has 0 placeholders; extend the existing script with the same multiset comparison so future drift is caught. Minimal, no new script. |
| Glossary term inconsistency across 12 languages | **Gap**: `docs/translation/2026-11-14-retranslation-handoff.md` §5 defines per-language official terms but nothing in CI enforces them. New `tools/check_translation_glossary.py` + workflow step. Scope: the 4 of the handoff §2 six keys whose translations actually carry the official commitment/reload-anytime names (2 labels + 2 descriptions); the 2 metric titles use a generic "save mode" phrase, and other keys contain documented legacy wording drift. Changing translations is out of scope for this PR, so those keys are deliberately not scanned. |
| UI-width truncation ("12-language truncation") | Skipped per brief: needs rendered real-device width data. |

| Q17/Q22 item | Decision |
| --- | --- |
| Q17 glossary machine verification | Covered by the new glossary check above (no separate implementation). |
| Q22 Steam/README/release-note sync | **Gap**: new minimal `tools/check_steam_readme_sync.py` + workflow step, asserting both bilingual BBCode sections exist and advertise the same factual markers as both README sections and the current release-note file. |

## 3. Implementation / verification log

Implemented (no translation data, version, release notes, UI or publish changes):

- `tools/check_translation_formats.py`: DefInjected values now compare their `{N}`
  placeholder multiset against the English entry, matching the existing Keyed contract.
- `tools/check_translation_glossary.py` (new): per-language official commitment/reload
  terms from handoff §5 asserted on the four standardized keys; normalizes quotation
  style, whitespace and case; reports all offending languages/keys at once.
- `tools/check_steam_readme_sync.py` (new): derives game version, Harmony workshop id
  from `About.xml`, language count from `Languages/`, workshop id from the Steam draft
  and the metric split from the English README; requires the same facts in the JA/EN
  README sections and JA/EN BBCode sections, plus bilingual release notes for the
  advertised MOD version.
- `.github/workflows/numeric-verification.yml`: new glossary call in the translation
  step, new sync call in the consistency step, and `docs/steam-workshop.md` added to
  both push and PR path filters.
- `tools/tests/test_lang_guards.py` (new): drift tests for all three guards (changing an
  official term, dropping a DefInjected placeholder, dropping an advertised metric
  count) plus pass cases; CI already runs `unittest discover -s tools/tests`.

Verification on the current tree:

- `bash tools/check_keys.sh` → 2182 used keys present in every language; 2182 translated
  keys + 4 DefInjected entries checked in 12 folders; source-label and provider-name
  checks passed.
- `python3 tools/check_translation_glossary.py` → consistent in 12 languages (4 keys each).
- `python3 tools/check_steam_readme_sync.py` → README / Steam / v2.1.0 notes agree on
  game 1.7, 12 languages, workshop id 3837802361 and 322+132=454 metrics.
- `python3 tools/check_version_consistency.py` → About.xml = README = 2.1.0 (2 markers).
- `python3 -m unittest discover -s tools/tests -p 'test_*.py' -v` → 22 tests, all OK.
- `DOTNET_ROOT=$HOME/.dotnet ~/.dotnet/dotnet test Tests/RimworldStatistics.Core.Tests -c Release`
  → Passed: 2493 total, 2479 succeeded, 14 skipped (private-input tests), 0 failed
  (the known `PerformanceContractTests.RecordingIntoAnExistingCounterAllocatesNothing`
  flake did not occur).
