"""Shared DDove local / Jenkins packaging entry point for prepared Windows build nodes."""
import argparse
from datetime import datetime, timezone
import json
import hashlib
import html
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
import time
from zipfile import BadZipFile, ZipFile

import assets
import build_channels as channels
import godot
import leanclr
import minigame_packs as packs

ROOT = godot.ROOT
ADAPTER = ROOT / "Framework/Adapters/LeanCLR.Godot"
sys.path.insert(0, str(ADAPTER))
import player
import publication
from web_assets import PROBE, TEMPLATE

OUTPUT = ROOT / "Output/BuildCenter"
WEB = PROBE / "stage/extern/godot/bin" / TEMPLATE


def project_files(name):
    if name == "AssetSmoke":
        return assets.SAMPLE, assets.SAMPLE / "package.json"
    folder = ROOT / "Projects" / name
    if (not re.fullmatch(r"[\w-][\w .-]*", name) or name.strip(" .") != name
            or folder.resolve().parent != (ROOT / "Projects").resolve()):
        raise ValueError("请选择 Projects 下的一个游戏目录")
    lock = (folder / "DDove.lock").read_text(encoding="utf-8-sig").strip()
    if lock != revision(ROOT):
        raise ValueError("DDove.lock 与当前框架提交不一致，请先核对框架版本")
    return folder / "Client", folder / "Build/package.json"


def revision(path):
    return subprocess.check_output(["git", "-C", path, "rev-parse", "HEAD"], text=True).strip()


def parse(args):
    parser = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    parser.add_argument("--project", default="AssetSmoke")
    parser.add_argument("--target", choices=channels.PLATFORMS, action="append")
    parser.add_argument("--channel", action="append")
    parser.add_argument("--channel-hash", help=argparse.SUPPRESS)
    parser.add_argument("--list-channels", action="store_true")
    parser.add_argument("--mode", choices=("full", "incremental"), default="incremental")
    parser.add_argument("--pack-mib", type=int)
    parser.add_argument("--cdn")
    parser.add_argument("--check", action="store_true")
    opts = parser.parse_args(args)
    if len(opts.target or []) > 1 or len(opts.channel or []) > 1:
        parser.error("每次构建只能指定一个目标平台和一个渠道")
    opts.target = opts.target[0] if opts.target else "Windows"
    opts.channel = opts.channel[0] if opts.channel else "default"
    opts.adapter = channels.PLATFORMS[opts.target]["adapter"]
    _, preset = project_files(opts.project)
    if opts.list_channels:
        opts.catalog = channels.catalog(preset.parent)
        return opts
    opts.profile = channels.load(preset.parent, opts.target, opts.channel)
    if opts.channel_hash and opts.channel_hash != opts.profile["digest"]:
        raise ValueError("渠道配置已变更，请刷新后重新确认")
    if opts.pack_mib is None:
        opts.pack_mib = opts.profile["packMiB"]
    opts.remote = None
    opts.portrait = False
    opts.environment = opts.profile["environment"]
    if opts.environment and opts.cdn is not None and opts.cdn != opts.profile["cdn"]:
        raise ValueError("项目已启用 BuildSettings.json，不能覆盖 CDN 地址")
    if opts.cdn is None:
        opts.cdn = opts.profile["cdn"]
    channels.validate_delivery(opts.adapter, opts.pack_mib, opts.cdn)
    return opts


def preflight(opts):
    client, preset = project_files(opts.project)
    data = json.loads(preset.read_text(encoding="utf-8-sig"))
    paths = publication.validate(client, data)
    web = opts.adapter != "windows"
    leanclr.select_compatibility_sdk()
    spec = publication.check_bridge()
    bcl = leanclr.runtime_dir()
    if web:
        if opts.environment and opts.cdn and not data.get("packs"):
            raise ValueError("远程清单需要独立 PCK")
        if opts.adapter == "minigame" and not data.get("packs"):
            raise ValueError("小游戏预设需要至少一组独立 PCK")
        if opts.adapter == "minigame" and not shutil.which("node"):
            raise ValueError("需要 Node.js，请检查工作区环境配置")
        bcl = Path(os.environ["ProgramFiles(x86)"]) / "dotnet/shared/Microsoft.NETCore.App" / spec["corelib"]["version"]
        if packs.digest(bcl / "System.Private.CoreLib.dll") != spec["corelib"]["wasm_sha256"]:
            raise ValueError("Wasm32 CoreLib 校验失败")
        with ZipFile(WEB) as template:
            if opts.adapter == "browser":
                for file in ("godot.audio.worklet.js", "godot.audio.position.worklet.js"):
                    if not template.getinfo(file).file_size:
                        raise ValueError(f"Web 模板缺少 {file}")
            if (b'Module["ddoveUnmount"]' not in template.read("godot.js")
                    or not template.getinfo("godot.wasm").file_size):
                raise ValueError("请用 build_web_template.ps1 重建支持卸载的 Web 模板")
    elif not all(p.is_file() for p in (publication.WINDOWS, publication.WINDOWS.with_suffix(".console.exe"))):
        raise ValueError("缺少 Windows 模板，请先运行 build.py --assets")
    editor = godot.LOCAL / "tools" / godot.NAME / (godot.NAME + "_console.exe")
    if subprocess.check_output([editor, "--headless", "--version"], text=True).strip() != godot.VERSION:
        raise ValueError("Godot 编辑器版本与锁定版本不一致")
    print(f"{opts.project} · {opts.target} · {opts.channel} · {len(paths)} 项输入 · .NET 10")
    if opts.environment:
        print("BuildSettings · " + opts.environment + (" · " + opts.cdn + "/CDNVersionConfig.json" if opts.cdn else ""))
    if web:
        print(f"{len(data.get('packs', []))} 组独立资源 · {opts.mode} · {opts.pack_mib} MiB · "
              + ("CDN 仅生成文件" if opts.cdn else "本地内置"))
    else:
        layout = "本地分包" if data.get("windowsPacks") else "整包"
        print(f"Windows x64 {layout} · 运行无界面启动检查")
    return client, preset, data, editor, spec, bcl


def input_digest(client, preset, data):
    paths = ["project.godot", *data["scripts"], *data.get("code", []), *data["resources"]]
    for name in data["resources"]:
        meta = client / (name + ".import")
        if meta.is_file():
            if not meta.resolve().is_relative_to(client):
                raise ValueError("Import metadata outside client")
            paths.append(name + ".import")
    files = [(p, packs.digest(client / p)) for p in paths]
    return hashlib.sha256(json.dumps([packs.digest(preset), files]).encode()).hexdigest()


def windows(result, opts, editor, game, manifest, data):
    folder = result / opts.target
    folder.mkdir()
    for suffix in (".exe", ".console.exe"):
        shutil.copyfile(publication.WINDOWS.with_suffix(suffix), folder / ("Game" + suffix))
    stats = {"reused": 0, "rebuilt": 0}
    if data.get("windowsPacks"):
        stats = packs.build(game, folder, data["packs"], editor=editor, shared=data.get("sharedPack"), native=True)
    else:
        player.pack(editor, game, folder / "Game.pck", manifest)
    run = subprocess.run([folder / "Game.console.exe", "--headless", "--quit-after", "180"],
                         env=dict(os.environ, DDOVE_TRACE_CALLBACKS="1"), cwd=folder,
                         stdout=subprocess.PIPE, stderr=subprocess.STDOUT, encoding="utf-8", errors="replace", timeout=60)
    print("\n".join(s for s in run.stdout.splitlines() if not s.startswith("DDOVE_CALLBACK ")))
    if opts.project == "AssetSmoke":
        player.verify_player(run.returncode, run.stdout, False, assets=True)
    elif (run.returncode or player.READY not in run.stdout.splitlines()
          or any(m in run.stdout for m in ("ERROR:", "[ERROR]", "LEANCLR_GODOT_FATAL"))):
        raise RuntimeError("Windows LeanCLR 启动检查失败")
    return stats


def browser(web, split, opts, game):
    index = json.loads((split / "packs.json").read_text(encoding="utf-8"))
    if packs.digest(split / "boot.pck") != index["bootstrap"]:
        raise ValueError("WebGL 启动包校验失败")
    shutil.copyfile(split / "boot.pck", web / "index.pck")
    for file in (split / "cdn").glob("*.pck"):
        if packs.digest(file) != file.stem:
            raise ValueError(f"WebGL 分包校验失败 {file.name}")
        if not opts.cdn:
            (web / "packs").mkdir(exist_ok=True)
            shutil.copyfile(file, web / "packs" / file.name)
    project = (game / "project.godot").read_text(encoding="utf-8")
    name = re.search(r'^config/name="([^"]+)"', project, re.M)
    title = html.escape(name[1] if name else opts.project)
    page = (ADAPTER / "webgl.html").read_text(encoding="utf-8")
    # Keep the shared pack scheduler scoped to an ES module in a browser.
    script = (ADAPTER / "minigame-packs.js").read_text(encoding="utf-8")
    (web / "packs.js").write_text("const module = {};\n" + script + "\nexport { createPacks, resolveRoutes };\n", encoding="utf-8")
    config = dict(routes={} if opts.remote else index["routes"], remote=opts.remote,
                  base=opts.cdn.rstrip("/") or "./packs", budget=opts.pack_mib * 1024 * 1024,
                  sizes={f: (web / f).stat().st_size for f in ("index.wasm", "index.pck")})
    if opts.remote:
        # One JSON request at startup. Never treat a URL or resource name as HTML.
        entry = json.dumps(config).replace("<", "\\u003c")
    else:
        save(web / "web.json", config)
        entry = "await localConfig()"
    (web / "index.html").write_text(page.replace("__TITLE__", title).replace("__CONFIG__", entry), encoding="utf-8")


def build_web(work, result, opts, editor, game, groups, previous, *, shared=None):
    is_browser = opts.adapter == "browser"
    web = result / opts.target if is_browser else work / "web"
    web.mkdir()
    extensions = ["js", "wasm"]
    if is_browser:
        extensions.extend(["audio.worklet.js", "audio.position.worklet.js"])
    with ZipFile(WEB) as template:
        for ext in extensions:
            with template.open("godot." + ext) as src, (web / ("index." + ext)).open("wb") as dst:
                shutil.copyfileobj(src, dst)
    split = result / "Packs"
    stats = packs.build(game, split, groups, previous=previous, editor=editor, shared=shared)
    if opts.environment and opts.cdn:
        routes = json.loads((split / "packs.json").read_text(encoding="utf-8"))["routes"]
        identity = dict(platform=opts.target, channel=opts.channel)
        save(split / "cdn/CDNVersionConfig.json",
             dict(**identity, version=channels.fingerprint(routes)[:16], routes=routes))
        opts.remote = dict(**identity, paths=sorted(routes), url=opts.cdn + "/CDNVersionConfig.json")
        if any(len(group) > 1 for group in groups):
            opts.remote["groups"] = [group for group in groups if len(group) > 1]
    if is_browser:
        browser(web, split, opts, game)
    else:
        project = (game / "project.godot").read_text(encoding="utf-8")
        opts.portrait = bool(re.search(r'^window/handheld/orientation=1$', project, re.M))
        minigame(opts, web, split, result)
    if {p.name for p in result.iterdir()} != {"Packs", opts.target}:
        raise RuntimeError("构建目录包含目标平台以外的产物")
    return stats


def minigame(opts, web, split, result):
    command = ["node", ROOT / "Tools/minigame_probe.mjs", opts.target, web, "--packs", split,
               "--pack-mib", str(opts.pack_mib), "--output", result]
    if opts.portrait:
        command.append("--portrait")
    if opts.remote:
        save(split / "remote.json", opts.remote)
        command += ["--remote", str(split / "remote.json")]
    if opts.profile["appId"]:
        command += ["--app-id", opts.profile["appId"]]
    if opts.cdn:
        command += ["--cdn", opts.cdn]
    subprocess.run(command, check=True, timeout=120)
    subprocess.run(["node", "--check", result / opts.target / "game.js"], check=True, timeout=30)


def save(path, data):
    path.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def pointer(opts, jenkins=False):
    if not jenkins and opts.channel == "default":
        return OUTPUT / f"{opts.project}-{opts.target}.txt"
    return OUTPUT / ("jenkins" if jenkins else "channels") / opts.project / opts.target / (opts.channel + ".txt")


def prior_packs(opts):
    try:
        old = pointer(opts).read_text(encoding="utf-8").strip()
        if not re.fullmatch(r"\d{8}-\d{6}-\d{6}", old):
            return None
        report = json.loads((OUTPUT / old / "report.json").read_text(encoding="utf-8"))
        if (isinstance(report, dict) and report.get("run") == old and report.get("project") == opts.project
                and report.get("target") == opts.target and report.get("channel", "default") == opts.channel):
            return OUTPUT / old / "Packs"
    except (OSError, ValueError):
        pass
    return None


def execute(opts, run_id):
    started = time.monotonic()
    client, preset, data, editor, spec, bcl = preflight(opts)
    if opts.check:
        print("预检通过 · 未执行编译或打包")
        return
    web = opts.adapter != "windows"
    latest = pointer(opts)
    latest.parent.mkdir(parents=True, exist_ok=True)
    previous = prior_packs(opts) if web and opts.mode == "incremental" else None
    report = {"inputs": input_digest(client, preset, data), "project": opts.project, "target": opts.target, "run": run_id, "framework": revision(ROOT),
              "source": revision(client), "preset": packs.digest(preset), "runtime": spec["corelib"]["version"],
              "mode": opts.mode if web else "full", "template": packs.digest(WEB if web else publication.WINDOWS)}
    report.update(environment=opts.environment, channel=opts.channel, channelDigest=opts.profile["digest"],
                  deliveryDigest=channels.fingerprint([opts.profile["digest"], opts.pack_mib, opts.cdn]))
    if web:
        report.update(budgetMiB=opts.pack_mib, distribution="cdn" if opts.cdn else "embedded")
    with tempfile.TemporaryDirectory(dir=OUTPUT, prefix="work-") as tmp:
        work = Path(tmp)
        result = work / "result"
        result.mkdir()
        print("编译脚本、注册入口并导入资源…")
        game, manifest = publication.stage(work, client, data, editor, spec, bcl, web)
        with (game / "project.godot").open("a", encoding="utf-8") as project:
            project.write(f'\n[ddove]\nbuild/platform="{opts.target}"\nbuild/channel="{opts.channel}"\n')
            if opts.environment:
                project.write(f'build/environment="{opts.environment}"\n')
        if web:
            stats = build_web(work, result, opts, editor, game, data.get("packs", []), previous,
                              shared=data.get("sharedPack"))
        else:
            stats = windows(result, opts, editor, game, manifest, data)
            report["distribution"] = "local-packs" if data.get("windowsPacks") else "embedded"
        report.update(stats, seconds=round(time.monotonic() - started, 2))
        report["artifacts"] = {p.relative_to(result).as_posix(): dict(bytes=p.stat().st_size, sha256=packs.digest(p))
                               for p in sorted(result.rglob("*")) if p.is_file()}
        if (input_digest(client, preset, data) != report["inputs"]
                or channels.load(preset.parent, opts.target, opts.channel) != opts.profile
                or json.loads(preset.read_text(encoding="utf-8-sig")) != data):
            raise ValueError("构建期间项目输入发生变化，请保存后重新打包")
        save(result / "report.json", report)
        (work / "latest").write_text(run_id, encoding="utf-8")
        result.rename(OUTPUT / run_id)
        (work / "latest").replace(latest)
    if web:
        print(f"独立 PCK · 重建 {stats['rebuilt']} · 复用 {stats['reused']}")
    print(f"完成 · {report['seconds']} 秒")
    print("DDOVE_OUTPUT=" + str(OUTPUT / run_id))


def jenkins_args(env):
    args = ["--project=" + env["DDOVE_PROJECT"], "--target=" + env["DDOVE_TARGET"],
            "--mode=" + env["DDOVE_MODE"], "--channel=" + env.get("DDOVE_CHANNEL", "default")]
    if env.get("DDOVE_MIB"):
        args.append("--pack-mib=" + env["DDOVE_MIB"])
    if env.get("DDOVE_CDN"):
        if env.get("EMBED_PACKS") == "true":
            raise ValueError("强制内置资源时需要清空 CDN_BASE")
        args.append("--cdn=" + env["DDOVE_CDN"])
    elif env.get("EMBED_PACKS") == "true":
        args.append("--cdn=")
    if env.get("CHECK_ONLY") == "true":
        args.append("--check")
    return args


def main():
    jenkins = sys.argv[1:] == ["--jenkins"]
    opts = parse(jenkins_args(os.environ) if jenkins else sys.argv[1:])
    if opts.list_channels:
        print(json.dumps(opts.catalog, ensure_ascii=False))
        return
    run_id = datetime.now(timezone.utc).strftime("%Y%m%d-%H%M%S-%f")
    OUTPUT.mkdir(parents=True, exist_ok=True)
    import msvcrt
    with (OUTPUT / "build.lock").open("a+b") as lock:
        try:
            msvcrt.locking(lock.fileno(), msvcrt.LK_NBLCK, 1)
        except OSError:
            raise RuntimeError("同一工作区已有打包任务在运行") from None
        execute(opts, run_id)
        if jenkins and not opts.check:
            marker = pointer(opts, jenkins=True)
            marker.parent.mkdir(parents=True, exist_ok=True)
            marker.write_text(run_id, encoding="utf-8")


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, RuntimeError, TypeError, AttributeError, KeyError, BadZipFile, subprocess.SubprocessError) as exc:
        sys.exit(f"打包失败 · {exc}")
