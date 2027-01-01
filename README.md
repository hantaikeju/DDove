# DDove 开发知识库

从 [任务索引](Wiki/index.md) 进入。首次参与开发，先读 [框架与游戏的边界](Wiki/架构/分仓与依赖.md)，再走一遍 [天赋解锁示例](Wiki/案例/天赋解锁.md)。

当前仓库保存架构方向、可回溯的旧项目经验和验证计划。尚未接入引擎、运行时、服务器或游戏。文档中的类型名和调用链均为设计示例。

| 想做什么 | 入口 |
| --- | --- |
| 给 Agent 最少必要上下文 | [AGENTS.md](AGENTS.md) |
| 比较 ET 与 Fantasy 的业务组织方式 | [实体、组件与系统](Wiki/架构/ECS业务组织.md) |
| 了解哪些旧设计值得迁移 | [Unity 经验](Wiki/经验/Unity框架迁移.md) · [TL2 经验](Wiki/经验/TL2运行时.md) |
| 开始独立游戏仓库 | [模板用法](Templates/README.md) |
| 核对资料或补充 Wiki | [维护与检索](Wiki/维护.md) |

使用 Python 3.10 或更新版本，在仓库根目录运行 `py -3 Tools/wiki.py check`。检查本仓库 Markdown 不需要旧工程或网络。
