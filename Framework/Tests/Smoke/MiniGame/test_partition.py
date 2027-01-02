"""Validate PCK lifetime boundaries without shipping any art."""
import json
from pathlib import Path
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[4] / "Tools"))
from minigame_packs import partition


class PackReferences(unittest.TestCase):
    def test_scene_boot_and_pinned_dependencies(self):
        with tempfile.TemporaryDirectory() as tmp:
            stage = Path(tmp)
            (stage / ".leanclr").mkdir()
            (stage / ".leanclr/manifest.json").write_text(json.dumps(dict(target="wasm", pointer_bits=32)))
            (stage / "project.godot").write_text('[application]\nrun/main_scene="res://Boot.tscn"')
            (stage / "Boot.tscn").touch()
            (stage / "Session.tscn").touch()
            (stage / "Font.tres").touch()
            font = '[ext_resource type="Font" path="res://Font.tres" id="font"]'
            (stage / "Page.tscn").write_text(font)
            shared = "res://Session.tscn"
            groups = [[shared, "res://Font.tres"], ["res://Page.tscn"]]
            with self.assertRaisesRegex(ValueError, "startup scene"):
                partition(stage, [["res://Boot.tscn"]])
            with self.assertRaisesRegex(ValueError, "separately unloadable"):
                partition(stage, groups)
            with self.assertRaisesRegex(ValueError, "shared session"):
                partition(stage, groups, shared="res://Missing.tscn")
            boot, parts = partition(stage, groups, shared=shared)
            self.assertEqual(boot, {"Boot.tscn", "project.godot", ".leanclr/manifest.json"})
            self.assertEqual(parts[1][1], {"Page.tscn"})
            (stage / "Boot.tscn").write_text(font)
            with self.assertRaisesRegex(ValueError, "separately unloadable"):
                partition(stage, groups, shared=shared)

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
