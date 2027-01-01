---
type: Playbook
status: active
tags: [Godot, UI, Tween, 绑定]
---
# 控件绑定与窗口动画

在游戏的 `Client/*.csproj` 中导入一次 `UI.props`。DDove 在构建时生成控件引用，并在运行时管理窗口的原生 Tween。布局、事件处理、动效参数和显示内容留在游戏。

```xml
<Import Project="../../../Framework/Adapters/Godot/UI/UI.props" />
```

## 只绑定带 % 标记的控件

1. 给窗口场景的根节点挂一个独立的 C# 脚本，例如 `Inventory.cs` 中的 `public partial class Inventory : Control`。文件名与类名一致。
2. 在场景树中选中需要访问的控件，右键勾选 **作为唯一名称访问（Access as Unique Name）**。可以多选。节点旁出现 `%` 即已标记，无需把 `%` 输入节点名。允许保留默认名称。
3. 保存 `.tscn` 并构建 C# 项目。只有标记过的静态控件才会出现在根脚本的 `UI.` 下。例如标记默认名的 Label 和 Button 后，在 `_Ready()` 中访问它们。点击后的行为由游戏脚本决定。

```csharp
public override void _Ready()
{
    UI.Label.Text = "准备就绪";
    UI.Button.Pressed += () => UI.Label.Text = "已确认";
}
```

| 场景中的控件 | 生成的属性 |
| --- | --- |
| 未标记的背景、布局容器 | 不生成 |
| `Left/%Button` 和 `Right/Button` | 仅生成左侧的 `UI.Button` |
| `%Button2`、`%标题` | `UI.Button2`、`UI.标题` |
| `%1 label`、`%class` | `UI._1_label`、`UI.@class` |

标记只对当前控件生效，子控件需单独标记。同一场景所有者下的唯一名称不能重复。如果两个 Button 都需要绑定，请分别命名，例如 `StartButton` 和 `BackButton`。特殊字符转为下划线，转换后重名会带上父路径，仍冲突时追加数字后缀。

移动、改名或取消标记后，保存场景并重新构建。取消标记会移除对应属性。如果没有标记任何可绑定控件，整个 `UI` 属性都不会生成。从全量生成版本升级时，给脚本实际使用的控件补上标记，按编译提示更新引用。

### 给控件快速加标记

- 单个控件可以按 `F2`、`Home`，在原名前输入半角 `%`，按回车确认。例如输入 `%Title`，Godot 将其识别为唯一名称标记，节点名仍是 `Title`，代码使用 `UI.Title`。
- Godot 4.8 默认没有给切换动作分配按键。在 **编辑器 → 编辑器设置 → 快捷键** 中搜索“切换作为唯一名称访问”（Toggle Access as Unique Name），为该动作指定按键。选中多个控件后可以一起切换。

### 生成范围与排查

- 本项目使用 .NET 10 SDK 和 C# 14。编译器从 `.tscn` 读取节点及根脚本，生成根类私有的 `UI` 属性。无需单独运行生成命令或提交生成文件。生成器位于 `Framework/Adapters/Godot/UI/Generator/`。
- 仅收集本场景显式声明原生类型且带 `unique_name_in_owner = true` 的 Control 及其子类。子场景内部控件交给子场景根脚本。继承场景中未写明类型的节点、运行时创建的列表项不展开。首次访问按相对路径查找并缓存。运行时销毁后重建的控件应由创建方管理引用。
- 没有生成属性时，检查控件旁的 `%`、项目导入、场景是否已保存、根脚本路径和同名 partial 类。多个场景共用一个根脚本，或者根类名、已有成员与 `UI` 冲突时，编译器会发出 `DDUI001` 并跳过该类。为不同布局使用独立根脚本，或消除命名冲突。

## 窗口动画

窗口脚本引入 `using DDove.UI;`。在已进树且可见的窗口根 Control 上创建 Tween，目标可以是子控件。例如场景中有已标记的 `%Caption`（Label）。

```csharp
var tween = this.CreateUITween();
tween.TweenProperty(UI.Caption, "modulate:a", 1.0f, 0.3).From(0.0f);
```

窗口内部调用原生 `CreateTween()`，Godot 绑定窗口并自动调度。继续使用原生的串并行、缓动和循环 API。直接调用原生 `CreateTween()` 创建的其他动画不受本扩展管理。

## 生命周期

| 事件 | 结果 |
| --- | --- |
| 播放完成 | 收到 Finished 后移除登记。最后一个动画完成后解除窗口监听 |
| 窗口或其父节点隐藏 | 通过 VisibilityChanged 和 IsVisibleInTree 检查实际可见性，终止该窗口登记的所有动画，包括暂停和循环动画 |
| 窗口离开场景树或释放 | TreeExiting 时清理。已停止的动画不会在重新进树时恢复 |
| 只隐藏动画目标 | 窗口仍可见时不影响窗口动画。需要按子控件独立管理时，改由它调用 CreateUITween |
| 主动中断 | `this.StopUITweens()` 立即停止本窗口全部登记动画。单独调用原生 `Kill()` 不触发 Finished，登记在下一次创建、隐藏、退树或统一停止时清除 |

窗口不可见时创建会抛出 InvalidOperationException。动画被中断时属性保持在当时的值，窗口自行设置隐藏后的默认状态和重开时的起点。不要仅依靠 Finished 执行必须发生的清理，也不要对可能被中断的动画无限等待 Finished。

隐藏期间，[纹理绑定](资源管理.md) 仍保留。动画停止与资源释放是两个独立操作。

## 验证

在 DDove 根目录运行 `py -3 Tools/check_ui.py`，验证标记增删、全部取消、移动控件、标识符转换及共享脚本冲突。用 `py -3 Tools/assets.py` 验证官方 Godot 的工程和独立 PCK。Windows x64 的 LeanCLR 运行 `py -3 Framework/Adapters/LeanCLR.Godot/build.py --assets`。两种宿主都已验证 `DDOVE_UI_BINDINGS_OK` 和 `DDOVE_UI_TWEEN_OK`。`Framework/Tests/Smoke/Assets/Main.tscn` 演示同名按钮中仅标记一个，以及中文名称绑定。动画测试在 `Framework/Tests/Smoke/Assets/UITweenChecks.cs`，覆盖自然完成、父级及窗口隐藏、重开、手动停止、退树与销毁、窗口间隔离。
