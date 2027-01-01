# GodotLeanCLR · DDove 框架工作区

**改玩法，从 `Projects/Sandbox/` 开始。** Sandbox 是独立的示例游戏，用来展示游戏如何使用 DDove。`Framework/Core/` 只放与具体玩法和引擎无关的基础机制。

以“使用药水后刷新血条”为例，以下是职责示意，当前还没有可运行的实现。

| 谁负责 | 代码位置 | 这个例子里做什么 |
| --- | --- | --- |
| 框架 Core | `Framework/Core/` | 提供通用的事件订阅、分发和退订机制。无需知道什么是药水或生命值 |
| 游戏配置 | `Projects/Sandbox/Config/` | 定义每瓶药水的回血量 |
| 游戏规则 | `Projects/Sandbox/Logic/` | 判断能否使用药水，扣除道具，计算新生命值 |
| 游戏表现 | `Projects/Sandbox/Client/` | 接收点击、提交使用意图，读取结果并刷新血条 |

把回血量从 20 改为 30，只改游戏的 `Config/`。调整满血时能否喝药，改 `Logic/`。需要让所有订阅都能统一释放时，再考虑改 Core。网络和 Godot 接入各有独立模块，见 [框架边界](Wiki/架构/分仓与依赖.md)。

## 继续阅读

本目录是 DDove 的 Git 根目录。[Agent 指南](AGENTS.md)、框架 Wiki 和研究资料随框架提交。每个游戏在 `Projects/<游戏名>/` 独立维护版本。

| 任务 | 入口 |
| --- | --- |
| 了解架构与接口 | [框架索引](Wiki/index.md) · [分仓与依赖](Wiki/架构/分仓与依赖.md) |
| 接入本地与远程宿主 | [部署与通信](Wiki/架构/部署与通信.md) · [适配边界](Wiki/架构/适配边界.md) |
| 研究旧项目经验与选型 | [研发知识库](Knowledge/index.md) |
| 恢复目录和维护版本 | [工作目录](Wiki/工作目录.md) · [Wiki 维护](Wiki/维护.md) |
| 新建游戏 | [游戏仓库模板](Templates/README.md) |

## 试用工程

试用工程从 `Projects/Sandbox/README.md` 进入。当前提供目录骨架和维护工具，尚未接入 Godot、LeanCLR 和 Fantasy。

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
