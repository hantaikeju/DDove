"""DDove local version selection and isolated Windows build actions."""
import argparse
from dataclasses import asdict, dataclass
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile

import check_net11
import dotnet11
import godot
import leanclr
import workspace_env
import tool_paths

ROOT = godot.ROOT
SETTINGS = workspace_env.LOCAL / "versions.json"
DEFAULT_NET = workspace_env.toolchain()["defaultNet"]
BUILDER = ROOT / "Framework/Adapters/LeanCLR.Godot/build.py"
SAMPLES = {"basic": "基础场景", "assets": "资源与 UI", "luban": "Luban 读表", "all": "全部三个样例"}


@dataclass(frozen=True)
class Selection:
    development: str = DEFAULT_NET
    release: str = DEFAULT_NET
    engine: str = godot.VERSION

    def __post_init__(self):
        if self.engine != godot.VERSION or any(v not in ("10", "11") for v in (self.development, self.release)):
            raise ValueError("配置包含未适配的引擎或 .NET 版本，请重新选择。")

    @property
    def notice(self):
        if self.development == "10" and self.release == "11":
            return "开发与发布版本不一致。10 → 11 未经项目验证，排查问题时请使用相同版本。"
        if self.release == "11":
            return "自维护 .NET 11 适配仅覆盖 Windows x64 样例。完整游戏、移动端和 Web 未验证。"
        if self.development == "11":
            return "开发与发布版本不一致。11 → 10 会重新编译，共享代码需兼容 net10.0。"
        return f"开发与发布均使用 .NET 10。LeanCLR 锁定 CoreLib {leanclr.BCL}。"

    @property
    def output(self):
        return ROOT / "Output" / ("LeanCLR.Godot11" if self.release == "11" else "LeanCLR.Godot") / "win64"

    def save(self, path=SETTINGS):
        path.parent.mkdir(parents=True, exist_ok=True)
        with tempfile.NamedTemporaryFile(dir=path.parent, delete=False, mode="w", encoding="utf-8") as f:
            json.dump(asdict(self), f, indent=2)
        Path(f.name).replace(path)


def load(path=None):
    if path is None:
        path = workspace_env.read_path("versions.json")
    if not path.exists():
        return Selection()
    data = json.loads(path.read_text(encoding="utf-8-sig"))
    if not isinstance(data, dict) or set(data) != set(asdict(Selection())):
        raise ValueError("本机版本配置不完整，请重新保存。")
    return Selection(**data)


def commands(selection, action, sample, python=sys.executable):
    if action == "runtime":
        if selection.release == "11":
            return [[python, ROOT / "Tools/check_net11.py", "--lean"]]
        return [[python, ROOT / "Tools/leanclr.py"]]
    if action != "publish" or sample not in SAMPLES:
        raise ValueError("未知构建任务")
    modes = ("basic", "assets", "luban") if sample == "all" else (sample,)
    return [[python, BUILDER, "--net", selection.release, *([] if m == "basic" else ["--" + m])]
            for m in modes]


def launch_editor(project, env, version):
    project = project.resolve(strict=True)
    if project.name != "project.godot" or not project.is_file():
        raise ValueError("请选择客户端的 project.godot")
    folder = project.parent
    projects = list(folder.glob("*.csproj"))
    if len(projects) != 1:
        raise ValueError("客户端目录需要一个 C# 工程")
    editor = godot.install()
    if subprocess.check_output([editor, "--headless", "--version"], env=env, text=True).strip() != godot.VERSION:
        raise ValueError("Godot 版本与工作区不匹配")
    dotnet = Path(env["DOTNET_ROOT"]) / "dotnet.exe"
    tfm = subprocess.check_output([dotnet, "msbuild", projects[0], "-getProperty:TargetFramework"],
                                  env=env, text=True, cwd=folder).strip()
    if tfm != f"net{version}.0":
        raise ValueError(f"开发目标为 {tfm}，请检查 DDove.Runtime.props 导入与 SDK 版本。")
    subprocess.run([dotnet, "build", projects[0], "-c", "Debug", "--nologo"], cwd=folder, env=env, check=True)
    gui = editor.with_name(godot.NAME + ".exe")
    subprocess.Popen([gui, "--editor", "--path", folder], env=env, cwd=folder,
                     stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    print(f"已请求启动 Godot 4.8 · {tfm}")


def execute(selection, action, project=None, sample="basic"):
    print(f"Godot 4.8   /   开发 .NET {selection.development}   /   发布 .NET {selection.release}", flush=True)
    print(selection.notice, flush=True)
    if action in ("editor", "verify"):
        if selection.development == "11":
            env, runtime = dotnet11.install(), dotnet11.RUNTIME
        else:
            env, sdk = leanclr.sdk10_environment()
            print("SDK", sdk, flush=True)
            runtime = leanclr.BCL
        if action == "editor":
            if not project:
                raise ValueError("请选择 project.godot")
            launch_editor(project, env, selection.development)
        else:
            (ROOT / "Output").mkdir(exist_ok=True)
            with tempfile.TemporaryDirectory(dir=ROOT / "Output", prefix="verify-") as tmp:
                check_net11.probe_clients(Path(tmp), env, None, None, None, False, runtime)
            print("DDOVE_DEVELOPMENT_OK")
        return
    env = dict(os.environ, **tool_paths.environment(os.environ))
    for cmd in commands(selection, action, sample, env["DDOVE_PYTHON"]):
        subprocess.run(cmd, cwd=ROOT, env=env, check=True)


def describe(path=None):
    """One source of truth for the CLI and the desktop version selectors."""
    error = ""
    try:
        current = load(path)
    except (ValueError, OSError) as exc:
        current = Selection()
        error = f"无法读取本机配置，暂用默认值。保存后才会覆盖原配置。\n{exc}"
    profiles = {}
    for development in ("10", "11"):
        for release in ("10", "11"):
            profile = Selection(development, release)
            profiles[f"{development}/{release}"] = {"notice": profile.notice, "output": str(profile.output)}
    return {"current": asdict(current), "samples": SAMPLES, "profiles": profiles, "error": error}


def main():
    if sys.stdout is not None:
        sys.stdout.reconfigure(encoding="utf-8")
        sys.stderr.reconfigure(encoding="utf-8")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", choices=("editor", "verify", "runtime", "publish", "gui", "describe", "save"), nargs="?", default="gui")
    parser.add_argument("--project", type=Path)
    parser.add_argument("--sample", choices=SAMPLES, default="basic")
    parser.add_argument("--development", choices=("10", "11"))
    parser.add_argument("--release", choices=("10", "11"))
    args = parser.parse_args()
    if args.action == "gui":
        from desktop import launch
        launch("Versions")
        return
    if args.action == "describe":
        print(json.dumps(describe(), ensure_ascii=False))
        return
    if args.action == "save":
        if not (args.development and args.release):
            parser.error("save requires --development and --release")
        Selection(args.development, args.release).save()
        return
    prefs = load() if not (args.development and args.release) else Selection()
    selection = Selection(args.development or prefs.development, args.release or prefs.release)
    execute(selection, args.action, args.project, args.sample)


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, subprocess.CalledProcessError) as exc:
        raise SystemExit(str(exc)) from exc
