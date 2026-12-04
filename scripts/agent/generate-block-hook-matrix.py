#!/usr/bin/env python3
"""Render and validate the Block and BlockBehavior hook coverage matrix."""

from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path
from typing import Any


ROOT = Path(__file__).resolve().parents[2]
MANIFEST = ROOT / "tests/Zaldaryon.Pharos.Tests/Fixtures/block-hook-manifest.json"
OUTPUT = ROOT / "docs/block-hook-coverage.md"
PROBES = ROOT / "tests/Zaldaryon.Pharos.Tests/TestMods/pharoshookmod/src/BlockHookProbes.cs"
DISPATCH = ROOT / "tests/Zaldaryon.Pharos.Tests/TestMods/pharoshookmod/src/BlockHookInvoker.cs"
TESTS = ROOT / "tests/Zaldaryon.Pharos.Tests/Server"
ALLOWED_TIME_DOMAINS = {"None", "Ticks", "Calendar", "Dt", "Random", "Background"}


def require_unique(rows: list[dict[str, Any]], key: str, label: str) -> None:
    values = [row.get(key) for row in rows]
    if len(values) != len(set(values)):
        raise ValueError(f"{label} must have unique {key} values")


def method_exists(source: str, method_name: str) -> bool:
    import re

    return re.search(rf"\b(?:async\s+)?(?:Task(?:<[^>]+>)?|void)\s+{re.escape(method_name)}\s*\(", source) is not None


def validate(manifest: dict[str, Any]) -> None:
    if manifest.get("gameVersion") != "1.22.7":
        raise ValueError("The block hook manifest must name its reflection baseline gameVersion 1.22.7")
    if manifest.get("issue") != 307:
        raise ValueError("The block hook manifest must attribute its entries to issue 307")

    rows = manifest.get("blockMembers", [])
    if len(rows) != 141:
        raise ValueError(f"Expected 141 Block and BlockBehavior hooks, found {len(rows)}")
    require_unique(rows, "surfaceId", "Block hook entries")
    require_unique(rows, "probeKey", "Block hook probe keys")

    counts = {name: sum(row.get("declaringType") == name for row in rows) for name in ("Block", "BlockBehavior")}
    if counts != {"Block": 106, "BlockBehavior": 35}:
        raise ValueError(f"Expected 106 Block and 35 BlockBehavior hooks, found {counts}")

    probe_source = PROBES.read_text(encoding="utf-8")
    dispatch_source = DISPATCH.read_text(encoding="utf-8")
    if "null!" in dispatch_source:
        raise ValueError("Coverage hook invocations must provide non-null arguments")
    test_sources = {path.name.removesuffix(".cs"): path.read_text(encoding="utf-8") for path in TESTS.glob("*Tests.cs")}
    coverage_source = test_sources.get("BlockHookCoverageTests", "")
    if "dispatcher.Invoke" in coverage_source or "CoverageDispatcher" in coverage_source:
        raise ValueError("The exhaustive hook test must call the typed fixture dispatcher without reflection")

    for row in rows:
        for field in ("surfaceId", "declaringType", "signature", "probeKey", "driver", "timeDomain", "probeScenario", "driverScenario"):
            if not row.get(field):
                raise ValueError(f"Every Block hook row needs {field}: {row}")
        if row["declaringType"] not in {"Block", "BlockBehavior"}:
            raise ValueError(f"Unknown Block hook declaring type {row['declaringType']}")
        if row["probeKey"] != f"{row['declaringType']}.{row['signature']}":
            raise ValueError(f"Probe key does not match the reflected signature: {row['probeKey']}")
        if row["timeDomain"] not in ALLOWED_TIME_DOMAINS:
            raise ValueError(f"Unknown time domain {row['timeDomain']} for {row['probeKey']}")
        if row.get("domainIssue") != 307:
            raise ValueError(f"Every Block hook row must attribute its proof to issue 307: {row['probeKey']}")
        if row["probeKey"] not in probe_source:
            raise ValueError(f"The test mod does not record {row['probeKey']}")
        if f'case "{row["probeKey"]}":' not in dispatch_source:
            raise ValueError(f"The typed test mod dispatcher does not invoke {row['probeKey']}")

        for scenario_field in ("probeScenario", "driverScenario"):
            scenario = row.get(scenario_field)
            class_name, method_name = scenario.split(".", 1)
            source = test_sources.get(class_name)
            if source is None or not method_exists(source, method_name):
                raise ValueError(f"{scenario_field} references a missing test scenario {scenario}")


def cell(value: object) -> str:
    return str(value).replace("|", "\\|").replace("\n", " ")


def render(manifest: dict[str, Any]) -> str:
    validate(manifest)
    rows = manifest["blockMembers"]
    lines = [
        "# Block and BlockBehavior hook coverage",
        "",
        f"This matrix tracks every virtual member declared by `Block` and `BlockBehavior` in Vintage Story {manifest['gameVersion']}, the fixture probe that records it, its driver route, and its time domain.",
        "The live server test compares the installed engine signatures and fixture overrides with this manifest. Hooks without a dedicated scenario are invoked through a compile-time typed test mod dispatcher on the server game thread and checked for per-instance call counts and copied arguments.",
        "The direct route proves that a mod can invoke and observe each typed hook on the game thread; it does not claim the engine emits every callback during ordinary play. Hooks whose side or lifecycle is part of the contract have dedicated scenarios.",
        "Activate, decor breaking, player placement, block outcomes, snow, worldgen, client interactions, client chunk meshing, async client particles, and falling-block particles have dedicated Pharos or engine-route scenarios.",
        "The typed dispatcher suppresses the engine base implementation only while it makes its isolated coverage call; normal world interactions use the fixture's base implementation.",
        "The quick CI lane checks this generated matrix. The full CI lane runs the live signature and hook dispatch scenario.",
        "",
        "Regenerate with `python3 scripts/agent/generate-block-hook-matrix.py`; use `--check` in CI.",
        "",
        f"Counts: {sum(row['declaringType'] == 'Block' for row in rows)} `Block` members and {sum(row['declaringType'] == 'BlockBehavior' for row in rows)} `BlockBehavior` members.",
        "",
        "| Surface | Member signature | Driver route | Time domain | Probe scenario | Driver scenario |",
        "| --- | --- | --- | --- | --- | --- |",
    ]
    for row in rows:
        probe = row["probeScenario"].split(".", 1)[-1]
        driver = row.get("driverScenario")
        driver_name = driver.split(".", 1)[-1] if driver else "No dedicated driver scenario"
        lines.append(
            "| "
            + " | ".join(
                cell(value)
                for value in (
                    f"`{row['surfaceId']}`",
                    f"`{row['declaringType']}.{row['signature']}`",
                    f"`{row['driver']}`",
                    f"`{row['timeDomain']}`",
                    f"`{probe}`",
                    f"`{driver_name}`",
                )
            )
            + " |"
        )
    return "\n".join(lines) + "\n"


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", action="store_true", help="fail if the generated matrix is stale")
    args = parser.parse_args()

    try:
        manifest = json.loads(MANIFEST.read_text(encoding="utf-8"))
        expected = render(manifest)
    except (OSError, json.JSONDecodeError, ValueError) as error:
        print(f"block hook matrix: {error}", file=sys.stderr)
        return 1

    if args.check:
        if not OUTPUT.exists() or OUTPUT.read_text(encoding="utf-8") != expected:
            print(f"{OUTPUT.relative_to(ROOT)} is stale; run python3 scripts/agent/generate-block-hook-matrix.py", file=sys.stderr)
            return 1
        print("block hook matrix is current")
        return 0

    OUTPUT.write_text(expected, encoding="utf-8")
    print(f"Wrote {OUTPUT.relative_to(ROOT)}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
