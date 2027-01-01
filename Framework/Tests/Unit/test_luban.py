"""Exercise generation safety without installing Luban or contacting GitHub."""
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[3] / "Tools"))
import luban


class LubanTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.game = Path(tmp.name) / "sample game"
        self.client = self.game / "Client"
        self.client.mkdir(parents=True)
        (self.client / "project.godot").touch()
        (self.game / "Config").mkdir()
        (self.game / "Config/luban.conf").touch()
        self.code = self.client / "Generated/Luban"
        self.resource = self.client / "Assets/Config/Tables.tres"

    @staticmethod
    def fake_cli(cmd, **kwargs):
        for prefix, name, data in [("outputCodeDir=", "Tables.cs", b"class Tables {}"),
                                   ("outputDataDir=", "example.bytes", b"\x00\xff")]:
            dest = Path(next(arg[len(prefix):] for arg in cmd if arg.startswith(prefix)))
            dest.mkdir()
            (dest / name).write_bytes(data)

    def generate(self, check=False):
        with patch.object(luban, "install", return_value=["cli"]), \
                patch.object(luban.subprocess, "run", side_effect=self.fake_cli):
            luban.generate(self.game, check=check)

    def test_check_never_updates_or_removes_files(self):
        self.generate()
        self.generate(check=True)
        self.assertIn('metadata/luban_example = PackedByteArray("AP8=")', self.resource.read_text())
        old = self.code / "Old.cs"
        old.write_text(luban.HEADER)
        keep = self.code / "Manual.cs"
        keep.write_text("class Manual {}")
        self.resource.write_text(luban.RESOURCE_HEADER + "stale")
        with self.assertRaisesRegex(ValueError, "Outdated"):
            self.generate(check=True)
        self.assertTrue(old.exists())
        self.assertIn("stale", self.resource.read_text())
        self.generate()
        self.assertFalse(old.exists())
        self.assertTrue(keep.exists())
        self.generate(check=True)

    def test_refuses_handwritten_files_before_updating_outputs(self):
        self.generate()
        manager = self.code / "Tables.cs"
        manager.write_text(luban.HEADER + "stale")
        self.resource.write_text("manual resource")
        with self.assertRaisesRegex(ValueError, "handwritten"):
            self.generate()
        self.assertIn("stale", manager.read_text())
        self.assertEqual("manual resource", self.resource.read_text())
        manager.write_text("manual code")
        with self.assertRaisesRegex(ValueError, "Tables.cs"):
            self.generate()

    def test_validate_both_is_strict_and_read_only(self):
        with patch.object(luban, "install", return_value=["cli"]), \
                patch.object(luban.subprocess, "run", side_effect=self.fake_cli) as cli:
            luban.generate(self.game, "both", validate=True)
        self.assertEqual(cli.call_count, 2)
        for call, target in zip(cli.call_args_list, ("client", "server")):
            args = call.args[0]
            self.assertIn("--strict", args)
            self.assertEqual(args[args.index("-t") + 1], target)
        self.assertFalse(self.resource.exists())
        self.assertFalse((self.game / "Output").exists())

    def test_server_validation_failure_leaves_client_alone(self):
        with patch.object(luban, "plan", side_effect=[
                ({self.resource: b"new"}, set()), ValueError("invalid ref")]):
            with self.assertRaisesRegex(ValueError, "invalid ref"):
                luban.generate(self.game, "both")
        self.assertFalse(self.resource.exists())

    def test_io_failure_rolls_back_deleted_new_and_changed_files(self):
        self.generate()
        old = self.resource.read_bytes()
        extra = self.code / "Extra.cs"
        stale = self.code / "Stale.cs"
        stale.write_bytes(b"old")
        blocked = self.game / "blocked"
        blocked.write_bytes(b"file")
        plans = [({self.resource: b"new", extra: b"new"}, {stale}),
                 ({blocked / "data.bytes": b"invalid"}, set())]
        with patch.object(luban, "plan", side_effect=plans):
            with self.assertRaises(OSError):
                luban.generate(self.game, "both")
        self.assertEqual(self.resource.read_bytes(), old)
        self.assertFalse(extra.exists())
        self.assertEqual(stale.read_bytes(), b"old")

    def test_invalid_metadata_key_or_no_tables(self):
        with self.assertRaisesRegex(ValueError, "No client tables"):
            luban.resource(self.game)
        (self.game / "bad name.bytes").touch()
        with self.assertRaisesRegex(ValueError, "bad name"):
            luban.resource(self.game)
