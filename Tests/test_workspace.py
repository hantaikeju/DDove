"""Offline regression tests. Operate exclusively on throwaway repositories."""
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest


class LayoutTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        tmp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(tmp.cleanup)
        cls.base = Path(tmp.name)
        source = Path(__file__).resolve().parents[1]
        cls.repo = cls.base / "DDove"
        cls.game = cls.base / "Demo"
        cls.tool = cls.repo / "Tools/workspace.py"
        # Use tracked files only, excluding machine paths and any installed SDKs.
        names = subprocess.check_output(
            ["git", "-C", str(source), "ls-files", "-z"]).decode().split("\0")
        for name in filter(None, names):
            if name.startswith(("Engine/", "ThirdParty/")) and not name.endswith(".gitkeep"):
                continue
            path = cls.repo / name
            path.parent.mkdir(exist_ok=True, parents=True)
            if (source / name).is_file():
                shutil.copyfile(source / name, path)
        shutil.copytree(cls.repo / "Templates/Game", cls.game)
        for directory in [cls.repo, cls.game]:
            subprocess.run(["git", "init", "-q", "-b", "main"], cwd=directory, check=True)
        subprocess.run(["git", "add", "."], cwd=cls.repo, check=True)
        subprocess.run(["git", "-c", "user.name=Test", "-c", "user.email=test@example.invalid",
                        "commit", "-qm", "fixture"], cwd=cls.repo, check=True)
        cls.lock = cls.game / "DDove.lock"
        cls.head = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=cls.repo).strip()

    def execute(self, action, expected=0):
        result = subprocess.run([sys.executable, str(self.tool), action, str(self.game)],
                                capture_output=True, cwd=self.base)
        self.assertEqual(result.returncode, expected, result.stderr.decode(errors="replace"))

    def test_prepare_is_idempotent(self):
        self.execute("prepare")
        self.execute("prepare")
        for name in ["Engine/Godot", "Engine/LeanCLR", "ThirdParty/Fantasy", "Output"]:
            self.assertTrue((self.repo / name).is_dir())
        self.assertTrue((self.game / "Output").is_dir())

    def test_pin_and_drift(self):
        self.execute("pin")
        self.assertEqual(self.lock.read_bytes().strip(), self.head)
        self.execute("check")
        previous = b"0" * 40
        self.lock.write_bytes(previous)
        self.execute("check", 1)
        self.assertEqual(self.lock.read_bytes(), previous)

    def test_dirty_pin_and_broken_link(self):
        self.lock.write_bytes(self.head)
        page = self.repo / "Knowledge/index.md"
        old = page.read_bytes()
        try:
            page.write_bytes(old + b"\n[example](missing.md)\n")
            self.execute("check", 1)
            page.write_bytes(old + b"\nExtra text\n")
            self.execute("check")
            self.lock.write_bytes(b"")
            self.execute("pin", 1)
            self.assertEqual(self.lock.read_bytes(), b"")
        finally:
            page.write_bytes(old)
