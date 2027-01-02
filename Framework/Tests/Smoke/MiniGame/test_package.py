"""Test the shared package contract without altering developer or CI builds."""
import json
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[4] / "Tools"))
import package
from package import packs, publication


class PackageChecks(unittest.TestCase):
    def test_leanclr_feature_in_project_root(self):
        project = publication.leanclr_project('config_version=5\n[application]\nconfig/name="Test"')
        self.assertIn('_custom_features="leanclr"', project.split("[application]")[0].splitlines())

    def test_settings(self):
        for args in (["--pack-mib=-1"], ["--pack-mib=20"], ["--cdn=https://example.org"],
                     ["--target=Douyin", "--cdn=https://user:secret@example.org"],
                     ["--target=Douyin", "--cdn=http://example.org"],
                     ["--target=Douyin", "--cdn=https://example.org/path?token=1"]):
            with self.subTest(args=args), self.assertRaises(ValueError):
                package.parse(args)
        with self.assertRaises(ValueError):
            package.project_files("../example")
        self.assertEqual(package.parse(["--target=Douyin", "--pack-mib=0"]).pack_mib, 0)

    def test_single_platform(self):
        for target in ("Windows", "WebGL", "WeChat", "Douyin"):
            self.assertEqual(package.parse(["--target", target]).target, target)
        for args in (["--target=Both"], ["--target=WeChat", "--target=Douyin"]):
            with self.subTest(args=args), patch("sys.stderr"), self.assertRaises(SystemExit) as error:
                package.parse(args)
            self.assertEqual(error.exception.code, 2)

    def test_browser_content(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            split = root / "Packs"
            (split / "cdn").mkdir(parents=True)
            boot = split / "boot.pck"
            boot.write_bytes(b"bootstrap")
            source = split / "part.pck"
            source.write_bytes(b"texture")
            key = packs.digest(source)
            name = key + ".pck"
            source.rename(split / "cdn" / name)
            routes = {"res://Icon.tres": {"hash": key, "size": 7}}
            package.save(split / "packs.json", {"bootstrap": packs.digest(boot), "routes": routes})
            (root / "project.godot").write_text('config/name="Title & <Tag>"')
            for local in (True, False):
                web = root / ("local" if local else "remote")
                web.mkdir()
                (web / "index.wasm").touch()
                cdn = "" if local else "https://example.org/art/"
                opts = package.parse(["--target=WebGL", "--cdn=" + cdn, "--pack-mib=8"])
                package.browser(web, split, opts, root)
                cfg = json.loads((web / "web.json").read_text(encoding="utf-8"))
                self.assertEqual(cfg["base"], "./packs" if local else cdn.rstrip("/"))
                self.assertEqual(cfg["routes"], routes)
                self.assertEqual(cfg["budget"], 8 * 1024 * 1024)
                self.assertEqual((web / "packs" / name).is_file(), local)
                self.assertIn("Title &amp; &lt;Tag&gt;", (web / "index.html").read_text(encoding="utf-8"))
            web = root / "single"
            web.mkdir()
            (web / "index.wasm").touch()
            opts.remote = dict(url=cdn + "CDNVersionConfig.json", platform="WebGL",
                               channel="default", paths=list(routes))
            package.browser(web, split, opts, root)
            page = (web / "index.html").read_text(encoding="utf-8")
            self.assertEqual(page.count(opts.remote["url"]), 1)
            self.assertNotIn(key, page)
            self.assertFalse((web / "web.json").exists())
            self.assertFalse((web / "packs").exists())

    def test_allowlist(self):
        client, preset = package.project_files("AssetSmoke")
        original = json.loads(preset.read_text(encoding="utf-8"))
        publication.validate(client, original)
        for change in ({"scripts": {"Main.cs": "Main);"}},
                       {"code": ["../Assets/Main.cs"]}, {"resources": ["Main.cs"]},
                       {"packs": [["res://Icon.tres"], ["res://Icon.tres"]]}):
            with self.subTest(change=change), self.assertRaises(ValueError):
                publication.validate(client, {**original, **change})

    def test_startup_and_shared_pack_validation(self):
        client, preset = package.project_files("AssetSmoke")
        original = json.loads(preset.read_text(encoding="utf-8"))
        for change in ({"windowsPacks": True, "packs": []}, {"windowsPacks": 1},
                       {"packs": [["res://Main.tscn"]]}, {"sharedPack": "res://Main.tscn"},
                       {"sharedPack": "res://Icon.tres"}, {"packs": [["res://" + publication.FALLBACK]]}):
            with self.subTest(change=change), self.assertRaises(ValueError):
                publication.validate(client, {**original, **change})

    def test_scene_requires_registered_script(self):
        client, preset = package.project_files("AssetSmoke")
        data = json.loads(preset.read_text(encoding="utf-8"))
        data.update(scripts={"UITweenChecks.cs": "UITweenChecks"}, code=["Main.cs"])
        with self.assertRaisesRegex(ValueError, "undeclared client input Main.cs"):
            publication.validate(client, data)

    def test_failure_does_not_advance_baseline(self):
        with tempfile.TemporaryDirectory() as temp, patch.object(package, "OUTPUT", Path(temp)):
            pointer = Path(temp) / "AssetSmoke-Douyin.txt"
            pointer.write_text("20260101-000000-000000")
            client, preset = package.project_files("AssetSmoke")
            plan = client, preset, json.loads(preset.read_text(encoding="utf-8")), None, {"corelib": {"version": "10"}}, None
            with (patch.object(package, "preflight", return_value=plan),
                  patch.object(package, "revision", return_value="test"),
                  patch.object(package, "WEB", preset),
                  patch.object(publication, "stage", side_effect=RuntimeError("injected failure")),
                  self.assertRaisesRegex(RuntimeError, "injected failure")):
                package.execute(package.parse(["--target=Douyin"]), "20270101-000000-000000")
            self.assertEqual(pointer.read_text(), "20260101-000000-000000")
            self.assertEqual(list(Path(temp).iterdir()), [pointer])

    def test_incremental(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            stage = root / "stage"
            (stage / ".leanclr").mkdir(parents=True)
            (stage / ".leanclr/manifest.json").write_text('{"target":"wasm","pointer_bits":32}')
            (stage / "project.godot").touch()
            groups = [["res://Icon.tres"], ["res://Badge.tres"]]
            for name in ("Icon.tres", "Badge.tres"):
                (stage / name).write_text(name)

            def fake_packer(command, **kwargs):
                Path(command[6]).write_bytes(b"".join((stage / p).read_bytes() for p in command[7:]))

            def build(name, previous, reused):
                with patch.object(packs.subprocess, "run", side_effect=fake_packer) as run:
                    stats = packs.build(stage, root / name, groups, previous=previous, editor="fake")
                    self.assertEqual(stats, {"reused": reused, "rebuilt": 2 - reused})
                    self.assertEqual(run.call_count, 3 - reused)  # Always rebuild bootstrap.
                return root / name

            full = build("full", None, 0)
            second = build("same", full, 2)
            next((second / "cdn").iterdir()).write_bytes(b"bad")
            third = build("repair", second, 1)
            (stage / "Icon.tres").write_text("changed")
            fourth = build("changed", third, 1)
            (fourth / "inputs.json").write_text("broken")
            build("reset", fourth, 0)


if __name__ == "__main__":
    unittest.main()
