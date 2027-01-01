# 在 Projects 下建立独立游戏

以下示例在框架根目录运行，游戏名为 MyGame。模板包含独立 Wiki、目录占位、忽略规则和空版本锁。已有游戏应单独克隆到 `Projects/<游戏名>`，不要重新初始化。

```powershell
py -3 Tools/workspace.py prepare
if ($LASTEXITCODE) { throw '框架目录准备失败' }
if (Test-Path -LiteralPath Projects/MyGame) { throw '目标已有内容，请选择新目录' }
Copy-Item -LiteralPath Templates/Game -Destination Projects/MyGame -Recurse -Force
git init -b main Projects/MyGame
if ($LASTEXITCODE) { throw '游戏仓库初始化失败' }
py -3 Tools/workspace.py prepare Projects/MyGame
py -3 Tools/workspace.py pin Projects/MyGame
py -3 Tools/workspace.py check Projects/MyGame
git -C Projects/MyGame status -sb
```

打开游戏目录内的 [README 模板](Game/README.md)，填写 [游戏索引](Game/Wiki/index.md)，按功能使用 [模块模板](Game/Wiki/模块模板.md)。检查通过后在游戏仓库单独提交。第一次锁定仅记录版本起点。后续按 [升级流程](../Wiki/工作目录.md) 验证。模板变化不覆盖已有工程。
