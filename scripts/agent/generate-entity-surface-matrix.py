#!/usr/bin/env python3
"""Generate or check the checked-in Entity, EntityBehavior and AI task matrix."""

from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path
from typing import Any


ROOT = Path(__file__).resolve().parents[2]
MANIFEST = ROOT / "tests/Zaldaryon.Pharos.Tests/Fixtures/entity-surface-manifest.json"
OUTPUT = ROOT / "docs/entity-surface-coverage.md"
TASK_PROOF_KINDS = {
    "bellalarm": "bell-spawn", "bellalarm-r": "bell-spawn",
    "cometoowner": "owner-approach", "cometoowner-r": "owner-approach",
    "eathelditem-r": "held-food-consumption", "useinventory": "held-food-consumption",
    "fleeentity": "flee-target", "fleeentity-r": "flee-target",
    "followleadholder": "follow-lead", "followleadholder-r": "follow-lead",
    "getoutofwater": "leave-liquid", "getoutofwater-r": "leave-liquid",
    "gotoentity": "target-approach",
    "eidolonmeleeattack": "damage-player", "eidolonslam": "spawn-projectile",
    "fishmovefast": "liquid-waypoint", "fishoutofwater": "liquid-waypoint",
    "idle": "idle-animation", "idle-r": "idle-animation",
    "jealousmeleeattack": "damage-rival", "meleeattacktargetingentity": "damage-rival",
    "jealousseekentity": "approach-rival", "seektargetingentity": "approach-rival",
    "lookaround": "turn-once", "lookaround-r": "turn-once",
    "lookatentity": "face-target", "lookatentity-r": "face-target",
    "meleeattack": "damage-player", "meleeattack-r": "damage-player",
    "seekblockandlay": "lay-egg", "seekbobber": "approach-bobber",
    "seekentity": "approach-target", "seekentity-r": "approach-target",
    "seekfoodandeat": "eat-loose-food", "seekfoodandeat-r": "eat-loose-food",
    "shootatentity-r": "spawn-projectile", "throwatentity": "spawn-projectile",
    "turretmode": "spawn-projectile", "turretmode-r": "spawn-projectile",
    "stayclosetoentity": "stay-close", "stayclosetoentity-r": "stay-close",
    "stayclosetoguardedentity": "stay-close",
    "stayinrange": "maintain-range", "stayinrange-r": "maintain-range",
    "wander": "wander", "wander-r": "wander",
}


def _require_unique(items: list[dict[str, Any]], key: str, label: str) -> None:
    values = [item[key] for item in items]
    if len(values) != len(set(values)):
        raise ValueError(f"{label} must have unique {key} values")


def _require_complete(manifest: dict[str, Any]) -> None:
    for key in ("entityMembers", "behaviorMembers", "behaviors", "aiTasks"):
        if not manifest.get(key):
            raise ValueError(f"manifest section {key} is empty")

    for label, entries, unique_key in (
        ("Entity members", manifest["entityMembers"], "signature"),
        ("EntityBehavior members", manifest["behaviorMembers"], "signature"),
        ("Entity behaviors", manifest["behaviors"], "code"),
        ("AI tasks", manifest["aiTasks"], "code"),
    ):
        _require_unique(entries, unique_key, label)
        if any(not entry.get("domainIssue") for entry in entries):
            raise ValueError(f"every {label} row needs a domain issue attribution")

    task_test = ROOT / "tests/Zaldaryon.Pharos.Tests/Server/AiTaskCoverageTests.cs"
    task_test_source = task_test.read_text(encoding="utf-8") if task_test.exists() else ""
    task_codes = {task["code"] for task in manifest["aiTasks"]}
    if task_codes != set(TASK_PROOF_KINDS):
        raise ValueError(
            "AI proof catalog differs from the checked-in task registry. "
            f"Missing: {sorted(task_codes - set(TASK_PROOF_KINDS))}; "
            f"extra: {sorted(set(TASK_PROOF_KINDS) - task_codes)}"
        )
    for task in manifest["aiTasks"]:
        if task.get("testEntityCode") is not None and not task["testEntityCode"]:
            raise ValueError(f"AI task {task.get('code')} has an empty testEntityCode")
        if task.get("config", {}).get("code") != task.get("code"):
            raise ValueError(f"AI task {task.get('code')} has a missing or mismatched task configuration")
        if task.get("proofKind") != TASK_PROOF_KINDS[task["code"]]:
            raise ValueError(f"AI task {task.get('code')} has no matching task-specific proof")
        for field in ("scenario", "trigger", "outcome", "afterStop"):
            if not task.get(field):
                raise ValueError(f"AI task {task.get('code')} needs a {field} assertion description")
        method_name = task["scenario"].rsplit(".", 1)[-1]
        if f"Task {method_name}(" not in task_test_source:
            raise ValueError(f"AI task {task['code']} references missing runtime scenario {task['scenario']}")


def _cell(value: object) -> str:
    return str(value).replace("|", "\\|").replace("\n", " ")


def _table(headers: tuple[str, ...], rows: list[tuple[object, ...]]) -> str:
    lines = ["| " + " | ".join(headers) + " |", "| " + " | ".join("---" for _ in headers) + " |"]
    lines.extend("| " + " | ".join(_cell(value) for value in row) + " |" for row in rows)
    return "\n".join(lines)


def render(manifest: dict[str, Any]) -> str:
    _require_complete(manifest)
    lines = [
        "# Entity and AI task surface coverage",
        "",
        f"This matrix is generated from `tests/Zaldaryon.Pharos.Tests/Fixtures/entity-surface-manifest.json` for Vintage Story {manifest['gameVersion']}.",
        "The live server scenario compares the exact virtual member signatures and code-to-type registrations with this manifest.",
        "Each AI task row links to an executable proof family checked against that task's registered code. Trigger, outcome, and after-stop text is descriptive documentation and is not fed to the test assertions.",
        "The 500 ms after-stop observation suppresses rescheduling of the isolated task. Movement proofs confirm the task remains inactive; an in-flight path may continue after the task is stopped.",
        "The quick CI lane checks that this generated file is current; the full CI lane runs the live registry comparison.",
        "",
        "Regenerate with `python3 scripts/agent/generate-entity-surface-matrix.py`; use `--check` in CI.",
        "",
        f"Counts: {len(manifest['entityMembers'])} `Entity` members, {len(manifest['behaviorMembers'])} `EntityBehavior` members, {len(manifest['behaviors'])} registered behaviors, and {len(manifest['aiTasks'])} registered AI tasks.",
        "",
        "## Entity virtual members",
        "",
        _table(("Member", "Kind", "Domain issue"), [
            (f"`{item['signature']}`", item["kind"], f"[#{item['domainIssue']}](https://github.com/Zaldaryon/Pharos/issues/{item['domainIssue']})")
            for item in manifest["entityMembers"]
        ]),
        "",
        "## EntityBehavior virtual members",
        "",
        _table(("Member", "Kind", "Domain issue"), [
            (f"`{item['signature']}`", item["kind"], f"[#{item['domainIssue']}](https://github.com/Zaldaryon/Pharos/issues/{item['domainIssue']})")
            for item in manifest["behaviorMembers"]
        ]),
        "",
        "## Registered entity behaviors",
        "",
        _table(("Behavior code", "Runtime type", "Domain issue"), [
            (f"`{item['code']}`", f"`{item['type']}`", f"[#{item['domainIssue']}](https://github.com/Zaldaryon/Pharos/issues/{item['domainIssue']})")
            for item in manifest["behaviors"]
        ]),
        "",
        "## Registered AI tasks",
        "",
        _table(("Task code", "Runtime type", "Declared entity", "Test actor", "Config source", "Executable proof", "Trigger description", "Outcome description", "After-stop observation", "Scenario"), [
            (
                f"`{item['code']}`",
                f"`{item['type']}`",
                f"`{item['entityCode']}`",
                f"`{item.get('testEntityCode', item['entityCode'])}`",
                f"`{item['configSource']}`",
                f"`{item['proofKind']}`",
                item["trigger"],
                item["outcome"],
                item["afterStop"],
                f"`{item['scenario']}`",
            )
            for item in manifest["aiTasks"]
        ]),
        "",
    ]
    return "\n".join(lines)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", action="store_true", help="fail when the checked-in matrix differs from the manifest")
    args = parser.parse_args()
    manifest = json.loads(MANIFEST.read_text(encoding="utf-8"))
    generated = render(manifest)

    if args.check:
        current = OUTPUT.read_text(encoding="utf-8") if OUTPUT.exists() else ""
        if current != generated:
            print(f"{OUTPUT.relative_to(ROOT)} is stale; run {Path(__file__).relative_to(ROOT)}", file=sys.stderr)
            return 1
        return 0

    OUTPUT.write_text(generated, encoding="utf-8")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
