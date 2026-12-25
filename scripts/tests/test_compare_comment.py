from __future__ import annotations

import importlib.util
import json
import os
import subprocess
import sys
import tempfile
import textwrap
import unittest
import urllib.error
from pathlib import Path


REPO_ROOT = Path(__file__).resolve().parents[2]
ACTION = REPO_ROOT / ".github" / "actions" / "compare-comment"
SPEC = importlib.util.spec_from_file_location("post_comment", ACTION / "post_comment.py")
post_comment = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(post_comment)


class FakeGitHub:
    def __init__(self, comments=(), error=None):
        self.comments = list(comments)
        self.error = error
        self.writes = []

    def __call__(self, method, url, payload=None):
        if method == "GET":
            page = int(url.rsplit("page=", 1)[1])
            return self.comments[(page - 1) * 100:page * 100]
        if self.error:
            raise urllib.error.HTTPError(url, self.error, "denied", None, None)
        self.writes.append((method, url, payload))
        return {}


class CompareCommentTests(unittest.TestCase):
    def run_action(self, fake, event={"pull_request": {"number": 7}}):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            (root / "comment.md").write_text("verdict\n", encoding="utf-8")
            (root / "event.json").write_text(json.dumps(event), encoding="utf-8")
            code = post_comment.main(
                [str(root / "comment.md")],
                {
                    "GITHUB_STEP_SUMMARY": str(root / "summary.md"),
                    "GITHUB_EVENT_PATH": str(root / "event.json"),
                    "GITHUB_REPOSITORY": "owner/repo",
                    "GITHUB_TOKEN": "t",
                },
                fake,
            )
            return code, (root / "summary.md").read_text(encoding="utf-8")

    def test_creates_the_comment_and_writes_the_summary(self):
        fake = FakeGitHub()
        code, summary = self.run_action(fake)
        self.assertEqual(0, code)
        self.assertIn("verdict", summary)
        self.assertEqual("POST", fake.writes[0][0])
        self.assertTrue(fake.writes[0][2]["body"].startswith(post_comment.marker("default")))

    def test_updates_only_the_bots_own_comment_on_any_page(self):
        tag = post_comment.marker("default")
        others = [{"id": i, "user": {"type": "User"}, "body": tag} for i in range(100)]
        fake = FakeGitHub(others + [{"id": 500, "user": {"type": "Bot"}, "body": tag + "\nold"}])
        self.run_action(fake)
        self.assertEqual("PATCH", fake.writes[0][0])
        self.assertTrue(fake.writes[0][1].endswith("/issues/comments/500"))

    def test_a_fork_without_permission_keeps_the_summary(self):
        code, summary = self.run_action(FakeGitHub(error=403))
        self.assertEqual(0, code)
        self.assertIn("verdict", summary)

    def test_a_server_error_is_not_hidden(self):
        with self.assertRaises(urllib.error.HTTPError):
            self.run_action(FakeGitHub(error=500))

    def test_the_action_never_interpolates_inputs_into_a_script(self):
        text = (ACTION / "action.yml").read_text(encoding="utf-8")
        for block in text.split("run:")[1:]:
            script = block.split("\n    - name:")[0]
            self.assertNotIn("${{", script)


@unittest.skipIf(sys.platform == "win32", "needs a POSIX shell and an executable stub")
class CompareStepTests(unittest.TestCase):
    """Runs the Compare step the way GitHub runs `shell: bash`, against a stub `pharos`."""

    def run_step(self, status: int):
        text = (ACTION / "action.yml").read_text(encoding="utf-8")
        block = text.split("      run: |\n", 1)[1].split("\n    - name:", 1)[0]
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            stub = root / "pharos"
            stub.write_text(f"#!/bin/sh\nexit {status}\n", encoding="utf-8")
            stub.chmod(0o755)
            script = root / "step.sh"
            script.write_text(textwrap.dedent(block), encoding="utf-8")
            env = {
                "PATH": f"{root}{os.pathsep}{os.environ['PATH']}",
                "RUNNER_TEMP": directory,
                "GITHUB_OUTPUT": str(root / "output"),
                "TEST_PROJECT": "tests/Mod.Tests",
                "BASELINE": "main",
                "REPEAT": "5",
                **dict.fromkeys(
                    ["COMPARISON_JSON", "FILTER", "BUDGETS", "TESTBED", "REPORT_URL",
                     "DASHBOARD_URL", "PHAROS_TOOL_VERSION"], ""),
            }
            result = subprocess.run(
                ["bash", "--noprofile", "--norc", "-eo", "pipefail", str(script)],
                env=env, capture_output=True, text=True, check=False)
            output = root / "output"
            return result.returncode, output.read_text(encoding="utf-8") if output.exists() else ""

    def test_over_budget_still_produces_the_comment(self):
        code, output = self.run_step(1)
        self.assertEqual(0, code)
        self.assertIn("comment=", output)
        self.assertIn("over-budget=1", output)

    def test_error_fails_the_step(self):
        code, output = self.run_step(2)
        self.assertEqual(2, code)
        self.assertEqual("", output)


class ModWorkflowHistoryTests(unittest.TestCase):
    def test_history_cache_is_separate_for_each_call_of_one_run(self):
        text = (REPO_ROOT / ".github" / "workflows" / "mod-ci.yml").read_text(encoding="utf-8")
        step = text.split("- name: Restore metric history", 1)[1].split("- name:", 1)[0]
        lines = dict(line.strip().split(": ", 1) for line in step.splitlines() if "key" in line)
        for name in ("matrix.os", "matrix.vs", "matrix.build", "inputs.test-project", "inputs.artifact-name"):
            self.assertIn("${{ " + name + " }}", lines["restore-keys"])
        self.assertTrue(lines["key"].startswith(lines["restore-keys"]))


if __name__ == "__main__":
    unittest.main()
