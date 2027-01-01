"""Offline regression tests for the pinned callback and player contracts."""
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "Adapters/LeanCLR.Godot"))
import check
import player


HEADER = """
using FuncStart = void(GD_CLR_STDCALL *)();
using FuncUpdate = void(GD_CLR_STDCALL *)(void *, bool *, AddMethod,
    AddProperty, AddSignal);
FuncStart Start;
FuncUpdate Update;
"""
MANAGED = """
public delegate* unmanaged<void> Start;
public delegate* unmanaged<IntPtr, godot_bool*,
    delegate* unmanaged<IntPtr, godot_string_name*, int, void*, godot_bool, void>,
    delegate* unmanaged<IntPtr, godot_string_name*, void*, void*, void>,
    delegate* unmanaged<IntPtr, godot_string_name*, int, void*, void>,
    void> Update;
"""


class CallbackTests(unittest.TestCase):
    def test_multiline_collectors(self):
        self.assertEqual(check.callbacks(HEADER, MANAGED), {"Start": 0, "Update": 5})

    def test_reject_wrong_order_or_arity(self):
        swapped = HEADER.replace("FuncStart Start;\nFuncUpdate Update;", "FuncUpdate Update;\nFuncStart Start;")
        for header in [swapped, HEADER.replace("AddProperty, ", ""), HEADER.replace("FuncStart Start;", "")]:
            with self.subTest(header=header), self.assertRaises(ValueError):
                check.callbacks(header, MANAGED)

    def test_malformed_delegates(self):
        for signature in ["", "A,,B", "A, ", "delegate* unmanaged<A,B, void", "A>, B"]:
            with self.subTest(signature=signature), self.assertRaises(ValueError):
                check.managed_arity(signature)

    def test_patch_changes_context_only(self):
        with tempfile.TemporaryDirectory() as tmp, patch.object(check, "SDK", Path(tmp)):
            path = Path(tmp) / "godot_patches/m0/export-policy.patch"
            path.parent.mkdir(parents=True)
            src = "--- a/platform/android/export/export_plugin.cpp\n .NET 9 .NET 9\n net9.0\n+keep\n"
            path.write_text(src, encoding="utf-8")
            self.assertIn(b" .NET 10 .NET 10\n net10.0\n+keep", check.export_patch())
            path.write_text(src.replace(" net9.0", "+net9.0"), encoding="utf-8")
            with self.assertRaises(ValueError):
                check.export_patch()


class PlayerTests(unittest.TestCase):
    def test_requires_real_backend_and_new_callbacks(self):
        lines = [player.READY, *("DDOVE_CALLBACK " + name for name in player.CALLBACKS), player.SUCCESS]
        player.verify_player(0, "\n".join(lines), False)
        for error in ("[ERROR] P/Invoke invoker not implemented", "ERROR: delegate", "LEANCLR_GODOT_FATAL"):
            with self.subTest(error=error), self.assertRaises(RuntimeError):
                player.verify_player(0, "\n".join([*lines, error]), False)
        for missing in lines:
            with self.subTest(missing=missing), self.assertRaises(RuntimeError):
                player.verify_player(0, "\n".join(s for s in lines if s != missing), False)

    def test_asset_player_requires_clean_shutdown(self):
        lines = [player.READY, "DDOVE_CALLBACK CallViaTrampoline", "DDOVE_CALLBACK FrameCallback",
                 player.BINDINGS_SUCCESS, player.UI_SUCCESS, player.ASSET_SUCCESS, "DDOVE_CALLBACK OnGodotShuttingDown"]
        output = "\n".join(lines)
        player.verify_player(0, output, False, assets=True)
        for code, log in [(3221225477, output), (0, "\n".join(lines[:-1])),
                          (0, output.replace(player.BINDINGS_SUCCESS, "")),
                          (0, output.replace(player.UI_SUCCESS, "")),
                          (0, output.replace(player.ASSET_SUCCESS, player.SUCCESS)), (0, output + "\nERROR: load")]:
            with self.subTest(code=code, log=log), self.assertRaises(RuntimeError):
                player.verify_player(code, log, False, assets=True)

    def test_luban_player_requires_table_read_and_clean_shutdown(self):
        output = "\n".join([player.READY, "DDOVE_CALLBACK CallViaTrampoline", "DDOVE_CALLBACK FrameCallback",
                            player.LUBAN_SUCCESS, "DDOVE_CALLBACK OnGodotShuttingDown"])
        player.verify_player(0, output, False, luban=True)
        for code, log in [(1, output), (0, output.rsplit("\n", 1)[0]),
                          (0, output.replace(player.LUBAN_SUCCESS, player.ASSET_SUCCESS))]:
            with self.subTest(code=code, log=log), self.assertRaises(RuntimeError):
                player.verify_player(code, log, False, luban=True)

    def test_negative_case_requires_rejection_before_startup(self):
        rejection = "LEANCLR_PUBLICATION_REJECTED"
        player.verify_player(78, rejection, True)
        for code, output in [(1, rejection), (78, "crash"), (78, rejection + "\n" + player.READY),
                             (78, rejection + "\nDDOVE_CORELIB_11")]:
            with self.assertRaises(RuntimeError):
                player.verify_player(code, output, True)
