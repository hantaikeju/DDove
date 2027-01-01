# 建立独立游戏仓库

以下命令在 DDove 的上级目录执行。示例使用 MyGame，只对不存在的目标执行。模板内包含游戏 Wiki、目录占位、忽略规则和空的版本锁。

```powershell
if (Test-Path -LiteralPath MyGame) { throw '目标已有内容，请选择新目录' }
Copy-Item -LiteralPath DDove/Templates/Game -Destination MyGame -Recurse -Force
git init -b main MyGame
py -3 DDove/Tools/workspace.py prepare MyGame
py -3 DDove/Tools/workspace.py pin MyGame
py -3 DDove/Tools/workspace.py check MyGame
```

打开 [游戏入口](Game/README.md)，填写 [游戏索引](Game/Wiki/index.md)，按功能使用 [模块模板](Game/Wiki/模块模板.md)。首次锁定只记录起点。在新仓库中检查文件并提交。后续按 [跨仓升级流程](../Wiki/工作目录.md) 维护。模板改动只影响新项目，已有游戏按需迁移。
