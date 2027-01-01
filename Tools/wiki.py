"""Check framework docs and verify the standalone game template offline."""
import argparse
from pathlib import Path
import re
import sys
from urllib.parse import unquote

BASE = Path(__file__).resolve().parents[1]


def check():
    docs = {BASE / n for n in ("README.md", "AGENTS.md")}
    for folder in ("Wiki", "Templates"):
        docs.update((BASE / folder).rglob("*.md"))
    pages = {p: p.read_text(encoding="utf-8-sig") for p in docs}
    errors = []
    paths = {p.relative_to(BASE).as_posix() for p in docs}
    reachable = set()
    queue = [BASE / "README.md"]
    while queue:
        page = queue.pop()
        if page in reachable:
            continue
        reachable.add(page)
        body = pages[page]
        for link in re.findall(r"\]\(([^)]+)\)", body):
            if link.startswith(("https://", "http://", "#")):
                continue
            item = (page.parent / unquote(link.split("#")[0])).resolve()
            if item not in docs or item.relative_to(BASE).as_posix() not in paths:
                errors.append(f"{page.name} 链接无效 {link}")
            elif page.is_relative_to(BASE / "Templates/Game") and not item.is_relative_to(BASE / "Templates/Game"):
                errors.append(f"模板不可独立复制 {link}")
            else:
                queue.append(item)
        if page.is_relative_to(BASE / "Wiki") and page != BASE / "Wiki/index.md":
            head, end, _ = body.partition("\n---\n")
            if not end or not head.startswith("---\n"):
                errors.append(f"{page.name} 缺少元数据边界")
            for key in ("type", "status", "tags"):
                if not re.search(rf"^{key}: .+", head, re.M):
                    errors.append(f"{page.name} 缺少 {key}")
    errors.extend(f"入口无法到达 {p.name}" for p in docs - reachable)
    if errors:
        raise ValueError("\n".join(errors))
    print(f"通过 · {len(docs)} 篇 Markdown。已检查入口可达性、相对链接、元数据及游戏模板边界。")


if __name__ == "__main__":
    if sys.platform == "win32":
        sys.stdout.reconfigure(encoding="utf-8")
        sys.stderr.reconfigure(encoding="utf-8")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", choices=["check"])
    parser.parse_args()
    try:
        check()
    except (OSError, ValueError) as exc:
        sys.exit(str(exc))
