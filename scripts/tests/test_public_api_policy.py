from __future__ import annotations

import unittest
import xml.etree.ElementTree as ET
from pathlib import Path


REPO_ROOT = Path(__file__).resolve().parents[2]
RELEASED_CODE_PROJECTS = {
    "Zaldaryon.Pharos": "0.8.0",
    "Zaldaryon.Pharos.Bridge": "0.8.0",
    "Zaldaryon.Pharos.XUnit": "0.8.0",
    "Zaldaryon.Pharos.XUnit.V3": "0.8.0-preview",
    "Zaldaryon.Pharos.Verify": "0.8.0",
    "Zaldaryon.Pharos.AtlasCompat": "0.8.0",
    "Zaldaryon.Pharos.Cli": "0.8.0",
}
RELEASED_LIBRARY_PROJECTS = set(RELEASED_CODE_PROJECTS) - {"Zaldaryon.Pharos.Cli"}
# Packages not released yet: no baseline to validate their API against until their first release,
# when they move to RELEASED_CODE_PROJECTS and drop PharosFirstRelease.
FIRST_RELEASE_PROJECTS = {
    "Zaldaryon.Pharos.NUnit": "0.8.0-preview",
    "Zaldaryon.Pharos.MSTest": "0.8.0-preview",
    "Zaldaryon.Pharos.TUnit": "0.8.0-preview",
}


def project_properties(path: Path) -> dict[str, str]:
    root = ET.parse(path).getroot()
    return {
        element.tag: (element.text or "").strip()
        for element in root.iter()
        if element.tag in {"IsPackable", "PackageType", "PackageId"} and element.get("Condition") is None
    }


class PublicApiPolicyTests(unittest.TestCase):
    def test_each_packable_code_package_has_shipped_and_unshipped_inventories(self) -> None:
        projects = sorted((REPO_ROOT / "src").glob("*/Zaldaryon.Pharos*.csproj"))
        packable_code = {}
        for project in projects:
            properties = project_properties(project)
            if properties.get("IsPackable") != "true" or properties.get("PackageType") == "Template":
                continue

            package_id = properties["PackageId"]
            packable_code[package_id] = project.parent
            for inventory in ("PublicAPI.Shipped.txt", "PublicAPI.Unshipped.txt"):
                contents = (project.parent / inventory).read_text()
                self.assertTrue(contents.startswith("#nullable enable\n"), f"{package_id}/{inventory}")

        self.assertEqual(set(RELEASED_CODE_PROJECTS) | set(FIRST_RELEASE_PROJECTS) | {"Zaldaryon.Pharos.Analyzers"}, set(packable_code))

    def test_only_unreleased_packages_skip_package_validation(self) -> None:
        targets = (REPO_ROOT / "src/Directory.Build.targets").read_text()
        self.assertIn("'$(PharosFirstRelease)' != 'true'", targets)
        for project in sorted((REPO_ROOT / "src").glob("*/Zaldaryon.Pharos*.csproj")):
            package_id = project_properties(project).get("PackageId", project.stem)
            first_release = "<PharosFirstRelease>true</PharosFirstRelease>" in project.read_text()
            self.assertEqual(package_id in FIRST_RELEASE_PROJECTS, first_release, package_id)
            if package_id in FIRST_RELEASE_PROJECTS:
                self.assertIn(f"<Version>{FIRST_RELEASE_PROJECTS[package_id]}</Version>", project.read_text())

    def test_analyzer_and_compatibility_baselines_are_enforced(self) -> None:
        targets = (REPO_ROOT / "src/Directory.Build.targets").read_text()
        editorconfig = (REPO_ROOT / ".editorconfig").read_text()

        self.assertIn('Include="Microsoft.CodeAnalysis.PublicApiAnalyzers" Version="5.6.0"', targets)
        self.assertIn("PackageValidationBaselineName", targets)
        self.assertIn("'$(AssemblyName)' == 'Zaldaryon.Pharos.XUnit'", targets)
        self.assertIn("'$(AssemblyName)' == 'Zaldaryon.Pharos.XUnit.V3'", targets)
        self.assertIn("<EnablePackageValidation", targets)
        self.assertIn("0.8.0-preview</PackageValidationBaselineVersion>", targets)
        self.assertIn("0.8.0</PackageValidationBaselineVersion>", targets)
        self.assertIn("ApiCompatEnableRuleAttributesMustMatch>true", targets)
        self.assertIn("ApiCompatEnableRuleCannotChangeParameterName>true", targets)
        excluded_attributes = (REPO_ROOT / "src/ApiCompatExcludedAttributes.txt").read_text()
        self.assertIn("System.Runtime.CompilerServices.AsyncStateMachineAttribute", excluded_attributes)
        self.assertIn("System.Runtime.CompilerServices.NullableAttribute", excluded_attributes)
        self.assertIn("System.Runtime.CompilerServices.NullableContextAttribute", excluded_attributes)
        self.assertIn("T:Zaldaryon.Pharos.XUnit.V3.ClientServerScenarioAttribute", excluded_attributes)
        self.assertIn("T:System.ObsoleteAttribute", excluded_attributes)
        versioning = (REPO_ROOT / "docs/versioning.md").read_text()
        self.assertIn("compiler-supplied `CallerFilePath`", versioning)
        self.assertIn("System.ObsoleteAttribute", versioning)
        self.assertIn("scripts/check_deprecations.py", versioning)
        self.assertIn("dotnet_public_api_analyzer.require_api_files = true", editorconfig)
        self.assertIn("dotnet_diagnostic.RS0016.severity = error", editorconfig)
        self.assertIn("dotnet_diagnostic.RS0017.severity = error", editorconfig)

    def test_ci_validates_libraries_and_builds_the_cli_tool(self) -> None:
        workflow = (REPO_ROOT / ".github/workflows/ci.yml").read_text()
        self.assertIn("- name: Validate package API compatibility", workflow)
        self.assertIn("PharosVersion: 0.8.1-ci.${{ github.run_id }}.${{ github.run_attempt }}", workflow)
        self.assertIn("pharos-version: 0.8.1-ci.${{ github.run_id }}.${{ github.run_attempt }}", workflow)
        self.assertLess(
            workflow.index("- name: Validate package API compatibility"),
            workflow.index("- name: Build and install Pharos CLI"),
        )
        for package_id in RELEASED_LIBRARY_PROJECTS:
            project_path = f"src/{package_id}/{package_id}.csproj"
            self.assertIn(project_path, workflow)
        self.assertIn("src/Zaldaryon.Pharos.Cli/Zaldaryon.Pharos.Cli.csproj", workflow)

    def test_csharp_and_public_api_files_keep_lf_line_endings(self) -> None:
        attributes = (REPO_ROOT / ".gitattributes").read_text()
        self.assertIn("*.cs text eol=lf", attributes)
        self.assertIn("PublicAPI.*.txt text eol=lf", attributes)


if __name__ == "__main__":
    unittest.main()
