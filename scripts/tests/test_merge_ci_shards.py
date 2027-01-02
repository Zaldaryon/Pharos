from __future__ import annotations

import json
import sys
import tempfile
import unittest
from pathlib import Path
from subprocess import CompletedProcess
from unittest.mock import call, patch


REPO_ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(REPO_ROOT / "scripts"))

from merge_ci_shards import main, select_results  # noqa: E402


def matrix(count):
    return {"include": [{"shard": shard, "total": count} for shard in range(1, count + 1)]}


class MergeCiShardsTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name) / "downloaded results"
        self.root.mkdir()

    def artifact(self, platform, shard, attempt, balance=False, missing=False):
        directory = self.root / f"pharos-results-{platform}-{shard}-{attempt}"
        directory.mkdir()
        if not missing:
            (directory / f"run-{shard}.json").write_text(
                json.dumps({"attempt": attempt}), encoding="utf-8"
            )
            (directory / f"shard-{shard}.trx").write_text("<TestRun/>", encoding="utf-8")
        if balance:
            (directory / "run-balance.json").write_text(
                json.dumps({"attempt": attempt}), encoding="utf-8"
            )
            (directory / "balance.trx").write_text("<TestRun/>", encoding="utf-8")
        return directory

    def test_partial_rerun_selects_latest_numeric_attempt_and_keeps_other_shards(self):
        for platform in ("linux", "windows"):
            with self.subTest(platform=platform):
                old = self.artifact(platform, 1, 1, balance=True)
                self.artifact(platform, 1, 9, balance=True)
                latest = self.artifact(platform, 1, 10, balance=True)
                other = self.artifact(platform, 2, 1)
                manifests, reports = select_results(self.root, platform, matrix(2), True)
                self.assertEqual(
                    [latest / "run-1.json", other / "run-2.json", latest / "run-balance.json"],
                    manifests,
                )
                self.assertEqual(
                    [latest / "shard-1.trx", other / "shard-2.trx", latest / "balance.trx"],
                    reports,
                )
                self.assertNotIn(old / "run-1.json", manifests)

    def test_latest_attempt_must_not_borrow_balance_from_older_attempt(self):
        self.artifact("linux", 1, 1, balance=True)
        self.artifact("linux", 1, 2)
        with self.assertRaisesRegex(ValueError, "latest artifact.*run-balance.json"):
            select_results(self.root, "linux", matrix(1), True)

    def test_missing_latest_manifest_and_missing_shard_are_errors(self):
        self.artifact("linux", 1, 1)
        self.artifact("linux", 1, 2, missing=True)
        with self.assertRaisesRegex(ValueError, "latest artifact.*run-1.json"):
            select_results(self.root, "linux", matrix(1), False)
        self.artifact("windows", 1, 1, balance=True)
        with self.assertRaisesRegex(ValueError, "missing windows shard 2 artifact"):
            select_results(self.root, "windows", matrix(2), True)

    def test_missing_latest_trx_is_not_silently_omitted(self):
        self.artifact("linux", 1, 1)
        latest = self.artifact("linux", 1, 2)
        (latest / "shard-1.trx").unlink()
        with self.assertRaisesRegex(ValueError, "latest artifact.*shard-1.trx"):
            select_results(self.root, "linux", matrix(1), False)

    def test_quick_lane_only_requires_one_shard_and_preserves_merge_exit_code(self):
        latest = self.artifact("linux", 1, 2)
        destination = self.root / "summary"
        with patch("merge_ci_shards.subprocess.run") as run:
            run.return_value.returncode = 2
            code = main([str(self.root), "linux", json.dumps(matrix(1)), "false", str(destination)])
        self.assertEqual(2, code)
        self.assertTrue(destination.is_dir())
        run.assert_called_once_with(
            ["pharos", "merge", str(latest / "run-1.json"),
             "-o", str(destination / "pharos-run-linux.json"),
             "--trx", str(destination / "pharos-linux.trx")],
            check=False,
        )

    def test_explicit_trx_merge_uses_exact_same_attempt_and_preserves_failure(self):
        self.artifact("windows", 1, 1, balance=True)
        latest = self.artifact("windows", 1, 2, balance=True)
        destination = self.root / "summary"
        trx = destination / "pharos-windows.trx"
        with patch("merge_ci_shards.subprocess.run") as run:
            run.side_effect = [CompletedProcess([], 0), CompletedProcess([], 2)]
            code = main([str(self.root), "windows", json.dumps(matrix(1)), "true", str(destination)])
        self.assertEqual(2, code)
        self.assertEqual([
            call(["pharos", "merge", str(latest / "run-1.json"), str(latest / "run-balance.json"),
                  "-o", str(destination / "pharos-run-windows.json"), "--trx", str(trx)], check=False),
            call(["pharos", "merge", str(latest / "shard-1.trx"), str(latest / "balance.trx"),
                  "-o", str(trx)], check=False),
        ], run.call_args_list)

    def test_workflow_keeps_artifact_directories_and_uses_selector_for_both_platforms(self):
        workflow = (REPO_ROOT / ".github/workflows/ci.yml").read_text(encoding="utf-8")
        summary = workflow.split("\n  summary:\n", 1)[1]
        self.assertNotIn("merge-multiple: true", summary)
        self.assertEqual(2, summary.count("merge-multiple: false"))
        for platform in ("linux", "windows"):
            self.assertIn(f"python3 scripts/merge_ci_shards.py artifacts/results-{platform} {platform}", summary)
        self.assertIn('SHARD_MATRIX: ${{ needs.plan.outputs.matrix }}', summary)
        self.assertIn('FULL: ${{ needs.plan.outputs.full }}', summary)


if __name__ == "__main__":
    unittest.main()
