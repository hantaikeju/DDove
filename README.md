# GodotLeanCLR · DDove 框架工作区

**[从 DDoveGame 模板创建项目](Docs/framework_wiki/创建游戏.md)**。用 [DDoveGame](https://github.com/hantaikeju/DDoveGame) 创建自己的仓库，克隆到 `Projects/DDoveGame/` 或 `Projects/<游戏名>/` 后直接开发。只检出 DDove 时不包含游戏。`Framework/Core/` 只放与具体玩法和引擎无关的基础机制。

以“使用药水后刷新血条”为例，以下是职责示意，当前还没有可运行的实现。

| 谁负责 | 代码位置 | 这个例子里做什么 |
| --- | --- | --- |
| 框架 Core | `Framework/Core/` | 提供通用的事件订阅、分发和退订机制。无需知道什么是药水或生命值 |
| 游戏配置 | `Projects/DDoveGame/Config/` | 定义每瓶药水的回血量 |
| 游戏规则 | `Projects/DDoveGame/Logic/` | 判断能否使用药水，扣除道具，计算新生命值 |
| 游戏表现 | `Projects/DDoveGame/Client/` | 接收点击、提交使用意图，读取结果并刷新血条 |

把回血量从 20 改为 30，只改游戏的 `Config/`。调整满血时能否喝药，改 `Logic/`。需要让所有订阅都能统一释放时，再考虑改 Core。网络和 Godot 接入各有独立模块，见 [框架边界](Docs/framework_wiki/架构/分仓与依赖.md)。

## 第一次在 Windows 上开发

双击 `Launchers/Setup.exe` 自动检查并补齐开发环境。完成后点「打开开发中心」。只做检查可运行 `.\Launchers\Setup.exe --check`，结果见 `Output/Setup.log`。详见 [一键准备开发环境](Docs/framework_wiki/工作目录.md#一键准备开发环境)。

## 根目录速查

| 要做的事 | 入口 |
| --- | --- |
| 开发游戏 | `Projects/<游戏名>/`，业务文档在游戏自己的 `Wiki/` |
| 维护框架 | `Framework/` 下的 Core 和适配层。教学示例放在 `Samples/`，单元、集成和冒烟测试放在 `Tests/` |
| 查框架约定、研究经验 | `Docs/` 下的 [framework_wiki](Docs/framework_wiki/index.md) 和 [research_wiki](Docs/research_wiki/index.md) |
| 查找环境配置 | `Environment/toolchain.json` 保存工具版本与校验值，`Environment/Local/` 保存本机设置。PowerShell 中运行 `.\Environment\Activate.ps1` 可加载 Python、Node.js 和 PATH。见 [环境配置](Docs/framework_wiki/工作目录.md#环境配置) |
| 检查上游依赖 | `Engine/` 和 `ThirdParty/` |
| 选择版本、启动 Godot | 双击 `Launchers/DDoveHub.exe`，选好工程后点「构建并打开」。直接启动可运行 `.\Launchers\DDoveHub.exe --editor`。参见 [引擎工具](Docs/framework_wiki/引擎工具.md) |
| 打包与构建记录 | 双击 `Launchers/BuildCenter.exe`，选择 Windows、网页 WebGL、微信或抖音。网页支持浏览器预览。本地和 Jenkins 共用[打包管线](Docs/framework_wiki/打包中心.md) |
| 编辑配置表 | 双击 `Launchers/LubanEditor.exe`，选择已有的游戏工程。参见 [Luban 配置](Docs/framework_wiki/Luban配置.md) |
| 运行工具、查找产物 | `Tools/` 和 `Output/` |

## 继续阅读

本目录是 DDove 的 Git 根目录。[Agent 指南](AGENTS.md)、框架 Wiki 和研究资料随框架提交。每个游戏在 `Projects/<游戏名>/` 独立维护版本。

| 任务 | 入口 |
| --- | --- |
| 了解架构与接口 | [框架索引](Docs/framework_wiki/index.md) · [分仓与依赖](Docs/framework_wiki/架构/分仓与依赖.md) |
| 接入本地与远程宿主 | [部署与通信](Docs/framework_wiki/架构/部署与通信.md) · [适配边界](Docs/framework_wiki/架构/适配边界.md) |
| 按地址加载场景、纹理和管理句柄 | [Godot 资源管理](Docs/framework_wiki/资源管理.md) |
| 导出配置和读取强类型表 | [Luban 配置](Docs/framework_wiki/Luban配置.md) |
| 研究旧项目经验与选型 | [研究 Wiki](Docs/research_wiki/index.md) |
| 恢复目录和维护版本 | [工作目录](Docs/framework_wiki/工作目录.md) · [Wiki 维护](Docs/framework_wiki/维护.md) |

## 开发入口

游戏开发从 `Projects/DDoveGame/README.md` 进入。引擎源码和本机开发环境按 [引擎工具与验证](Docs/framework_wiki/引擎工具.md) 准备。Godot 4.8 官方 .NET 编辑器和 LeanCLR Windows x64 测试包已运行同一个 C# 场景。准备好依赖后，运行 `py -3 Framework/Adapters/LeanCLR.Godot/build.py` 构建并验证最小测试包。

## 常用命令

在本目录使用 Python 3.10+ 和 Git。只检出框架时，可运行前两条。框架忽略整个 `Projects/`，需单独检出已有游戏。

```powershell
py -3 Tools/workspace.py prepare
py -3 Tools/wiki.py check
py -3 Tools/workspace.py check Projects/DDoveGame
git status -sb
git -C Projects/DDoveGame status -sb
```

游戏锁定的框架版本由它自己的 `DDove.lock` 记录。先验证升级，再按 [跨仓维护步骤](Docs/framework_wiki/工作目录.md) 更新锁。不要在外层强制添加游戏文件。
