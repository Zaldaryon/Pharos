from __future__ import annotations

import json
import sys
from pathlib import Path
from typing import Any, Iterable


def read_results(paths: Iterable[str]) -> list[dict[str, Any]]:
    results: list[dict[str, Any]] = []
    for path in paths:
        result = json.loads(Path(path).read_text(encoding="utf-8"))
        if not isinstance(result, dict) or not isinstance(result.get("version"), str):
            raise ValueError(f"{path}: result must contain a version string")
        if not isinstance(result.get("status"), str):
            raise ValueError(f"{path}: result must contain a status string")
        if not isinstance(result.get("contracts_status"), str):
            raise ValueError(f"{path}: result must contain a contracts_status string")
        if not isinstance(result.get("required_unverified_count"), int):
            raise ValueError(f"{path}: result must contain a required_unverified_count integer")
        results.append(result)
    return results


def validate_coverage(
    results: Iterable[dict[str, Any]], expected_versions: Iterable[str], required_versions: Iterable[str]
) -> tuple[list[dict[str, Any]], list[str]]:
    expected = list(expected_versions)
    required = set(required_versions)
    by_version: dict[str, dict[str, Any]] = {}
    for result in results:
        version = result["version"]
        if not isinstance(result.get("contracts_status"), str):
            raise ValueError(f"result for Vintage Story {version} has no contracts_status string")
        if not isinstance(result.get("required_unverified_count"), int):
            raise ValueError(f"result for Vintage Story {version} has no required_unverified_count integer")
        if version in by_version:
            raise ValueError(f"duplicate result for Vintage Story {version}")
        by_version[version] = result

    missing = sorted(set(expected) - by_version.keys())
    unexpected = sorted(by_version.keys() - set(expected))
    if unexpected:
        raise ValueError(f"unexpected result version(s): {', '.join(unexpected)}")
    if missing:
        raise ValueError(f"missing result(s) for requested version(s): {', '.join(missing)}")

    missing_required = sorted(required - set(expected))
    if missing_required:
        raise ValueError(f"required supported version(s) were not requested: {', '.join(missing_required)}")

    failures = [
        by_version[version]
        for version in sorted(required)
        if by_version[version]["status"] != "pass"
        or by_version[version]["contracts_status"] != "pass"
        or by_version[version]["required_unverified_count"] > 0
    ]
    return failures, missing


def main(args: list[str]) -> int:
    if len(args) not in (3, 4):
        print(
            "Usage: check_compatibility_results.py <expected-versions.json> "
            "<required-versions.json> <results-directory>",
            file=sys.stderr,
        )
        return 2

    try:
        expected = json.loads(Path(args[0]).read_text(encoding="utf-8"))
        required = json.loads(Path(args[1]).read_text(encoding="utf-8"))
        if not isinstance(expected, list) or not all(isinstance(item, str) for item in expected) or not expected:
            raise ValueError("expected versions must be a nonempty JSON string array")
        if not isinstance(required, list) or not all(isinstance(item, str) for item in required) or not required:
            raise ValueError("required versions must be a nonempty JSON string array")
        paths = sorted(Path(args[2]).rglob("result-*.json"))
        if not paths:
            raise ValueError("no compatibility result files were found")
        results = read_results(str(path) for path in paths)
        if len(args) == 4:
            from game_builds import builds_list
            builds = builds_list(args[3])
            if "vanilla" not in builds:
                raise ValueError("compatibility requires vanilla")
            unexpected_builds = {result.get("game_build", "vanilla") for result in results} - set(builds)
            if unexpected_builds:
                raise ValueError(f"unexpected builds: {unexpected_builds}")
            for build in builds:
                validate_coverage([r for r in results if r.get("game_build", "vanilla") == build],
                                  expected, required if build == "vanilla" else [])
            vanilla = [r for r in results if r.get("game_build", "vanilla") == "vanilla"]
            failures, _ = validate_coverage(vanilla, expected, required)
        else:
            failures, _ = validate_coverage(results, expected, required)
    except (OSError, json.JSONDecodeError, ValueError) as error:
        print(f"Invalid compatibility result: {error}", file=sys.stderr)
        return 2

    for result in failures:
        print(
            f"Supported Vintage Story {result['version']} did not pass compatibility: "
            f"{result['status']} (contracts: {result.get('contracts_status', 'unknown')}, "
            f"required unverified: {result.get('required_unverified_count', 'unknown')}, build: {result.get('build', 'unknown')}, "
            f"failed tests: {result.get('failed', 'unknown')}).",
            file=sys.stderr,
        )

    if failures:
        print(f"{len(failures)} required supported version(s) failed.", file=sys.stderr)
        return 1

    optional_failures = [
        result
        for result in results
        if (result["version"] not in required or result.get("game_build", "vanilla") != "vanilla")
        and (result["status"] != "pass" or result["contracts_status"] != "pass" or result["required_unverified_count"] > 0)
    ]
    for result in optional_failures:
        print(
            f"Informational Vintage Story {result['version']} result: {result['status']}.",
            file=sys.stdout,
        )
    print(f"All {len(required)} required supported version(s) passed; all {len(results)} requested versions reported.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv[1:]))
