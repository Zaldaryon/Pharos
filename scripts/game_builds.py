"""Validate a build matrix and apply explicitly supplied, checksum-pinned ZIP overlays."""
from __future__ import annotations

import argparse
import hashlib
import json
import re
import shutil
import stat
import tempfile
import zipfile
from pathlib import Path, PurePosixPath
from urllib.parse import urlparse
from urllib.request import urlopen

BUILD = re.compile(r"[a-z0-9][a-z0-9_-]{0,63}\Z")


def builds_list(selection: str) -> list[str]:
    builds = json.loads(selection)
    if (not isinstance(builds, list) or not builds or
            any(not isinstance(build, str) or not BUILD.fullmatch(build) for build in builds) or
            len(set(builds)) != len(builds)):
        raise ValueError("builds must be a nonempty JSON array of unique lowercase identifiers")
    return builds


def source_for(sources: dict, build: str, version: str, os: str) -> dict:
    source = sources.get(build, {}).get(version, {}).get(os)
    if not isinstance(source, dict):
        raise ValueError(f"No overlay configured for {build}/{version}/{os}")
    url, digest = source.get("url", ""), source.get("sha256", "")
    parsed = urlparse(url)
    if parsed.scheme != "https" or not parsed.hostname or parsed.username or parsed.password:
        raise ValueError("Overlay URLs must use HTTPS without embedded credentials")
    if not re.fullmatch(r"[a-fA-F0-9]{64}", digest):
        raise ValueError("Overlay requires a SHA-256 digest")
    return source


def apply_overlay(archive: Path, destination: Path, digest: str) -> None:
    with archive.open("rb") as stream:
        if hashlib.file_digest(stream, "sha256").hexdigest() != digest.lower():
            raise ValueError("Overlay SHA-256 mismatch")
    with zipfile.ZipFile(archive) as package:
        files = package.infolist()
        for entry in files:
            member = PurePosixPath(entry.filename)
            mode = entry.external_attr >> 16
            if (member.is_absolute() or ".." in member.parts or "\\" in entry.filename
                    or ":" in entry.filename or stat.S_ISLNK(mode)):
                raise ValueError(f"Unsafe overlay entry: {entry.filename}")
            target = destination.joinpath(*member.parts)
            if not target.resolve().is_relative_to(destination.resolve()):
                raise ValueError(f"Overlay escapes install: {entry.filename}")
        for entry in files:
            package.extract(entry, destination)


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--builds")
    parser.add_argument("--sources", default="{}")
    parser.add_argument("--build")
    parser.add_argument("--version")
    parser.add_argument("--os")
    parser.add_argument("--install", type=Path)
    args = parser.parse_args()
    if args.builds is not None:
        print(json.dumps(builds_list(args.builds), separators=(",", ":")))
    elif args.build != "vanilla":
        source = source_for(json.loads(args.sources), args.build, args.version, args.os)
        with tempfile.TemporaryDirectory() as directory:
            archive = Path(directory) / "overlay.zip"
            with urlopen(source["url"], timeout=120) as response, archive.open("wb") as output:
                if urlparse(response.geturl()).scheme != "https":
                    raise ValueError("Overlay redirected outside HTTPS")
                shutil.copyfileobj(response, output)
            apply_overlay(archive, args.install, source["sha256"])


if __name__ == "__main__":
    main()
