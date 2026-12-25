"""Compare public game APIs with ApiCompat, then identify affected Pharos contracts."""
from __future__ import annotations

import argparse
import json
import re
import subprocess
from pathlib import Path

ASSEMBLIES = ("VintagestoryAPI", "VintagestoryLib", "VSEssentials", "VSSurvivalMod")


def assembly(root: Path, name: str) -> Path:
    for folder in (root, root / "Lib", root / "Mods"):
        file = folder / f"{name}.dll"
        if file.is_file():
            return file
    raise FileNotFoundError(f"{name}.dll not found in {root}")


def affected_members(text: str, contracts: list[dict], name: str) -> list[dict]:
    affected = []
    for contract in contracts:
        if contract["assemblyName"] != name:
            continue
        target = contract["typeName"] + "." + contract["memberName"]
        pattern = r"(?<![\w.])" + re.escape(target) + r"(?![\w])"
        type_pattern = r"(?<![\w.])" + re.escape(contract["typeName"]) + r"(?![\w.])"
        lines = [line.strip() for line in text.splitlines() if re.search(r"\bCP\d{4}\b", line)
                 and (re.search(pattern, line) or
                      ("type" in line.lower() and re.search(type_pattern, line)))]
        if lines:
            affected.append({"member": target, "drivers": contract["drivers"], "changes": lines})
    return affected


def compare(tool: str, previous: Path, current: Path, contracts: list[dict]) -> dict:
    results = []
    for name in ASSEMBLIES:
        try:
            old, new = assembly(previous, name), assembly(current, name)
            run = subprocess.run([tool, "--left", str(old), "--right", str(new), "--strict-mode"],
                                 capture_output=True, text=True, timeout=180)
            output = run.stdout + run.stderr
            # ApiCompat returns nonzero for incompatibilities as well as execution errors.
            changes = bool(re.search(r"\bCP\d{4}\b", output))
            status = "changes" if changes else "pass" if run.returncode == 0 else "error"
            results.append({"assembly": name, "status": status, "output": output,
                            "affected": affected_members(output, contracts, name)})
        except (OSError, subprocess.SubprocessError) as error:
            results.append({"assembly": name, "status": "error", "output": str(error), "affected": []})
    return {"status": "error" if any(r["status"] == "error" for r in results) else
            "changes" if any(r["status"] == "changes" for r in results) else "pass", "assemblies": results}


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--tool", required=True)
    parser.add_argument("--previous", type=Path, required=True)
    parser.add_argument("--current", type=Path, required=True)
    parser.add_argument("--registry", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    registry = json.loads(args.registry.read_text(encoding="utf-8"))
    result = compare(args.tool, args.previous, args.current, registry["contracts"])
    args.output.write_text(json.dumps(result, indent=2), encoding="utf-8")
    return int(result["status"] == "error")


if __name__ == "__main__":
    raise SystemExit(main())
