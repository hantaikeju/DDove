"""Ensure tool paths work independently of a developer's local installation."""
import json
import os
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[3] / "Tools"))
import tool_paths


class ToolPathTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.config = self.root / "paths.json"

    def test_relative_paths_priority_and_repeat_activation(self):
        for folder in ["工具 A/Scripts", "Node", "more", "system"]:
            (self.root / folder).mkdir(parents=True)
        python = self.root / "工具 A/python.exe"
        python.touch()
        (self.root / "Node/node.exe").touch()
        self.config.write_text(json.dumps({
            "python": "工具 A/python.exe", "node": "Node/node.exe", "path": ["more", "Node"]
        }, ensure_ascii=False), encoding="utf-8-sig")
        original = {"PATH": str(self.root / "system")}
        result = tool_paths.environment(original, self.config, root=self.root, strict=True)
        self.assertEqual(original, {"PATH": str(self.root / "system")})
        self.assertEqual(result["DDOVE_PYTHON"], str(python))
        self.assertEqual(result["PATH"].split(os.pathsep), [str(self.root / name) for name in
                         ["工具 A", "Node", "工具 A/Scripts", "more", "system"]])
        self.assertEqual(result, tool_paths.environment(result, self.config, root=self.root))

    def test_no_node_required_and_init_preserves_manual_choices(self):
        with patch.object(tool_paths, "CONFIG", self.config), patch.object(tool_paths.shutil, "which", return_value=None):
            tool_paths.initialize()
            self.assertEqual(json.loads(self.config.read_text(encoding="utf-8"))["node"], "")
            self.config.write_text('{"path": []}')
            tool_paths.initialize()
            self.assertEqual(self.config.read_text(), '{"path": []}')
        result = tool_paths.environment({}, self.config, root=self.root, strict=True)
        self.assertEqual(result["DDOVE_PYTHON"], sys.executable)

    def test_invalid_settings_are_reported(self):
        for data in [{"python": "missing/python.exe"}, {"node": "missing/node.exe"},
                     {"path": "not an array"}, {"path": [""]}, {"path": ["missing"]}, {"pah": []}]:
            with self.subTest(data=data):
                self.config.write_text(json.dumps(data))
                with self.assertRaises(ValueError):
                    tool_paths.environment({}, self.config, root=self.root, strict=True)
