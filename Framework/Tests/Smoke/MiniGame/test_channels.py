"""Exercise game-owned channel profiles without touching game or IDE settings."""
import json
from pathlib import Path
import shutil
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[4] / "Tools"))
import package


class ChannelTests(unittest.TestCase):
    def setUp(self):
        self.root = Path(self.enterContext(tempfile.TemporaryDirectory()))
        self.base = self.root / "Build"
        self.enterContext(patch.object(package, "OUTPUT", self.root / "Output"))
        self.enterContext(patch.object(package, "project_files", return_value=(self.root, self.base / "package.json")))

    def profile(self, target="WeChat", channel="partner", **data):
        path = self.base / "Channels" / target / (channel + ".json")
        path.parent.mkdir(parents=True, exist_ok=True)
        package.save(path, data)
        return path

    def test_build_settings(self):
        self.profile()
        path = self.base / "BuildSettings.json"
        args = ["--target=WeChat", "--channel=partner"]
        package.save(path, dict(environment="local"))
        self.assertEqual(package.parse(args).cdn, "")
        package.save(path, dict(environment="release"))
        with self.assertRaisesRegex(ValueError, "release"):
            package.parse(args)
        package.save(path, dict(environment="release", test="https://test.invalid", release="https://prod.invalid/r/"))
        self.assertEqual(package.parse(args).cdn, "https://prod.invalid/r/WeChat/partner")
        with self.assertRaisesRegex(ValueError, "覆盖"):
            package.parse(args + ["--cdn="])
        self.assertEqual(package.parse(["--target=Windows"]).cdn, "")
        self.profile(cdn="https://override.invalid")
        with self.assertRaisesRegex(ValueError, "移除"):
            package.parse(args)

    def test_discovery_and_precedence(self):
        self.profile(name="合作测试", packMiB=8, cdn="https://example.org/packages")
        self.profile("Douyin", packMiB=0)
        self.profile("WeChat", "invalid", secret="not allowed")
        catalog = {p["id"]: p["channels"] for p in package.parse(["--list-channels"]).catalog}
        self.assertEqual([c["id"] for c in catalog["WeChat"]], ["default", "invalid", "partner"])
        self.assertIn("error", catalog["WeChat"][1])
        self.assertEqual(catalog["WeChat"][2]["name"], "合作测试")
        self.assertEqual(len(catalog["WebGL"]), 1)
        args = ["--target=WeChat", "--channel=partner"]
        opts = package.parse(args)
        self.assertEqual((opts.pack_mib, opts.cdn), (8, "https://example.org/packages"))
        override = package.parse(args + ["--pack-mib=0", "--cdn="])
        self.assertEqual((override.pack_mib, override.cdn), (0, ""))
        self.assertEqual(package.parse(["--target=Douyin", "--channel=partner"]).pack_mib, 0)
        self.profile(packMiB=32)
        with self.assertRaisesRegex(ValueError, "刷新"):
            package.parse(args + ["--channel-hash=" + opts.profile["digest"]])

    def test_only_one_valid_channel(self):
        with patch("sys.stderr"), self.assertRaises(SystemExit):
            package.parse(["--target=WeChat", "--channel=default", "--channel=partner"])
        for key in ("../other", "a/b", "a,b", "Partner", "missing", "nul", ""):
            with self.subTest(key=key), self.assertRaises(ValueError):
                package.parse(["--target=WeChat", "--channel=" + key])
        for target, fields in (("WebGL", {"appId": "abc"}), ("Windows", {"cdn": ""}),
                               ("WeChat", {"packMiB": True}), ("Douyin", {"appId": "abc\n"}),
                               ("WeChat", {"cdn": "https://example.org/?key=value"}),
                               ("WeChat", {"appSecret": "rejected"})):
            self.profile(target, **fields)
            with self.subTest(target=target, fields=fields), self.assertRaises(ValueError):
                package.parse(["--target=" + target, "--channel=partner"])
        self.profile().write_text('{"name":"a","name":"b"}')
        with self.assertRaisesRegex(ValueError, "重复"):
            package.parse(["--target=WeChat", "--channel=partner"])

    def test_legacy_and_cross_channel_pointers(self):
        self.profile()
        default = package.parse(["--target=WeChat"])
        partner = package.parse(["--target=WeChat", "--channel=partner"])
        self.assertNotEqual(package.pointer(default, True), package.pointer(partner, True))
        run = "20270101-000000-000000"
        folder = package.OUTPUT / run
        folder.mkdir(parents=True)
        report = dict(run=run, project=default.project, target=default.target)
        package.save(folder / "report.json", report)
        (package.OUTPUT / "AssetSmoke-WeChat.txt").write_text(run)
        self.assertEqual(package.prior_packs(default), folder / "Packs")
        self.assertIsNone(package.prior_packs(partner))
        package.pointer(partner).parent.mkdir(parents=True)
        package.pointer(partner).write_text(run)
        self.assertIsNone(package.prior_packs(partner))
        package.save(folder / "report.json", dict(report, channel="partner"))
        self.assertEqual(package.prior_packs(partner), folder / "Packs")
        self.assertIsNone(package.prior_packs(default))

    def test_jenkins_settings(self):
        self.profile(packMiB=12, cdn="https://example.org/packs")
        env = dict(DDOVE_PROJECT="AssetSmoke", DDOVE_TARGET="WeChat", DDOVE_MODE="incremental",
                   DDOVE_CHANNEL="partner", DDOVE_MIB="", DDOVE_CDN="")
        result = package.parse(package.jenkins_args(env))
        self.assertEqual((result.channel, result.pack_mib, result.cdn), ("partner", 12, "https://example.org/packs"))
        env.update(DDOVE_MIB="0", EMBED_PACKS="true")
        result = package.parse(package.jenkins_args(env))
        self.assertEqual((result.pack_mib, result.cdn), (0, ""))
        with self.assertRaises(ValueError):
            package.jenkins_args(dict(env, DDOVE_CDN="https://example.org"))

    @unittest.skipUnless(shutil.which("node"), "Node.js is needed for mini game adapters")
    def test_mini_game_config(self):
        web = self.root / "web"
        web.mkdir()
        (web / "index.wasm").write_bytes(b"test")
        (web / "index.js").write_text(
            'var Godot = {};\n// Module["ddoveUnmount"] Module["copyToFS"]\n'
            'function _godot_js_display_window_icon_set() {}\nfunction _godot_js_display_window_size_get() {}\n'
            'function _godot_js_eval() {}\nvar GodotFetch = {};\n'
            'var _random_get = (buffer, size) => randomFill(buffer);\nsource += UTF8Decoder.decode(slice);\n'
            '// Export using a UMD style export\n')
        split = self.root / "Packs"
        (split / "cdn").mkdir(parents=True)
        boot = split / "boot.pck"
        boot.write_bytes(b"sample")
        key = package.packs.digest(boot)
        shutil.copyfile(boot, split / "cdn" / (key + ".pck"))
        package.save(split / "packs.json", dict(bootstrap=key, routes={"res://Icon.tres": dict(hash=key, size=6)}))
        for target, api in (("WeChat", "wx"), ("Douyin", "tt")):
            self.profile(target, appId=api + "TestOnly")
            opts = package.parse(["--target", target, "--channel", "partner"])
            result = self.root / ("build-" + target)
            package.minigame(opts, web, split, result)
            self.assertEqual(list(result.iterdir()), [result / target])
            config = json.loads((result / target / "project.config.json").read_text(encoding="utf-8"))
            self.assertEqual(config["appid"], api + "TestOnly")
            self.assertIn("const api = " + api + ";", (result / target / "game.js").read_text(encoding="utf-8"))
            opts.portrait = True
            opts.cdn = "https://cdn.invalid/" + target + "/partner"
            opts.remote = dict(platform=target, channel="partner", paths=["res://Icon.tres"],
                               url=opts.cdn + "/CDNVersionConfig.json")
            result = self.root / ("remote-" + target)
            package.minigame(opts, web, split, result)
            entry = (result / target / "game.js").read_text(encoding="utf-8")
            self.assertEqual(entry.count(opts.remote["url"]), 1)
            self.assertNotIn(key, entry)
            self.assertFalse(list((result / target).glob("ddove-*.bin")))
            settings = json.loads((result / target / "game.json").read_text(encoding="utf-8"))
            self.assertEqual(settings["deviceOrientation"], "portrait")
