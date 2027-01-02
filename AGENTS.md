# GodotLeanCLR 工作区与 DDove 框架指南

这里是框架 Git 根目录。先确定任务归属，按需阅读对应入口。

1. 框架、宿主、构建和兼容性从 [框架索引](Docs/framework_wiki/index.md) 开始。区分架构方向、待验证方案与已有实现。适配层负责平台生命周期，通用模块不引用游戏程序集或根据玩法标识选择业务。
2. 涉及游戏规则、协议、配置或界面时，读目标游戏内的 `AGENTS.md`、`Wiki/index.md` 和 `DDove.lock`。默认检出路径为 `Projects/DDoveGame`。先核对框架版本。新项目从独立的 DDoveGame 仓库 Fork 或克隆，业务改动只落在项目自己的副本中。研究案例不能当成需求。
3. 技术研究或历史排障才读取 [研究指南](Docs/research_wiki/AGENTS.md) 和 [研发索引](Docs/research_wiki/index.md)。研究资料与框架文档共用版本。
4. 外层 Git 忽略 `Projects/`。游戏改动用 `git -C Projects/DDoveGame status` 等命令单独检查和提交。缺少已有游戏时先定位其独立仓库，不要用 [新游戏模板](Docs/framework_wiki/创建游戏.md) 覆盖它。
5. 修改对应 Wiki、索引和必要的决策记录。在根目录运行 `py -3 Tools/wiki.py check`。联调时运行 `py -3 Tools/workspace.py check Projects/DDoveGame`。仅核查历史资料时运行 `py -3 Tools/wiki.py audit`。版本差异不能用自动改锁掩盖。详见 [目录与升级](Docs/framework_wiki/工作目录.md)。

记录实际验证结果。文档检查不能代替编译、运行或发布验证。
