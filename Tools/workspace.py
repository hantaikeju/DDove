"""Check local checkouts, create optional directories, or pin a tested framework commit."""
import argparse
from pathlib import Path
import re
import subprocess
import sys

import wiki
import workspace_env
import tool_paths

ROOT = wiki.BASE
UPSTREAM = ("Engine/Godot", "Engine/LeanCLR", "ThirdParty/Fantasy")
FRAMEWORK_DIRS = ("Engine", "ThirdParty", "Framework/Core", "Framework/Adapters",
                  "Framework/Samples", "Framework/Tests/Unit", "Framework/Tests/Integration",
                  "Framework/Tests/Smoke", "Tools/Build",
                  wiki.FRAMEWORK_WIKI.relative_to(ROOT).as_posix(),
                  wiki.RESEARCH_WIKI.relative_to(ROOT).as_posix())
GAME_DIRS = ("Client", "Server", "Shared", "Logic", "LocalServer", "Protocol",
             "Config", "Tools", "Build", "Tests")


def git(path, *args):
    result = subprocess.run(["git", "-C", str(path), *args], capture_output=True,
                            encoding="utf-8", errors="replace")
    if result.returncode:
        raise ValueError(result.stderr.strip() or "Git 命令失败")
    return result.stdout.strip()


def repository(path):
    if not path.is_dir() or Path(git(path, "rev-parse", "--show-toplevel")).resolve() != path:
        raise ValueError(f"需要独立 Git 仓库 {path}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", choices=["check", "prepare", "pin"])
    parser.add_argument("game", nargs="?", type=Path, help="游戏仓库路径，相对于当前工作目录")
    args = parser.parse_args()
    game = args.game.resolve(strict=True) if args.game else None
    if args.action == "pin" and not game:
        parser.error("pin 需要指定游戏路径")
    repository(ROOT)
    if game:
        if ROOT.is_relative_to(game):
            raise ValueError("不能把框架仓库或它的父目录当作游戏")
        if game.is_relative_to(ROOT):
            if game.parent != ROOT / "Projects":
                raise ValueError("框架内的游戏应放在 Projects/<游戏名>")
            relative = game.relative_to(ROOT).as_posix()
            if git(ROOT, "ls-files", "--", relative):
                raise ValueError("游戏内容已被外层 Git 跟踪，请检查仓库边界")
            if not git(ROOT, "check-ignore", "--", relative):
                raise ValueError("外层 Git 应忽略 Projects 目录")
        repository(game)
        if not (game / "DDove.lock").is_file() or (game / "DDove.lock").is_symlink():
            raise ValueError("只操作已有常规 DDove.lock 文件的游戏仓库")
    if args.action == "prepare":
        targets = [ROOT / name for name in (*UPSTREAM, "Output", "Projects")]
        if game:
            targets.append(game / "Output")
        for path in targets:
            if not path.exists():
                path.mkdir(parents=True, exist_ok=True)
            if not path.is_dir():
                raise ValueError(f"目录路径冲突 {path}")
        workspace_env.prepare()
        if sys.platform == "win32":
            tool_paths.initialize()
        print("本地工作目录与环境配置已就绪。没有下载依赖或切换版本。")
        return

    wiki.check()
    workspace_env.toolchain()
    missing = [name for name in FRAMEWORK_DIRS if not (ROOT / name).is_dir()]
    if missing:
        raise ValueError("缺少框架目录 " + ", ".join(missing))
    head = git(ROOT, "rev-parse", "HEAD")
    dirty = bool(git(ROOT, "status", "--porcelain"))
    if dirty:
        print("注意：框架工作区有未提交更改。锁定值只能标识提交。")
    if not game:
        return
    wiki.check(game)
    missing = [name for name in GAME_DIRS if not (game / name).is_dir()]
    if missing:
        raise ValueError("缺少游戏目录 " + ", ".join(missing))
    lock = game / "DDove.lock"
    if args.action == "pin":
        if dirty:
            raise ValueError("请先提交或整理框架更改，再更新游戏的版本锁")
        lock.write_text(head + "\n", encoding="ascii", newline="\n")
        print(f"已更新 {lock}，请检查游戏差异和回归结果")
        return
    pinned = lock.read_text(encoding="ascii").strip()
    if not re.fullmatch(r"[0-9a-f]{40}|[0-9a-f]{64}", pinned):
        raise ValueError("DDove.lock 需要完整 Git 提交号")
    if pinned != head:
        raise ValueError(f"游戏锁定 {pinned}，框架当前 {head}。请使用对应检出，或在验证升级后运行 pin。")
    print(f"{game.name} 锁定版本一致 · {head[:12]}")


if __name__ == "__main__":
    if sys.platform == "win32":
        sys.stdout.reconfigure(encoding="utf-8")
        sys.stderr.reconfigure(encoding="utf-8")
    try:
        main()
    except (OSError, ValueError, KeyError) as exc:
        sys.exit(str(exc))
