---
type: Playbook
status: active
tags: [Luban, 配置, Godot, LeanCLR]
---
# 用 Luban 生成与加载配置

游戏维护 `Config/` 中的 CSV、字段分组和生成的 `cfg.Tables`。DDove 提供导表工具、二进制读取和 Godot 资源适配。查看冒烟工程 `Framework/Tests/Smoke/Luban/`，其中 Client 和 Server 独立编译。

## 用编辑器维护配置

在 Windows x64 双击框架目录下的 `Launchers/LubanEditor.exe`。启动器依赖完整工作区，优先使用 [本机配置](工作目录.md#环境配置) 的 Python 3.10+，未指定时使用 `py -3`。首次启动用 Python 3 下载并校验隔离的 .NET SDK 11.0.101，然后编译 WPF 编辑器。选择已经包含 `Config/luban.conf` 的游戏目录或其 `Config` 目录。最近打开的工程和外观偏好只保存在 [本机配置目录](工作目录.md#环境配置) `Environment/Local/`。命令行可直接传入项目路径，例如 `.\Launchers\LubanEditor.exe Framework\Tests\Smoke\Luban`。相对路径从框架根目录解析。若窗口未出现，检查 `Output/LubanEditor.log`，也可在框架根目录执行 `py -3 Tools/desktop.py LubanEditor`。首次校验或导出前可运行 [Setup.exe](工作目录.md#一键准备开发环境) 自动准备 Luban，或按下节手工准备。

左下角「外观」可选深色、浅色或跟随系统。偏好与[开发中心](引擎工具.md)共享，切回已打开的窗口时自动同步。窄窗口会自动收起侧栏，点击左上角的侧栏按钮可以临时展开，点击遮罩或按 Esc 收起。侧栏收起时，标题栏仍可打开工程和选择外观。

| 视图 | 常用操作 |
| --- | --- |
| 数据 | 直接编辑记录，双击列头设置字段，悬停列头查看完整类型和说明 |
| 字段 | 逐行查看字段名、Luban 类型、分组和说明，双击某一行编辑 |
| 原表 | 查看和编辑 CSV 表头、首列标记和数据，适合检查高级配置 |

| 快捷键 | 操作 |
| --- | --- |
| Ctrl+O | 选择工程 |
| Ctrl+B / Ctrl+K | 切换侧栏 / 搜索表或定义 |
| Ctrl+F / Enter | 在当前表格视图查找 / 跳到下一处匹配 |
| Ctrl+S / F5 | 保存当前文件 / 从磁盘重新加载工程 |

1. 选左侧已有数据表，或点击「数据表」旁的加号创建默认以 `id:int` 为主键的 map 表。新表和新类型确认后立即写入源文件。普通单元格和字段改动用 Ctrl+S 保存。在非编辑状态下用 Ctrl+V 粘贴制表符分隔的数据块。右键单元格或点击「…」可删除行或字段，红色标记的内容会在保存时删除，保存前可从同一菜单恢复。
2. 双击列头编辑字段。选类型、分组和生成方式，可组合列表、集合、字典、单表或多表引用。引用目标下拉框来自可识别主键的 map 表，多表用英文逗号分隔。引用列表会分别生成列表分隔符和元素的 ref 表达式。编辑器只把能原样生成的常用表达式还原为表单选项。选择「直接填写类型」可编辑「Luban 类型」原文。保存后运行「仅校验」检查值和引用。
3. 新建枚举或 Bean 时，选择 CSV 定义表或 XML。XML 支持模块名，首次自动登记空的 `Defines` 目录需要标准 JSON 格式的 luban.conf。已有未登记的定义或含注释的配置请先手工登记。已有 CSV 定义可在网格编辑，XML 在文本区编辑。点击「打开源文件」使用系统关联程序，外部修改后刷新。若磁盘内容变化，编辑器会拒绝覆盖。
4. 在底部选择客户端、服务端或双端，点击「仅校验」或「导出配置」。点击底部状态可查看日志，出错时日志会自动展开。双端都校验成功才写入。导出覆盖生成物中的手改内容。工具先在临时目录完整生成并比较结果，增量只写差异，全量重写全部目标文件。两者都会清理过期生成物。写入遇到 I/O 错误时尝试恢复已替换的文件。

| 操作 | 游戏目录参数之后的命令行选项 |
| --- | --- |
| 双端严格校验，允许生成物过期，保持目标目录不变 | `--target both --validate` |
| 校验并检查已提交产物是否最新 | `--target client --check` |
| 双端增量写入 | `--target both` |
| 服务端全量重写 | `--target server --full` |

首版面向 DDove 的 UTF-8 CSV 结构和单文件数据源。虚拟表格保留当前源文本、行偏移、最多 256 行解码缓存及编辑记录。字段助手要求存在 `##var`、`##type`、`##group`、`##`。尚未实现 Excel 内嵌编辑、完整 XML 可视化、反向引用图或按依赖跳过生成。复合数据源与高级定义通过原文件维护，最终由 Luban 严格校验。仅打开可信工程。

编辑器回归测试在临时工程运行，包含主题切换、视图切换、字段对话框往返、工程加载失败保护、CSV 引号与换行、并发修改保护、字段删除恢复、枚举和 Bean、引用失败、只校验与差异导出。

```powershell
py -3 Tools/dotnet11.py build Tools/LubanEditor -c Release
py -3 Tools/dotnet11.py Tools/LubanEditor/bin/studio/Release/net11.0-windows/DDove.LubanEditor.dll --test .local/editor-test.txt
```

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
py -3 Tools/luban.py Projects/DDoveGame
py -3 Tools/luban.py Projects/DDoveGame --check
py -3 Tools/luban.py Projects/DDoveGame --target server
```

客户端提交源表、`Client/Generated/Luban/` 和 `Client/Assets/Config/Tables.tres`。工具先在临时目录生成，Luban 拒绝重复主键时保留原有文件。`--check` 比对生成结果，有差异时失败且不改目标文件。过期的自动生成 C# 会被清理。请把手写扩展放在生成目录之外。回退时同时恢复源表、生成代码和数据。

服务端独立输出至游戏的 `Output/Luban/server/`，其中 `Generated/Luban/` 和 `Data/*.bytes` 均为可再生成的文件。引用 `Framework/Adapters/Luban/DDove.Luban.csproj`，按 `Framework/Tests/Smoke/Luban/Server/Program.cs` 使用 `TableReader.Read`。双端同名类型分开编译。不要把源表、服务端输出或私有字段放进客户端。当前验证仅覆盖独立 .NET 进程读表，尚未接入 Fantasy。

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
