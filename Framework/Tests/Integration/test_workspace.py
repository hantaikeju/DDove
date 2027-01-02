"""Offline regression tests. Operate exclusively on throwaway repositories."""
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[3]
sys.path[:0] = [str(ROOT / "Tools"), str(ROOT / "Framework/Adapters/LeanCLR.Godot")]
import assets
import desktop
import godot
import luban
import player


class LayoutTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        tmp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(tmp.cleanup)
        cls.base = Path(tmp.name)
        source = ROOT
        cls.repo = cls.base / "GodotLeanCLR"
        cls.game = cls.repo / "Projects/DDoveGame"
        cls.tool = cls.repo / "Tools/workspace.py"
        # Use tracked files only, excluding machine paths and any installed SDKs.
        names = subprocess.check_output(
            ["git", "-C", str(source), "ls-files", "-z"]).decode().split("\0")
        for name in filter(None, names):
            if name.startswith(("Engine/", "ThirdParty/")) and not name.endswith(".gitkeep"):
                continue
            path = cls.repo / name
            path.parent.mkdir(exist_ok=True, parents=True)
            if (source / name).is_file():
                shutil.copyfile(source / name, path)
        subprocess.run(["git", "init", "-q", "-b", "main"], cwd=cls.repo, check=True)
        subprocess.run(["git", "add", "."], cwd=cls.repo, check=True)
        subprocess.run(["git", "-c", "user.name=Test", "-c", "user.email=test@example.invalid",
                        "commit", "-qm", "fixture"], cwd=cls.repo, check=True)
        cls.head = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=cls.repo).strip()
        # Model a separate upstream without requiring a DDoveGame checkout in the framework.
        upstream = cls.base / "upstream"
        for folder in ("Client", "Server", "Shared", "Logic", "LocalServer", "Protocol",
                       "Config", "Tools", "Build", "Tests", "Wiki"):
            path = upstream / folder
            path.mkdir(parents=True)
            (path / ".gitkeep").touch()
        (upstream / "README.md").write_text("[Agent](AGENTS.md) [Wiki](Wiki/index.md)")
        (upstream / "AGENTS.md").touch()
        (upstream / "Wiki/index.md").touch()
        (upstream / "DDove.lock").write_bytes(cls.head + b"\n")
        subprocess.run(["git", "init", "-q", "-b", "main"], cwd=upstream, check=True)
        subprocess.run(["git", "add", "."], cwd=upstream, check=True)
        subprocess.run(["git", "-c", "user.name=Test", "-c", "user.email=test@example.invalid",
                        "commit", "-qm", "game"], cwd=upstream, check=True)
        subprocess.run(["git", "clone", "-q", "--no-local", str(upstream), str(cls.game)],
                       check=True)
        cls.lock = cls.game / "DDove.lock"

    def setUp(self):
        # Failure cases deliberately leave an invalid or incompatible pin.
        self.lock.write_bytes(self.head + b"\n")

    def execute(self, action, expected=0):
        result = subprocess.run([sys.executable, str(self.tool), action, str(self.game)],
                                capture_output=True, cwd=self.base)
        self.assertEqual(result.returncode, expected, result.stderr.decode(errors="replace"))

    def test_framework_and_research_have_separate_indexes(self):
        for folder in ("framework_wiki", "research_wiki"):
            self.assertTrue((self.repo / "Docs" / folder / "index.md").is_file())
        self.assertTrue((self.game / "Wiki/index.md").is_file())
        self.execute("check")

    def test_desktop_launchers_survive_a_fresh_checkout(self):
        folder = self.repo / "Launchers"
        self.assertEqual({p.name for p in folder.iterdir()},
                         {"Setup.exe", "DDoveHub.exe", "LubanEditor.exe", "BuildCenter.exe"})
        for tool, (_, _, icon) in desktop.TOOLS.items():
            with self.subTest(tool=tool):
                self.assertTrue((self.repo / "Tools/Desktop" / icon).is_file())
                binary = (folder / f"{tool}.exe").read_bytes()
                self.assertIn(f"{tool}.exe".encode("utf-16-le"), binary)
                pe = int.from_bytes(binary[60:64], "little")
                self.assertEqual(binary[pe:pe + 6], b"PE\0\0\x64\x86")  # Windows x64
                self.assertEqual(binary[pe + 92:pe + 94], b"\x02\0")  # GUI subsystem

    @unittest.skipUnless(sys.platform == "win32", "Windows launchers")
    def test_desktop_launchers_route_arguments(self):
        # Run the real binaries with a recording backend, without installing SDKs.
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp) / "工作区 DDove"
            (root / "Tools").mkdir(parents=True)
            (root / "Launchers").mkdir()
            (root / "Tools/desktop.py").write_text(
                "import json, sys\nfrom pathlib import Path\n"
                "Path('args.json').write_text(json.dumps(sys.argv[1:]), encoding='utf-8')\n",
                encoding="utf-8")
            config = root / "Environment/Local/paths.json"
            config.parent.mkdir(parents=True)
            for tool in desktop.TOOLS:
                with self.subTest(tool=tool):
                    exe = root / "Launchers" / f"{tool}.exe"
                    shutil.copyfile(self.repo / "Launchers" / exe.name, exe)
                    args = (["--editor", "net10"] if tool == "DDoveHub" else []) + ["Projects/测试 & DDoveGame"]
                    def run(env):
                        subprocess.run([exe, *args], cwd=tmp, env=env, check=True, timeout=15)
                        result = root / "args.json"
                        actual = json.loads(result.read_text(encoding="utf-8"))
                        self.assertEqual(actual, ["--windowed", tool, *args])
                        result.unlink()

                    if shutil.which("py"):
                        run(os.environ)
                    config.write_text(json.dumps({"python": sys.executable}), encoding="utf-8-sig")
                    run(dict(os.environ, PATH=os.environ["SystemRoot"] + r"\System32"))
                    config.unlink()

    def test_smoke_projects_survive_a_fresh_checkout(self):
        for location, folder, name in [(godot.SAMPLE, "Godot", "GodotSmoke"),
                                       (assets.SAMPLE, "Assets", "AssetSmoke"),
                                       (luban.SAMPLE / "Client", "Luban/Client", "LubanSmoke")]:
            with self.subTest(project=name):
                path = self.repo / location.relative_to(ROOT)
                self.assertEqual(path, self.repo / "Framework/Tests/Smoke" / folder)
                self.assertEqual(player.sample_name(path), name)
                project = (path / "project.godot").read_text(encoding="utf-8")
                self.assertIn(f'assembly_name="{name}"', project)

    def test_environment_migration_and_version_overrides(self):
        # Use an isolated copy so this checkout's actual preferences never enter the test.
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            shutil.copytree(self.repo / "Tools", root / "Tools")
            shutil.copytree(self.repo / "Environment", root / "Environment")
            old = root / ".local"
            old.mkdir()
            local = root / "Environment/Local"
            local.mkdir(exist_ok=True)
            (local / "desktop-appearance.txt").write_text("Light")
            (old / "desktop-appearance.txt").write_text("Dark")
            (old / "roots.json").write_text("{}")
            (old / "luban-editor-last.txt").write_text("project")
            (old / "cache.zip").touch()
            cli = [sys.executable, "Tools/versions.py"]
            def profile():
                result = subprocess.check_output([*cli, "describe"], cwd=root)
                return json.loads(result)["current"]
            defaults = profile()
            self.assertEqual((defaults["development"], defaults["release"]), ("10", "10"))
            legacy = dict(defaults, development="11")
            (old / "versions.json").write_text(json.dumps(legacy))
            self.assertEqual(profile(), legacy)
            subprocess.run([sys.executable, "-c",
                            "import workspace_env as w; w.prepare(); w.prepare()"],
                           cwd=root / "Tools", check=True)
            self.assertEqual(profile(), legacy)
            self.assertFalse((old / "versions.json").exists())
            self.assertEqual((local / "roots.json").read_text(), "{}")
            self.assertEqual((local / "luban-editor-last.txt").read_text(), "project")
            self.assertEqual((local / "desktop-appearance.txt").read_text(), "Light")
            self.assertEqual((old / "desktop-appearance.txt").read_text(), "Dark")
            self.assertTrue((old / "cache.zip").exists())
            subprocess.run([*cli, "save", "--development", "10", "--release", "10"], cwd=root, check=True)
            self.assertEqual(json.loads((local / "versions.json").read_text()), defaults)
            self.assertEqual(profile(), defaults)

    def test_environment_preferences_are_private(self):
        paths = ["Environment/Local/paths.json", "Environment/Local/versions.json", "Environment/Local/roots.json",
                 "Environment/Local/luban-editor-last.txt", "Environment/Local/desktop-appearance.txt"]
        ignored = subprocess.check_output(["git", "check-ignore", "--", *paths], cwd=self.repo)
        self.assertEqual(ignored.decode().splitlines(), paths)
        tracked = subprocess.check_output(["git", "ls-files", "Environment"], cwd=self.repo)
        self.assertIn("Environment/toolchain.json", tracked.decode().splitlines())
        self.assertNotIn("Environment/Local/", tracked.decode())

    def test_prepare_is_idempotent(self):
        self.execute("prepare")
        self.execute("prepare")
        for name in ["Engine/Godot", "Engine/LeanCLR", "ThirdParty/Fantasy", "Output"]:
            self.assertTrue((self.repo / name).is_dir())
        self.assertTrue((self.game / "Output").is_dir())

    def test_nested_game_is_owned_only_by_its_repo(self):
        self.assertEqual(subprocess.check_output(
            ["git", "ls-files", "Projects"], cwd=self.repo), b"")
        subprocess.run(["git", "check-ignore", "-q", "Projects/DDoveGame/AGENTS.md"],
                       cwd=self.repo, check=True)
        self.assertEqual(Path(subprocess.check_output(
            ["git", "rev-parse", "--show-toplevel"], cwd=self.game,
            text=True).strip()).resolve(), self.game.resolve())
        self.lock.write_bytes(self.head)
        subprocess.run([sys.executable, "../../Tools/workspace.py", "check", "."],
                       cwd=self.game, capture_output=True, check=True)

    def test_plain_directory_cannot_be_pinned(self):
        with tempfile.TemporaryDirectory(dir=self.game.parent) as folder:
            lock = Path(folder) / "DDove.lock"
            lock.write_bytes(b"")
            result = subprocess.run([sys.executable, str(self.tool), "pin", folder],
                                    capture_output=True, cwd=self.repo)
            self.assertNotEqual(result.returncode, 0)
            self.assertEqual(lock.read_bytes(), b"")

    def test_fresh_copy_keeps_pin_and_rejects_cross_repo_links(self):
        with tempfile.TemporaryDirectory(dir=self.game.parent) as folder:
            subprocess.run(["git", "clone", "-q", "--no-local", str(self.game), folder],
                           check=True)
            copy = Path(folder)
            command = [sys.executable, "../../Tools/workspace.py", "check", "."]
            subprocess.run(command, cwd=copy, capture_output=True, check=True)
            self.assertEqual((copy / "DDove.lock").read_bytes().strip(), self.head)
            (copy / "Wiki/index.md").write_text("[outside](../../../README.md)")
            result = subprocess.run(command, cwd=copy, capture_output=True)
            self.assertNotEqual(result.returncode, 0)
            self.assertIn(b"../../../README.md", result.stderr)

    def test_pin_and_drift(self):
        self.execute("pin")
        self.assertEqual(self.lock.read_bytes().strip(), self.head)
        self.execute("check")
        previous = b"0" * 40
        self.lock.write_bytes(previous)
        self.execute("check", 1)
        self.assertEqual(self.lock.read_bytes(), previous)

    def test_dirty_pin_and_broken_link(self):
        self.lock.write_bytes(self.head)
        page = self.repo / "Docs/research_wiki/index.md"
        old = page.read_bytes()
        try:
            page.write_bytes(old + b"\n[example](missing.md)\n")
            self.execute("check", 1)
            page.write_bytes(old + b"\nExtra text\n")
            self.execute("check")
            self.lock.write_bytes(b"")
            self.execute("pin", 1)
            self.assertEqual(self.lock.read_bytes(), b"")
        finally:
            page.write_bytes(old)
