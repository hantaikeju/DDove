"""Version switches must select one SDK and one complete publication profile."""
import json
import os
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[3] / "Tools"))
import dotnet11
import leanclr
import versions


class VersionTests(unittest.TestCase):
    def test_default_development_and_publication_use_net10(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "versions.json"
            for invalid in (False, True):
                if invalid:
                    path.write_text("bad")
                profile = versions.describe(path)["current"]
                self.assertEqual((profile["development"], profile["release"]), ("10", "10"))
            self.assertEqual(path.read_text(), "bad")
        for command in versions.commands(versions.Selection(), "publish", "all"):
            self.assertEqual(command[2:4], ["--net", "10"])
        with patch.object(versions.leanclr, "sdk10_environment", return_value=({}, "10.0.300")), \
                patch.object(versions, "launch_editor") as launch, patch.object(versions.dotnet11, "install") as sdk11:
            versions.execute(versions.Selection(), "editor", Path("project.godot"))
            launch.assert_called_once_with(Path("project.godot"), {}, "10")
            sdk11.assert_not_called()

    def test_local_round_trip_and_reject_stale_settings(self):
        with tempfile.TemporaryDirectory() as tmp:
            file = Path(tmp) / "versions.json"
            self.assertEqual(versions.load(file), versions.Selection("10", "10"))
            selected = versions.Selection("11", "10")
            selected.save(file)
            self.assertEqual(versions.load(file), selected)
            for data in [{"engine": "4.9", "development": "11", "release": "11"},
                         {"engine": selected.engine, "development": "11", "release": "12"}, {}, []]:
                file.write_text(json.dumps(data))
                with self.assertRaises(ValueError):
                    versions.load(file)

    def test_desktop_profiles_use_cli_rules_and_do_not_overwrite_invalid_settings(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "versions.json"
            path.write_text("bad")
            data = versions.describe(path)
            self.assertTrue(data["error"])
            self.assertEqual(path.read_text(), "bad")
            versions.Selection("10", "11").save(path)
            data = versions.describe(path)
            self.assertEqual(data["error"], "")
            self.assertEqual(data["current"]["development"], "10")
            self.assertEqual(data["current"]["release"], "11")
            self.assertEqual(data["samples"], versions.SAMPLES)
            self.assertEqual(len(data["profiles"]), 4)
            for key, profile in data["profiles"].items():
                selection = versions.Selection(*key.split("/"))
                self.assertEqual(profile["output"], str(selection.output))
                self.assertEqual(profile["notice"], selection.notice)

    def test_release_does_not_follow_development(self):
        for dev in ("10", "11"):
            for release in ("10", "11"):
                prefs = versions.Selection(dev, release)
                self.assertEqual("不一致" in prefs.notice, dev != release)
                commands = versions.commands(prefs, "publish", "all")
                self.assertEqual([cmd[4:] for cmd in commands], [[], ["--assets"], ["--luban"]])
                for cmd in commands:
                    self.assertEqual(cmd[1:4], [versions.BUILDER, "--net", release])
                runtime, = versions.commands(prefs, "runtime", "basic")
                self.assertEqual("--lean" in runtime, release == "11")
                self.assertEqual(prefs.output.parent.name.endswith("11"), release == "11")
        self.assertIn("未经", versions.Selection("10", "11").notice)

    def test_child_environment_uses_only_selected_sdk(self):
        with tempfile.TemporaryDirectory() as tmp, patch.dict(os.environ, {
            "DDOVE_LEAN_DOTNET": tmp, "DDOVELEANTARGET": "net11.0", "DDOVELEANCLR": "1",
            "DDOVEUSENET11": "1", "MSBUILDSDKSPATH": "old", "DOTNET_HOST_PATH": "old"
        }):
            (Path(tmp) / "dotnet.exe").touch()
            with patch.object(leanclr.subprocess, "check_output", return_value="10.0.300"):
                ten, _ = leanclr.sdk10_environment()
            with patch.object(dotnet11, "verify_layout"), patch.object(
                    dotnet11.subprocess, "check_output", return_value=dotnet11.VERSION):
                eleven = dotnet11.install()
            for env in (ten, eleven):
                keys = {key.upper() for key in env}
                self.assertFalse(keys & {"DDOVELEANTARGET", "DDOVELEANCLR", "MSBUILDSDKSPATH", "DOTNET_HOST_PATH"})
                self.assertEqual(env["PATH"].split(os.pathsep)[0], env["DOTNET_ROOT"])
            self.assertFalse(any(key.upper() == "DDOVEUSENET11" for key in ten))
            self.assertEqual(eleven["DDoveUseNet11"], "1")
            self.assertEqual(os.environ["DDOVELEANTARGET"], "net11.0")

    def test_editor_does_not_open_when_target_does_not_match(self):
        with tempfile.TemporaryDirectory() as tmp:
            project = Path(tmp) / "project.godot"
            project.touch()
            project.with_suffix(".csproj").touch()
            with patch.object(versions.godot, "install", return_value=Path(tmp) / "editor.exe"), patch.object(
                    versions.subprocess, "check_output", side_effect=[versions.godot.VERSION, "net10.0"]), patch.object(
                    versions.subprocess, "Popen") as launch:
                with self.assertRaises(ValueError):
                    versions.launch_editor(project, {"DOTNET_ROOT": tmp}, "11")
                launch.assert_not_called()
