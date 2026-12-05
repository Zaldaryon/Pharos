from __future__ import annotations

import json
import sys
import tempfile
import unittest
from contextlib import redirect_stderr
from io import StringIO
from pathlib import Path


REPO_ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(REPO_ROOT / "scripts"))

from check_compatibility_results import main, read_results, validate_coverage  # noqa: E402


class CompatibilityResultsTests(unittest.TestCase):
    def test_workflow_checks_each_version_against_the_pinned_contract_baseline(self) -> None:
        configuration = json.loads((REPO_ROOT / "scripts/compatibility-supported-versions.json").read_text(encoding="utf-8"))
        workflow = (REPO_ROOT / ".github/workflows/compat.yml").read_text(encoding="utf-8")

        self.assertEqual("1.22.7", configuration["contractBaselineVersion"])
        self.assertIn("contract_baseline_version", workflow)
        self.assertIn("contract-cli/Zaldaryon.Pharos.Cli.dll", workflow)
        self.assertIn("--contracts-reference", workflow)
        self.assertIn("contract-reference", workflow)
        self.assertIn("contract_reference_version", workflow)
        doctor = (REPO_ROOT / "src/Zaldaryon.Pharos/Cli/DoctorCommand.cs").read_text(encoding="utf-8")
        self.assertIn("--contracts-reference", doctor)

    def test_windows_gpu_support_matches_tested_software_rendering(self) -> None:
        compatibility = (REPO_ROOT / "docs/compatibility.md").read_text(encoding="utf-8")

        self.assertIn("Windows support covers the Mesa software OpenGL setup used by CI.", compatibility)
        self.assertIn("NVIDIA and AMD vendor drivers are not covered", compatibility)
        self.assertNotIn("Any GPU driver that supports OpenGL 4.3+ works.", compatibility)

    def test_failed_build_blocks_supported_version_gate(self) -> None:
        results = [
            {"version": "1.22.7", "status": "pass", "contracts_status": "pass", "required_unverified_count": 0},
            {"version": "1.22.0", "status": "build failed", "contracts_status": "not run", "required_unverified_count": 0},
        ]

        failures, _ = validate_coverage(results, ["1.22.0", "1.22.7"], ["1.22.7"])
        self.assertEqual([], failures)

    def test_failed_required_version_blocks_gate(self) -> None:
        results = [
            {"version": "1.22.7", "status": "build failed", "contracts_status": "not run", "required_unverified_count": 0},
            {"version": "1.22.0", "status": "pass", "contracts_status": "pass", "required_unverified_count": 0},
        ]

        failures, _ = validate_coverage(results, ["1.22.0", "1.22.7"], ["1.22.7"])
        self.assertEqual(["1.22.7"], [result["version"] for result in failures])

    def test_all_passing_versions_leave_gate_open(self) -> None:
        results = [
            {"version": "1.22.7", "status": "pass", "contracts_status": "pass", "required_unverified_count": 0},
            {"version": "1.22.0", "status": "pass", "contracts_status": "pass", "required_unverified_count": 0},
        ]

        failures, _ = validate_coverage(results, ["1.22.0", "1.22.7"], ["1.22.7"])
        self.assertEqual([], failures)

    def test_failed_contract_check_blocks_supported_version_gate(self) -> None:
        results = [
            {"version": "1.22.7", "status": "pass", "contracts_status": "fail", "required_unverified_count": 0},
            {"version": "1.22.0", "status": "pass", "contracts_status": "pass", "required_unverified_count": 0},
        ]

        failures, _ = validate_coverage(results, ["1.22.0", "1.22.7"], ["1.22.7"])

        self.assertEqual(["1.22.7"], [result["version"] for result in failures])

    def test_required_unverified_contract_blocks_supported_version_gate(self) -> None:
        results = [
            {"version": "1.22.7", "status": "pass", "contracts_status": "pass", "required_unverified_count": 1},
            {"version": "1.22.0", "status": "pass", "contracts_status": "pass", "required_unverified_count": 0},
        ]

        failures, _ = validate_coverage(results, ["1.22.0", "1.22.7"], ["1.22.7"])

        self.assertEqual(["1.22.7"], [result["version"] for result in failures])

    def test_missing_requested_result_fails_coverage(self) -> None:
        results = [{"version": "1.22.7", "status": "pass", "contracts_status": "pass", "required_unverified_count": 0}]

        with self.assertRaisesRegex(ValueError, "missing result.*1.22.0"):
            validate_coverage(results, ["1.22.0", "1.22.7"], ["1.22.7"])

    def test_missing_required_version_from_request_fails_coverage(self) -> None:
        results = [{"version": "1.22.0", "status": "pass", "contracts_status": "pass", "required_unverified_count": 0}]

        with self.assertRaisesRegex(ValueError, "required supported version.*1.22.7"):
            validate_coverage(results, ["1.22.0"], ["1.22.7"])

    def test_duplicate_result_fails_coverage(self) -> None:
        results = [
            {"version": "1.22.7", "status": "pass", "contracts_status": "pass", "required_unverified_count": 0},
            {"version": "1.22.7", "status": "pass", "contracts_status": "pass", "required_unverified_count": 0},
        ]

        with self.assertRaisesRegex(ValueError, "duplicate result"):
            validate_coverage(results, ["1.22.7"], ["1.22.7"])

    def test_reads_workflow_result_artifact(self) -> None:
        with tempfile.TemporaryDirectory() as temp_dir:
            result_path = Path(temp_dir) / "result-1.22.7.json"
            result_path.write_text(
                json.dumps({"version": "1.22.7", "status": "pass", "contracts_status": "pass", "required_unverified_count": 0}),
                encoding="utf-8",
            )

            self.assertEqual(
                [{"version": "1.22.7", "status": "pass", "contracts_status": "pass", "required_unverified_count": 0}],
                read_results([str(result_path)]),
            )

    def test_failed_result_exits_nonzero(self) -> None:
        with tempfile.TemporaryDirectory() as temp_dir:
            result_path = Path(temp_dir) / "result-1.22.0.json"
            result_path.write_text(
                json.dumps({"version": "1.22.0", "status": "build failed", "contracts_status": "not run", "required_unverified_count": 0}),
                encoding="utf-8",
            )
            error = StringIO()
            expected_path = Path(temp_dir) / "expected.json"
            required_path = Path(temp_dir) / "required.json"
            expected_path.write_text('["1.22.0"]', encoding="utf-8")
            required_path.write_text('["1.22.0"]', encoding="utf-8")
            with redirect_stderr(error):
                exit_code = main([str(expected_path), str(required_path), temp_dir])

        self.assertEqual(1, exit_code)
        self.assertIn("Supported Vintage Story 1.22.0 did not pass", error.getvalue())


if __name__ == "__main__":
    unittest.main()
