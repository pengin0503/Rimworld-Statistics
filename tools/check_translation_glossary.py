#!/usr/bin/env python3
"""Guard the officially standardized terminology in all 12 shipped languages (Q1/Q17).

`tools/translation/glossary.py` can only look up Ludeon's vanilla translations in a
git-ignored cache; it does not assert anything in CI. This check instead uses the
per-language official terms recorded in
`docs/translation/2026-11-14-retranslation-handoff.md` (sections 2 and 5) and verifies
that they do not drift in the shipped `Languages/*/Keyed` files.

Scope is deliberately narrow: the four keys of the handoff's six-key standardization
set whose translations actually carry the official mode names (the two labels and the
two descriptions). The two metric titles use a generic "save mode" phrase (Japanese:
"モード別") instead, and other keys still contain older wording (e.g.
"Verpflichtungsmodus" beside "Hardcore-Modus"); fixing translations is out of scope for
this PR, so those keys are not checked. Format placeholders and key coverage are
already covered by `tools/check_translation_formats.py` / `tools/check_keys.sh`.
"""
from __future__ import annotations

import argparse
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

LANGUAGES = {
    "ChineseSimplified", "ChineseTraditional", "English", "French", "German",
    "Japanese", "Korean", "Portuguese", "PortugueseBrazilian", "Russian",
    "Spanish", "SpanishLatin",
}

# (commitment mode, reload anytime mode) — official terms from handoff §5; the six
# keys below were standardized on these forms in handoff §2.
TERMS = {
    "English": ("Commitment mode", "Reload anytime mode"),
    "Japanese": ("コミットメントモード", "無制限リロードモード"),
    "German": ("Hardcore-Modus", "Laden-Erlaubt-Modus"),
    "French": ("Mode Engagement", "Mode Rechargeable à tout moment"),
    "Spanish": ("Modo comprometido", "Modo recarga libre"),
    "SpanishLatin": ("Modo comprometido", "Modo recarga libre"),
    "PortugueseBrazilian": ("Morte Permanente", "Recarregar a Qualquer Momento"),
    "Portuguese": ("Modo de compromisso", "Modo de recarregar a qualquer momento"),
    "Russian": ("Ответственный режим", "Загрузка в любой момент"),
    "ChineseSimplified": ("硬核模式", "普通模式"),
    "ChineseTraditional": ("無悔模式", "自由讀檔模式"),
    "Korean": ("철인 모드", "기본 모드"),
}

LABEL_KEYS = ("RWS_Details_Permadeath", "RWS_Details_NotPermadeath")
DESCRIPTION_KEYS = ("RWS_MetricDesc_RankByPermadeathDays", "RWS_MetricDesc_RankByPermadeathEndings")
QUOTATION_MARKS = "«»„“”‘’「」『』"


def normalize(value: str) -> str:
    """Ignore quotation style, spacing and case; keep every other character."""
    for mark in QUOTATION_MARKS:
        value = value.replace(mark, " ")
    return re.sub(r"\s+", " ", value).strip().casefold()


def read_language(folder: Path) -> dict[str, str]:
    strings: dict[str, str] = {}
    for path in sorted((folder / "Keyed").glob("*.xml")):
        root = ET.parse(path).getroot()
        if root.tag != "LanguageData":
            raise ValueError(f"{path}: expected LanguageData")
        for element in root:
            strings[element.tag] = element.text or ""
    return strings


def check(languages: Path) -> None:
    present = {folder.name for folder in languages.iterdir() if folder.is_dir()}
    if missing := LANGUAGES - present:
        raise ValueError(f"Missing language folders: {', '.join(sorted(missing))}")

    problems: list[str] = []
    for name in sorted(LANGUAGES):
        strings = read_language(languages / name)
        terms = TERMS[name]
        for key, term in zip(LABEL_KEYS, terms):
            if key not in strings:
                problems.append(f"{name}/{key}: key missing")
                continue
            if normalize(strings[key]) != normalize(term):
                problems.append(f"{name}/{key}: {strings[key]!r}, expected official term {term!r}")
        for key in DESCRIPTION_KEYS:
            if key not in strings:
                problems.append(f"{name}/{key}: key missing")
                continue
            for term in terms:
                if normalize(term) not in normalize(strings[key]):
                    problems.append(f"{name}/{key}: missing official term {term!r}")
    if problems:
        raise ValueError("\n".join(problems))
    print(f"official commitment/reload terminology consistent in {len(LANGUAGES)} languages "
          f"({len(LABEL_KEYS) + len(DESCRIPTION_KEYS)} keys each)")


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parent.parent,
                        help="repository root (default: this script's grandparent)")
    args = parser.parse_args()
    try:
        check(args.root / "Languages")
    except (ET.ParseError, ValueError, OSError) as error:
        print(f"translation glossary check failed: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
