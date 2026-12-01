from __future__ import annotations

import json
import math
import re
import sys
from datetime import datetime, timedelta
from pathlib import Path
from typing import Any


_PHAROS_09 = re.compile(r"^0\.9\.\d+(?:\.\d+)?(?:[-+][0-9A-Za-z.-]+)?$")
_SHA = re.compile(r"^[0-9a-f]{40}$")
_RUN_URL = re.compile(r"^https://github\.com/Zaldaryon/Pharos/actions/runs/(?P<id>\d+)$")
_TIMING_METRICS = {
    "server.boot.superflat.noMods": ("seconds", "p95", "p95Seconds"),
    "client.engine.join": ("seconds", "p95", "p95Seconds"),
    "rollback.3x3": ("seconds", "p95", "p95Seconds"),
    "process.workingSetMb": ("MiB", "max", "max"),
    "process.workingSetGrowthAfter200RollbacksMb": ("MiB", "max", "max"),
}


def calibration_errors(
    release_version: str, baseline: dict[str, Any], report: dict[str, Any] | None = None
) -> list[str]:
    try:
        major = int(release_version.split(".", maxsplit=1)[0])
    except (AttributeError, ValueError):
        return [f"invalid release version: {release_version!r}"]

    if major < 1:
        return []

    guarantees = baseline.get("guarantees")
    if not isinstance(guarantees, dict):
        return ["pharos-baselines.json has no guarantees object"]
    calibration = guarantees.get("calibration")
    if not isinstance(calibration, dict):
        return ["performance calibration evidence is missing"]

    errors: list[str] = []
    if calibration.get("status") != "verified":
        errors.append("performance calibration status must be 'verified'")

    source_version = calibration.get("sourcePharosVersion")
    if not isinstance(source_version, str) or not _PHAROS_09.fullmatch(source_version):
        errors.append("performance limits must cite a measured Pharos 0.9.x version")

    source_commit = calibration.get("sourceCommit")
    if not isinstance(source_commit, str) or not _SHA.fullmatch(source_commit):
        errors.append("performance calibration must cite the 0.9 source commit SHA")

    run_url = calibration.get("workflowRunUrl")
    run_match = _RUN_URL.fullmatch(run_url) if isinstance(run_url, str) else None
    if run_match is None:
        errors.append("performance calibration must cite its GitHub Actions run")

    attempt = calibration.get("runAttempt")
    if not isinstance(attempt, int) or attempt < 1:
        errors.append("performance calibration must cite its workflow run attempt")

    measured_at = calibration.get("measuredAtUtc")
    try:
        parsed = datetime.fromisoformat(measured_at.replace("Z", "+00:00")) if isinstance(measured_at, str) else None
    except ValueError:
        parsed = None
    if parsed is None or parsed.utcoffset() != timedelta(0):
        errors.append("performance calibration must include an ISO 8601 UTC measurement time")

    if guarantees.get("testbed") != "ubuntu-latest/llvmpipe":
        errors.append("performance calibration testbed must be ubuntu-latest/llvmpipe")

    if report is None:
        errors.append("the cited performance artifact was not supplied")
    else:
        errors.extend(_report_errors(report, guarantees, calibration, run_match.group("id") if run_match else None))

    return errors


def calibration_run_errors(baseline: dict[str, Any], workflow_run: dict[str, Any]) -> list[str]:
    guarantees = baseline.get("guarantees")
    if not isinstance(guarantees, dict):
        return ["pharos-baselines.json has no guarantees object"]
    calibration = guarantees.get("calibration")
    if not isinstance(calibration, dict):
        return ["performance calibration evidence is missing"]

    errors: list[str] = []
    run_url = calibration.get("workflowRunUrl")
    match = _RUN_URL.fullmatch(run_url) if isinstance(run_url, str) else None
    if match is None:
        errors.append("performance calibration must cite its GitHub Actions run")
        expected_id = None
    else:
        expected_id = int(match.group("id"))

    if workflow_run.get("id") != expected_id:
        errors.append("cited CI run ID does not match the calibration URL")
    if workflow_run.get("head_sha") != calibration.get("sourceCommit"):
        errors.append("cited CI run head does not match the calibrated source commit")
    if workflow_run.get("head_branch") != "main":
        errors.append("performance calibration CI run must come from the main branch")
    if workflow_run.get("event") not in {"push", "workflow_dispatch", "schedule"}:
        errors.append("performance calibration CI run must be a push, manual, or scheduled main run")
    if workflow_run.get("run_attempt") != calibration.get("runAttempt"):
        errors.append("cited CI run attempt does not match the calibration metadata")
    if workflow_run.get("status") != "completed" or workflow_run.get("conclusion") != "success":
        errors.append("cited CI run did not complete successfully")
    if workflow_run.get("path") != ".github/workflows/ci.yml":
        errors.append("performance calibration must cite the Pharos CI workflow")
    return errors


def _report_errors(
    report: dict[str, Any],
    guarantees: dict[str, Any],
    calibration: dict[str, Any],
    run_id: str | None,
) -> list[str]:
    errors: list[str] = []
    if report.get("schemaVersion") != 1:
        errors.append("performance artifact schemaVersion must be 1")
    for field, expected in (
        ("sourceCommit", calibration.get("sourceCommit")),
        ("pharosVersion", calibration.get("sourcePharosVersion")),
        ("gameVersion", guarantees.get("gameVersion")),
        ("sampleCount", guarantees.get("sampleCount")),
        ("warmupSamples", guarantees.get("warmupSamples")),
        ("rollbacksInMemoryWindow", 200),
    ):
        if report.get(field) != expected:
            errors.append(f"performance artifact {field} does not match the calibration metadata")

    if report.get("budgetEnforcement") != "calibration-pending":
        errors.append("source performance run must collect calibration samples with pending budgets")
    runner_image = report.get("runnerImage")
    if not isinstance(runner_image, str) or not runner_image.lower().startswith("ubuntu") or report.get("architecture") != "X64":
        errors.append("performance artifact must come from the hosted Ubuntu x64 runner")

    renderer = report.get("renderer")
    if not isinstance(renderer, dict) or "llvmpipe" not in str(renderer.get("renderer", "")).lower():
        errors.append("performance artifact must use Mesa llvmpipe")

    measured_at = calibration.get("measuredAtUtc")
    artifact_time = report.get("startedAtUtc")
    try:
        expected_time = datetime.fromisoformat(measured_at.replace("Z", "+00:00")) if isinstance(measured_at, str) else None
        actual_time = datetime.fromisoformat(artifact_time.replace("Z", "+00:00")) if isinstance(artifact_time, str) else None
    except ValueError:
        expected_time = actual_time = None
    if (
        expected_time is None
        or actual_time is None
        or expected_time.utcoffset() != timedelta(0)
        or actual_time.utcoffset() != timedelta(0)
        or expected_time != actual_time
    ):
        errors.append("calibration measuredAtUtc must match the report start time")

    metrics_value = report.get("metrics")
    if not isinstance(metrics_value, list):
        return errors + ["performance artifact metrics must be an array"]
    metrics: dict[str, dict[str, Any]] = {}
    for metric in metrics_value:
        if not isinstance(metric, dict) or not isinstance(metric.get("name"), str):
            errors.append("performance artifact contains a malformed metric")
            continue
        if metric["name"] in metrics:
            errors.append(f"performance artifact repeats metric {metric['name']}")
            continue
        metrics[metric["name"]] = metric

    limits = guarantees.get("limits")
    if not isinstance(limits, dict):
        return errors + ["pharos-baselines.json has no performance limits object"]

    sample_count = guarantees.get("sampleCount")
    for name, (unit, limit_kind, limit_property) in _TIMING_METRICS.items():
        metric = metrics.get(name)
        if metric is None:
            errors.append(f"performance artifact is missing metric {name}")
            continue
        samples = metric.get("samples")
        expected_samples = 1 if name == "process.workingSetGrowthAfter200RollbacksMb" else sample_count
        if not isinstance(samples, list) or len(samples) != expected_samples:
            errors.append(f"performance artifact metric {name} has an invalid sample count")
            continue
        if not all(isinstance(value, (int, float)) and math.isfinite(value) for value in samples):
            errors.append(f"performance artifact metric {name} has a non-finite sample")
            continue

        baseline_metric = limits.get(name)
        if not isinstance(baseline_metric, dict):
            errors.append(f"pharos-baselines.json has no limit for {name}")
            continue
        limit = baseline_metric.get(limit_property)
        if not isinstance(limit, (int, float)) or not math.isfinite(limit) or limit <= 0:
            errors.append(f"pharos-baselines.json has an invalid limit for {name}")
            continue
        if metric.get("unit") != unit or metric.get("limitKind") != limit_kind:
            errors.append(f"performance artifact metric {name} has the wrong unit or statistic")
            continue

        sorted_samples = sorted(samples)
        p50 = sorted_samples[math.ceil(len(samples) * 0.50) - 1]
        p95 = sorted_samples[math.ceil(len(samples) * 0.95) - 1]
        maximum = sorted_samples[-1]
        measured = p95 if limit_kind == "p95" else maximum
        expected_value = measured
        for property_name, expected in (
            ("value", expected_value),
            ("p50", p50),
            ("p95", p95),
            ("maximum", maximum),
            ("limit", float(limit)),
        ):
            actual = metric.get(property_name)
            if not isinstance(actual, (int, float)) or not math.isfinite(actual) or not math.isclose(actual, expected, rel_tol=1e-9, abs_tol=1e-9):
                errors.append(f"performance artifact metric {name} has an invalid {property_name} summary")

        if metric.get("enforced") is not False or metric.get("passed") is not None:
            errors.append(f"performance artifact metric {name} was not collected with pending limits")
        if measured > limit:
            errors.append(f"configured {name} limit is below its measured value")

    return errors


def main(args: list[str]) -> int:
    if len(args) == 3 and args[0] == "run":
        try:
            baseline = json.loads(Path(args[1]).read_text(encoding="utf-8"))
            workflow_run = json.loads(Path(args[2]).read_text(encoding="utf-8"))
            if not isinstance(baseline, dict):
                raise ValueError("baseline root must be an object")
            if not isinstance(workflow_run, dict):
                raise ValueError("workflow run root must be an object")
            errors = calibration_run_errors(baseline, workflow_run)
        except (OSError, json.JSONDecodeError, ValueError) as error:
            print(f"Invalid performance calibration run: {error}", file=sys.stderr)
            return 2

        if errors:
            for error in errors:
                print(f"::error::{error}", file=sys.stderr)
            return 1

        print("Performance calibration cites a successful full CI run on main.")
        return 0

    if len(args) != 3:
        print(
            "Usage: check_performance_calibration.py run <baseline-file> <workflow-run>\n"
            "   or: check_performance_calibration.py <release-version> <baseline-file> <performance-report>",
            file=sys.stderr,
        )
        return 2

    try:
        baseline = json.loads(Path(args[1]).read_text(encoding="utf-8"))
        report = json.loads(Path(args[2]).read_text(encoding="utf-8"))
        if not isinstance(baseline, dict):
            raise ValueError("baseline root must be an object")
        if not isinstance(report, dict):
            raise ValueError("performance report root must be an object")
        errors = calibration_errors(args[0], baseline, report)
    except (OSError, json.JSONDecodeError, ValueError) as error:
        print(f"Invalid performance baseline: {error}", file=sys.stderr)
        return 2

    if errors:
        for error in errors:
            print(f"::error::{error}", file=sys.stderr)
        return 1

    if args[0].startswith("1."):
        print(f"Performance limits have verified 0.9.x calibration for release {args[0]}.")
    else:
        print(f"No 1.x performance calibration is required for release {args[0]}.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv[1:]))
