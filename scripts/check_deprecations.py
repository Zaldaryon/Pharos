#!/usr/bin/env python3
"""Validate scheduled API deprecations and block releases that retain removed APIs."""

from __future__ import annotations

import argparse
import json
import os
import re
import subprocess
import sys
from dataclasses import dataclass
from pathlib import Path
import xml.etree.ElementTree as ET


REPO_ROOT = Path(__file__).resolve().parents[1]
CATALOG_PATH = REPO_ROOT / "docs/deprecations.json"
GUIDE_PATH = REPO_ROOT / "docs/deprecations.md"
SOURCE_ROOTS = (
    REPO_ROOT / "src/Zaldaryon.Pharos",
    REPO_ROOT / "src/Zaldaryon.Pharos.XUnit",
    REPO_ROOT / "src/Zaldaryon.Pharos.XUnit.V3",
    REPO_ROOT / "src/Zaldaryon.Pharos.NUnit",
    REPO_ROOT / "src/Zaldaryon.Pharos.MSTest",
    REPO_ROOT / "src/Zaldaryon.Pharos.TUnit",
)
OBSOLETE_ATTRIBUTE = re.compile(r'\[Obsolete\("(?P<message>[^"]*)"(?P<args>[^)]*)\)\]')
DIAGNOSTIC_ID = re.compile(r'\bDiagnosticId\s*=\s*"(?P<id>PHAROSOBS\d{3})"')
URL_FORMAT = 'UrlFormat = "https://zaldaryon.github.io/Pharos/deprecations#{0}"'
PACKAGE_TRANSITION_CONDITION = "$([MSBuild]::VersionGreaterThanOrEquals('$(Version)', '1.0.0'))"
PACKAGE_TRANSITION = {
    REPO_ROOT / "src/Zaldaryon.Pharos.XUnit/Zaldaryon.Pharos.XUnit.csproj": "Zaldaryon.Pharos.XUnit.V2",
    REPO_ROOT / "src/Zaldaryon.Pharos.XUnit.V3/Zaldaryon.Pharos.XUnit.V3.csproj": "Zaldaryon.Pharos.XUnit",
}
SERIALIZATION_ONLY_OBSOLETES = {
    "src/Zaldaryon.Pharos.XUnit.V3/Execution/ScenarioTestCaseV3.cs": {
        "Called by the de-serializer; should only be called for de-serialization purposes.": 1,
    },
    "src/Zaldaryon.Pharos.XUnit/Execution/ScenarioExecution.cs": {
        "Called by the de-serializer; should only be called by deriving classes for de-serialization purposes": 2,
    },
    "src/Zaldaryon.Pharos/UI/WindowLayout.cs": {
        "For xUnit's serialization only.": 1,
    },
}


@dataclass(frozen=True)
class ObsoleteApi:
    diagnostic_id: str
    source: Path
    line: int
    declaration: str
    message: str
    arguments: str


def _version_tuple(value: str) -> tuple[int, int, int]:
    core = value.split("-", 1)[0]
    match = re.fullmatch(r"(\d+)\.(\d+)(?:\.(\d+))?", core)
    if not match:
        raise ValueError(f"invalid release version: {value!r}")
    major, minor, patch = match.groups()
    return int(major), int(minor), int(patch or 0)


def _declaration_after_attribute(lines: list[str], attribute_index: int) -> str:
    for line in lines[attribute_index + 1 :]:
        declaration = line.strip()
        if not declaration or declaration.startswith(("///", "//", "[", "/*", "*", "*/")):
            continue
        return declaration
    return ""


def _scheduled_obsoletes() -> tuple[list[ObsoleteApi], list[str]]:
    found: list[ObsoleteApi] = []
    errors: list[str] = []
    serialization_only_counts: dict[tuple[str, str], int] = {}
    for source_root in SOURCE_ROOTS:
        for source in sorted(source_root.rglob("*.cs")):
            source_lines = source.read_text(encoding="utf-8").splitlines()
            for line_index, line in enumerate(source_lines):
                line_number = line_index + 1
                if "[Obsolete(" not in line:
                    continue
                match = OBSOLETE_ATTRIBUTE.search(line)
                if not match:
                    errors.append(f"{source.relative_to(REPO_ROOT)}:{line_number}: obsolete attribute must be on one line")
                    continue
                arguments = match.group("args")
                diagnostic = DIAGNOSTIC_ID.search(arguments)
                if diagnostic is None:
                    relative_source = source.relative_to(REPO_ROOT).as_posix()
                    message = match.group("message")
                    allowed_count = SERIALIZATION_ONLY_OBSOLETES.get(relative_source, {}).get(message, 0)
                    key = (relative_source, message)
                    serialization_only_counts[key] = serialization_only_counts.get(key, 0) + 1
                    if allowed_count == 0:
                        errors.append(f"{relative_source}:{line_number}: public obsolete API requires a PHAROSOBS diagnostic ID")
                    continue
                if re.search(r"\berror\s*:\s*true", arguments):
                    errors.append(f"{source.relative_to(REPO_ROOT)}:{line_number}: {diagnostic.group('id')} must remain a warning during its deprecation window")
                found.append(
                    ObsoleteApi(
                        diagnostic.group("id"),
                        source,
                        line_number,
                        _declaration_after_attribute(source_lines, line_index),
                        match.group("message"),
                        arguments,
                    )
                )
    for relative_source, messages in SERIALIZATION_ONLY_OBSOLETES.items():
        for message, expected_count in messages.items():
            actual_count = serialization_only_counts.get((relative_source, message), 0)
            if actual_count != expected_count:
                errors.append(
                    f"{relative_source}: expected {expected_count} serialization-only obsolete annotations, found {actual_count}"
                )
    return found, errors


def _project_properties(path: Path, release_version: str) -> tuple[dict[str, str], set[str]]:
    root = ET.parse(path).getroot()
    properties: dict[str, str] = {}
    transitioned_package_id: str | None = None
    for element in root.iter():
        if element.tag == "PackageId":
            value = (element.text or "").strip()
            if element.get("Condition") is None:
                properties["PackageId"] = value
            elif element.get("Condition") == PACKAGE_TRANSITION_CONDITION:
                transitioned_package_id = value
        elif element.tag == "Version" and element.get("Condition") is None:
            properties["Version"] = (element.text or "").strip()
    if _version_tuple(release_version) >= (1, 0, 0) and transitioned_package_id is not None:
        properties["PackageId"] = transitioned_package_id
    package_references = {
        element.attrib["Include"]
        for element in root.iter("PackageReference")
        if "Include" in element.attrib
    }
    return properties, package_references


def _validate_1_0_package_transition(version: str) -> list[str]:
    errors: list[str] = []
    if _version_tuple(version) < (1, 0, 0):
        return errors

    for project, expected_id in PACKAGE_TRANSITION.items():
        try:
            properties, references = _project_properties(project, version)
        except (OSError, ET.ParseError) as error:
            errors.append(f"cannot read {project.relative_to(REPO_ROOT)}: {error}")
            continue
        if properties.get("PackageId") != expected_id:
            errors.append(f"{project.relative_to(REPO_ROOT)} must use package ID {expected_id} for 1.0")
        if properties.get("Version") != version:
            errors.append(f"{project.relative_to(REPO_ROOT)} must carry release version {version}")
        if project == REPO_ROOT / "src/Zaldaryon.Pharos.XUnit/Zaldaryon.Pharos.XUnit.csproj":
            if "xunit.core" not in references or "xunit.v3" in references:
                errors.append("Zaldaryon.Pharos.XUnit.V2 must retain xUnit v2 dependencies only")
        else:
            if "xunit.v3.extensibility.core" not in references:
                errors.append("Zaldaryon.Pharos.XUnit must include the xUnit v3 framework")

    atlas = REPO_ROOT / "src/Zaldaryon.Pharos.AtlasCompat/Zaldaryon.Pharos.AtlasCompat.csproj"
    try:
        atlas_properties, atlas_references = _project_properties(atlas, version)
    except (OSError, ET.ParseError) as error:
        errors.append(f"cannot read {atlas.relative_to(REPO_ROOT)}: {error}")
    else:
        if atlas_properties.get("Version") != version:
            errors.append(f"{atlas.relative_to(REPO_ROOT)} must carry release version {version}")
        if "xunit.core" not in atlas_references:
            errors.append("AtlasCompat must remain on xUnit v2 through its support window")
        xunit_v2_project = "../Zaldaryon.Pharos.XUnit/Zaldaryon.Pharos.XUnit.csproj"
        if xunit_v2_project not in atlas_references:
            errors.append("AtlasCompat must reference the project that ships Zaldaryon.Pharos.XUnit.V2")

    return errors


def _validate_warning_release_history(release_version: tuple[int, int, int], entries: dict[str, dict[str, str]]) -> list[str]:
    try:
        result = subprocess.run(
            ["git", "tag", "--list"],
            cwd=REPO_ROOT,
            capture_output=True,
            text=True,
            check=False,
        )
    except OSError as error:
        return [f"cannot inspect release tags for the warning window: {error}"]
    if result.returncode != 0:
        return ["cannot inspect release tags for the warning window"]

    release_tags = {
        tag.strip()
        for tag in result.stdout.splitlines()
        if re.fullmatch(r"v\d+\.\d+\.\d+", tag.strip())
    }
    errors: list[str] = []
    scheduled_warning_releases: set[tuple[int, int, str]] = set()
    for entry in entries.values():
        try:
            warning_version = _version_tuple(entry["deprecatedIn"])
            removal_version = _version_tuple(entry["removedIn"])
        except ValueError:
            continue
        if removal_version[0] <= warning_version[0] and not (warning_version[0] == 0 and removal_version[0] == 1):
            errors.append(
                f"{entry['id']}: removal in {entry['removedIn']} must be a later major than warning release {entry['deprecatedIn']}"
            )
        if release_version >= removal_version:
            scheduled_warning_releases.add((warning_version[0], warning_version[1], entry["deprecatedIn"]))
    for major, minor, warning_release in sorted(scheduled_warning_releases):
        warning_prefix = f"v{major}.{minor}."
        if not any(tag.startswith(warning_prefix) for tag in release_tags):
            errors.append(
                f"publish the scheduled warning release {warning_prefix}x before removing deprecated APIs in Pharos {release_version[0]}.{release_version[1]}.{release_version[2]}"
            )
    return errors


def _validate_published_warning_releases(
    release_version: tuple[int, int, int],
    entries: dict[str, dict[str, str]],
    published_release_tags: set[str],
) -> list[str]:
    required_warning_releases: set[tuple[int, int]] = set()
    for entry in entries.values():
        try:
            warning_version = _version_tuple(entry["deprecatedIn"])
            removal_version = _version_tuple(entry["removedIn"])
        except ValueError:
            continue
        if release_version >= removal_version:
            required_warning_releases.add((warning_version[0], warning_version[1]))

    errors: list[str] = []
    for major, minor in sorted(required_warning_releases):
        stable_tag = re.compile(rf"v{major}\.{minor}\.\d+")
        if not any(stable_tag.fullmatch(tag) for tag in published_release_tags):
            errors.append(
                f"publish a stable GitHub release in v{major}.{minor}.x before removing deprecated APIs in Pharos {release_version[0]}.{release_version[1]}.{release_version[2]}"
            )
    return errors


def _published_release_tags(repository: str) -> tuple[set[str] | None, str | None]:
    try:
        result = subprocess.run(
            ["gh", "release", "list", "--repo", repository, "--limit", "1000", "--json", "tagName,isDraft,isPrerelease"],
            cwd=REPO_ROOT,
            capture_output=True,
            text=True,
            check=False,
        )
    except OSError as error:
        return None, f"cannot inspect published GitHub releases: {error}"
    if result.returncode != 0:
        return None, "cannot inspect published GitHub releases with gh"
    try:
        releases = json.loads(result.stdout)
    except json.JSONDecodeError as error:
        return None, f"cannot parse published GitHub releases: {error}"
    return {
        release["tagName"]
        for release in releases
        if isinstance(release, dict)
        and isinstance(release.get("tagName"), str)
        and not release.get("isDraft", False)
        and not release.get("isPrerelease", False)
    }, None


def validate(version: str) -> list[str]:
    """Return policy violations for a repository state and requested release version."""
    try:
        release_version = _version_tuple(version)
    except ValueError as error:
        return [str(error)]

    errors: list[str] = []
    errors.extend(_validate_1_0_package_transition(version))
    try:
        catalog = json.loads(CATALOG_PATH.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError) as error:
        try:
            catalog_label = CATALOG_PATH.relative_to(REPO_ROOT)
        except ValueError:
            catalog_label = CATALOG_PATH
        return [f"cannot read {catalog_label}: {error}"]

    if not isinstance(catalog, dict) or catalog.get("schemaVersion") != 1 or not isinstance(catalog.get("entries"), list):
        return ["docs/deprecations.json must use schemaVersion 1 and contain an entries array"]

    entries: dict[str, dict[str, str]] = {}
    for entry in catalog["entries"]:
        if not isinstance(entry, dict):
            errors.append("deprecation catalog entries must be objects")
            continue
        diagnostic_id = entry.get("id")
        if not isinstance(diagnostic_id, str) or not re.fullmatch(r"PHAROSOBS\d{3}", diagnostic_id):
            errors.append(f"invalid deprecation diagnostic ID: {diagnostic_id!r}")
            continue
        if diagnostic_id in entries:
            errors.append(f"duplicate deprecation diagnostic ID: {diagnostic_id}")
            continue
        if not all(isinstance(entry.get(key), str) and entry[key] for key in ("deprecatedIn", "removedIn", "source", "member")):
            errors.append(f"{diagnostic_id} must include deprecatedIn, removedIn, source, and member")
            continue
        entries[diagnostic_id] = entry

    errors.extend(_validate_warning_release_history(release_version, entries))

    found, parse_errors = _scheduled_obsoletes()
    errors.extend(parse_errors)
    found_by_id: dict[str, list[ObsoleteApi]] = {}
    for api in found:
        found_by_id.setdefault(api.diagnostic_id, []).append(api)
        if api.diagnostic_id not in entries:
            errors.append(f"{api.source.relative_to(REPO_ROOT)}:{api.line}: {api.diagnostic_id} is missing from docs/deprecations.json")
        if URL_FORMAT not in api.arguments:
            errors.append(f"{api.source.relative_to(REPO_ROOT)}:{api.line}: {api.diagnostic_id} has no canonical UrlFormat")
        entry = entries.get(api.diagnostic_id)
        if entry is not None and (
            entry["source"] != api.source.relative_to(REPO_ROOT).as_posix() or
            entry["member"] not in api.declaration
        ):
            errors.append(
                f"{api.source.relative_to(REPO_ROOT)}:{api.line}: {api.diagnostic_id} is not attached to its catalog declaration"
            )

    for diagnostic_id, apis in found_by_id.items():
        if len(apis) > 1:
            errors.append(f"{diagnostic_id} is assigned to {len(apis)} obsolete API declarations")

    guide = GUIDE_PATH.read_text(encoding="utf-8")
    for diagnostic_id, entry in entries.items():
        source = REPO_ROOT / entry["source"]
        member_exists = source.is_file() and entry["member"] in source.read_text(encoding="utf-8")
        attribute_exists = bool(found_by_id.get(diagnostic_id))
        heading_exists = f"## {diagnostic_id}" in guide
        if not heading_exists:
            errors.append(f"{diagnostic_id} is missing from docs/deprecations.md")

        try:
            warning_version = _version_tuple(entry["deprecatedIn"])
            removal_version = _version_tuple(entry["removedIn"])
        except ValueError as error:
            errors.append(f"{diagnostic_id}: {error}")
            continue
        removal_label = (
            f"{removal_version[0]}.{removal_version[1]}"
            if removal_version[2] == 0
            else f"{removal_version[0]}.{removal_version[1]}.{removal_version[2]}"
        )
        if attribute_exists and not any(
            f"pharos {removal_label}" in api.message.lower()
            for api in found_by_id[diagnostic_id]
        ):
            errors.append(f"{diagnostic_id}: obsolete warning must name removal in Pharos {removal_label}")

        if release_version < removal_version:
            if not source.is_file():
                errors.append(f"{diagnostic_id}: source file is missing before {entry['removedIn']}")
            elif not member_exists:
                errors.append(f"{diagnostic_id}: scheduled API member is missing before {entry['removedIn']}")
            if not attribute_exists:
                errors.append(f"{diagnostic_id}: scheduled API diagnostic is missing before {entry['removedIn']}")
        else:
            if member_exists:
                errors.append(f"{diagnostic_id}: API member remains in {entry['source']} after removal release {entry['removedIn']}")
            if attribute_exists:
                errors.append(f"{diagnostic_id}: obsolete API diagnostic remains after removal release {entry['removedIn']}")

    return errors


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--version", required=True, help="release version being prepared, such as 0.9.0 or 1.0.0")
    args = parser.parse_args()

    errors = validate(args.version)
    try:
        release_version = _version_tuple(args.version)
    except ValueError:
        release_version = (0, 0, 0)
    if release_version >= (1, 0, 0):
        try:
            catalog = json.loads(CATALOG_PATH.read_text(encoding="utf-8"))
        except (OSError, json.JSONDecodeError):
            catalog = None
        if isinstance(catalog, dict) and isinstance(catalog.get("entries"), list):
            entries = {
                entry["id"]: entry
                for entry in catalog["entries"]
                if isinstance(entry, dict)
                and isinstance(entry.get("id"), str)
                and isinstance(entry.get("deprecatedIn"), str)
                and isinstance(entry.get("removedIn"), str)
            }
            if entries:
                repository = os.environ.get("GITHUB_REPOSITORY", "Zaldaryon/Pharos")
                published_tags, release_error = _published_release_tags(repository)
                if release_error:
                    errors.append(release_error)
                elif published_tags is not None:
                    errors.extend(_validate_published_warning_releases(release_version, entries, published_tags))
    if errors:
        for error in errors:
            print(f"error: {error}", file=sys.stderr)
        return 1
    print(f"Deprecation policy checks passed for Pharos {args.version}.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
