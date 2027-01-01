# GodotLeanCLR · DDove 框架工作区

本目录是 DDove 框架的 Git 根目录。最外层的 [Agent 指南](AGENTS.md)、本页、框架源码、Wiki、研发资料和模板随框架提交。每个游戏在 `Projects/<游戏名>/` 独立维护版本。

| 任务 | 入口 |
| --- | --- |
| 了解架构与接口 | [框架索引](Wiki/index.md) · [分仓与依赖](Wiki/架构/分仓与依赖.md) |
| 接入本地与远程宿主 | [部署与通信](Wiki/架构/部署与通信.md) · [适配边界](Wiki/架构/适配边界.md) |
| 研究旧项目经验与选型 | [研发知识库](Knowledge/index.md) |
| 恢复目录和维护版本 | [工作目录](Wiki/工作目录.md) · [Wiki 维护](Wiki/维护.md) |
| 新建游戏 | [游戏仓库模板](Templates/README.md) |

## 试用工程

`Projects/Sandbox` 是当前试用游戏。Sandbox 意为“试验场”，用于验证接入方式和发布流程。项目的 Agent 入口在 `Projects/Sandbox/AGENTS.md`，游戏索引在 `Projects/Sandbox/Wiki/index.md`。当前只有工程骨架与维护工具，尚未接入 Godot、LeanCLR 和 Fantasy。

## 常用命令

在本目录使用 Python 3.10+ 和 Git。只检出框架时，可运行前两条。框架忽略整个 `Projects/`，需单独检出已有游戏。

```powershell
py -3 Tools/workspace.py prepare
py -3 Tools/wiki.py check
py -3 Tools/workspace.py check Projects/Sandbox
git status -sb
git -C Projects/Sandbox status -sb
```

游戏锁定的框架版本由它自己的 `DDove.lock` 记录。先验证升级，再按 [跨仓维护步骤](Wiki/工作目录.md) 更新锁。不要在外层强制添加游戏文件。
