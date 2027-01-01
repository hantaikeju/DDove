# 游戏工作目录

**写玩法先看本仓库。** `Logic/` 管理规则，`Config/` 管理配置，`Client/` 处理交互和表现。只有与具体游戏无关、可独立测试的基础机制才考虑放到框架的 `Framework/Core/`。

先读 [Agent 指南](AGENTS.md) 和 [游戏 Wiki](Wiki/index.md)。游戏仓库独立管理客户端、服务端、业务协议、纯规则与配置。运行环境和实际验证状态由游戏 Wiki 记录。

`DDove.lock` 存放框架提交号。在游戏根目录执行 `py -3 ../../Tools/workspace.py check .` 可核对文档和框架版本。若框架检出在其他位置，请使用该检出的工具路径。
