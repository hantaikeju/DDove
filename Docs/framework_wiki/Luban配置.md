---
type: Playbook
status: active
tags: [Luban, 配置, Godot, LeanCLR]
---
# 用 Luban 生成与加载配置

游戏维护 `Config/` 中的 CSV、字段分组和生成的 `cfg.Tables`。DDove 提供导表工具、二进制读取和 Godot 资源适配。查看可运行样例 `Framework/Samples/LubanSmoke/`，其中 Client 和 Server 独立编译。

## 准备与验证

在 DDove 根目录准备 [Godot 4.8 .NET 与 .NET 10](引擎工具.md)。已有生成物时，客户端编译只需恢复两个子模块。首次导表需安装 7z 解压依赖。

```powershell
git submodule update --init --depth 1 ThirdParty/GameFrameX.AssetSystem ThirdParty/Luban.Runtime
py -3 -m pip install py7zr==1.1.3
py -3 Tools/luban_cli.py
py -3 Tools/check_luban.py
```

生成器固定为 Luban 5.3.0。安装脚本校验下载包的 SHA-256，解压到 `.local/tools/luban-5.3.0/`。离线可预放官方包到 `.local/downloads/Luban-5.3.0.7z`。运行库取自 `ThirdParty/Luban.Runtime` 的 1.2.0 版本，适配程序集只编译 ByteBuf、BeanBase 和 StringUtil，不需要 Unity。升级任一端后重新导表并回归。

## 填表和导出

新项目在游戏根目录参考样例的 `Config/luban.conf` 和 `Config/Data/`。CSV 使用带 BOM 的 UTF-8，保留首列和表头。先在 `__tables__.csv` 登记表名、行类型、输入文件、主键、模式和分组。复杂结构和枚举分别登记到 `__beans__.csv`、`__enums__.csv`。样例采用表内字段定义和 map 主键查询。

```csv
##var,id,label,serial,serverNote
##type,int,string,long,string
##group,,c,,s
##,主键,客户端标记,共享整数,服务端验证
,7,山岚,9007199254740991,SERVER_ONLY_MARKER
```

- 当前约定下，空分组在所属表允许的目标间共享，`c` 仅客户端，`s` 仅服务端。整表私有时也要在表定义中指定分组。`e` 为预留分组，当前没有对应导出目标。
- 数据使用 `cs-bin` 和 `bin`，避免运行时 JSON 数值转换。当前生成器默认检查安全整数范围，`long` 控制在 ±9007199254740991 内。更大的外部编号可按字符串保存。
- 客户端的表输出名只能含英文字母、数字和下划线，保持唯一。资源字段填写游戏登记的逻辑地址。

将下列路径替换为实际游戏目录。省略目录会操作框架样例。客户端要求已有 `Client/project.godot`。

```powershell
py -3 Tools/luban.py Projects/Game
py -3 Tools/luban.py Projects/Game --check
py -3 Tools/luban.py Projects/Game --target server
```

客户端提交源表、`Client/Generated/Luban/` 和 `Client/Assets/Config/Tables.tres`。工具先在临时目录生成，Luban 拒绝重复主键时保留原有文件。`--check` 比对生成结果，有差异时失败且不改目标文件。过期的自动生成 C# 会被清理。请把手写扩展放在生成目录之外。回退时同时恢复源表、生成代码和数据。

服务端独立输出至游戏的 `Output/Luban/server/`，其中 `Generated/Luban/` 和 `Data/*.bytes` 均为可再生成的文件。引用 `Framework/Adapters/Luban/DDove.Luban.csproj`，按 `Framework/Samples/LubanSmoke/Server/Program.cs` 使用 `TableReader.Read`。双端同名类型分开编译。不要把源表、服务端输出或私有字段放进客户端。当前验证仅覆盖独立 .NET 进程读表，尚未接入 Fantasy。

## Godot 中查询

在 `Projects/<游戏名>/Client/` 的 csproj 中导入以下文件。它已经引用 DDove.Assets 和 DDove.Luban，可移除对 DDove.Assets 的重复引用。

```xml
<Import Project="../../../Framework/Adapters/Godot/Luban/Luban.props" />
```

引用 `DDove.Configuration`，在已有的 [LocalAssets 地址表](资源管理.md) 中加入 `[LubanAssets.Address] = LubanAssets.Path`。默认地址 `cfg.tables` 映射到 `res://Assets/Config/Tables.tres`。通过 `LocalAssets.Attach` 创建资源包后，框架自动驱动加载和退出清理。在启动阶段调用以下代码，按需要将结果传给业务系统。

```csharp
var tables = await assets.LoadTablesAsync(read => new cfg.Tables(read));
var marker = tables.TbMarker.Get(7);
GD.Print(marker.Label);
```

每张表的二进制数据对应资源中的一个 `PackedByteArray`。构造函数会同步读取全部表并解析引用。加载成功或解析异常时框架都会释放资源句柄。游戏可以继续持有和查询已构造的表，避免每次查询都重新加载。缺表、类型不符、空数据或尾部有未读字节会报错，先检查生成物是否成套。此方式适合一次加载全量配置，尚未验证大型配置的启动耗时和内存占用。

## 验证范围

- `py -3 Tools/check_luban.py` 检查样例生成物、双端字段隔离、服务端读取及多余字节拒绝。官方 Godot 客户端验证中文、整数、缺表异常和句柄归零。预期出现 `DDOVE_LUBAN_SERVER_OK` 和 `DDOVE_LUBAN_OK`。
- `py -3 Framework/Adapters/LeanCLR.Godot/build.py --luban` 在 Windows x64 构建并运行样例 PCK，验证版本拒绝、读表及退出回调。与其他桥接构建共用输出目录，依次运行。游戏导出需显式包含动态加载的 Tables.tres、所需程序集和许可文件。
