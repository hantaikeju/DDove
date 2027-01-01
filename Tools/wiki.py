"""Offline checks and a local, read-only inventory of historical Markdown."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import sys
from urllib.parse import unquote

BASE = Path(__file__).resolve().parents[1]
LOCAL = BASE / ".local"
KNOWLEDGE = BASE / "Knowledge"
INDEX = KNOWLEDGE / "来源/目录.md"
SELECTED = BASE / "Tools/sources.json"
LABELS = {
    "L": "TL2 · 13-新项目复用",
    "U": "旧 DDove · DDoveMiniGameWiki",
    "M": "MeowPantry · 说明/02-程序-前",
    "T": "TEngine Fantasy 分支 · Books",
}


def read(path):
    return path.read_text(encoding="utf-8-sig")


def sources():
    selected = json.loads(read(SELECTED))
    for key, name in selected.items():
        if not re.fullmatch(r"[LUMT][0-9]{2}", key) or Path(name).suffix != ".md":
            raise ValueError(f"来源格式错误 {key} {name}")
    return selected


def metadata(path):
    body = read(path)
    head = body.partition("\n---")[0] if body.startswith("---\n") else ""
    def value(pattern):
        found = re.search(pattern, head, re.M)
        return found.group(1).strip(" \"'") if found else "—"
    return (value(r"^type:[ \t]*([^\n]+)"), value(r"^status:[ \t]*([^\n]+)"),
            value(r"^generated:(?:[^\n]*?\bat:|\n(?:[ \t]+[^\n]+\n)*?[ \t]+at:)[ \t]*([^,}\n]+)"),
            hashlib.sha256(body.encode("utf-8")).hexdigest()[:16])


def inventory(write):
    roots = json.loads(read(LOCAL / "roots.json"))
    selected = sources()
    rows = ["# 历史资料目录", "",
            "按编号回查原文。原始路径相对于各组的本地资料根目录，绝对路径只保存在本机。"
            "最后一列是规范化换行后正文 SHA-256 的前 16 位，仅用于检测改动。"
            "破折号表示原文没有对应元数据。源文状态不代表 DDove 实现状态。", "",
            "专题见 [TL2 运行时](../经验/TL2运行时.md)、[Unity 迁移](../经验/Unity框架迁移.md)"
            " 与 [资源交付](../经验/资源与交付.md)。编号仅供追溯，迁移范围以专题说明为准。"
            "本表由 [维护工具](../维护.md) 生成。"]
    local = ["# 本机原文导航", "", "仅索引文件名。未编号的条目尚未归入专题，不能直接用作结论。"]
    total = 0
    for prefix, label in LABELS.items():
        cited = any(key.startswith(prefix) for key in selected)
        if not cited and (not roots.get(prefix) or not Path(roots[prefix]).is_dir()):
            continue
        root = Path(roots[prefix]).resolve(strict=True)
        if cited:
            rows += ["", "## " + label, "", "| 编号 | 相对路径 | 类型 | 状态 | generated.at | 指纹 |",
                     "| --- | --- | --- | --- | --- | --- |"]
        local += ["", "## " + label, ""]
        chosen = {}
        for key, name in selected.items():
            if not key.startswith(prefix):
                continue
            path = (root / name).resolve(strict=True)
            if not path.is_relative_to(root):
                raise ValueError(f"来源越界 {name}")
            chosen[path] = key
            rows.append("| " + " | ".join([key, name, *metadata(path)]) + " |")
        folders = ["01-策划", "02-程序-前", "03-程序-后"] if prefix == "U" else ["."]
        files = {p.resolve() for folder in folders for p in (root / folder).glob("*.md")
                 if not p.stem.lower().startswith("index") and p.stem != "README"}
        for path in sorted(files | chosen.keys(), key=lambda item: item.as_posix()):
            name = path.relative_to(root).as_posix()
            local.append(f"- {chosen.get(path, '···')} [{name}]({path.as_uri()})")
            total += 1
    (LOCAL / "原文导航.md").write_text("\n".join(local) + "\n", encoding="utf-8")
    expected = "\n".join(rows) + "\n"
    print(f"本机索引 {total} 篇，专题引用 {len(selected)} 篇")
    if write:
        INDEX.write_text(expected, encoding="utf-8", newline="\n")
    elif not INDEX.exists() or read(INDEX) != expected:
        old = set(read(INDEX).splitlines()) if INDEX.exists() else set()
        for row in rows:
            if row.startswith("| ") and row not in old:
                print("变更", row)
        raise ValueError("资料有变化。先核对专题，再用 refresh 更新目录。")


def check(root=BASE):
    """Check only documentation roots, never engine or generated directories."""
    root = root.resolve()
    framework = root == BASE
    docs = {root / n for n in ("README.md", "AGENTS.md", "Wiki/index.md")}
    docs.update((root / "Wiki").rglob("*.md"))
    template = BASE / "Templates/Game"
    if framework:
        docs.update(KNOWLEDGE.rglob("*.md"))
        docs.update((BASE / "Templates").rglob("*.md"))
        docs.update([INDEX, KNOWLEDGE / "index.md", KNOWLEDGE / "AGENTS.md",
                     template / "AGENTS.md", template / "Wiki/index.md"])
    pages = {p: read(p) for p in docs}
    refs = sources() if framework else {}
    errors = []
    paths = {p.relative_to(root).as_posix() for p in docs}
    reachable = set()
    queue = [root / "README.md"]
    while queue:
        page = queue.pop()
        if page in reachable:
            continue
        reachable.add(page)
        body = pages[page]
        name = page.relative_to(root).as_posix()
        for link in re.findall(r"\]\(([^)]+)\)", body):
            if link.startswith(("https://", "http://", "#")):
                continue
            item = (page.parent / unquote(link.split("#")[0])).resolve()
            if item not in docs or item.relative_to(root).as_posix() not in paths:
                errors.append(f"{name} 链接无效 {link}")
            elif page.is_relative_to(template) and not item.is_relative_to(template):
                errors.append(f"模板不可独立复制 {link}")
            else:
                queue.append(item)
        research = page.is_relative_to(KNOWLEDGE)
        if research and page != INDEX:
            for key in re.findall(r"(?<![A-Za-z0-9])[LUMT]\d{2}(?![A-Za-z0-9])", body):
                if key not in refs:
                    errors.append(f"{name} 未知来源 {key}")
        if framework and (research or page.is_relative_to(BASE / "Wiki")) and (
                page != INDEX and page.name not in {"index.md", "AGENTS.md"}):
            head, end, _ = body.partition("\n---\n")
            if not end or not head.startswith("---\n"):
                errors.append(f"{name} 缺少元数据边界")
            for key in ("type", "status", "tags"):
                if not re.search(rf"^{key}: .+", head, re.M):
                    errors.append(f"{name} 缺少 {key}")
    errors.extend(f"入口无法到达 {p.relative_to(root)}" for p in docs - reachable)
    for key, name in refs.items():
        if f"| {key} | {name} |" not in pages[INDEX]:
            errors.append(f"目录缺少 {key}")
    if errors:
        raise ValueError("\n".join(errors))
    summary = f"，{len(refs)} 条来源" if framework else ""
    print(f"{root.name} 文档通过 · {len(docs)} 篇 Markdown{summary}")


if __name__ == "__main__":
    if sys.platform == "win32":
        sys.stdout.reconfigure(encoding="utf-8")
        sys.stderr.reconfigure(encoding="utf-8")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", choices=["check", "audit", "refresh"])
    action = parser.parse_args().action
    try:
        if action != "check":
            inventory(action == "refresh")
        check()
    except (OSError, ValueError, KeyError) as exc:
        sys.exit(str(exc))
