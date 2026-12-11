#!/usr/bin/env python3
"""Validate that a Pharos NuGet package contains only its expected files."""

from __future__ import annotations

import argparse
import fnmatch
import hashlib
import stat
import sys
import xml.etree.ElementTree as ET
from pathlib import Path, PurePosixPath
from zipfile import BadZipFile, ZipFile


SBOM_PATH = "_manifest/spdx_2.2/manifest.spdx.json"
ICON_PATH = "pharos-icon.png"
COMMON_PATTERNS = (
    "_rels/.rels",
    "[Content_Types].xml",
    "README.md",
    "package/services/metadata/core-properties/*.psmdcp",
    SBOM_PATH,
    ICON_PATH,
)

PACKAGE_FILES: dict[str, tuple[str, ...]] = {
    "Zaldaryon.Pharos": ("lib/net10.0/Zaldaryon.Pharos.dll",),
    "Zaldaryon.Pharos.Bridge": ("lib/net10.0/Zaldaryon.Pharos.Bridge.dll",),
    "Zaldaryon.Pharos.XUnit": (
        "lib/net10.0/Zaldaryon.Pharos.XUnit.runtimeconfig.json",
        "lib/net10.0/Zaldaryon.Pharos.XUnit.dll",
        "analyzers/dotnet/cs/Zaldaryon.Pharos.Analyzers.dll",
    ),
    "Zaldaryon.Pharos.XUnit.V2": (
        "lib/net10.0/Zaldaryon.Pharos.XUnit.runtimeconfig.json",
        "lib/net10.0/Zaldaryon.Pharos.XUnit.dll",
        "analyzers/dotnet/cs/Zaldaryon.Pharos.Analyzers.dll",
    ),
    "Zaldaryon.Pharos.XUnit.V3": ("lib/net10.0/Zaldaryon.Pharos.XUnit.V3.dll",),
    "Zaldaryon.Pharos.NUnit": ("lib/net10.0/Zaldaryon.Pharos.NUnit.dll",),
    "Zaldaryon.Pharos.MSTest": ("lib/net10.0/Zaldaryon.Pharos.MSTest.dll",),
    "Zaldaryon.Pharos.TUnit": ("lib/net10.0/Zaldaryon.Pharos.TUnit.dll",),
    "Zaldaryon.Pharos.Verify": ("lib/net10.0/Zaldaryon.Pharos.Verify.dll",),
    "Zaldaryon.Pharos.AtlasCompat": (
        "lib/net10.0/Zaldaryon.Pharos.AtlasCompat.runtimeconfig.json",
        "lib/net10.0/Zaldaryon.Pharos.AtlasCompat.dll",
    ),
    "Zaldaryon.Pharos.Cli": (
        "tools/net10.0/any/DotnetToolSettings.xml",
        "tools/net10.0/any/Microsoft.Bcl.AsyncInterfaces.dll",
        "tools/net10.0/any/BuildHost-net472/Microsoft.Bcl.AsyncInterfaces.dll",
        "tools/net10.0/any/BuildHost-net472/Microsoft.Build.Locator.dll",
        "tools/net10.0/any/BuildHost-net472/Microsoft.CodeAnalysis.Workspaces.MSBuild.BuildHost.exe",
        "tools/net10.0/any/BuildHost-net472/Microsoft.CodeAnalysis.Workspaces.MSBuild.BuildHost.exe.config",
        "tools/net10.0/any/BuildHost-net472/Microsoft.CodeAnalysis.Workspaces.MSBuild.Contracts.dll",
        "tools/net10.0/any/BuildHost-net472/Microsoft.CodeAnalysis.Workspaces.MSBuild.Contracts.pdb",
        "tools/net10.0/any/BuildHost-net472/Microsoft.IO.Redist.dll",
        "tools/net10.0/any/BuildHost-net472/System.Buffers.dll",
        "tools/net10.0/any/BuildHost-net472/System.IO.Pipelines.dll",
        "tools/net10.0/any/BuildHost-net472/System.Memory.dll",
        "tools/net10.0/any/BuildHost-net472/System.Numerics.Vectors.dll",
        "tools/net10.0/any/BuildHost-net472/System.Runtime.CompilerServices.Unsafe.dll",
        "tools/net10.0/any/BuildHost-net472/System.Text.Encodings.Web.dll",
        "tools/net10.0/any/BuildHost-net472/System.Text.Json.dll",
        "tools/net10.0/any/BuildHost-net472/System.Threading.Tasks.Extensions.dll",
        "tools/net10.0/any/BuildHost-netcore/Microsoft.Build.Locator.dll",
        "tools/net10.0/any/BuildHost-netcore/Microsoft.CodeAnalysis.Workspaces.MSBuild.BuildHost.deps.json",
        "tools/net10.0/any/BuildHost-netcore/Microsoft.CodeAnalysis.Workspaces.MSBuild.BuildHost.dll",
        "tools/net10.0/any/BuildHost-netcore/Microsoft.CodeAnalysis.Workspaces.MSBuild.BuildHost.runtimeconfig.json",
        "tools/net10.0/any/BuildHost-netcore/Microsoft.CodeAnalysis.Workspaces.MSBuild.Contracts.dll",
        "tools/net10.0/any/BuildHost-netcore/Microsoft.CodeAnalysis.Workspaces.MSBuild.Contracts.pdb",
        "tools/net10.0/any/Humanizer.dll",
        "tools/net10.0/any/Microsoft.Build.Locator.dll",
        "tools/net10.0/any/Microsoft.CodeAnalysis.CSharp.Workspaces.dll",
        "tools/net10.0/any/Microsoft.CodeAnalysis.CSharp.dll",
        "tools/net10.0/any/Microsoft.CodeAnalysis.ExternalAccess.RazorCompiler.dll",
        "tools/net10.0/any/Microsoft.CodeAnalysis.Workspaces.MSBuild.Contracts.dll",
        "tools/net10.0/any/Microsoft.CodeAnalysis.Workspaces.MSBuild.dll",
        "tools/net10.0/any/Microsoft.CodeAnalysis.Workspaces.dll",
        "tools/net10.0/any/Microsoft.CodeAnalysis.dll",
        "tools/net10.0/any/Microsoft.Extensions.DependencyInjection.Abstractions.dll",
        "tools/net10.0/any/Microsoft.Extensions.DependencyInjection.dll",
        "tools/net10.0/any/Microsoft.Extensions.Logging.Abstractions.dll",
        "tools/net10.0/any/Microsoft.Extensions.Logging.dll",
        "tools/net10.0/any/Microsoft.Extensions.Options.dll",
        "tools/net10.0/any/Microsoft.Extensions.Primitives.dll",
        "tools/net10.0/any/Microsoft.VisualStudio.SolutionPersistence.dll",
        "tools/net10.0/any/Newtonsoft.Json.dll",
        "tools/net10.0/any/System.Composition.AttributedModel.dll",
        "tools/net10.0/any/System.Composition.Convention.dll",
        "tools/net10.0/any/System.Composition.Hosting.dll",
        "tools/net10.0/any/System.Composition.Runtime.dll",
        "tools/net10.0/any/System.Composition.TypedParts.dll",
        "tools/net10.0/any/Zaldaryon.Pharos.Analyzers.dll",
        "tools/net10.0/any/Zaldaryon.Pharos.Analyzers.pdb",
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

CLI_RESOURCE_CULTURES = frozenset(("cs", "de", "es", "fr", "it", "ja", "ko", "pl", "pt-BR", "ru", "tr", "zh-Hans", "zh-Hant"))
CLI_RESOURCE_ASSEMBLIES = frozenset((
    "Microsoft.CodeAnalysis.CSharp.resources.dll",
    "Microsoft.CodeAnalysis.CSharp.Workspaces.resources.dll",
    "Microsoft.CodeAnalysis.resources.dll",
    "Microsoft.CodeAnalysis.Workspaces.MSBuild.resources.dll",
    "Microsoft.CodeAnalysis.Workspaces.resources.dll",
))

SYMBOL_FILES: dict[str, tuple[str, ...]] = {
    package_id: (
        ("tools/net10.0/any/Zaldaryon.Pharos.Cli.pdb", "tools/net10.0/any/Zaldaryon.Pharos.pdb")
        if package_id == "Zaldaryon.Pharos.Cli"
        else (f"lib/net10.0/{package_id}.pdb",)
    )
    for package_id in PACKAGE_FILES
    if package_id != "Zaldaryon.Pharos.Templates"
}


def _expected_files(package_id: str, package_version: str, symbol_package: bool) -> tuple[str, ...] | None:
    """Resolve package contents across the planned 1.0 xUnit package ID transition."""
    major = package_version.split("-", 1)[0].split(".", 1)[0]
    if package_id == "Zaldaryon.Pharos.XUnit" and major.isdigit() and int(major) >= 1:
        assembly = "Zaldaryon.Pharos.XUnit.V3"
        return (f"lib/net10.0/{assembly}.pdb",) if symbol_package else (f"lib/net10.0/{assembly}.dll",)
    if package_id == "Zaldaryon.Pharos.XUnit.V2":
        assembly = "Zaldaryon.Pharos.XUnit"
        return (f"lib/net10.0/{assembly}.pdb",) if symbol_package else PACKAGE_FILES["Zaldaryon.Pharos.XUnit"]
    mapping = SYMBOL_FILES if symbol_package else PACKAGE_FILES
    return mapping.get(package_id)


def _is_optional_package_file(package_id: str, name: str) -> bool:
    path = PurePosixPath(name)
    return (
        package_id == "Zaldaryon.Pharos.Cli"
        and len(path.parts) == 5
        and path.parts[:3] == ("tools", "net10.0", "any")
        and path.parts[3] in CLI_RESOURCE_CULTURES
        and path.parts[4] in CLI_RESOURCE_ASSEMBLIES
    )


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

            package_id, package_version = _package_metadata(archive, package_path)
            symbol_package = package_path.suffix == ".snupkg"
            package_files = _expected_files(package_id, package_version, symbol_package)
            if package_files is None:
                return [f"unknown {'symbol ' if symbol_package else ''}package ID: {package_id}"]

            expected = {f"{package_id}.nuspec", *package_files, "_rels/.rels", "[Content_Types].xml"}
            if not symbol_package:
                expected.update(("README.md", ICON_PATH))
            metadata_pattern = COMMON_PATTERNS[3]
            sbom_present = SBOM_PATH in names
            if sbom_present and not symbol_package:
                expected.add(SBOM_PATH)
            if require_sbom and not sbom_present:
                errors.append(f"missing embedded SBOM: {SBOM_PATH}")

            for name in names:
                if (
                    name in expected
                    or fnmatch.fnmatchcase(name, metadata_pattern)
                    or _is_optional_package_file(package_id, name)
                ):
                    continue
                errors.append(f"unexpected package file: {name}")

            required_files = [f"{package_id}.nuspec", "_rels/.rels", "[Content_Types].xml", *package_files]
            if not symbol_package:
                required_files.extend(("README.md", ICON_PATH))
            for required in required_files:
                if required not in names:
                    errors.append(f"missing required package file: {required}")

            if game_install is not None:
                if not game_install.is_dir():
                    errors.append(f"Vintage Story install does not exist: {game_install}")
                else:
                    game_files = [path for path in game_install.iterdir() if path.is_file()]
                    game_library = game_install / "Lib"
                    if game_library.is_dir():
                        game_files.extend(path for path in game_library.iterdir() if path.is_file())
                    game_hashes: dict[str, set[bytes]] = {}
                    for game_file in game_files:
                        if game_file.name == "Newtonsoft.Json.dll":
                            continue
                        digest = hashlib.sha256(game_file.read_bytes()).digest()
                        game_hashes.setdefault(game_file.name, set()).add(digest)
                    offending = sorted(
                        name
                        for name in names
                        if PurePosixPath(name).name in game_hashes
                        and hashlib.sha256(archive.read(name)).digest() in game_hashes[PurePosixPath(name).name]
                    )
                    if offending:
                        errors.append("package contains Vintage Story install files: " + ", ".join(offending))
            return errors
    except (BadZipFile, OSError, ET.ParseError, ValueError) as error:
        return [str(error)]


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("package", type=Path)
    parser.add_argument("--require-sbom", action="store_true")
    parser.add_argument("--game-install", type=Path, help="reject files copied from the Vintage Story install")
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
