from __future__ import annotations

import hashlib
import json
import os
import sys
import tempfile
import unittest
import zipfile
from contextlib import redirect_stdout
from io import StringIO
from pathlib import Path
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from compare_game_api import affected_members, compare, ASSEMBLIES
from compatibility_report import complete, issue_body, render, replace_table, publish, START, END
from game_builds import apply_overlay, builds_list, source_for
from plan_game_versions import main, verify_update_versions
from test_game_version_plan import feed


def result(version="1.22.7", build="vanilla", status="pass"):
    return {"version": version, "game_build": build, "status": status,
            "contracts_status": "pass", "required_unverified_count": 0,
            "build": "success", "api_status": "changes", "failures": ["Example.Test"],
            "api_changes": [{"member": "Game.Example.Value", "drivers": ["Driver.Read"],
                             "changes": ["CP0002: Game.Example.Value removed"]}]}


class CompatibilityAutomationTests(unittest.TestCase):
    def test_build_names_are_validated(self):
        self.assertEqual(["vanilla", "optimum", "custom"], builds_list('["vanilla","optimum","custom"]'))
        for value in ('[]', '["vanilla","vanilla"]', '["../optimum"]', '["UPPER"]', '[1]'):
            with self.subTest(value=value), self.assertRaises(ValueError):
                builds_list(value)

    def test_source_must_exist_and_be_pinned(self):
        with self.assertRaises(ValueError):
            source_for({}, "optimum", "1.22.7", "Linux")
        with self.assertRaises(ValueError):
            source_for({"optimum": {"1.22.7": {"Linux": {"url": "http://example.com/a", "sha256": "a"*64}}}},
                       "optimum", "1.22.7", "Linux")

    def test_overlay_only_accepts_valid_digest_and_safe_paths(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            zip_path = root / "test.zip"
            target = root / "game"
            target.mkdir()
            with zipfile.ZipFile(zip_path, "w") as archive:
                archive.writestr("Mods/test.dll", "example")
            digest = hashlib.sha256(zip_path.read_bytes()).hexdigest()
            with self.assertRaises(ValueError):
                apply_overlay(zip_path, target, "0"*64)
            apply_overlay(zip_path, target, digest)
            self.assertEqual("example", (target / "Mods/test.dll").read_text())
            with zipfile.ZipFile(zip_path, "w") as archive:
                archive.writestr("../escape", "example")
            with self.assertRaises(ValueError):
                apply_overlay(zip_path, target, hashlib.sha256(zip_path.read_bytes()).hexdigest())
            self.assertFalse((root / "escape").exists())

    def test_each_build_must_report_every_version(self):
        results = [result(), result(build="optimum")]
        complete(results, ["1.22.7"], ["vanilla","optimum"], ["1.22.7"])
        with self.assertRaises(ValueError):
            complete(results[:1], ["1.22.7"], ["vanilla","optimum"], ["1.22.7"])
        with self.assertRaises(ValueError):
            complete(results + results[:1], ["1.22.7"], ["vanilla","optimum"], ["1.22.7"])

    def test_docs_table_is_diagnostic_and_markers_preserve_other_content(self):
        table = render([result(), result("1.22.8", status="fail")], ["1.22.7"], "https://example.com/run")
        self.assertIn("Primary", table)
        self.assertIn("Unsupported", table)
        document = replace_table("header\n"+START+"\nold\n"+END+"\nfooter", table)
        self.assertIn("header", document)
        self.assertIn("footer", document)
        self.assertNotIn("\nold\n", document)
        with self.assertRaises(ValueError):
            replace_table("missing", table)

    def test_api_matches_exact_member_not_similar_identifier(self):
        contracts = [{"assemblyName": "VintagestoryAPI", "typeName": "Game.Example", "memberName": "Value", "drivers": ["Driver.Read"]}]
        self.assertEqual([], affected_members("CP0002 Game.Example.ValueOther removed", contracts, "VintagestoryAPI"))
        self.assertEqual(1, len(affected_members("CP0002 Game.Example.Value removed", contracts, "VintagestoryAPI")))

    def test_api_compares_each_assembly_and_distinguishes_tool_failure(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            for name in ASSEMBLIES:
                (root / f"{name}.dll").touch()
            with patch("compare_game_api.subprocess.run") as run:
                run.return_value.returncode = 1
                run.return_value.stdout = "CP0002: Game.Example.Value removed"
                run.return_value.stderr = ""
                self.assertEqual("changes", compare("apicompat", root, root, [])["status"])
                self.assertEqual(4, run.call_count)
                run.return_value.stdout = "tool unavailable"
                self.assertEqual("error", compare("apicompat", root, root, [])["status"])

    def test_issue_has_exact_build_marker_and_failure_evidence(self):
        body = issue_body(result("1.22.8", "optimum", "fail"), "https://example.com/run")
        self.assertIn("<!-- pharos-compat:1.22.8:optimum -->", body)
        self.assertIn("Example.Test", body)
        self.assertIn("Driver.Read", body)

    def test_existing_issue_is_updated_not_duplicated(self):
        failed = result("1.22.8", status="fail")
        issue = {"number": 42, "state": "open", "body": "<!-- pharos-compat:1.22.8:vanilla -->"}
        import base64
        table = "new table\n"
        document = START + "\n\n" + table + "\n" + END
        encoded = base64.b64encode(document.encode()).decode()
        with patch.dict(os.environ, {"GITHUB_REPOSITORY":"owner/repo", "GITHUB_REF_NAME":"main"}), patch("compatibility_report.gh") as gh:
            gh.side_effect = [json.dumps([issue]), "", json.dumps({"content":encoded})]
            publish([failed], ["1.22.7"], table, "https://example.com/run")
            self.assertIn("PATCH", gh.call_args_list[1].args)
            self.assertEqual(3, gh.call_count)

    def test_update_endpoint_must_match_download_listings(self):
        stable, unstable = feed("stable", "1.22.7"), feed("unstable", "1.23.0-pre.1")
        with patch("plan_game_versions.read_update_version", side_effect=["1.22.7", "1.23.0-pre.1"]):
            verify_update_versions(stable, unstable)
        with patch("plan_game_versions.read_update_version", return_value="1.22.8"):
            with self.assertRaisesRegex(ValueError, "missing from the CDN"):
                verify_update_versions(stable, unstable)

    def test_details_discovers_new_stables_and_unstable_predecessor(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            stable, unstable = root/"stable.json", root/"unstable.json"
            stable.write_text(json.dumps(feed("stable", "1.22.6", "1.22.7", "1.22.8", "1.22.9")))
            unstable.write_text(json.dumps(feed("unstable", "1.23.0-pre.1", "1.23.0-pre.2")))
            output = StringIO()
            with redirect_stdout(output):
                self.assertEqual(0, main(["--config", str(Path(__file__).resolve().parents[1]/"compatibility-supported-versions.json"),
                                         "--mode","compatibility","--details","--stable-feed",str(stable),"--unstable-feed",str(unstable)]))
            plan = json.loads(output.getvalue())
            self.assertIn("1.22.8", plan["versions"])
            self.assertEqual("1.23.0-pre.1", plan["previous"]["1.23.0-pre.2"])


if __name__ == "__main__":
    unittest.main()
