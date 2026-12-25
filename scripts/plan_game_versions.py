from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path
from typing import Any, Iterable
from urllib.request import urlopen


FEED_ROOT = "https://api.vintagestory.at"
VERSION = re.compile(r"[0-9]+\.[0-9]+\.[0-9]+(?:-[0-9A-Za-z]+(?:\.[0-9A-Za-z]+)*)?\Z")
CLIENT_URL = re.compile(
    r"https?://cdn\.vintagestory\.at/gamefiles/(?P<channel>stable|unstable)/"
    r"vs_client_linux-x64_(?P<version>[0-9A-Za-z.-]+)\.tar\.gz\Z"
)
MAX_FEED_BYTES = 8 * 1024 * 1024


def version_key(version: str) -> tuple:
    """Numeric release ordering, with prereleases before their final release."""
    if not isinstance(version, str) or not VERSION.fullmatch(version):
        raise ValueError(f"invalid Vintage Story version: {version!r}")
    core, separator, prerelease = version.partition("-")
    parts = tuple((0, int(part)) if part.isdigit() else (1, part) for part in prerelease.split("."))
    return (*map(int, core.split(".")), not bool(separator), parts if separator else ())


def versions_list(value: Any, name: str, *, allow_empty: bool = False) -> list[str]:
    if not isinstance(value, list) or (not value and not allow_empty):
        raise ValueError(f"{name} must be a {'JSON array' if allow_empty else 'nonempty JSON array'} of unique versions")
    for item in value:
        version_key(item)
    if len(set(value)) != len(value):
        raise ValueError(f"{name} must not contain duplicate versions")
    return value


def strings(value: Any) -> Iterable[str]:
    if isinstance(value, str):
        yield value
    elif isinstance(value, dict):
        for item in value.values():
            yield from strings(item)
    elif isinstance(value, list):
        for item in value:
            yield from strings(item)


def feed_versions(feed: Any, channel: str) -> set[str]:
    """Only accept versions with a Linux client artifact on the official CDN."""
    versions = set()
    for item in strings(feed):
        match = CLIENT_URL.fullmatch(item)
        if match and match["channel"] == channel:
            version = match["version"]
            version_key(version)
            versions.add(version)
    if not versions and not (channel == "unstable" and feed in ({}, [])):
        raise ValueError(f"{channel} release feed contains no recognized Linux client downloads")
    return versions


def read_feed(channel: str, fixture: Path | None) -> Any:
    if fixture is not None:
        return json.loads(fixture.read_text(encoding="utf-8"))
    with urlopen(f"{FEED_ROOT}/{channel}.json", timeout=20) as response:
        payload = response.read(MAX_FEED_BYTES + 1)
    if len(payload) > MAX_FEED_BYTES:
        raise ValueError(f"{channel} release feed exceeds {MAX_FEED_BYTES} bytes")
    return json.loads(payload)


def discovered_versions(stable_feed: Any, unstable_feed: Any) -> tuple[str, str | None]:
    stable = [version for version in feed_versions(stable_feed, "stable") if "-" not in version]
    if not stable:
        raise ValueError("stable release feed contains no final releases")
    latest_stable = max(stable, key=version_key)
    # Do not test stale RCs after their final release has shipped. The installer routes
    # pre and rc suffixed versions to the unstable channel.
    prereleases = [
        version for version in feed_versions(unstable_feed, "unstable")
        if re.search(r"-(?:pre|rc)(?:\.|[0-9]|$)", version)
        and version_key(version) > version_key(latest_stable)
    ]
    return latest_stable, max(prereleases, key=version_key, default=None)


def plan_versions(config: dict[str, Any], selection: str, mode: str,
                  discovery: tuple[str, str | None] | None = None) -> list[str]:
    required = versions_list(config["requiredVersions"], "requiredVersions")
    baseline = config["contractBaselineVersion"]
    version_key(baseline)
    diagnostic = versions_list(config.get("diagnosticVersions", []), "diagnosticVersions", allow_empty=True)
    if selection != "auto":
        versions = versions_list(json.loads(selection), "versions")
    else:
        if discovery is None:
            raise ValueError("automatic version selection requires release discovery")
        stable, prerelease = discovery
        versions = list(required if mode == "compatibility" else (version for version in required if "-" not in version))
        if not versions:
            raise ValueError("automatic mod CI needs at least one supported stable version")
        if mode == "compatibility":
            versions.extend([baseline, *diagnostic, stable])
        if prerelease is not None:
            versions.append(prerelease)
        versions = sorted(set(versions), key=version_key)
    if mode == "compatibility":
        missing = set([*required, baseline]) - set(versions)
        if missing:
            raise ValueError("requested matrix omits required or baseline versions: "
                             + ", ".join(sorted(missing, key=version_key)))
    return versions


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Resolve a Pharos compatibility or mod CI version matrix.")
    parser.add_argument("--config", type=Path, required=True)
    parser.add_argument("--mode", choices=["compatibility", "mod"], required=True)
    parser.add_argument("--selection", default="auto", help="auto or an explicit JSON version array")
    parser.add_argument("--stable-feed", type=Path, help="offline stable feed fixture")
    parser.add_argument("--unstable-feed", type=Path, help="offline unstable feed fixture")
    args = parser.parse_args(argv)
    try:
        config = json.loads(args.config.read_text(encoding="utf-8"))
        discovery = None
        if args.selection == "auto":
            discovery = discovered_versions(read_feed("stable", args.stable_feed),
                                            read_feed("unstable", args.unstable_feed))
        versions = plan_versions(config, args.selection, args.mode, discovery)
        print(json.dumps(versions, separators=(",", ":")))
    except (OSError, KeyError, TypeError, ValueError) as error:
        print(f"Cannot plan game versions: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
