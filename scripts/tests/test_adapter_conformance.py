from __future__ import annotations

import json
import sys
import tempfile
import unittest
from contextlib import redirect_stderr, redirect_stdout
from io import StringIO
from pathlib import Path


REPO_ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(REPO_ROOT / "scripts"))

from check_adapter_conformance import EXPECTED_SCENARIOS, main, scenario_key  # noqa: E402


TRX = """<?xml version="1.0" encoding="utf-8"?>
<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><Results>{results}</Results></TestRun>"""
RESULT = '<UnitTestResult testName="{name}" outcome="{outcome}"><Output><StdOut>{output}</StdOut></Output></UnitTestResult>'


def scenario(class_name: str, method: str, row: str | None, outcome: str, **extra: object) -> dict[str, object]:
    return {"class": class_name, "method": method, "row": row, "outcome": outcome, **extra}


REFERENCE = [
    scenario("ServerProbes", "Passes", None, "Passed"),
    scenario("ServerProbes", "PassesAgain", None, "Passed"),
    scenario("ServerProbes", "Fails", None, "Failed", phase="body", artifacts=True),
    scenario("ServerProbes", "SkipsInTheBody", None, "NotExecuted", note=False),
    scenario("ServerProbes", "SkipsAtTheGate", None, "NotExecuted", attempts=0, note=False),
    scenario("ServerProbes", "PassesOnTheSecondAttempt", None, "Passed", attempts=2, flaky=True, artifacts=True),
    scenario("ServerProbes", "RunsEachRow", "first", "Passed"),
    scenario("ServerProbes", "RunsEachRow", "second", "Passed"),
    scenario("TimeoutProbes", "TimesOut", None, "Failed", phase="timeout", artifacts=True),
    scenario("MatrixProbes", "RunsEachServerConfig", "4", "Passed"),
    scenario("MatrixProbes", "RunsEachServerConfig", "8", "Passed"),
    scenario("InheritedProbes", "RunsFromTheBaseClass", None, "Passed"),
]


def write_run(directory: Path, style: str, scenarios: list[dict[str, object]]) -> Path:
    """Writes a pharos run results directory, naming the tests the way the framework does."""
    directory.mkdir(parents=True)
    tests, results = [], []
    for item in scenarios:
        class_name, method, row = item["class"], item["method"], item["row"]
        fqn = f"Conformance.{class_name}.{method}"
        if style == "xunit":
            display = fqn + (f'(row: "{row}")' if row else "")
        elif style == "nunit":
            display = method + (f'("{row}")' if row else "")
            fqn += f'("{row}")' if row else ""
        elif style == "mstest":
            display = method + (f' ("{row}")' if row else "")
        else:
            display = method + (f"({row})" if row else "")
        attempts = int(item.get("attempts", 1))
        artifact = ["/artifacts"] if item.get("artifacts") else []
        tests.append({
            "fullyQualifiedName": fqn,
            "displayName": display,
            "finalOutcome": item["outcome"],
            "flaky": item.get("flaky", False),
            "failurePhase": item.get("phase"),
            "attempts": [{"number": n + 1, "artifactDirectories": artifact} for n in range(attempts)],
        })
        output = "isolation: rolled back" if item.get("note", True) else ""
        results.append(RESULT.format(name=display.replace('"', "&quot;"), outcome=item["outcome"], output=output))
    trx = directory / "pharos.trx"
    trx.write_text(TRX.format(results="".join(results)), encoding="utf-8")
    (directory / "pharos-run.json").write_text(json.dumps({"trx": str(trx), "tests": tests}), encoding="utf-8")
    return directory


class AdapterConformanceTests(unittest.TestCase):
    def run_check(self, *runs: tuple[str, Path]) -> tuple[int, str]:
        errors, output = StringIO(), StringIO()
        with redirect_stderr(errors), redirect_stdout(output):
            code = main([f"{name}={path}" for name, path in runs])
        return code, errors.getvalue()

    def test_every_framework_names_a_row_the_same_way(self) -> None:
        self.assertEqual("Probes.Rows[first]", scenario_key("Ns.Probes.Rows", 'Ns.Probes.Rows(row: "first")'))
        self.assertEqual("Probes.Rows[first]", scenario_key('Ns.Probes.Rows("first")', 'Rows("first")'))
        self.assertEqual("Probes.Rows[first]", scenario_key("Ns.Probes.Rows", 'Rows ("first")'))
        self.assertEqual("Probes.Rows[first,2]", scenario_key("Ns.Probes.Rows", "Rows(first, 2)"))
        self.assertEqual("Probes.Plain", scenario_key("Ns.Probes.Plain", "Plain"))

    def test_the_same_reports_under_every_naming_style_pass(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            runs = [(style, write_run(root / style, style, REFERENCE)) for style in ("xunit", "nunit", "mstest", "tunit")]
            code, errors = self.run_check(*runs)
        self.assertEqual(0, code, errors)

    def test_a_retry_that_did_not_happen_is_reported(self) -> None:
        changed = [dict(item) for item in REFERENCE]
        changed[5].update(attempts=1, flaky=False, outcome="Failed", phase="body")
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            code, errors = self.run_check(("xunit", write_run(root / "x", "xunit", REFERENCE)),
                                          ("nunit", write_run(root / "n", "nunit", changed)))
        self.assertEqual(1, code)
        self.assertIn("nunit: ServerProbes.PassesOnTheSecondAttempt outcome is 'Failed'", errors)
        self.assertIn("attempts is 1", errors)

    def test_a_timeout_reported_as_a_body_failure_is_reported(self) -> None:
        changed = [dict(item) for item in REFERENCE]
        changed[8].update(phase="body")  # TimeoutProbes.TimesOut
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            code, errors = self.run_check(("xunit", write_run(root / "x", "xunit", REFERENCE)),
                                          ("tunit", write_run(root / "t", "tunit", changed)))
        self.assertEqual(1, code)
        self.assertIn("TimeoutProbes.TimesOut failure_phase is 'body'", errors)

    def test_missing_artifacts_and_isolation_notes_are_reported(self) -> None:
        changed = [dict(item) for item in REFERENCE]
        changed[2].update(artifacts=False)
        changed[0].update(note=False)
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            code, errors = self.run_check(("xunit", write_run(root / "x", "xunit", REFERENCE)),
                                          ("mstest", write_run(root / "m", "mstest", changed)))
        self.assertEqual(1, code)
        self.assertIn("ServerProbes.Fails artifacts is False", errors)
        self.assertIn("ServerProbes.Passes isolation_note is False", errors)

    def test_a_skipped_test_needs_no_isolation_note(self) -> None:
        changed = [dict(item) for item in REFERENCE]
        changed[3].update(note=True)
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            code, errors = self.run_check(("xunit", write_run(root / "x", "xunit", REFERENCE)),
                                          ("nunit", write_run(root / "n", "nunit", changed)))
        self.assertEqual(0, code, errors)

    def test_a_scenario_that_did_not_run_is_reported(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            code, errors = self.run_check(("xunit", write_run(root / "x", "xunit", REFERENCE)),
                                          ("nunit", write_run(root / "n", "nunit", REFERENCE[:8])))
        self.assertEqual(1, code)
        self.assertIn("nunit: TimeoutProbes.TimesOut did not run", errors)
        self.assertIn("nunit: InheritedProbes.RunsFromTheBaseClass did not run", errors)

    def test_the_reference_must_run_every_probe(self) -> None:
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            code, errors = self.run_check(("xunit", write_run(root / "x", "xunit", REFERENCE[1:])))
        self.assertEqual(1, code)
        self.assertIn("xunit: ServerProbes.Passes did not run", errors)

    def test_the_probe_list_matches_the_shared_scenarios(self) -> None:
        source = (REPO_ROOT / "tests/Conformance/ConformanceScenarios.cs").read_text(encoding="utf-8")
        for key in EXPECTED_SCENARIOS:
            method = key.split(".")[1].split("[")[0]
            self.assertIn(f"public void {method}(", source)


if __name__ == "__main__":
    unittest.main()
