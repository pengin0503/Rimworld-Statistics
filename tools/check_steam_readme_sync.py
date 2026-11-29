#!/usr/bin/env python3
"""Minimal Q22 guard: keep the bilingual README, Steam BBCode draft and release notes in sync.

`check_version_consistency.py` only compares the README version markers with About.xml,
and `sync-release-notes.yml` only pushes existing notes to published GitHub releases.
Neither notices when one surface drops or changes an advertised fact. This check derives
the facts from About.xml, the Languages folder and the English README, then requires the
same facts in both Japanese and English sections of README.md and docs/steam-workshop.md,
plus a bilingual release-note file for the advertised MOD version.
"""
from __future__ import annotations

import argparse
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

HEADING = re.compile(r"^## (日本語|English)\s*$", re.MULTILINE)
METRIC_SPLIT = re.compile(r"(\d+) core \+ (\d+) integrated mod metrics = (\d+) total")


def split_sections(text: str, source: str, problems: list[str]) -> dict[str, str]:
    matches = list(HEADING.finditer(text))
    sections: dict[str, list[str]] = {"日本語": [], "English": []}
    for index, match in enumerate(matches):
        end = matches[index + 1].start() if index + 1 < len(matches) else len(text)
        sections[match.group(1)].append(text[match.end():end])
    for language, parts in sections.items():
        if len(parts) != 1:
            problems.append(f"{source}: expected exactly one '## {language}' section, found {len(parts)}")
    return {language: parts[0] for language, parts in sections.items() if len(parts) == 1}


def check(root: Path) -> None:
    problems: list[str] = []
    about_path = root / "About/About.xml"
    readme_path = root / "README.md"
    steam_path = root / "docs/steam-workshop.md"
    for path in (about_path, readme_path, steam_path):
        if not path.is_file():
            raise ValueError(f"missing {path.relative_to(root)}")

    about = ET.parse(about_path).getroot()
    game = (about.findtext("supportedVersions/li") or "").strip()
    mod_version = (about.findtext("modVersion") or "").strip()
    harmony_url = about.find("modDependencies/li/steamWorkshopUrl")
    harmony_text = harmony_url.text if harmony_url is not None else None
    harmony_id = re.search(r"(\d+)", harmony_text or "")
    if not game or not mod_version or not harmony_id:
        raise ValueError("About.xml must declare supportedVersions/li, modVersion and a Harmony workshop id")

    language_count = sum(1 for folder in (root / "Languages").iterdir() if folder.is_dir())
    if language_count < 1:
        raise ValueError("no Languages folders found")

    readme = readme_path.read_text(encoding="utf-8")
    steam = steam_path.read_text(encoding="utf-8")
    readme_sections = split_sections(readme, "README.md", problems)
    steam_sections = split_sections(steam, "docs/steam-workshop.md", problems)

    split = METRIC_SPLIT.search(readme_sections.get("English", ""))
    if not split:
        problems.append("README.md English: could not parse the advertised metric split "
                        "(e.g. '322 core + 132 integrated mod metrics = 454 total')")
        metric_numbers: list[str] = []
    else:
        core, integrated, total = (int(group) for group in split.groups())
        if core + integrated != total:
            problems.append(f"README.md English: {core} + {integrated} != {total} advertised metrics")
        metric_numbers = [str(core), str(integrated), str(total)]

    published = re.search(r"PublishedFileId:\s*`?(\d+)`?", steam)
    if not published:
        problems.append("docs/steam-workshop.md: PublishedFileId is missing")
    workshop_id = published.group(1) if published else ""

    surfaces = [("README.md", readme_sections), ("docs/steam-workshop.md", steam_sections)]
    for source, sections in surfaces:
        for language, text in sections.items():
            if f"RimWorld {game}" not in text:
                problems.append(f"{source} {language}: missing 'RimWorld {game}'")
            if harmony_id.group(1) not in text:
                problems.append(f"{source} {language}: missing Harmony workshop id {harmony_id.group(1)}")
            language_marker = f"{language_count}言語" if language == "日本語" else f"Supported Languages ({language_count})"
            if language_marker not in text:
                problems.append(f"{source} {language}: missing '{language_marker}'")
            for number in metric_numbers:
                if number not in text:
                    problems.append(f"{source} {language}: missing advertised metric count {number}")
            if workshop_id and workshop_id not in text and source == "README.md":
                problems.append(f"{source} {language}: missing workshop id {workshop_id}")

    notes_path = root / f"docs/releases/v{mod_version}.md"
    if not notes_path.is_file():
        problems.append(f"missing release notes for v{mod_version}: {notes_path.relative_to(root)}")
    else:
        notes = notes_path.read_text(encoding="utf-8")
        notes_sections = split_sections(notes, notes_path.relative_to(root).as_posix(), problems)
        for language, text in notes_sections.items():
            if f"RimWorld {game}" not in text and f"RimWorld {game}" not in notes:
                problems.append(f"{notes_path.name} {language}: missing 'RimWorld {game}'")
            if "Harmony" not in text and "Harmony" not in notes:
                problems.append(f"{notes_path.name} {language}: missing Harmony")

    if problems:
        raise ValueError("\n".join(problems))
    print(f"README / Steam / v{mod_version} release notes agree on game {game}, "
          f"{language_count} languages, {workshop_id} and metric split "
          f"{'+'.join(metric_numbers) if metric_numbers else '?'}")


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parent.parent,
                        help="repository root (default: this script's grandparent)")
    args = parser.parse_args()
    try:
        check(args.root)
    except (ET.ParseError, ValueError, OSError) as error:
        print(f"Steam/README sync check failed: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
