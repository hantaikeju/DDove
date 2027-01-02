"""Shared tool versions and private settings for this DDove checkout."""
from functools import cache
import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
ENVIRONMENT = ROOT / "Environment"
LOCAL = ENVIRONMENT / "Local"
LEGACY = ROOT / ".local"
SETTINGS = ("versions.json", "desktop-appearance.txt", "luban-editor-last.txt", "roots.json")


@cache
def toolchain():
    path = ENVIRONMENT / "toolchain.json"
    try:
        pins = json.loads(path.read_text(encoding="utf-8-sig"))
        if pins["defaultNet"] not in ("10", "11"):
            raise ValueError("defaultNet 只支持 10 或 11")
        for key, fields, digest in (
            ("godot", ("release", "version"), "sha256"),
            ("net10", ("runtime",), "coreLibSha256"),
            ("net10", ("sdk",), "sdkSha512"),
            ("python", ("version",), "sha256"),
            ("node", ("version",), "sha256"),
            ("mingit", ("tag", "version"), "sha256"),
            ("sevenzip", ("version",), "sha256"),
            ("net11", ("sdk", "runtime"), "sdkSha512"),
            ("luban", ("version",), "sha256"),
        ):
            for field in fields:
                if not re.fullmatch(r"[0-9][0-9A-Za-z.+-]*", pins[key][field]):
                    raise ValueError(f"{key}.{field} 版本无效")
            size = 128 if digest.endswith("512") else 64
            if not re.fullmatch("[0-9a-f]{%d}" % size, pins[key][digest]):
                raise ValueError(f"{key}.{digest} 校验值无效")
        return pins
    except (OSError, ValueError, KeyError, TypeError) as exc:
        raise ValueError(f"无法读取 {path}，请检查工具链配置。{exc}") from exc


def prepare():
    """Move only known preferences on upgrade. Never replace a newer choice."""
    LOCAL.mkdir(parents=True, exist_ok=True)
    for name in SETTINGS:
        source = LEGACY / name
        target = LOCAL / name
        if source.is_file() and not source.is_symlink() and not target.exists():
            try:
                source.rename(target)
            except (FileNotFoundError, FileExistsError):
                # Another launcher may have initialized the workspace first.
                if not target.is_file():
                    raise


def read_path(name):
    """CLI calls made before prepare can still read the old location."""
    current = LOCAL / name
    return current if current.exists() or not (LEGACY / name).is_file() else LEGACY / name
