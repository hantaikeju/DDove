"""Check SDK isolation without running a real SDK or modifying the machine."""
import os
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[3] / "Tools"))
import dotnet11
import leanclr


class SdkTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        (self.root / "dotnet.exe").touch()
        env = patch.dict(os.environ, {
            "ProgramFiles": temp.name,
            "DDOVE_LEAN_DOTNET": temp.name,
            "DDoveUseNet11": "1",
            "MSBuildSDKsPath": "sdk11",
            "DOTNET_HOST_PATH": "dotnet11",
            "DOTNET_ROLL_FORWARD": "LatestMajor",
            "DOTNET_ROOT": "sdk11",
            "DOTNET_ROOT_X64": "sdk11",
        })
        env.start()
        self.addCleanup(env.stop)

    def test_reject_incomplete_install(self):
        with self.assertRaisesRegex(SystemExit, "Incomplete SDK"):
            dotnet11.verify_layout(self.root)

    def test_release_process_does_not_inherit_editor_sdk(self):
        with patch.object(leanclr.subprocess, "check_output", return_value="10.0.300\n"):
            leanclr.select_compatibility_sdk()
        for name in ("DOTNET_HOST_PATH", "DDoveUseNet11", "MSBuildSDKsPath", "DOTNET_ROLL_FORWARD"):
            self.assertNotIn(name, os.environ)
        self.assertEqual(os.environ["DDoveLeanCLR"], "1")
        self.assertEqual(os.environ["DOTNET_ROOT"], str(self.root))
        self.assertEqual(os.environ["DOTNET_ROOT_X64"], str(self.root))
        self.assertEqual(os.environ["PATH"].split(os.pathsep)[0], str(self.root))

    def test_wrong_sdk_fails_before_publish(self):
        with patch.object(leanclr.subprocess, "check_output", return_value="11.0.101"):
            with self.assertRaisesRegex(SystemExit, "requires SDK 10"):
                leanclr.select_compatibility_sdk()
