from __future__ import annotations

import importlib.util
import io
import json
import re
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET
from pathlib import Path
from unittest import mock


REPO_ROOT = Path(__file__).resolve().parents[2]
SCRIPT_ROOT = REPO_ROOT / "scripts"
sys.path.insert(0, str(SCRIPT_ROOT))


def load_script(name: str):
    spec = importlib.util.spec_from_file_location(name, SCRIPT_ROOT / name)
    if spec is None or spec.loader is None:
        raise RuntimeError(f"cannot load {name}")
    module = importlib.util.module_from_spec(spec)
    sys.modules[name] = module
    spec.loader.exec_module(module)
    return module


deprecations = load_script("check_deprecations.py")
release_notes = load_script("render_release_notes.py")


def project_properties(path: Path) -> dict[str, str]:
    root = ET.parse(path).getroot()
    return {
        element.tag: (element.text or "").strip()
        for element in root.iter()
        if element.tag in {"PackageId", "Version"} and element.get("Condition") is None
    }


class DeprecationPolicyTests(unittest.TestCase):
    def test_policy_documents_api_and_package_lifecycles(self) -> None:
        policy = (REPO_ROOT / "docs/deprecation.md").read_text()
        for phrase in (
            "PHAROSOBS###",
            "minor release that ships the warning",
            "only in a major release",
            "APIs deprecated before 1.0 are scheduled for removal in 1.0",
            "The guide and command are delivered with this policy",
            "12 months after the 1.0 release",
            "Zaldaryon.Pharos.XUnit.V2",
            "NuGet deprecation metadata",
        ):
            self.assertIn(phrase, policy)

    def test_xunit_v3_docs_match_the_shipped_preview_package(self) -> None:
        v2 = project_properties(REPO_ROOT / "src/Zaldaryon.Pharos.XUnit/Zaldaryon.Pharos.XUnit.csproj")
        v3 = project_properties(REPO_ROOT / "src/Zaldaryon.Pharos.XUnit.V3/Zaldaryon.Pharos.XUnit.V3.csproj")
        migration = (REPO_ROOT / "docs/xunit-v3.md").read_text()
        support = (REPO_ROOT / "docs/policies/support.md").read_text()

        self.assertEqual("Zaldaryon.Pharos.XUnit", v2["PackageId"])
        self.assertEqual("0.8.0", v2["Version"])
        self.assertEqual("Zaldaryon.Pharos.XUnit.V3", v3["PackageId"])
        self.assertEqual("0.8.0-preview", v3["Version"])
        self.assertIn(f'<PackageReference Include="{v2["PackageId"]}" Version="{v2["Version"]}" />', migration)
        self.assertIn(f'<PackageReference Include="{v3["PackageId"]}" Version="{v3["Version"]}" />', migration)
        self.assertIn("xUnit v3 package is preview", support)
        self.assertNotRegex(migration, r"\|\s*0\.8\.x\s*\|\s*Stable\s*\|")

    def test_xunit_package_ids_switch_at_1_0_without_changing_0_8_ids(self) -> None:
        v2_project = REPO_ROOT / "src/Zaldaryon.Pharos.XUnit/Zaldaryon.Pharos.XUnit.csproj"
        v3_project = REPO_ROOT / "src/Zaldaryon.Pharos.XUnit.V3/Zaldaryon.Pharos.XUnit.V3.csproj"

        v2_current, _ = deprecations._project_properties(v2_project, "0.8.1")
        v3_current, _ = deprecations._project_properties(v3_project, "0.8.1")
        v2_next, _ = deprecations._project_properties(v2_project, "1.0.0")
        v3_next, _ = deprecations._project_properties(v3_project, "1.0.0")

        self.assertEqual("Zaldaryon.Pharos.XUnit", v2_current["PackageId"])
        self.assertEqual("Zaldaryon.Pharos.XUnit.V3", v3_current["PackageId"])
        self.assertEqual("Zaldaryon.Pharos.XUnit.V2", v2_next["PackageId"])
        self.assertEqual("Zaldaryon.Pharos.XUnit", v3_next["PackageId"])

        project = ET.parse(v3_project).getroot()
        descriptions = {
            element.get("Condition"): (element.text or "").strip()
            for element in project.iter("Description")
        }
        self.assertIn("preview", descriptions[None])
        self.assertNotIn("preview", descriptions[deprecations.PACKAGE_TRANSITION_CONDITION])
        self.assertEqual(
            "xUnit v3 integration package for Pharos headless client test harness.",
            descriptions[deprecations.PACKAGE_TRANSITION_CONDITION],
        )

    def test_policy_links_are_present_in_release_and_xunit_docs(self) -> None:
        versioning = (REPO_ROOT / "docs/versioning.md").read_text()
        migration = (REPO_ROOT / "docs/xunit-v3.md").read_text()
        support = (REPO_ROOT / "docs/policies/support.md").read_text()
        self.assertIn("[deprecation policy](deprecation.md)", versioning)
        self.assertIn("[deprecation policy](deprecation.md)", migration)
        self.assertIn("[deprecation policy](../deprecation.md)", support)
        self.assertTrue((REPO_ROOT / "docs/deprecation.md").is_file())

    def test_scheduled_obsolete_apis_have_catalog_entries_and_pass_before_removal(self) -> None:
        catalog = json.loads((REPO_ROOT / "docs/deprecations.json").read_text())
        ids = [entry["id"] for entry in catalog["entries"]]

        self.assertEqual(79, len(ids))
        self.assertEqual(len(ids), len(set(ids)))
        self.assertTrue(all(entry["deprecatedIn"] == "0.9.0" for entry in catalog["entries"]))
        self.assertEqual([], deprecations.validate("0.9.0"))

    def test_migration_guide_and_catalog_have_concrete_replacements_for_every_api(self) -> None:
        catalog = json.loads((REPO_ROOT / "docs/deprecations.json").read_text())
        expected = {entry["id"]: entry["replacement"] for entry in catalog["entries"]}
        guide = (REPO_ROOT / "docs/migrating-to-1.0.md").read_text()
        guide_replacements = {
            match.group(1): match.group(2).strip()
            for match in re.finditer(
                r"^\| \[`(PHAROSOBS\d+)`\]\(deprecations\.md#[^)]*\) \|[^\n]*?\| 0\.9\.0 \| (.*?) \|$",
                guide,
                re.MULTILINE,
            )
        }
        catalog_markdown = (REPO_ROOT / "docs/deprecations.md").read_text()
        markdown_replacements = {
            match.group(1): match.group(2).strip()
            for match in re.finditer(
                r"^## (PHAROSOBS\d+)\n\n- \*\*API:\*\* [^\n]+\n- \*\*Replacement:\*\* ([^\n]+)",
                catalog_markdown,
                re.MULTILINE,
            )
        }

        self.assertEqual(set(expected), set(guide_replacements))
        self.assertEqual(expected, guide_replacements)
        self.assertEqual(expected, markdown_replacements)
        for diagnostic_id, replacement in expected.items():
            with self.subTest(diagnostic_id=diagnostic_id):
                self.assertNotIn("No direct replacement; consult the migration guide", replacement)

    def test_pre_warning_patch_release_is_not_blocked_by_future_schedule(self) -> None:
        self.assertEqual([], deprecations.validate("0.8.1"))

    def test_every_idless_obsolete_is_a_known_serialization_api(self) -> None:
        scheduled, errors = deprecations._scheduled_obsoletes()

        self.assertEqual([], errors)
        self.assertEqual(79, len(scheduled))

    def test_release_gate_blocks_1_0_while_scheduled_apis_remain(self) -> None:
        errors = deprecations.validate("1.0.0")

        self.assertTrue(any("API member remains" in error for error in errors))
        self.assertFalse(any("must use package ID" in error for error in errors))
        self.assertTrue(any("publish the scheduled warning release v0.9.x" in error for error in errors))

    def test_1_0_requires_a_published_stable_warning_release(self) -> None:
        entries = {
            "PHAROSOBS001": {
                "id": "PHAROSOBS001",
                "deprecatedIn": "0.9.0",
                "removedIn": "1.0.0",
            }
        }

        self.assertEqual([], deprecations._validate_published_warning_releases((1, 0, 0), entries, {"v0.9.0"}))
        errors = deprecations._validate_published_warning_releases((1, 0, 0), entries, set())

        self.assertTrue(any("publish a stable GitHub release in v0.9.x" in error for error in errors))
        malformed_tag_errors = deprecations._validate_published_warning_releases(
            (1, 0, 0), entries, {"v0.9.preview", "v0.9.1-rc.1"}
        )
        self.assertTrue(any("publish a stable GitHub release in v0.9.x" in error for error in malformed_tag_errors))

    def test_invalid_catalog_shapes_return_validation_errors(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            catalog_path = Path(directory) / "deprecations.json"
            for contents in ("{", "[]"):
                with self.subTest(contents=contents):
                    catalog_path.write_text(contents)
                    with mock.patch.object(deprecations, "CATALOG_PATH", catalog_path):
                        errors = deprecations.validate("0.9.0")
                    self.assertTrue(errors)

    def test_1_0_gate_reports_invalid_catalog_without_traceback(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            catalog_path = Path(directory) / "deprecations.json"
            invalid_catalogs = (
                "{",
                '{"schemaVersion":1,"entries":[{"id":"PHAROSOBS001"}]}',
            )
            for contents in invalid_catalogs:
                with self.subTest(contents=contents):
                    catalog_path.write_text(contents)
                    stderr = io.StringIO()
                    with (
                        mock.patch.object(deprecations, "CATALOG_PATH", catalog_path),
                        mock.patch.object(sys, "argv", ["check_deprecations.py", "--version", "1.0.0"]),
                        mock.patch.object(deprecations, "_published_release_tags") as published_releases,
                        mock.patch("sys.stderr", stderr),
                    ):
                        result = deprecations.main()

                    self.assertEqual(1, result)
                    self.assertIn("error: ", stderr.getvalue())
                    self.assertNotIn("Traceback", stderr.getvalue())
                    published_releases.assert_not_called()

    def test_1_0_release_notes_calculate_a_twelve_month_support_window(self) -> None:
        rendered = release_notes.render("1.0.0", release_notes.date(2028, 2, 29))

        self.assertIn("stable 1.0 release date is `2028-02-29`", rendered)
        self.assertIn("on `2029-02-28` (12 calendar months", rendered)
        self.assertNotIn("{{", rendered)


if __name__ == "__main__":
    unittest.main()
