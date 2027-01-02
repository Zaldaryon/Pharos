"""Merge complete per-platform CI manifests without mixing rerun attempts."""
from __future__ import annotations

import argparse
import json
import re
import subprocess
import sys
from pathlib import Path


def select_results(root: Path, platform: str, matrix: dict, full: bool) -> tuple[list[Path], list[Path]]:
    shards = [entry["shard"] for entry in matrix["include"]]
    if not shards or any(type(shard) is not int or shard < 1 for shard in shards):
        raise ValueError("expected positive integer shard numbers")
    if len(set(shards)) != len(shards):
        raise ValueError("duplicate shard in CI matrix")

    pattern = re.compile(rf"pharos-results-{re.escape(platform)}-(\d+)-(\d+)")
    latest: dict[int, tuple[int, Path]] = {}
    for directory in root.iterdir():
        match = pattern.fullmatch(directory.name)
        if not directory.is_dir() or match is None:
            continue
        shard, attempt = map(int, match.groups())
        if shard not in shards:
            raise ValueError(f"unexpected {platform} shard artifact: {directory.name}")
        if shard not in latest or attempt > latest[shard][0]:
            latest[shard] = (attempt, directory)

    pairs = []
    for shard in sorted(shards):
        if shard not in latest:
            raise ValueError(f"missing {platform} shard {shard} artifact")
        _, directory = latest[shard]
        # Select the complete artifact, not the newest copy of each individual file.
        # In particular, never use the balance report from an older failed attempt.
        names = [(f"run-{shard}.json", f"shard-{shard}.trx")]
        if full and shard == 1:
            names.append(("run-balance.json", "balance.trx"))
        for manifest_name, report_name in names:
            manifest, report = directory / manifest_name, directory / report_name
            for result in (manifest, report):
                if not result.is_file():
                    raise ValueError(f"missing result in latest artifact: {result}")
            pairs.append((manifest, report))

    pairs.sort(key=lambda pair: pair[0].name)
    return [manifest for manifest, _ in pairs], [report for _, report in pairs]


def main(args: list[str]) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path)
    parser.add_argument("platform", choices=("linux", "windows"))
    parser.add_argument("matrix", help="CI plan matrix JSON")
    parser.add_argument("full", choices=("true", "false"))
    parser.add_argument("output", type=Path)
    options = parser.parse_args(args)

    try:
        manifests, reports = select_results(
            options.root, options.platform, json.loads(options.matrix), options.full == "true"
        )
        for manifest in manifests:
            print(f"Using {manifest}", flush=True)
        options.output.mkdir(parents=True, exist_ok=True)
        trx = options.output / f"pharos-{options.platform}.trx"
        code = subprocess.run(
            ["pharos", "merge", *map(str, manifests),
             "-o", str(options.output / f"pharos-run-{options.platform}.json"),
             "--trx", str(trx)],
            check=False,
        ).returncode
        if code != 0:
            return code
        # The manifests refer to absolute paths on the original runners, and the TRX
        # filenames are not the JSON basenames. Merge the downloaded companions explicitly.
        return subprocess.run(
            ["pharos", "merge", *map(str, reports), "-o", str(trx)], check=False,
        ).returncode
    except (OSError, ValueError, KeyError, TypeError) as error:
        print(f"Unable to merge {options.platform} CI results: {error}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
