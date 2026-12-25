"""Render and publish a complete compatibility run. No artifact text is executed."""
from __future__ import annotations

import argparse
import base64
import json
import os
import subprocess
from pathlib import Path

from check_compatibility_results import read_results, validate_coverage
from game_builds import builds_list
from plan_game_versions import versions_list, version_key

START = "<!-- compatibility-results:start -->"
END = "<!-- compatibility-results:end -->"


def cell(value: object) -> str:
    return str(value).replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;").replace("|", "&#124;").replace("\r", " ").replace("\n", " ")


def complete(results: list[dict], versions: list[str], builds: list[str], required: list[str]) -> None:
    if {r.get("game_build", "vanilla") for r in results} != set(builds):
        raise ValueError("Reported builds differ from the planned matrix")
    for build in builds:
        validate_coverage([r for r in results if r.get("game_build", "vanilla") == build],
                          versions, required if build == "vanilla" else [])
    if not set(required) <= set(versions) or "vanilla" not in builds:
        raise ValueError("Required vanilla versions are missing")


def passing(result: dict) -> bool:
    return (result["status"] == "pass" and result["contracts_status"] == "pass"
            and result["required_unverified_count"] == 0)


def render(results: list[dict], required: list[str], run: str) -> str:
    lines = ["| Vintage Story | Build | Support | Compile | Contracts | API diff | Passed | Failed | Skipped | Status |",
             "|---|---|---|---|---|---|---|---|---|---|"]
    for r in sorted(results, key=lambda r: (version_key(r["version"]), r.get("game_build", "vanilla"))):
        build = r.get("game_build", "vanilla")
        support = ("Primary" if r["version"] in required and build == "vanilla" else "Best effort") if passing(r) else "Unsupported"
        values = [r["version"], build, support, r.get("build", "unknown"), r["contracts_status"],
                  r.get("api_status", "unavailable"), r.get("passed", 0), r.get("failed", 0),
                  r.get("skipped", 0), r["status"]]
        lines.append("| " + " | ".join(map(cell, values)) + " |")
    lines += ["", f"[Latest compatibility run]({run}). Versions outside the required list remain diagnostic."]
    return "\n".join(lines) + "\n"


def replace_table(document: str, table: str) -> str:
    if document.count(START) != 1 or document.count(END) != 1:
        raise ValueError("Compatibility documentation markers are missing or duplicated")
    before, tail = document.split(START)
    _, after = tail.split(END)
    return before + START + "\n\n" + table + "\n" + END + after


def issue_body(result: dict, run: str) -> str:
    build = result.get("game_build", "vanilla")
    marker = f"<!-- pharos-compat:{result['version']}:{build} -->"
    failures = "\n".join("- " + cell(test) for test in result.get("failures", [])) or "- No failing test names recorded."
    affected = []
    for change in result.get("api_changes", []):
        affected.append("- " + cell(change["member"]) + ": " + cell(", ".join(change["drivers"])))
        affected.extend("  - " + cell(line) for line in change["changes"])
    return (f"{marker}\n\n[Compatibility run]({run})\n\n"
            f"Build: {cell(result.get('build'))}; status: {cell(result['status'])}; "
            f"contracts: {cell(result['contracts_status'])}; API diff: {cell(result.get('api_status'))} "
            f"(previous: {cell(result.get('previous'))}).\n\n"
            f"Contract failures: {cell(result.get('contract_failures', 'none'))}\n\n"
            f"Failing tests:\n{failures}\n\nAPI changes touching Pharos:\n"
            + ("\n".join(affected) or "- None reported.") + "\n\nPublic API diagnostics:\n" +
            ("\n".join("- " + cell(line) for line in result.get("api_diagnostics", [])) or "- No diagnostics recorded.") +
            "\n\nSee the run artifacts for the complete API diff.")[:60000]


def gh(*args: str, payload: dict | None = None) -> str:
    command = ["gh", *args]
    if payload is not None:
        command.extend(["--input", "-"])
    return subprocess.run(command, input=json.dumps(payload) if payload is not None else None,
                          text=True, capture_output=True, check=True).stdout


def paged(endpoint: str) -> list[dict]:
    # gh emits one JSON array per page. Decode the stream without relying on --slurp.
    payload = gh("api", "--paginate", endpoint)
    decoder = json.JSONDecoder()
    items = []
    while payload.strip():
        page, end = decoder.raw_decode(payload.lstrip())
        payload = payload.lstrip()[end:]
        items.extend(page)
    return items


def publish(results: list[dict], required: list[str], table: str, run: str) -> None:
    repo = os.environ["GITHUB_REPOSITORY"]
    base = os.environ["GITHUB_REF_NAME"]
    prefix = f"repos/{repo}"
    # Paginated issue retrieval, then match the exact version/build marker (including closed issues).
    issues = paged(f"{prefix}/issues?state=all&per_page=100")
    existing = [issue for issue in issues if "pull_request" not in issue]
    for result in results:
        build = result.get("game_build", "vanilla")
        if passing(result) or (build == "vanilla" and result["version"] in required):
            continue
        body = issue_body(result, run)
        marker = body.splitlines()[0]
        matches = [issue for issue in existing if marker in (issue.get("body") or "")]
        if not matches:
            gh("api", "--method", "POST", f"{prefix}/issues",
               payload={"title": f"Compatibility: Vintage Story {result['version']} ({build})", "body": body})
        elif matches[0]["state"] == "open" and matches[0].get("body") != body:
            gh("api", "--method", "PATCH", f"{prefix}/issues/{matches[0]['number']}", payload={"body": body})

    path = "docs/compatibility.md"
    current = json.loads(gh("api", f"{prefix}/contents/{path}?ref={base}"))
    old = base64.b64decode(current["content"]).decode("utf-8")
    new = replace_table(old, table)
    if old == new:
        return
    branch = "automation/compatibility-table"
    owner = repo.split("/")[0]
    pulls = paged(f"{prefix}/pulls?state=open&base={base}&per_page=100")
    prs = [pr for pr in pulls
           if pr["head"]["label"].startswith(f"{owner}:{branch}-")]
    if not prs:
        # Use a unique branch when a previous report branch remains after its PR was closed.
        branch += "-" + os.environ["GITHUB_RUN_ID"] + "-" + os.environ.get("GITHUB_RUN_ATTEMPT", "1")
        ref = json.loads(gh("api", f"{prefix}/git/ref/heads/{base}"))
        gh("api", "--method", "POST", f"{prefix}/git/refs",
           payload={"ref": f"refs/heads/{branch}", "sha": ref["object"]["sha"]})
    else:
        branch = prs[0]["head"]["ref"]
    # Read the branch document; do not overwrite unrelated edits or force-push.
    branch_file = json.loads(gh("api", f"{prefix}/contents/{path}?ref={branch}"))
    branch_old = base64.b64decode(branch_file["content"]).decode("utf-8")
    branch_new = replace_table(branch_old, table)
    if branch_new != branch_old:
        gh("api", "--method", "PUT", f"{prefix}/contents/{path}",
           payload={"message": "Refresh compatibility table", "branch": branch, "sha": branch_file["sha"],
                    "content": base64.b64encode(branch_new.encode()).decode()})
    if not prs:
        gh("api", "--method", "POST", f"{prefix}/pulls", payload={"title": "Refresh compatibility table",
           "head": branch, "base": base, "body": f"Generated from the [compatibility run]({run}). Support policy is unchanged."})


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--results", type=Path, required=True)
    parser.add_argument("--versions", required=True)
    parser.add_argument("--builds", required=True)
    parser.add_argument("--required", required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--publish", action="store_true")
    args = parser.parse_args()
    versions = versions_list(json.loads(args.versions), "versions")
    required = versions_list(json.loads(args.required), "required")
    builds = builds_list(args.builds)
    results = read_results(str(p) for p in args.results.rglob("result-*.json"))
    complete(results, versions, builds, required)
    run = f"{os.environ['GITHUB_SERVER_URL']}/{os.environ['GITHUB_REPOSITORY']}/actions/runs/{os.environ['GITHUB_RUN_ID']}"
    table = render(results, required, run)
    args.output.write_text(table, encoding="utf-8")
    if args.publish:
        publish(results, required, table, run)


if __name__ == "__main__":
    main()
