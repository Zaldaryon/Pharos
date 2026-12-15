from __future__ import annotations

import re
import shlex
import sys
import unittest
from pathlib import Path


REPO_ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(REPO_ROOT / "scripts"))

from check_performance_calibration import calibration_errors, calibration_run_errors  # noqa: E402


class PerformanceCalibrationTests(unittest.TestCase):
    def setUp(self) -> None:
        self.baseline = {
            "guarantees": {
                "testbed": "ubuntu-latest/llvmpipe",
                "gameVersion": "1.22.7",
                "sampleCount": 20,
                "warmupSamples": 2,
                "calibration": {
                    "status": "verified",
                    "sourcePharosVersion": "0.9.0",
                    "sourceCommit": "a" * 40,
                    "workflowRunUrl": "https://github.com/Zaldaryon/Pharos/actions/runs/1234",
                    "runAttempt": 1,
                    "measuredAtUtc": "2026-12-01T12:00:00Z",
                },
                "limits": {
                    "server.boot.superflat.noMods": {"p95Seconds": 1.2},
                    "client.engine.join": {"p95Seconds": 3.0},
                    "rollback.3x3": {"p95Seconds": 0.2},
                    "process.workingSetMb": {"max": 1500.0},
                    "process.workingSetGrowthAfter200RollbacksMb": {"max": 40.0},
                },
            }
        }
        self.report = {
            "schemaVersion": 1,
            "startedAtUtc": "2026-12-01T12:00:00Z",
            "sourceCommit": "a" * 40,
            "pharosVersion": "0.9.0",
            "gameVersion": "1.22.7",
            "runnerImage": "ubuntu24",
            "architecture": "X64",
            "renderer": {"renderer": "llvmpipe (LLVM 20.0.0)"},
            "sampleCount": 20,
            "warmupSamples": 2,
            "rollbacksInMemoryWindow": 200,
            "budgetEnforcement": "calibration-pending",
            "metrics": [],
        }
        self.workflow_run = {
            "id": 1234,
            "head_sha": "a" * 40,
            "head_branch": "main",
            "event": "workflow_dispatch",
            "run_attempt": 1,
            "status": "completed",
            "conclusion": "success",
            "path": ".github/workflows/ci.yml",
        }
        for name, unit, limit_kind, limit, samples in (
            ("server.boot.superflat.noMods", "seconds", "p95", 1.2, [1.0] * 20),
            ("client.engine.join", "seconds", "p95", 3.0, [2.0] * 20),
            ("rollback.3x3", "seconds", "p95", 0.2, [0.1] * 20),
            ("process.workingSetMb", "MiB", "max", 1500.0, [1000.0] * 20),
            ("process.workingSetGrowthAfter200RollbacksMb", "MiB", "max", 40.0, [10.0]),
        ):
            self.report["metrics"].append(
                {
                    "name": name,
                    "unit": unit,
                    "limitKind": limit_kind,
                    "value": samples[-1],
                    "p50": samples[-1],
                    "p95": samples[-1],
                    "maximum": samples[-1],
                    "limit": limit,
                    "samples": samples,
                    "enforced": False,
                    "passed": None,
                }
            )

    def test_pre_1x_release_does_not_require_future_lts_calibration(self) -> None:
        baseline = {"guarantees": {"calibration": {"status": "pending"}}}

        self.assertEqual([], calibration_errors("0.9.0", baseline))

    def test_regular_ci_excludes_the_parameterized_sample_test(self) -> None:
        workflow = (REPO_ROOT / ".github/workflows/ci.yml").read_text(encoding="utf-8")

        self.assertIn("Category!=PerformanceGateSample", workflow)

    def test_local_quick_lane_filters_match_ci(self) -> None:
        workflow = (REPO_ROOT / ".github/workflows/ci.yml").read_text(encoding="utf-8")
        contributing = (REPO_ROOT / "CONTRIBUTING.md").read_text(encoding="utf-8")
        headless_script = (REPO_ROOT / "scripts/run-headless-linux.sh").read_text(encoding="utf-8")
        headless_commands = [shlex.split(line.strip()) for line in headless_script.splitlines()]
        isolation = re.search(r'^\s*isolation_filter=([\'"])([^\'"]+)\1\s*$', workflow, re.MULTILINE)

        self.assertIsNotNone(isolation, "Update the parity check if CI moves the shared isolation filter.")
        isolation_filter = set(isolation.group(2).split("&"))
        self.assertEqual(
            {
                "FullyQualifiedName!~TheSmokeCommand_FailsWhenAModCatchesBlockedNetworkAccess",
                "Category!=PerformanceGate",
                "Category!=PerformanceGateSample",
            },
            isolation_filter,
        )
        expected_filter = {
            "Category!=Live",
            "Category!=Benchmark",
            "Category!=Soak",
            *isolation_filter,
        }
        quick_lane_commands = [
            line.strip()
            for line in contributing.splitlines()
            if "--filter" in line and "Category!=Live&Category!=Benchmark&Category!=Soak" in line
        ]

        self.assertEqual(
            4,
            len(quick_lane_commands),
            "Update the parity check when adding or removing a documented quick-lane command.",
        )
        for command in quick_lane_commands:
            match = re.search(r"--filter\s+['\"]([^'\"]+)['\"]", command)
            self.assertIsNotNone(match, command)
            self.assertEqual(expected_filter, set(match.group(1).split("&")), command)

        self.assertIn(
            ["xvfb-run", "-a", "-s", "-screen 0 1280x720x24", "dotnet", "test", "$REPO_DIR/Pharos.sln", "$@"],
            headless_commands,
            "The Xvfb branch of run-headless-linux.sh must forward arguments to dotnet test.",
        )
        self.assertIn(
            ["dotnet", "test", "$REPO_DIR/Pharos.sln", "$@"],
            headless_commands,
            "The direct branch of run-headless-linux.sh must forward arguments to dotnet test.",
        )

    def test_1x_release_requires_measured_09_evidence(self) -> None:
        self.baseline["guarantees"]["calibration"]["status"] = "pending"

        errors = calibration_errors("1.0.0", self.baseline, self.report)

        self.assertIn("performance calibration status must be 'verified'", errors)

    def test_complete_calibration_metadata_and_samples_pass(self) -> None:
        self.assertEqual([], calibration_errors("1.0.0", self.baseline, self.report))

    def test_successful_main_ci_run_passes_calibration_provenance(self) -> None:
        self.assertEqual([], calibration_run_errors(self.baseline, self.workflow_run))

    def test_release_workflow_validates_the_cited_run_before_download(self) -> None:
        workflow = (REPO_ROOT / ".github/workflows/release.yml").read_text(encoding="utf-8")

        self.assertIn("run pharos-baselines.json \"$run_path\"", workflow)

    def test_feature_branch_run_cannot_calibrate_release_limits(self) -> None:
        self.workflow_run["head_branch"] = "perf-calibration"

        errors = calibration_run_errors(self.baseline, self.workflow_run)

        self.assertIn("performance calibration CI run must come from the main branch", errors)

    def test_pull_request_run_cannot_calibrate_release_limits(self) -> None:
        self.workflow_run["event"] = "pull_request"

        errors = calibration_run_errors(self.baseline, self.workflow_run)

        self.assertIn("performance calibration CI run must be a push, manual, or scheduled main run", errors)

    def test_wrong_run_sha_cannot_calibrate_release_limits(self) -> None:
        self.workflow_run["head_sha"] = "b" * 40

        errors = calibration_run_errors(self.baseline, self.workflow_run)

        self.assertIn("cited CI run head does not match the calibrated source commit", errors)

    def test_1x_release_rejects_incomplete_provenance(self) -> None:
        calibration = self.baseline["guarantees"]["calibration"]
        calibration["sourcePharosVersion"] = "0.8.0"
        calibration["sourceCommit"] = "not-a-commit"
        calibration["workflowRunUrl"] = "https://example.com/run"
        calibration["measuredAtUtc"] = "yesterday"
        self.baseline["guarantees"]["testbed"] = "local"

        errors = calibration_errors("1.0.0", self.baseline, self.report)

        self.assertTrue(any("0.9.x" in error for error in errors))
        self.assertTrue(any("commit SHA" in error for error in errors))
        self.assertTrue(any("Actions run" in error for error in errors))
        self.assertTrue(any("UTC measurement time" in error for error in errors))
        self.assertTrue(any("testbed" in error for error in errors))

    def test_assembly_version_with_four_components_is_valid(self) -> None:
        self.baseline["guarantees"]["calibration"]["sourcePharosVersion"] = "0.9.2.0"
        self.report["pharosVersion"] = "0.9.2.0"

        self.assertEqual([], calibration_errors("1.0.0", self.baseline, self.report))

    def test_1x_release_rejects_caps_below_the_cited_measurement(self) -> None:
        self.baseline["guarantees"]["limits"]["rollback.3x3"]["p95Seconds"] = 0.05

        errors = calibration_errors("1.0.0", self.baseline, self.report)

        self.assertIn("configured rollback.3x3 limit is below its measured value", errors)

    def test_1x_release_rejects_an_unrelated_report(self) -> None:
        self.report["sourceCommit"] = "b" * 40

        errors = calibration_errors("1.0.0", self.baseline, self.report)

        self.assertIn("performance artifact sourceCommit does not match the calibration metadata", errors)

    def test_1x_release_rejects_tampered_metric_summary(self) -> None:
        self.report["metrics"][0]["p95"] = 0.5

        errors = calibration_errors("1.0.0", self.baseline, self.report)

        self.assertIn("performance artifact metric server.boot.superflat.noMods has an invalid p95 summary", errors)


if __name__ == "__main__":
    unittest.main()
