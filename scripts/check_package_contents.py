#!/usr/bin/env python3
"""Validate that a Pharos NuGet package contains only its expected files."""

from __future__ import annotations

import argparse
import fnmatch
import stat
import sys
import xml.etree.ElementTree as ET
from pathlib import Path, PurePosixPath
from zipfile import BadZipFile, ZipFile


SBOM_PATH = "_manifest/spdx_2.2/manifest.spdx.json"
COMMON_PATTERNS = (
    "_rels/.rels",
    "[Content_Types].xml",
    "README.md",
    "package/services/metadata/core-properties/*.psmdcp",
    SBOM_PATH,
)

PACKAGE_FILES: dict[str, tuple[str, ...]] = {
    "Zaldaryon.Pharos": ("lib/net10.0/Zaldaryon.Pharos.dll",),
    "Zaldaryon.Pharos.Bridge": ("lib/net10.0/Zaldaryon.Pharos.Bridge.dll",),
    "Zaldaryon.Pharos.XUnit": (
        "lib/net10.0/Zaldaryon.Pharos.XUnit.runtimeconfig.json",
        "lib/net10.0/Zaldaryon.Pharos.XUnit.dll",
        "analyzers/dotnet/cs/Zaldaryon.Pharos.Analyzers.dll",
    ),
    "Zaldaryon.Pharos.XUnit.V3": ("lib/net10.0/Zaldaryon.Pharos.XUnit.V3.dll",),
    "Zaldaryon.Pharos.Verify": ("lib/net10.0/Zaldaryon.Pharos.Verify.dll",),
    "Zaldaryon.Pharos.AtlasCompat": (
        "lib/net10.0/Zaldaryon.Pharos.AtlasCompat.runtimeconfig.json",
        "lib/net10.0/Zaldaryon.Pharos.AtlasCompat.dll",
    ),
    "Zaldaryon.Pharos.Cli": (
        "tools/net10.0/any/DotnetToolSettings.xml",
        "tools/net10.0/any/Microsoft.Bcl.AsyncInterfaces.dll",
        "tools/net10.0/any/Newtonsoft.Json.dll",
        "tools/net10.0/any/xunit.abstractions.dll",
        "tools/net10.0/any/xunit.core.dll",
        "tools/net10.0/any/xunit.execution.dotnet.dll",
        "tools/net10.0/any/xunit.v3.common.dll",
        "tools/net10.0/any/xunit.v3.runner.common.dll",
        "tools/net10.0/any/xunit.v3.runner.utility.netcore.dll",
        "tools/net10.0/any/Zaldaryon.Pharos.Cli.deps.json",
        "tools/net10.0/any/Zaldaryon.Pharos.Cli.dll",
        "tools/net10.0/any/Zaldaryon.Pharos.Cli.pdb",
        "tools/net10.0/any/Zaldaryon.Pharos.Cli.runtimeconfig.json",
        "tools/net10.0/any/Zaldaryon.Pharos.dll",
        "tools/net10.0/any/Zaldaryon.Pharos.pdb",
    ),
    "Zaldaryon.Pharos.Templates": (
        "content/pharos-ci/.github/workflows/pharos.yml",
        "content/pharos-ci/.template.config/template.json",
        "content/pharos-mod-tests/.template.config/template.json",
        "content/pharos-mod-tests/AssemblyInfo.cs",
        "content/pharos-mod-tests/ClientServerTests.cs",
        "content/pharos-mod-tests/ModUnderTest.cs",
        "content/pharos-mod-tests/pharos.runsettings",
        "content/pharos-mod-tests/PharosModTests.csproj",
        "content/pharos-mod-tests/ServerTests.cs",
        "content/pharos-mod-tests/Smoke.cs",
        "content/pharos-mod-tests/xunit.runner.json",
    ),
}

SYMBOL_FILES: dict[str, tuple[str, ...]] = {
    package_id: (
        ("tools/net10.0/any/Zaldaryon.Pharos.Cli.pdb", "tools/net10.0/any/Zaldaryon.Pharos.pdb")
        if package_id == "Zaldaryon.Pharos.Cli"
        else (f"lib/net10.0/{package_id}.pdb",)
    )
    for package_id in PACKAGE_FILES
    if package_id != "Zaldaryon.Pharos.Templates"
}


def _package_metadata(archive: ZipFile, package_path: Path) -> tuple[str, str]:
    nuspecs = [name for name in archive.namelist() if name.endswith(".nuspec")]
    if len(nuspecs) != 1:
        raise ValueError(f"expected one .nuspec file, found {len(nuspecs)}")

    root = ET.fromstring(archive.read(nuspecs[0]))
    metadata = {element.tag.rsplit("}", 1)[-1]: element.text for element in root.iter()}
    package_id = metadata.get("id")
    package_version = metadata.get("version")
    if not package_id or not package_version:
        raise ValueError("the .nuspec does not contain a package ID and version")
    if Path(nuspecs[0]).name != f"{package_id}.nuspec":
        raise ValueError(f"the .nuspec name does not match package ID {package_id}")
    if package_path.suffix not in (".nupkg", ".snupkg") or package_path.name != f"{package_id}.{package_version}{package_path.suffix}":
        raise ValueError(f"package filename {package_path.name} does not match package ID {package_id} and version {package_version}")
    return package_id, package_version


def _is_safe_entry(name: str) -> bool:
    if not name or name.startswith("/") or "\\" in name:
        return False
    path = PurePosixPath(name)
    return all(part not in ("", ".", "..") for part in path.parts)


def validate_package(package_path: Path, require_sbom: bool = False, game_install: Path | None = None) -> list[str]:
    """Return validation errors for a package; an empty list means it is valid."""
    try:
        with ZipFile(package_path) as archive:
            infos = archive.infolist()
            names = [info.filename for info in infos]
            errors = [f"unsafe archive path: {name}" for name in names if not _is_safe_entry(name)]
            if len(names) != len(set(names)):
                errors.append("archive contains duplicate paths")
            if any(stat.S_IFMT(info.external_attr >> 16) == stat.S_IFLNK for info in infos):
                errors.append("archive contains a symbolic link")
            if errors:
                return errors

            package_id, _ = _package_metadata(archive, package_path)
            symbol_package = package_path.suffix == ".snupkg"
            package_files = SYMBOL_FILES.get(package_id) if symbol_package else PACKAGE_FILES.get(package_id)
            if package_files is None:
                return [f"unknown {'symbol ' if symbol_package else ''}package ID: {package_id}"]

            expected = {f"{package_id}.nuspec", *package_files, "_rels/.rels", "[Content_Types].xml"}
            if not symbol_package:
                expected.add("README.md")
            metadata_pattern = COMMON_PATTERNS[3]
            sbom_present = SBOM_PATH in names
            if sbom_present and not symbol_package:
                expected.add(SBOM_PATH)
            if require_sbom and not sbom_present:
                errors.append(f"missing embedded SBOM: {SBOM_PATH}")

            for name in names:
                if name in expected or fnmatch.fnmatchcase(name, metadata_pattern):
                    continue
                errors.append(f"unexpected package file: {name}")

            required_files = [f"{package_id}.nuspec", "_rels/.rels", "[Content_Types].xml", *package_files]
            if not symbol_package:
                required_files.append("README.md")
            for required in required_files:
                if required not in names:
                    errors.append(f"missing required package file: {required}")

            if game_install is not None:
                if not game_install.is_dir():
                    errors.append(f"Vintage Story install does not exist: {game_install}")
                else:
                    game_names = {path.name for path in game_install.iterdir()}
                    game_library = game_install / "Lib"
                    if game_library.is_dir():
                        game_names.update(path.name for path in game_library.iterdir())
                    package_names = {PurePosixPath(name).name for name in names}
                    offending = sorted(game_names & package_names - {"Newtonsoft.Json.dll"})
                    if offending:
                        errors.append("package contains Vintage Story install files: " + ", ".join(offending))
            return errors
    except (BadZipFile, OSError, ET.ParseError, ValueError) as error:
        return [str(error)]


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("package", type=Path)
    parser.add_argument("--require-sbom", action="store_true")
    parser.add_argument("--game-install", type=Path, help="reject filenames from the Vintage Story install")
    args = parser.parse_args()

    errors = validate_package(args.package, args.require_sbom, args.game_install)
    if errors:
        for error in errors:
            print(f"{args.package}: {error}", file=sys.stderr)
        return 1

    print(f"{args.package.name} contains only expected package files.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
