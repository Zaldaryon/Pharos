from __future__ import annotations

import importlib.util
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET
import zipfile
from pathlib import Path


SCRIPT_ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(SCRIPT_ROOT))


def load_script(name: str):
    spec = importlib.util.spec_from_file_location(name, SCRIPT_ROOT / name)
    if spec is None or spec.loader is None:
        raise RuntimeError(f"cannot load {name}")
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


contents = load_script("check_package_contents.py")
compare = load_script("compare-package-contents.py")
sbom = load_script("embed-package-sbom.py")


class PackageContentsTests(unittest.TestCase):
    def create_package(self, path: Path, extra: tuple[str, bytes] | None = None, include_sbom: bool = False) -> None:
        package_id = "Zaldaryon.Pharos"
        entries = {
            "_rels/.rels": b"<Relationships />",
            f"{package_id}.nuspec": (
                f"<package><metadata><id>{package_id}</id><version>0.8.0</version></metadata></package>".encode()
            ),
            "lib/net10.0/Zaldaryon.Pharos.dll": b"assembly",
            "README.md": b"Pharos",
            contents.ICON_PATH: b"\x89PNG",
            "[Content_Types].xml": b'<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types" />',
            "package/services/metadata/core-properties/123.psmdcp": b"<metadata />",
        }
        if include_sbom:
            entries[contents.SBOM_PATH] = b'{"spdxVersion":"SPDX-2.2"}'
        if extra is not None:
            entries[extra[0]] = extra[1]
        with zipfile.ZipFile(path, "w") as archive:
            for name, data in entries.items():
                archive.writestr(name, data)

    def create_cli_package(self, path: Path, extra: tuple[str, bytes] | None = None) -> None:
        package_id = "Zaldaryon.Pharos.Cli"
        entries = {
            "_rels/.rels": b"<Relationships />",
            f"{package_id}.nuspec": (
                f"<package><metadata><id>{package_id}</id><version>0.8.0</version></metadata></package>".encode()
            ),
            "README.md": b"Pharos CLI",
            contents.ICON_PATH: b"\x89PNG",
            "[Content_Types].xml": b'<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types" />',
            "package/services/metadata/core-properties/123.psmdcp": b"<metadata />",
        }
        entries.update({name: b"package dependency" for name in contents.PACKAGE_FILES[package_id]})
        if extra is not None:
            entries[extra[0]] = extra[1]
        with zipfile.ZipFile(path, "w") as archive:
            for name, data in entries.items():
                archive.writestr(name, data)

    def create_xunit_transition_package(self, path: Path, package_id: str, package_version: str) -> None:
        entries = {
            "_rels/.rels": b"<Relationships />",
            f"{package_id}.nuspec": (
                f"<package><metadata><id>{package_id}</id><version>{package_version}</version></metadata></package>".encode()
            ),
            "README.md": b"Pharos xUnit integration",
            contents.ICON_PATH: b"\x89PNG",
            "[Content_Types].xml": b'<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types" />',
            "package/services/metadata/core-properties/123.psmdcp": b"<metadata />",
        }
        for name in contents._expected_files(package_id, package_version, symbol_package=False) or ():
            entries[name] = b"package file"
        with zipfile.ZipFile(path, "w") as archive:
            for name, data in entries.items():
                archive.writestr(name, data)

    def test_package_with_expected_files_and_embedded_sbom_passes(self) -> None:
        with tempfile.TemporaryDirectory() as temporary_directory:
            package = Path(temporary_directory) / "Zaldaryon.Pharos.0.8.0.nupkg"
            self.create_package(package, include_sbom=True)

            self.assertEqual([], contents.validate_package(package, require_sbom=True))

    def test_unexpected_game_assets_are_rejected(self) -> None:
        with tempfile.TemporaryDirectory() as temporary_directory:
            package = Path(temporary_directory) / "Zaldaryon.Pharos.0.8.0.nupkg"
            self.create_package(package, extra=("assets/world/blocktypes.json", b"{}"))

            self.assertIn("unexpected package file: assets/world/blocktypes.json", contents.validate_package(package))

    def test_cli_package_accepts_required_xunit_runner_runtime_dependencies(self) -> None:
        with tempfile.TemporaryDirectory() as temporary_directory:
            package = Path(temporary_directory) / "Zaldaryon.Pharos.Cli.0.8.0.nupkg"
            self.create_cli_package(package)

            self.assertEqual([], contents.validate_package(package))

    def test_cli_package_still_rejects_unlisted_runtime_dependencies(self) -> None:
        with tempfile.TemporaryDirectory() as temporary_directory:
            package = Path(temporary_directory) / "Zaldaryon.Pharos.Cli.0.8.0.nupkg"
            self.create_cli_package(package, extra=("tools/net10.0/any/Unexpected.dll", b"unexpected"))

            self.assertIn(
                "unexpected package file: tools/net10.0/any/Unexpected.dll",
                contents.validate_package(package),
            )

    def test_cli_package_accepts_roslyn_satellite_assemblies_in_known_cultures(self) -> None:
        with tempfile.TemporaryDirectory() as temporary_directory:
            package = Path(temporary_directory) / "Zaldaryon.Pharos.Cli.0.8.0.nupkg"
            self.create_cli_package(
                package,
                extra=("tools/net10.0/any/pt-BR/Microsoft.CodeAnalysis.resources.dll", b"localized resource"),
            )

            self.assertEqual([], contents.validate_package(package))

    def test_cli_package_rejects_roslyn_satellites_outside_known_culture_paths(self) -> None:
        with tempfile.TemporaryDirectory() as temporary_directory:
            package = Path(temporary_directory) / "Zaldaryon.Pharos.Cli.0.8.0.nupkg"
            self.create_cli_package(
                package,
                extra=("tools/net10.0/any/unknown/Microsoft.CodeAnalysis.resources.dll", b"unexpected"),
            )

            self.assertIn(
                "unexpected package file: tools/net10.0/any/unknown/Microsoft.CodeAnalysis.resources.dll",
                contents.validate_package(package),
            )

    def test_v1_xunit_id_contains_the_v3_assembly(self) -> None:
        with tempfile.TemporaryDirectory() as temporary_directory:
            package = Path(temporary_directory) / "Zaldaryon.Pharos.XUnit.1.0.0.nupkg"
            self.create_xunit_transition_package(package, "Zaldaryon.Pharos.XUnit", "1.0.0")

            self.assertEqual([], contents.validate_package(package))

    def test_v1_v2_package_id_contains_the_v2_assembly_and_analyzer(self) -> None:
        with tempfile.TemporaryDirectory() as temporary_directory:
            package = Path(temporary_directory) / "Zaldaryon.Pharos.XUnit.V2.1.0.0.nupkg"
            self.create_xunit_transition_package(package, "Zaldaryon.Pharos.XUnit.V2", "1.0.0")

            self.assertEqual([], contents.validate_package(package))

    def test_known_game_assemblies_are_rejected_even_inside_expected_package_paths(self) -> None:
        with tempfile.TemporaryDirectory() as temporary_directory:
            root = Path(temporary_directory)
            package = root / "Zaldaryon.Pharos.0.8.0.nupkg"
            game = root / "game"
            (game / "Lib").mkdir(parents=True)
            (game / "VintagestoryAPI.dll").write_bytes(b"game")
            self.create_package(package, extra=("lib/net10.0/VintagestoryAPI.dll", b"game"))

            errors = contents.validate_package(package, game_install=game)

            self.assertTrue(any("VintagestoryAPI.dll" in error for error in errors))

    def test_same_named_non_game_dependency_is_not_mistaken_for_a_copied_game_file(self) -> None:
        with tempfile.TemporaryDirectory() as temporary_directory:
            root = Path(temporary_directory)
            package = root / "Zaldaryon.Pharos.0.8.0.nupkg"
            game = root / "game"
            game.mkdir()
            (game / "Zaldaryon.Pharos.dll").write_bytes(b"game assembly with different bytes")
            self.create_package(package)

            self.assertEqual([], contents.validate_package(package, game_install=game))

    def test_path_traversal_is_rejected(self) -> None:
        with tempfile.TemporaryDirectory() as temporary_directory:
            package = Path(temporary_directory) / "Zaldaryon.Pharos.0.8.0.nupkg"
            self.create_package(package, extra=("../VintagestoryAPI.dll", b"game"))

            self.assertTrue(any("unsafe archive path" in error for error in contents.validate_package(package)))

    def test_required_package_files_cannot_be_missing(self) -> None:
        with tempfile.TemporaryDirectory() as temporary_directory:
            package = Path(temporary_directory) / "Zaldaryon.Pharos.0.8.0.nupkg"
            self.create_package(package)
            with zipfile.ZipFile(package) as source:
                entries = {name: source.read(name) for name in source.namelist() if name != "README.md"}
            with zipfile.ZipFile(package, "w") as output:
                for name, data in entries.items():
                    output.writestr(name, data)

            self.assertIn("missing required package file: README.md", contents.validate_package(package))

    def test_package_icon_cannot_be_missing(self) -> None:
        with tempfile.TemporaryDirectory() as temporary_directory:
            package = Path(temporary_directory) / "Zaldaryon.Pharos.0.8.0.nupkg"
            self.create_package(package)
            with zipfile.ZipFile(package) as source:
                entries = {name: source.read(name) for name in source.namelist() if name != contents.ICON_PATH}
            with zipfile.ZipFile(package, "w") as output:
                for name, data in entries.items():
                    output.writestr(name, data)

            self.assertIn(f"missing required package file: {contents.ICON_PATH}", contents.validate_package(package))

    def test_symbol_package_accepts_only_its_expected_pdb(self) -> None:
        with tempfile.TemporaryDirectory() as temporary_directory:
            package = Path(temporary_directory) / "Zaldaryon.Pharos.0.8.0.snupkg"
            entries = {
                "_rels/.rels": b"<Relationships />",
                "Zaldaryon.Pharos.nuspec": (
                    b"<package><metadata><id>Zaldaryon.Pharos</id><version>0.8.0</version></metadata></package>"
                ),
                "lib/net10.0/Zaldaryon.Pharos.pdb": b"symbols",
                "[Content_Types].xml": b"<Types />",
                "package/services/metadata/core-properties/123.psmdcp": b"<metadata />",
            }
            with zipfile.ZipFile(package, "w") as archive:
                for name, data in entries.items():
                    archive.writestr(name, data)

            self.assertEqual([], contents.validate_package(package))

            with zipfile.ZipFile(package, "a") as archive:
                archive.writestr("assets/world/blocktypes.json", b"{}")
            self.assertIn("unexpected package file: assets/world/blocktypes.json", contents.validate_package(package))


class PackageReproducibilityTests(unittest.TestCase):
    def create_package(self, path: Path, content: bytes, metadata_name: str, created: str) -> None:
        metadata = ET.Element("metadata")
        created_element = ET.SubElement(metadata, "created")
        created_element.text = created
        with zipfile.ZipFile(path, "w") as archive:
            relationships = (
                '<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">'
                '<Relationship Type="http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties" '
                f'Target="/package/services/metadata/core-properties/{metadata_name}.psmdcp" Id="R{metadata_name}" />'
                '</Relationships>'
            )
            archive.writestr("_rels/.rels", relationships)
            archive.writestr("lib/net10.0/Pharos.dll", content)
            archive.writestr(f"package/services/metadata/core-properties/{metadata_name}.psmdcp", ET.tostring(metadata))

    def test_generated_metadata_ids_and_timestamps_are_normalized(self) -> None:
        with tempfile.TemporaryDirectory() as temporary_directory:
            first = Path(temporary_directory) / "first"
            second = Path(temporary_directory) / "second"
            first.mkdir()
            second.mkdir()
            self.create_package(first / "Pharos.1.0.0.nupkg", b"same", "one", "2026-01-01T00:00:00Z")
            self.create_package(second / "Pharos.1.0.0.nupkg", b"same", "two", "2026-01-02T00:00:00Z")

            self.assertEqual([], compare.compare_directories(first, second))

    def test_rebuild_detects_changed_package_payload(self) -> None:
        with tempfile.TemporaryDirectory() as temporary_directory:
            first = Path(temporary_directory) / "first"
            second = Path(temporary_directory) / "second"
            first.mkdir()
            second.mkdir()
            self.create_package(first / "Pharos.1.0.0.nupkg", b"original", "one", "2026-01-01T00:00:00Z")
            self.create_package(second / "Pharos.1.0.0.nupkg", b"changed", "two", "2026-01-02T00:00:00Z")

            self.assertIn("Pharos.1.0.0.nupkg: package file names or contents differ", compare.compare_directories(first, second))


class SbomEmbeddingTests(unittest.TestCase):
    def test_sbom_is_embedded_without_changing_existing_package_files(self) -> None:
        with tempfile.TemporaryDirectory() as temporary_directory:
            package = Path(temporary_directory) / "Zaldaryon.Pharos.0.8.0.nupkg"
            sbom_file = Path(temporary_directory) / "manifest.spdx.json"
            PackageContentsTests().create_package(package)
            sbom_file.write_bytes(b'{"spdxVersion":"SPDX-2.2"}')
            with zipfile.ZipFile(package) as before:
                before_files = {name: before.read(name) for name in before.namelist()}

            sbom.rewrite_package_with_sbom(package, sbom_file)

            with zipfile.ZipFile(package) as after:
                after_files = {name: after.read(name) for name in after.namelist()}
            self.assertEqual(
                {name: data for name, data in before_files.items() if name != "[Content_Types].xml"},
                {
                    name: data
                    for name, data in after_files.items()
                    if name not in {contents.SBOM_PATH, "[Content_Types].xml"}
                },
            )
            content_types = ET.fromstring(after_files["[Content_Types].xml"])
            self.assertTrue(
                any(
                    element.attrib.get("PartName") == f"/{contents.SBOM_PATH}"
                    and element.attrib.get("ContentType") == "application/json"
                    for element in content_types
                )
            )
            self.assertEqual(sbom_file.read_bytes(), after_files[contents.SBOM_PATH])


class ReleaseWorkflowTests(unittest.TestCase):
    @staticmethod
    def job_block(workflow: str, job_name: str) -> str:
        import re

        match = re.search(rf"(?m)^  {re.escape(job_name)}:\s*$", workflow)
        if match is None:
            raise AssertionError(f"release workflow has no {job_name} job")
        next_job = re.search(r"(?m)^  [a-zA-Z0-9_-]+:\s*$", workflow[match.end() :])
        end = match.end() + next_job.start() if next_job else len(workflow)
        return workflow[match.start() : end]

    def test_package_build_has_no_publish_permissions(self) -> None:
        workflow = (SCRIPT_ROOT.parent / ".github/workflows/release.yml").read_text()
        package = self.job_block(workflow, "package")

        self.assertIn("    permissions:\n      contents: read", package)
        self.assertNotIn("id-token: write", package)
        self.assertNotIn("contents: write", package)

    def test_publisher_jobs_do_not_checkout_or_build_repository_code(self) -> None:
        workflow = (SCRIPT_ROOT.parent / ".github/workflows/release.yml").read_text()
        attest = self.job_block(workflow, "attest")
        nuget = self.job_block(workflow, "publish-nuget")
        release = self.job_block(workflow, "release")

        self.assertIn("attestations: write", attest)
        self.assertIn("artifact-metadata: write", attest)
        self.assertIn("id-token: write", attest)
        self.assertIn("attestations: read", nuget)
        self.assertIn("id-token: write", nuget)
        self.assertNotIn("contents: write", nuget)
        self.assertIn("contents: write", release)
        self.assertNotIn("id-token: write", release)
        for publisher in (attest, nuget, release):
            lowered = publisher.lower()
            self.assertNotIn("actions/checkout@", publisher)
            self.assertNotIn("scripts/", publisher)
            self.assertNotIn("dotnet build", lowered)
            self.assertNotIn("dotnet pack", lowered)

    def test_attest_action_is_pinned_to_a_full_commit_sha(self) -> None:
        import re

        workflow = (SCRIPT_ROOT.parent / ".github/workflows/release.yml").read_text()
        match = re.search(r"uses: actions/attest@([0-9a-f]+)", workflow)

        self.assertIsNotNone(match)
        self.assertEqual(40, len(match.group(1)))


if __name__ == "__main__":
    unittest.main()
