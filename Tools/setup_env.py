"""Inspect the Windows development toolchain and install missing components locally."""
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import time
import urllib.request
import zipfile

import dotnet11
import godot
import leanclr
import luban_cli
import tool_paths
import workspace_env

ROOT = workspace_env.ROOT
TOOLS = ROOT / ".local/tools"
CACHE = ROOT / ".local/downloads"
PINS = workspace_env.toolchain()
DEPS = ("ThirdParty/GameFrameX.AssetSystem", "ThirdParty/Luban.Runtime")


def event(key, state, detail):
    print("@setup", key, state, " ".join(str(detail).split()), sep="\t", flush=True)


def run(*args, cwd=ROOT, env=None, timeout=45):
    return subprocess.check_output(args, cwd=cwd, env=env, stderr=subprocess.STDOUT,
                                   encoding="utf-8", errors="replace", timeout=timeout).strip()


def verify(path, digest):
    h = hashlib.sha512() if len(digest) == 128 else hashlib.sha256()
    with path.open("rb") as file:
        for block in iter(lambda: file.read(1024 * 1024), b""):
            h.update(block)
    if h.hexdigest() != digest:
        raise ValueError(f"校验失败，请检查缓存文件 {path}")


def fetch(name, urls, digest):
    target = CACHE / name
    if target.exists():
        verify(target, digest)
        return target
    CACHE.mkdir(exist_ok=True, parents=True)
    with tempfile.TemporaryDirectory(dir=CACHE) as tmp:
        staged = Path(tmp) / name
        for url in urls * 2:
            print("GET", url, flush=True)
            try:
                with urllib.request.urlopen(url, timeout=90) as response, staged.open("wb") as out:
                    shutil.copyfileobj(response, out, 1024 * 1024)
                verify(staged, digest)
                staged.rename(target)
                return target
            except OSError as exc:
                error = exc
                print(exc, flush=True)
        raise error


def unpack(archive, folder, member, required):
    """Publish a complete staging directory only. Preserve partial or customized installs."""
    folder.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=folder.parent) as tmp:
        stage = Path(tmp) / "stage"
        with zipfile.ZipFile(archive) as package:
            package.extractall(stage)
        source = stage / member
        if not (source / required).is_file():
            raise ValueError(f"压缩包缺少 {required}")
        if folder.exists():
            raise ValueError(f"已有不完整的安装，请先移走 {folder}")
        # A virus scanner may briefly hold a newly extracted SDK file on Windows.
        for wait in (0.2, 0.5, 1, 2, 4):
            try:
                source.rename(folder)
                return
            except PermissionError:
                time.sleep(wait)
        if folder.exists():
            raise FileExistsError(folder)
        shutil.move(source, folder)


def portable(path):
    return path.relative_to(ROOT).as_posix() if path.is_relative_to(ROOT) else path.as_posix()


def save_paths(config, data):
    if config.is_file():
        if json.loads(config.read_text("utf-8-sig")) == data:
            return
        backup = config.with_suffix(".json.bak")
        if not backup.exists():
            shutil.copyfile(config, backup)
    config.parent.mkdir(exist_ok=True, parents=True)
    with tempfile.NamedTemporaryFile("w", dir=config.parent, delete=False, encoding="utf-8") as temp:
        json.dump(data, temp, indent=2, ensure_ascii=False)
        temp.write("\n")
    Path(temp.name).replace(config)


def check_10():
    _, version = leanclr.sdk10_environment()
    bcl = leanclr.sdk10_root() / "shared/Microsoft.NETCore.App" / leanclr.BCL
    verify(bcl / "System.Private.CoreLib.dll", leanclr.CORELIB_SHA)
    return f"SDK {version}  ·  CoreLib {leanclr.BCL}"


def dotnet10(install):
    try:
        return check_10()
    except (SystemExit, OSError, ValueError, subprocess.SubprocessError):
        if not install or os.environ.get("DDOVE_LEAN_DOTNET"):
            raise
    pin = PINS["net10"]
    v = pin["sdk"]
    name = f"dotnet-sdk-{v}-win-x64.zip"
    urls = [f"https://{host}/dotnet/Sdk/{v}/{name}" for host in
            ("dotnetcli.blob.core.windows.net", "builds.dotnet.microsoft.com")]
    unpack(fetch(name, urls, pin["sdkSha512"]), TOOLS / f"dotnet-{v}", ".", "dotnet.exe")
    return check_10()


def dotnet_tools(install):
    if not install:
        dotnet11.verify_layout(dotnet11.HOME)
    env = dotnet11.install()
    # Luban's version probe must use the same runtime as the desktop editor.
    os.environ.update(env)
    return "SDK " + dotnet11.VERSION


def editor(install):
    exe = TOOLS / godot.NAME / (godot.NAME + "_console.exe")
    if not exe.is_file() and install:
        exe = godot.install()
    if not exe.is_file() or not exe.with_name(godot.NAME + ".exe").is_file():
        raise ValueError("缺少 Godot .NET 编辑器")
    if run(exe, "--headless", "--version") != godot.VERSION:
        raise ValueError("编辑器版本与工作区不匹配")
    return PINS["godot"]["release"] + "  ·  .NET"


def luban(install):
    dll = TOOLS / f"luban-{luban_cli.VERSION}/Luban/Luban.dll"
    extractor = None
    if not dll.exists():
        if not install:
            raise ValueError("尚未安装 Luban")
        pin = PINS["sevenzip"]
        v = pin["version"]
        extractor = fetch(f"7zr-{v}.exe", [f"https://github.com/ip7z/7zip/releases/download/{v}/7zr.exe"],
                          pin["sha256"])
    luban_cli.install(extractor)
    return luban_cli.VERSION


def node(install, paths):
    value = paths.get("node")
    exe = ROOT / value if value else Path(shutil.which("node.exe") or "node.exe")
    if not exe.is_file() or not (exe.parent / "node_modules/npm/bin/npm-cli.js").is_file():
        pin = PINS["node"]
        v = pin["version"]
        name = f"node-v{v}-win-x64"
        folder = TOOLS / name
        exe = folder / "node.exe"
        if not exe.is_file():
            if not install:
                raise ValueError("未发现 Node.js")
            urls = [f"https://nodejs.org/{prefix}/v{v}/{name}.zip" for prefix in ("dist", "download/release")]
            unpack(fetch(name + ".zip", urls, pin["sha256"]), folder, name, "node.exe")
    if exe.name.lower() != "node.exe":
        raise ValueError("paths.json 中的 node 应指向 node.exe")
    version = run(exe, "--version")
    npm = exe.parent / "node_modules/npm/bin/npm-cli.js"
    if not npm.is_file():
        raise ValueError("Node.js 安装缺少 npm")
    npm_version = run(exe, npm, "--version")
    if not value or ROOT / value != exe:
        paths["node"] = portable(exe)
    return f"{version}  ·  npm {npm_version}"


def git_tools(install, paths):
    git = shutil.which("git.exe")
    if not git:
        pin = PINS["mingit"]
        name = f"MinGit-{pin['version']}-64-bit"
        folder = TOOLS / name
        git = folder / "cmd/git.exe"
        if not git.is_file():
            if not install:
                raise ValueError("未发现 Git")
            url = f"https://github.com/git-for-windows/git/releases/download/v{pin['tag']}/{name}.zip"
            unpack(fetch(name + ".zip", [url], pin["sha256"]), folder, ".", "cmd/git.exe")
        if portable(git.parent) not in paths["path"]:
            paths["path"].append(portable(git.parent))
    version = run(git, "--version")
    if not (ROOT / ".git").exists():
        raise ValueError("缺少 Git 仓库信息，请使用 git clone 检出框架")
    for name in DEPS:
        folder = ROOT / name
        if not (folder / ".git").exists():
            if not install:
                raise ValueError("未初始化 " + name)
            if folder.exists() and any(folder.iterdir()):
                raise ValueError("保留已有目录，请检查 " + name)
            run(git, "submodule", "update", "--init", "--depth", "1", "--", name, timeout=360)
        if run(git, "-C", folder, "rev-parse", "HEAD") != run(git, "rev-parse", ":" + name):
            raise ValueError(f"{name} 与锁定提交不同，已保留当前检出")
        if not (folder / "Runtime").is_dir():
            raise ValueError(f"{name} 缺少 Runtime")
    return version.replace("git version ", "") + "  ·  2 个运行库"


def release():
    vs = Path(os.environ["ProgramFiles(x86)"]) / "Microsoft Visual Studio/Installer/vswhere.exe"
    if not vs.exists() or not run(vs, "-latest", "-products", "*", "-requires",
                                  "Microsoft.VisualStudio.Component.VC.Tools.x86.x64",
                                  "-property", "installationPath", "-utf8"):
        raise ValueError("需安装 Visual Studio C++ 桌面组件")
    leanclr.cmake_path()
    if not (ROOT / ".local/scons/SCons").is_dir():
        raise ValueError("未准备 SCons，请参阅引擎工具文档")
    if not all((ROOT / name / ".git").exists() for name in
               ("Engine/Godot", "Engine/LeanCLR", "ThirdParty/LeanCLR.Godot")):
        raise ValueError("发布源码子模块尚未检出")
    return "已找到 C++、CMake、SCons 和源码"


def main(install):
    config = tool_paths.CONFIG
    paths = json.loads(config.read_text("utf-8-sig")) if config.exists() else {}
    if not isinstance(paths, dict) or not isinstance(paths.get("path", []), list):
        raise ValueError("请检查 Environment/Local/paths.json 格式")
    paths.setdefault("path", [])
    paths.setdefault("node", "")
    if not paths.get("python") or ROOT / paths["python"] != Path(sys.executable):
        paths["python"] = portable(Path(sys.executable))
    if install:
        (ROOT / "Projects").mkdir(exist_ok=True)
        workspace_env.prepare()
        save_paths(config, paths)
    os.environ.update(tool_paths.environment(os.environ))
    os.environ.update(GIT_TERMINAL_PROMPT="0", GCM_INTERACTIVE="Never", DOTNET_CLI_TELEMETRY_OPTOUT="1")
    failures = 0
    steps = [("node", lambda: node(install, paths)), ("git", lambda: git_tools(install, paths)),
             ("net10", lambda: dotnet10(install)), ("net11", lambda: dotnet_tools(install)),
             ("godot", lambda: editor(install)), ("luban", lambda: luban(install)), ("release", release)]
    for key, action in steps:
        event(key, "busy", "正在检查与准备…" if install and key != "release" else "正在检查…")
        try:
            result = action()
            event(key, "ok", result)
        except (Exception, SystemExit) as exc:
            optional = key == "release"
            failures += int(not optional)
            detail = getattr(exc, "output", "") or str(exc)
            print(key, repr(exc), flush=True)
            event(key, "optional" if optional else "error", detail)
        if install and key in ("node", "git"):
            save_paths(config, paths)
            os.environ.update(tool_paths.environment(os.environ))
    return 1 if failures else 0


if __name__ == "__main__":
    if sys.argv[1:] not in (["--check"], ["--install"]):
        raise SystemExit("Use --check or --install")
    sys.exit(main(sys.argv[1] == "--install"))
