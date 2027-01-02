"""Project-owned distribution profiles for the registered build targets."""
import hashlib
import json
from pathlib import Path
import re
from urllib.parse import urlsplit

REGISTRY = Path(__file__).with_name("Build") / "platforms.json"
PLATFORMS = json.loads(REGISTRY.read_text(encoding="utf-8-sig"))
for target, info in PLATFORMS.items():
    if (not re.fullmatch(r"[A-Z][A-Za-z0-9]{0,31}", target)
            or info["adapter"] not in {"windows", "browser", "minigame"}
            or (info["adapter"] == "minigame" and not info.get("host"))):
        raise ValueError(f"请检查平台登记 {target}")


def fingerprint(data):
    return hashlib.sha256(json.dumps(data, sort_keys=True).encode()).hexdigest()


def validate_delivery(adapter, budget, cdn):
    if type(budget) is not int or not 0 <= budget <= 4096:
        raise ValueError("PCK 预算范围为 0 到 4096 MiB 整数")
    if not isinstance(cdn, str):
        raise ValueError("CDN 地址应为字符串")
    if adapter == "windows" and (cdn or budget != 16):
        raise ValueError("Windows 整包不使用 CDN 或分包预算")
    if cdn:
        url = urlsplit(cdn)
        if (url.scheme != "https" or not url.hostname or url.username is not None or url.port == 0
                or re.search(r"[\s\\?#\x00-\x1f]", cdn)):
            raise ValueError("请输入不含凭据、参数或片段的 HTTPS CDN 根地址")


def unique_fields(pairs):
    result = dict(pairs)
    if len(pairs) != len(result):
        raise ValueError("渠道字段重复")
    return result


def directory(base, target):
    folder = base.resolve() / "Channels" / target
    if folder.resolve() != folder:
        raise ValueError("渠道目录不可重定向")
    return folder


def build_settings(base, target, channel):
    path = base.resolve() / "BuildSettings.json"
    if path.resolve() != path:
        raise ValueError("BuildSettings.json 不可重定向")
    if not path.exists():
        return "", ""
    settings = json.loads(path.read_text(encoding="utf-8-sig"), object_pairs_hook=unique_fields)
    if not isinstance(settings, dict) or settings.keys() - {"environment", "test", "release"}:
        raise ValueError("请检查 BuildSettings.json 字段")
    env = settings.get("environment")
    if env not in ("local", "test", "release"):
        raise ValueError("BuildSettings.environment 应为 local、test 或 release")
    if env == "local" or PLATFORMS[target]["adapter"] == "windows":
        return env, ""
    root = settings.get(env)
    if not root:
        raise ValueError(f"请在 BuildSettings.json 填写 {env} 的 HTTPS 根地址")
    validate_delivery("browser", 16, root)
    return env, f"{root.rstrip('/')}/{target}/{channel}"


def load(base, target, channel):
    if (not re.fullmatch(r"[a-z][a-z0-9_-]{0,39}", channel)
            or re.fullmatch(r"con|prn|aux|nul|com[1-9]|lpt[1-9]", channel)):
        raise ValueError("渠道 ID 请使用小写字母开头的 1 到 40 位小写字母、数字、下划线或短横线，避开设备名")
    path = directory(base, target) / (channel + ".json")
    if path.resolve() != path:
        raise ValueError("渠道文件不可重定向")
    if path.is_file():
        data = json.loads(path.read_text(encoding="utf-8-sig"), object_pairs_hook=unique_fields)
    elif channel == "default" and not path.exists():
        data = {}
    else:
        raise ValueError(f"未找到渠道 {target}/{channel}.json")
    adapter = PLATFORMS[target]["adapter"]
    keys = {"name"}
    if adapter != "windows":
        keys.update(("cdn", "packMiB"))
    if adapter == "minigame":
        keys.add("appId")
    if not isinstance(data, dict) or data.keys() - keys:
        raise ValueError(f"{target}/{channel}.json 仅支持 {', '.join(sorted(keys))}")
    name = data.get("name", "默认" if channel == "default" else channel)
    if not isinstance(name, str) or not name.strip() or not name.isprintable() or len(name) > 48:
        raise ValueError("渠道名称应为 1 到 48 个可显示字符")
    app_id = data.get("appId", "")
    if not isinstance(app_id, str) or not re.fullmatch(r"[A-Za-z0-9_-]{0,80}", app_id):
        raise ValueError("请检查公开 appId 格式")
    budget, cdn = data.get("packMiB", 16), data.get("cdn", "")
    env, root = build_settings(base, target, channel)
    if env:
        if "cdn" in data:
            raise ValueError("使用 BuildSettings.json 时请移除渠道内的 cdn")
        cdn = root
    validate_delivery(adapter, budget, cdn)
    return dict(environment=env, id=channel, name=name, packMiB=budget, cdn=cdn, appId=app_id,
                digest=fingerprint([target, PLATFORMS[target], channel, data] + ([env, cdn] if env else [])))


def catalog(base):
    result = []
    for target, info in PLATFORMS.items():
        channels = []
        try:
            folder = directory(base, target)
            ids = {p.stem for p in folder.glob("*.json")}
            for channel in ["default", *sorted(ids - {"default"})]:
                try:
                    channels.append(load(base, target, channel))
                except (ValueError, OSError) as exc:
                    channels.append(dict(id=channel, name="配置有误", error=str(exc)))
        except (ValueError, OSError) as exc:
            channels.append(dict(id="default", name="配置有误", error=str(exc)))
        result.append(dict(id=target, name=info["name"], adapter=info["adapter"], channels=channels))
    return result
