---
type: Playbook
status: active
tags: [Godot, UI, Tween, 绑定]
---
# 控件绑定与窗口动画

在游戏的 `Client/*.csproj` 中加入下列导入，窗口脚本引用 `DDove.UI`。框架只管理窗口中原生 Tween 的生命周期。布局、动效参数与显示内容留在游戏。

```xml
<Import Project="../../../Framework/Adapters/Godot/UI/UI.props" />
```

## 如何绑定

1. 在 Godot 场景树中右键目标控件，启用 Access as Unique Name。名称前出现 % 标记，场景中会保存 `unique_name_in_owner = true`。
2. 在窗口脚本的 `_Ready()` 中按类型获取控件，例如 `GetNode<Label>("%Caption")`。在同一场景所有者下移动层级仍可查找。改名要同步修改代码，嵌套子场景由自己的脚本绑定内部控件。
3. 在已进树且可见的窗口根节点上创建 Tween。动画归调用方窗口管理，属性目标可以是它的子控件。

```csharp
var caption = GetNode<Label>("%Caption");
var tween = this.CreateUITween();
tween.TweenProperty(caption, "modulate:a", 1.0f, 0.3).From(0.0f);
```

这里的 `this` 是窗口根 Control。`caption` 是被改变透明度的 Label。窗口内部调用原生 `CreateTween()`，Godot 绑定窗口并自动调度。继续使用原生的串并行、缓动和循环 API。直接调用原生 `CreateTween()` 创建的其他动画不受本扩展管理。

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

在 DDove 根目录运行 `py -3 Tools/assets.py`。Windows x64 的 LeanCLR 运行 `py -3 Framework/Adapters/LeanCLR.Godot/build.py --assets`。两者均检查 `DDOVE_UI_TWEEN_OK`。样例在 `Framework/Samples/AssetSmoke/UITweenChecks.cs`，覆盖自然完成、父级及窗口隐藏、重开、手动停止、退树与销毁、窗口间隔离。
