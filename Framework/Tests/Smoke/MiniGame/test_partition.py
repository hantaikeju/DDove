"""Validate PCK lifetime boundaries without shipping any art."""
import json
from pathlib import Path
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[4] / "Tools"))
from minigame_packs import partition


class PackReferences(unittest.TestCase):
    def test_text_dependency(self):
        with tempfile.TemporaryDirectory() as tmp:
            stage = Path(tmp)
            (stage / ".leanclr").mkdir()
            (stage / ".leanclr/manifest.json").write_text(json.dumps(dict(target="wasm", pointer_bits=32)))
            (stage / "project.godot").touch()
            (stage / "A.tres").write_text('[ext_resource type="Resource" path="res://B.tres" id="1"]')
            (stage / "B.tres").touch()
            a, b = "res://A.tres", "res://B.tres"
            for groups in ([[a], [b]], [[b]]):
                with self.assertRaisesRegex(ValueError, "separately unloadable"):
                    partition(stage, groups)
            for groups in ([[a, b]], [[a]]):
                partition(stage, groups)


if __name__ == "__main__":
    unittest.main()
