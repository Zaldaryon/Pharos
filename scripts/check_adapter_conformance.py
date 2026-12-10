#!/usr/bin/env python3
"""Check that every test framework adapter reports the conformance scenarios the same way.

Each argument names a framework and the results directory `pharos run` wrote for its conformance
project: `xunit=out/xunit nunit=out/nunit`. The first is the reference. For every scenario the
check compares the final outcome, the attempt count, whether the run was flaky, the phase a
failure was classified in (a timeout is its own phase), whether failure artifacts were saved,
and whether the isolation report reached the test output.
"""

from __future__ import annotations

import argparse
import json
import re
import sys
import xml.etree.ElementTree as ET
from dataclasses import dataclass
from pathlib import Path


TRX_NAMESPACE = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}

# Differences that are known and accepted, by (framework, scenario, field), with the reason.
ALLOWED: dict[tuple[str, str, str], str] = {}

EXPECTED_SCENARIOS = {
    "ServerProbes.Passes",
    "ServerProbes.PassesAgain",
    "ServerProbes.Fails",
    "ServerProbes.SkipsInTheBody",
    "ServerProbes.SkipsAtTheGate",
    "ServerProbes.PassesOnTheSecondAttempt",
    "ServerProbes.RunsEachRow[first]",
    "ServerProbes.RunsEachRow[second]",
    "TimeoutProbes.TimesOut",
    "MatrixProbes.RunsEachServerConfig[4]",
    "MatrixProbes.RunsEachServerConfig[8]",
    "InheritedProbes.RunsFromTheBaseClass",
}


@dataclass(frozen=True)
class Scenario:
    outcome: str
    attempts: int
    flaky: bool
    failure_phase: str | None
    artifacts: bool
    isolation_note: bool


def scenario_key(fully_qualified_name: str, display_name: str) -> str:
    """Names a scenario the same way under every framework: Class.Method, then the row values."""
    method_path = fully_qualified_name.split("(", 1)[0].strip()
    parts = method_path.split(".")
    key = ".".join(parts[-2:])
    row = re.search(r"\((.*)\)\s*$", display_name)
    if row and row.group(1).strip():
        values = []
        for value in row.group(1).split(","):
            value = value.strip()
            # xUnit names the parameter: row: "first".
            value = re.sub(r"^[A-Za-z_][A-Za-z0-9_]*\s*:\s*", "", value)
            values.append(value.strip().strip('"'))
        key += "[" + ",".join(values) + "]"
    return key


def read_isolation_notes(trx_path: Path) -> dict[str, bool]:
    """Whether each result's output carries the isolation report, by TRX test name."""
    notes: dict[str, bool] = {}
    root = ET.parse(trx_path).getroot()
    for result in root.iterfind(".//t:UnitTestResult", TRX_NAMESPACE):
        output = result.find("t:Output/t:StdOut", TRX_NAMESPACE)
        text = output.text if output is not None and output.text else ""
        notes[result.get("testName", "")] = "isolation:" in text
    return notes


def read_results(results_directory: Path) -> dict[str, Scenario]:
    manifest = json.loads((results_directory / "pharos-run.json").read_text(encoding="utf-8"))
    notes = read_isolation_notes(Path(manifest["trx"]))
    scenarios: dict[str, Scenario] = {}
    for test in manifest["tests"]:
        attempts = test.get("attempts") or []
        key = scenario_key(test["fullyQualifiedName"], test["displayName"])
        if key in scenarios:
            raise ValueError(f"{results_directory}: two results for {key}")
        scenarios[key] = Scenario(
            outcome=test["finalOutcome"],
            attempts=len(attempts),
            flaky=bool(test.get("flaky")),
            failure_phase=test.get("failurePhase"),
            artifacts=any(attempt.get("artifactDirectories") for attempt in attempts),
            isolation_note=notes.get(test["displayName"], False),
        )
    return scenarios


def compare(reference_name: str, reference: dict[str, Scenario], name: str, other: dict[str, Scenario]) -> list[str]:
    problems: list[str] = []
    for key in sorted(EXPECTED_SCENARIOS - reference.keys()):
        problems.append(f"{reference_name}: {key} did not run")
    for key in sorted(reference.keys() - other.keys()):
        problems.append(f"{name}: {key} did not run")
    for key in sorted(other.keys() - reference.keys()):
        problems.append(f"{name}: {key} has no {reference_name} counterpart")
    for key in sorted(reference.keys() & other.keys()):
        expected, actual = reference[key], other[key]
        fields = ["outcome", "attempts", "flaky", "failure_phase", "artifacts"]
        # A test that did not run has no isolation to report; xUnit leaves it out of skipped output.
        if expected.outcome in ("Passed", "Failed"):
            fields.append("isolation_note")
        for field in fields:
            want, got = getattr(expected, field), getattr(actual, field)
            if want != got and (name, key, field) not in ALLOWED:
                problems.append(f"{name}: {key} {field} is {got!r}, {reference_name} reports {want!r}")
    return problems


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("results", nargs="+", metavar="framework=directory")
    args = parser.parse_args(argv)
    runs: list[tuple[str, dict[str, Scenario]]] = []
    for argument in args.results:
        name, separator, directory = argument.partition("=")
        if not separator:
            parser.error(f"expected framework=directory, got {argument}")
        runs.append((name, read_results(Path(directory))))

    reference_name, reference = runs[0]
    problems: list[str] = []
    for name, scenarios in runs[1:]:
        problems.extend(compare(reference_name, reference, name, scenarios))
    if len(runs) == 1:
        problems.extend(compare(reference_name, reference, reference_name, reference))

    for problem in problems:
        print(problem, file=sys.stderr)
    if problems:
        return 1
    print(f"{len(runs)} frameworks report the same {len(reference)} scenarios.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
