"""Drift tests for the PR-2 language / terminology guards."""
from __future__ import annotations

import shutil
import sys
import tempfile
import unittest
from pathlib import Path
from xml.sax.saxutils import escape

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "tools"))
import check_steam_readme_sync as steam_sync  # noqa: E402
import check_translation_formats as formats  # noqa: E402
import check_translation_glossary as glossary  # noqa: E402


class TranslationGlossaryTests(unittest.TestCase):
    def build_tree(self, root: Path) -> None:
        for language in sorted(glossary.LANGUAGES):
            folder = root / "Languages" / language / "Keyed"
            folder.mkdir(parents=True)
            keys = dict(zip(glossary.LABEL_KEYS, glossary.TERMS[language]))
            keys.update({key: f"{glossary.TERMS[language][0]} or {glossary.TERMS[language][1]}"
                         for key in glossary.DESCRIPTION_KEYS})
            body = "".join(f"<{key}>{escape(value)}</{key}>\n" for key, value in keys.items())
            (folder / "RimworldStatistics.xml").write_text(
                '<?xml version="1.0"?>\n<LanguageData>\n' + body + "</LanguageData>\n", encoding="utf-8")

    def test_good_tree_passes(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            self.build_tree(root)
            glossary.check(root / "Languages")

    def test_changed_official_term_fails(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            self.build_tree(root)
            path = root / "Languages/German/Keyed/RimworldStatistics.xml"
            text = path.read_text(encoding="utf-8")
            text = text.replace("<RWS_Details_Permadeath>Hardcore-Modus</RWS_Details_Permadeath>",
                                "<RWS_Details_Permadeath>Verpflichtungsmodus</RWS_Details_Permadeath>")
            path.write_text(text, encoding="utf-8")
            with self.assertRaises(ValueError):
                glossary.check(root / "Languages")


class DefInjectedPlaceholderTests(unittest.TestCase):
    def build_tree(self, root: Path, german_placeholder: bool, english_defs: bool = True) -> None:
        for language in sorted(formats.LANGUAGES):
            keyed = root / "Languages" / language / "Keyed"
            injected = root / "Languages" / language / "DefInjected" / "KeyBindingDef"
            keyed.mkdir(parents=True)
            injected.mkdir(parents=True)
            (keyed / "RimworldStatistics.xml").write_text(
                '<?xml version="1.0"?>\n<LanguageData><RWS_Retry>Retry {0}</RWS_Retry></LanguageData>\n',
                encoding="utf-8")
            if language == "English" and not english_defs:
                continue
            value = "{0} toggle" if language != "German" or german_placeholder else "toggle"
            (injected / "KeyBindings.xml").write_text(
                '<?xml version="1.0"?>\n<LanguageData>'
                f'<RWS_ToggleStatistics.label>{escape(value)}</RWS_ToggleStatistics.label>'
                '</LanguageData>\n', encoding="utf-8")

    def test_matching_definjected_placeholders_pass(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            self.build_tree(root, german_placeholder=True)
            formats.check(root / "Languages")

    def test_missing_definjected_placeholder_fails(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            self.build_tree(root, german_placeholder=False)
            with self.assertRaisesRegex(ValueError, "DefInjected.*placeholders"):
                formats.check(root / "Languages")

    def test_fallback_reference_language_is_named_in_the_error(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            self.build_tree(root, german_placeholder=False, english_defs=False)
            with self.assertRaisesRegex(ValueError, "German/DefInjected.*differ from ChineseSimplified"):
                formats.check(root / "Languages")


class SteamReadmeSyncTests(unittest.TestCase):
    def copy_repo_surfaces(self, root: Path) -> None:
        for relative in ("About/About.xml", "README.md", "docs/steam-workshop.md",
                         "docs/releases/v2.1.0.md"):
            destination = root / relative
            destination.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(ROOT / relative, destination)
        for language in sorted(glossary.LANGUAGES):
            (root / "Languages" / language).mkdir(parents=True)

    def test_current_surfaces_pass(self) -> None:
        steam_sync.check(ROOT)

    def test_empty_harmony_workshop_url_fails_with_value_error(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            self.copy_repo_surfaces(root)
            path = root / "About/About.xml"
            text = path.read_text(encoding="utf-8")
            text = text.replace(
                "<steamWorkshopUrl>steam://url/CommunityFilePage/2009463077</steamWorkshopUrl>",
                "<steamWorkshopUrl />")
            path.write_text(text, encoding="utf-8")
            # An empty element has .text == None; the guard must report a ValueError, not raise TypeError.
            with self.assertRaisesRegex(ValueError, "About.xml must declare"):
                steam_sync.check(root)

    def test_dropped_steam_metric_count_fails(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            self.copy_repo_surfaces(root)
            path = root / "docs/steam-workshop.md"
            text = path.read_text(encoding="utf-8")
            text = text.replace("322 core + 132 integrated mod metrics = 454 total",
                                "322 core + 132 integrated mod metrics")
            path.write_text(text, encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "missing advertised metric count 454"):
                steam_sync.check(root)


if __name__ == "__main__":
    unittest.main()
