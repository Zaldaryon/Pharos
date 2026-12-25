from __future__ import annotations

import json
import sys
import tempfile
import unittest
from contextlib import redirect_stderr, redirect_stdout
from io import StringIO
from pathlib import Path
from unittest.mock import patch


REPO_ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(REPO_ROOT / "scripts"))

from plan_game_versions import discovered_versions, feed_versions, main, plan_versions, version_key  # noqa: E402


CONFIG = {
    "contractBaselineVersion": "1.22.7",
    "requiredVersions": ["1.22.7"],
    "diagnosticVersions": ["1.22.0"],
}


def feed(channel: str, *versions: str) -> dict:
    return {
        version: {"linux": {"urls": {
            "cdn": f"https://cdn.vintagestory.at/gamefiles/{channel}/vs_client_linux-x64_{version}.tar.gz",
        }}}
        for version in versions
    }


class GameVersionPlanTests(unittest.TestCase):
    def test_discovery_sorts_numeric_versions_and_prereleases(self) -> None:
        stable = feed("stable", "1.22.9", "1.22.10", "1.9.100")
        unstable = feed("unstable", "1.23.0-rc.2", "1.23.0-rc.10", "1.23.0-pre.12")
        self.assertEqual(("1.22.10", "1.23.0-rc.10"), discovered_versions(stable, unstable))

    def test_discovery_ignores_released_prereleases(self) -> None:
        self.assertEqual(("1.22.7", None), discovered_versions(
            feed("stable", "1.22.7"), feed("unstable", "1.22.7-rc.2", "1.22.6-pre.4")))

    def test_discovery_accepts_empty_unstable_channel(self) -> None:
        self.assertEqual(("1.22.7", None), discovered_versions(feed("stable", "1.22.7"), {}))

    def test_discovery_rejects_unrecognized_nonempty_feed(self) -> None:
        with self.assertRaisesRegex(ValueError, "no recognized"):
            discovered_versions(feed("stable", "1.22.7"), {"error": "temporary failure"})

    def test_discovery_ignores_untrusted_hosts_and_server_downloads(self) -> None:
        values = feed("stable", "1.22.7")
        values["fake"] = {"url": "https://example.invalid/gamefiles/stable/vs_client_linux-x64_99.0.0.tar.gz"}
        values["server"] = {"url": "https://cdn.vintagestory.at/gamefiles/stable/vs_server_linux-x64_99.0.0.tar.gz"}
        self.assertEqual({"1.22.7"}, feed_versions(values, "stable"))

    def test_automatic_compatibility_preserves_required_and_diagnostic_versions(self) -> None:
        self.assertEqual(["1.22.0", "1.22.7", "1.22.8", "1.23.0-pre.1"],
                         plan_versions(CONFIG, "auto", "compatibility", ("1.22.8", "1.23.0-pre.1")))
        self.assertEqual(["1.22.7"], CONFIG["requiredVersions"])

    def test_automatic_mod_matrix_does_not_promote_unverified_stable(self) -> None:
        self.assertEqual(["1.22.7", "1.23.0-pre.1"],
                         plan_versions(CONFIG, "auto", "mod", ("1.22.8", "1.23.0-pre.1")))

    def test_automatic_matrix_deduplicates_baseline_and_latest(self) -> None:
        self.assertEqual(["1.22.0", "1.22.7"],
                         plan_versions(CONFIG, "auto", "compatibility", ("1.22.7", None)))

    def test_explicit_compatibility_selection_requires_baseline_and_supported_versions(self) -> None:
        config = {**CONFIG, "contractBaselineVersion": "1.22.6"}
        for selection in ('["1.22.7"]', '["1.22.6"]'):
            with self.subTest(selection=selection), self.assertRaisesRegex(ValueError, "omits required"):
                plan_versions(config, selection, "compatibility")

    def test_explicit_mod_selection_does_not_require_supported_versions(self) -> None:
        self.assertEqual(["1.22.8-rc.1"], plan_versions(CONFIG, '["1.22.8-rc.1"]', "mod"))

    def test_rejects_invalid_explicit_input(self) -> None:
        for selection in ('[]', '"1.22.7"', '["1.22.7","1.22.7"]', '["1.22.7;touch x"]', '[42]', '["1.22.7\\n"]'):
            with self.subTest(selection=selection), self.assertRaises(ValueError):
                plan_versions(CONFIG, selection, "mod")

    def test_final_release_sorts_after_same_version_prerelease(self) -> None:
        self.assertLess(version_key("1.22.8-rc.99"), version_key("1.22.8"))

    def test_cli_explicit_matrix_does_not_contact_network(self) -> None:
        output = StringIO()
        config = REPO_ROOT / "scripts/compatibility-supported-versions.json"
        with patch("plan_game_versions.urlopen", side_effect=AssertionError("unexpected fetch")), redirect_stdout(output):
            self.assertEqual(0, main(["--config", str(config), "--mode", "mod", "--selection", '["1.22.7"]']))
        self.assertEqual(["1.22.7"], json.loads(output.getvalue()))

    def test_cli_reads_offline_feeds(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            stable = Path(directory) / "stable.json"
            unstable = Path(directory) / "unstable.json"
            stable.write_text(json.dumps(feed("stable", "1.22.8")))
            unstable.write_text(json.dumps(feed("unstable", "1.23.0-pre.1")))
            output = StringIO()
            with redirect_stdout(output):
                self.assertEqual(0, main(["--config", str(REPO_ROOT / "scripts/compatibility-supported-versions.json"),
                                          "--mode", "compatibility", "--stable-feed", str(stable),
                                          "--unstable-feed", str(unstable)]))
            self.assertEqual(["1.22.0", "1.22.7", "1.22.8", "1.23.0-pre.1"], json.loads(output.getvalue()))

    def test_cli_failed_discovery_reports_error_not_a_partial_matrix(self) -> None:
        with patch("plan_game_versions.urlopen", side_effect=OSError("offline")), redirect_stderr(StringIO()) as error:
            self.assertEqual(1, main(["--config", str(REPO_ROOT / "scripts/compatibility-supported-versions.json"),
                                      "--mode", "compatibility"]))
        self.assertIn("offline", error.getvalue())


if __name__ == "__main__":
    unittest.main()
