#!/usr/bin/env python3
"""Compare two directories of NuGet packages by their uncompressed file contents."""

from __future__ import annotations

import hashlib
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path
from zipfile import BadZipFile, ZipFile


CORE_METADATA = re.compile(r"^package/services/metadata/core-properties/[^/]+\.psmdcp$")
CORE_METADATA_RELATIONSHIP = "http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties"


def _normalized_content(name: str, content: bytes) -> bytes:
    if name == "_rels/.rels":
        root = ET.fromstring(content)
        for element in root.iter():
            if element.tag.rsplit("}", 1)[-1] == "Relationship" and element.attrib.get("Type") == CORE_METADATA_RELATIONSHIP:
                element.attrib["Id"] = "<normalized-core-properties-id>"
                element.attrib["Target"] = "/package/services/metadata/core-properties/*.psmdcp"
        return ET.tostring(root, encoding="utf-8")

    if not CORE_METADATA.fullmatch(name):
        return content

    root = ET.fromstring(content)
    for element in root.iter():
        if element.tag.rsplit("}", 1)[-1] == "created":
            element.text = "<normalized-created>"
    return ET.tostring(root, encoding="utf-8")


def _package_entries(package: Path) -> dict[str, str]:
    with ZipFile(package) as archive:
        entries: dict[str, str] = {}
        for name in archive.namelist():
            normalized_name = "package/services/metadata/core-properties/*.psmdcp" if CORE_METADATA.fullmatch(name) else name
            content_hash = hashlib.sha256(_normalized_content(name, archive.read(name))).hexdigest()
            if normalized_name in entries:
                raise ValueError(f"{package.name} contains duplicate normalized entry {normalized_name}")
            entries[normalized_name] = content_hash
        return entries


def compare_directories(first: Path, second: Path) -> list[str]:
    errors: list[str] = []
    first_packages = {path.name: path for pattern in ("*.nupkg", "*.snupkg") for path in first.glob(pattern)}
    second_packages = {path.name: path for pattern in ("*.nupkg", "*.snupkg") for path in second.glob(pattern)}
    if first_packages.keys() != second_packages.keys():
        return ["package filename sets differ"]

    for filename in sorted(first_packages):
        try:
            first_entries = _package_entries(first_packages[filename])
            second_entries = _package_entries(second_packages[filename])
        except (BadZipFile, OSError, ET.ParseError, ValueError) as error:
            errors.append(f"{filename}: {error}")
            continue

        if first_entries != second_entries:
            errors.append(f"{filename}: package file names or contents differ")

    return errors


def main() -> int:
    if len(sys.argv) != 3:
        print("Usage: compare-package-contents.py <first-directory> <second-directory>", file=sys.stderr)
        return 2

    errors = compare_directories(Path(sys.argv[1]), Path(sys.argv[2]))
    if errors:
        print("Package rebuilds are not content-identical:", file=sys.stderr)
        for error in errors:
            print(f"- {error}", file=sys.stderr)
        return 1

    print("All rebuilt NuGet package contents match.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
