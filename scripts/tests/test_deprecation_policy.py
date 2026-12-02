from __future__ import annotations

import unittest
import xml.etree.ElementTree as ET
from pathlib import Path


REPO_ROOT = Path(__file__).resolve().parents[2]


def project_properties(path: Path) -> dict[str, str]:
    root = ET.parse(path).getroot()
    return {
        element.tag: (element.text or "").strip()
        for element in root.iter()
        if element.tag in {"PackageId", "Version"}
    }


class DeprecationPolicyTests(unittest.TestCase):
    def test_policy_documents_api_and_package_lifecycles(self) -> None:
        policy = (REPO_ROOT / "docs/deprecation.md").read_text()
        for phrase in (
            "PHAROSOBS###",
            "at least one minor release",
            "only in a major release",
            "APIs deprecated before 1.0 are scheduled for removal in 1.0",
            "issue #287",
            "12 months after the 1.0 release",
            "Zaldaryon.Pharos.XUnit.V2",
            "NuGet deprecation metadata",
        ):
            self.assertIn(phrase, policy)

    def test_xunit_v3_docs_match_the_shipped_preview_package(self) -> None:
        v2 = project_properties(REPO_ROOT / "src/Zaldaryon.Pharos.XUnit/Zaldaryon.Pharos.XUnit.csproj")
        v3 = project_properties(REPO_ROOT / "src/Zaldaryon.Pharos.XUnit.V3/Zaldaryon.Pharos.XUnit.V3.csproj")
        migration = (REPO_ROOT / "docs/xunit-v3.md").read_text()
        support = (REPO_ROOT / "docs/policies/support.md").read_text()

        self.assertEqual("Zaldaryon.Pharos.XUnit", v2["PackageId"])
        self.assertEqual("0.8.0", v2["Version"])
        self.assertEqual("Zaldaryon.Pharos.XUnit.V3", v3["PackageId"])
        self.assertEqual("0.8.0-preview", v3["Version"])
        self.assertIn(f'<PackageReference Include="{v2["PackageId"]}" Version="{v2["Version"]}" />', migration)
        self.assertIn(f'<PackageReference Include="{v3["PackageId"]}" Version="{v3["Version"]}" />', migration)
        self.assertIn("xUnit v3 package is preview", support)
        self.assertNotRegex(migration, r"\|\s*0\.8\.x\s*\|\s*Stable\s*\|")

    def test_policy_links_are_present_in_release_and_xunit_docs(self) -> None:
        versioning = (REPO_ROOT / "docs/versioning.md").read_text()
        migration = (REPO_ROOT / "docs/xunit-v3.md").read_text()
        support = (REPO_ROOT / "docs/policies/support.md").read_text()
        self.assertIn("[deprecation policy](deprecation.md)", versioning)
        self.assertIn("[deprecation policy](deprecation.md)", migration)
        self.assertIn("[deprecation policy](../deprecation.md)", support)
        self.assertTrue((REPO_ROOT / "docs/deprecation.md").is_file())


if __name__ == "__main__":
    unittest.main()
