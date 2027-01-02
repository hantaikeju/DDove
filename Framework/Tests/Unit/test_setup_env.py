"""Offline safety and first-run tests for the workspace installer."""
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch
import zipfile

ROOT = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT / "Tools"))
import setup_env


class SetupTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)

    def test_bad_cache_is_rejected_without_extracting_or_overwriting(self):
        archive = self.root / "sdk.zip"
        archive.write_bytes(b"incomplete")
        with patch.object(setup_env, "CACHE", self.root):
            for method in (hashlib.sha256, hashlib.sha512):
                with self.assertRaises(ValueError):
                    setup_env.fetch(archive.name, [], method(b"valid").hexdigest())
                self.assertEqual(archive.read_bytes(), b"incomplete")
                valid = setup_env.fetch(archive.name, [], method(b"incomplete").hexdigest())
                self.assertEqual(valid, archive)

    def test_existing_install_is_preserved_and_windows_rename_is_retried(self):
        archive = self.root / "node.zip"
        with zipfile.ZipFile(archive, "w") as z:
            z.writestr("node/node.exe", b"new")
        target = self.root / "tools/node"
        rename = Path.rename
        calls = []
        def retry(path, dest):
            calls.append(path)
            if len(calls) == 1:
                raise PermissionError()
            return rename(path, dest)
        with patch.object(Path, "rename", retry), patch.object(setup_env.time, "sleep"):
            setup_env.unpack(archive, target, "node", "node.exe")
        self.assertEqual(len(calls), 2)
        self.assertEqual((target / "node.exe").read_bytes(), b"new")
        (target / "node.exe").write_bytes(b"mine")
        with self.assertRaises(ValueError):
            setup_env.unpack(archive, target, "node", "node.exe")
        self.assertEqual((target / "node.exe").read_bytes(), b"mine")

    def test_config_backup_and_repeat(self):
        file = self.root / "paths.json"
        file.write_text('{"path":["my tools"]}', encoding="utf-8")
        original = file.read_bytes()
        data = {"path":["my tools"], "python":"tools/python.exe"}
        setup_env.save_paths(file, data)
        self.assertEqual(file.with_suffix(".json.bak").read_bytes(), original)
        self.assertEqual(json.loads(file.read_text()), data)
        with patch.object(setup_env.tempfile, "NamedTemporaryFile", side_effect=AssertionError):
            setup_env.save_paths(file, data)

    @unittest.skipUnless(sys.platform == "win32", "Windows bootstrap")
    def test_check_needs_no_python_and_does_not_install(self):
        import shutil
        for folder in ("Launchers", "Environment", "Tools"):
            (self.root / folder).mkdir()
        for name in ("Launchers/Setup.exe", "Environment/toolchain.json", "Tools/setup_env.py"):
            shutil.copyfile(ROOT / name, self.root / name)
        result = subprocess.run([self.root / "Launchers/Setup.exe", "--check"], cwd=self.root,
                                env=dict(os.environ, PATH=os.environ["SystemRoot"] + r"\System32"), timeout=20)
        self.assertEqual(result.returncode, 1)
        self.assertIn("Python 3.10", (self.root / "Output/Setup.log").read_text("utf-8-sig"))
        self.assertFalse((self.root / ".local").exists())
        self.assertFalse((self.root / "Environment/Local").exists())
