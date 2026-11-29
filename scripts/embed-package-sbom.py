#!/usr/bin/env python3
"""Generate SPDX 2.2 SBOMs for NuGet packages and embed them in each package."""

from __future__ import annotations

import argparse
import shutil
import subprocess
import tempfile
import xml.etree.ElementTree as ET
from pathlib import Path, PurePosixPath
from zipfile import ZIP_DEFLATED, BadZipFile, ZipFile

from check_package_contents import SBOM_PATH, validate_package


CONTENT_TYPES_PATH = "[Content_Types].xml"
CONTENT_TYPES_NAMESPACE = "http://schemas.openxmlformats.org/package/2006/content-types"


def _content_types_with_sbom(content_types_bytes: bytes, package_name: str) -> bytes:
    content_types = ET.fromstring(content_types_bytes)
    if content_types.tag != f"{{{CONTENT_TYPES_NAMESPACE}}}Types":
        raise ValueError(f"{package_name} has an invalid content types document")

    existing = [
        element
        for element in content_types
        if element.tag.rsplit("}", 1)[-1] == "Override" and element.attrib.get("PartName") == f"/{SBOM_PATH}"
    ]
    if existing:
        raise ValueError(f"{package_name} already declares an SBOM content type")

    ET.register_namespace("", CONTENT_TYPES_NAMESPACE)
    ET.SubElement(
        content_types,
        f"{{{CONTENT_TYPES_NAMESPACE}}}Override",
        {"PartName": f"/{SBOM_PATH}", "ContentType": "application/json"},
    )
    return ET.tostring(content_types, encoding="utf-8", xml_declaration=True)


def rewrite_package_with_sbom(package_path: Path, sbom_path: Path) -> None:
    """Add the generated SBOM while preserving all existing uncompressed package entries."""
    temporary_package = package_path.with_suffix(package_path.suffix + ".tmp")
    with ZipFile(package_path) as source, ZipFile(temporary_package, "w", compression=ZIP_DEFLATED) as destination:
        content_types_bytes = _content_types_with_sbom(source.read(CONTENT_TYPES_PATH), package_path.name)

        for info in source.infolist():
            if info.filename == SBOM_PATH:
                raise ValueError(f"{package_path.name} already contains an SBOM")
            if not info.filename or info.filename.startswith("/") or "\\" in info.filename or ".." in PurePosixPath(info.filename).parts:
                raise ValueError(f"unsafe archive path in {package_path.name}: {info.filename}")
            content = content_types_bytes if info.filename == CONTENT_TYPES_PATH else source.read(info.filename)
            destination.writestr(info, content)
        destination.write(sbom_path, SBOM_PATH)

    temporary_package.replace(package_path)


def generate_for_package(tool: Path, package_path: Path, project_directory: Path, sbom_directory: Path) -> Path:
    errors = validate_package(package_path)
    if errors:
        raise ValueError("; ".join(errors))

    with tempfile.TemporaryDirectory(prefix="pharos-sbom-") as temporary_directory:
        temporary_root = Path(temporary_directory)
        extracted_package = temporary_root / "package"
        extracted_package.mkdir()

        with ZipFile(package_path) as archive:
            archive.extractall(extracted_package)

        content_types_path = extracted_package / CONTENT_TYPES_PATH
        content_types_path.write_bytes(_content_types_with_sbom(content_types_path.read_bytes(), package_path.name))

        nuspecs = list(extracted_package.glob("*.nuspec"))
        package_id = nuspecs[0].stem
        metadata = ET.parse(nuspecs[0]).getroot()
        package_version = next((element.text for element in metadata.iter() if element.tag.rsplit("}", 1)[-1] == "version"), None)
        if not package_version:
            raise ValueError(f"{package_path.name} has no package version")

        subprocess.run(
            [
                str(tool),
                "generate",
                "-b",
                str(extracted_package),
                "-bc",
                str(project_directory),
                "-pn",
                package_id,
                "-pv",
                package_version,
                "-ps",
                "Zaldaryon",
                "-nsb",
                "https://github.com/Zaldaryon/Pharos/sbom",
            ],
            check=True,
        )

        sbom_file = extracted_package / SBOM_PATH
        if not sbom_file.is_file():
            raise FileNotFoundError(f"SBOM tool did not create {SBOM_PATH}")

        validation_output = temporary_root / "sbom-validation.json"
        subprocess.run(
            [str(tool), "validate", "-b", str(extracted_package), "-o", str(validation_output), "-mi", "SPDX:2.2"],
            check=True,
        )

        sbom_directory.mkdir(parents=True, exist_ok=True)
        archived_sbom = sbom_directory / f"{package_id}.{package_version}.spdx.json"
        shutil.copyfile(sbom_file, archived_sbom)
        rewrite_package_with_sbom(package_path, sbom_file)

        final_package = temporary_root / "final-package"
        final_package.mkdir()
        with ZipFile(package_path) as archive:
            archive.extractall(final_package)
        subprocess.run(
            [str(tool), "validate", "-b", str(final_package), "-o", str(validation_output), "-mi", "SPDX:2.2"],
            check=True,
        )

    errors = validate_package(package_path, require_sbom=True)
    if errors:
        raise ValueError("embedded package validation failed: " + "; ".join(errors))
    return archived_sbom


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--tool", required=True, type=Path)
    parser.add_argument("--packages", required=True, type=Path)
    parser.add_argument("--projects", required=True, type=Path)
    parser.add_argument("--sboms", required=True, type=Path)
    args = parser.parse_args()

    packages = sorted(args.packages.glob("*.nupkg"))
    if not packages:
        parser.error(f"no .nupkg files found in {args.packages}")

    try:
        for package in packages:
            with ZipFile(package) as archive:
                nuspec = next(name for name in archive.namelist() if name.endswith(".nuspec"))
                package_id = Path(nuspec).stem
            project = args.projects / package_id
            if not project.is_dir():
                raise FileNotFoundError(f"no project directory for package {package_id}: {project}")
            sbom_path = generate_for_package(args.tool, package, project, args.sboms)
            print(f"Generated {sbom_path.name} and embedded it in {package.name}.")
    except (BadZipFile, OSError, StopIteration, ValueError, subprocess.CalledProcessError) as error:
        parser.exit(1, f"SBOM generation failed: {error}\n")

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
