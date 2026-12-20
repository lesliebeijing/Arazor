# Arazor 对三方 UI 库的支持验证

本次调研并验证了两个常用开源 Avalonia UI 库：

- [Semi.Avalonia](https://github.com/irihitech/Semi.Avalonia) 12.1.0.2：Avalonia 原生控件的主题，不新增控件。
- [TKCode.Arc](https://github.com/AIDotNet/TKCode.Arc) 1.3.4：带设计令牌、主题和动效的原生控件库。

两个可运行工程分别位于 [SemiAvaloniaDemo](SemiAvaloniaDemo/README.md) 和 [TKCodeArcDemo](TKCodeArcDemo/README.md)。

验证环境：macOS，.NET SDK 10.0.405，Arazor 0.7.0，Avalonia 12.2.1。

## 结论

| | Semi.Avalonia | TKCode.Arc |
|---|---|---|
| 库的形态 | 给 Avalonia 控件换主题 | 独立控件库 + 主题 / 令牌 / 动效 |
| Arazor 接入点 | `App.cs` 里 `Styles.Add(new SemiTheme { ... })` | `Program.cs` 里 `UseArc(arc => arc.UseArcControls()...)` |
| `.arazor` 里怎么写 | 直接写 Avalonia 控件标签 | 直接写 Arc 标签；与 Avalonia 同名的类型用 `@using` 别名 |
| 常用属性 / 枚举字面量 | 可用 | 可用 |
| `@bind` 双向绑定 | 可用，已验证 | 可用，已验证 |
| `@onClick` 等 CLR 事件 | 可用 | 可用 |
| `Classes` 样式类 | 可用 | 控件自身的 API 为主 |
| `ControlTheme` 变体 | 可行：资源键在 C# 里取出后通过 `Theme` 设置 | Arc 自带隐式主题，不需要设置 |
| 浅色 / 深色 | 页面按钮改 `RequestedThemeVariant` | `ThemeSwitcher` 或 `ArcTheme.Apply` |
| 非控件数据对象作为标签 | 不涉及 | 不支持；用 `ItemsSource` |
| XAML 标记扩展 / 资源键 | 不支持；用 C# 查找资源 | 不支持；用 C# 的 `ArcTokens` / 资源 API |
| 结论 | 完整可用，写法自然 | 常用组件可用；同名控件需要一个别名，少数组件有集成注意点 |

## 验证方法

两个工程都执行了：

```bash
dotnet build samples/SemiAvaloniaDemo/SemiAvaloniaDemo.csproj
dotnet build samples/TKCodeArcDemo/TKCodeArcDemo.csproj
```

并用临时工程做了无窗口验证（Avalonia.Headless + Skia，真实渲染到 PNG，同时模拟点击、键盘输入和属性变更）：

- 检查生成代码通过编译、界面能渲染出首帧、没有运行时异常。
- 点击浅色 / 深色切换，确认主题真的随控件变化。
- 在 `TextBox` / Arc `Input` 中输入或设置值，确认 `@code` 里的状态收到双向绑定。
- 调整 `ComboBox`、`Slider`、`TabControl` 和 Arc 的 `RadioGroup`、`SegmentedControl`、`Select`、`DatePicker`、
  `Switch`，确认对应状态更新。
- 检查页面启动时的 `ScrollViewer.Offset`，覆盖了下面提到的 Arc 滚动问题。

两边的检查都通过，构建 0 警告 0 错误。这个验证覆盖到“编译、渲染、常用交互、双向绑定、主题切换”，不覆盖
性能、无障碍、NativeAOT、全部控件或全部事件。

## Semi.Avalonia

### 接入

它只提供主题。工程里引用包，在 `App.Initialize` 里加入主题，并且不要再加入 Fluent：

```csharp
Styles.Add(new SemiTheme { Locale = CultureInfo.GetCultureInfo("zh-CN") });
```

`.arazor` 里就是普通的 Avalonia 控件。Semi 的样式类可以直接写在 `Classes` 上（如 `Primary`、`Danger`、
`TextArea`、`clearButton`），例如：

```razor
<Button Content="Primary" Classes="Primary" />
<TextBox PlaceholderText="请输入姓名" @bind-Text="_name" Classes="Bordered" />
```

### 主题变体

Semi 的 `CardBorder`、`TitleTextBlock`、`TagLabel` 等是 `ControlTheme` 资源。Arazor 不支持
`{DynamicResource ...}`，但可以在 C# 里取出来赋给 `Theme`：

```csharp
private static ControlTheme? Resource(string key)
    => Application.Current!.TryFindResource(key, out var value) ? value as ControlTheme : null;

private static ControlTheme? CardBorderTheme => Resource("CardBorder");
```

```razor
<Border Theme="@CardBorderTheme">
    <TextBlock Text="标题" Theme="@TitleTextBlockTheme" Classes="H2" />
</Border>
```

示例用了 `CardBorder`、`TitleTextBlock`、`TagLabel`，截图里能看到对应效果。`Locale` 在 C# 中是
`CultureInfo`，不是字符串。

### 已验证

浅色 / 深色切换、`TextBox` 绑定、`ComboBox` / `Slider` / `TabControl` 的选中状态绑定、`Slider` 驱动
`ProgressBar`、常见主题样式和标题 / 标签主题。`Semi.Avalonia.ColorPicker`、`DataGrid`、`TreeDataGrid`、`Dock`、
`Tabalonia`、`AvaloniaEdit` 是单独的包，本次没有验证。

## TKCode.Arc

### 接入

Arc 在 `AppBuilder` 上注册，`App` 类不需要改：

```csharp
.UseArc(arc => arc
    .UseArcControls()
    .WithTheme(t => t.Appearance(ArcAppearance.System).Accent(ArcAccentPreset.Blue)))
```

`.arazor` 顶部 `@using TKCode.Arc` 后就可以直接写 Arc 控件。

### 同名类型

Arc 的类型名和 `Avalonia.Controls` 相同的有：`Button`、`Calendar`、`Carousel`、`ContextMenu`、`DatePicker`、
`Slider`、`SplitButton`、`TabItem`、`TimePicker`、`TreeView`、`TreeViewItem`。在 Arazor 里用别名解决：

```razor
@using ArcButton = TKCode.Arc.Button
@using ArcDatePicker = TKCode.Arc.DatePicker
@using ArcSlider = TKCode.Arc.Slider
@using ArcTabItem = TKCode.Arc.TabItem
```

示例用了 `ArcButton`、`ArcDatePicker`、`ArcSlider`、`ArcTabItem`。别名标签会生成完全限定的 C# 类型名，不影响
属性、事件和绑定。

### 可用部分

示例里直接写标签并使用绑定 / 事件的 Arc 控件包括：`Avatar`、`Badge`、`Card`、`Button`、`Input`、`Textarea`、
`Select`、`DatePicker`、`Checkbox`、`Switch`、`RadioGroup`、`SegmentedControl`、`Alert`、`Progress`、`Slider`、
`Accordion`、`Tabs`、`ThemeSwitcher`。`Tabs` 的 `TabItem` 和 `Accordion` 的 `AccordionItem` 作为控件子项也能
直接写成标签；`Card`、`Button` 等通过 `[Content]` 取子内容。`@bind` 验证了 `Input.Text`、
`Switch.IsChecked`、`RadioGroup.SelectedIndex`、`SegmentedControl.SelectedIndex`、`Select.SelectedIndex`、
`DatePicker.SelectedDate`。

### 不能直接写标签的选项对象

Arc 的 `RadioOption`、`SegmentedOption` 是数据对象（继承 `AvaloniaObject`，不是 `Control`）。写成标签会生成
`RadioOption` 实例，随后运行时要求 `Control`，编译失败。错误类似：

```text
参数 1: 无法从“TKCode.Arc.RadioOption”转换为“Avalonia.Controls.Control”
```

解决办法是从 C# 通过 `ItemsSource` 传入对象，示例里就是这样做的：

```csharp
private static readonly RadioOption[] _plans =
[
    new() { Value = "hobby", Label = "Hobby", Description = "..." },
    new() { Value = "pro", Label = "Pro", Description = "..." },
];
```

```razor
<RadioGroup Header="套餐" ItemsSource="@_plans" @bind-SelectedIndex="_planIndex" />
```

### 选项控件引起的页面滚动

Arc 的 `RadioGroup` / `SegmentedControl` 在选中项变化时会把该项滚入可视区。Arazor 在挂载后才执行 `@bind`
对应 effect，把初始选中值写进去，因此外层 `ScrollViewer` 页面打开时会被滚动到选中项。示例的处理方式是在
根 `ScrollViewer` 上 `@ref`，在 `OnMount` 里把 offset 重置：

```razor
<ScrollViewer @ref="_page">
```

```csharp
protected override void OnMount()
{
    base.OnMount();
    Dispatcher.UIThread.Post(() => { if (_page != null) _page.Offset = default; }, DispatcherPriority.Loaded);
}
```

这个问题与纯 C# 构造时直接设置选中项不同；在示例页面里不重置的话，页面会在启动时停在选中项附近。

### 资源和令牌

Arc 文档里的 `{arc:ArcDesignTokenResource Surface}`、`{x:Static arc:ArcIcons.Check}` 等是 XAML 标记扩展，
Arazor 没有对应语法。需要读取令牌时用 C# 的 `ArcTokens`（例如 `ArcTokens.Bind`），图标可以引用
`ArcIcons` 的静态成员或使用自定义内容。示例主要依赖 Arc 控件自带的主题，不需要直接引用令牌。Arc 的
`ThemeSwitcher` 自带文案默认是英文，可以通过 `Text` / `Label` 属性覆盖；示例把它改成了“切换主题”。

### 未覆盖

`TKCode.Arc.Blocks`、`AdvancedCharts`（DataGrid）、`Markdown`、`Special`、`Workflow`、`Dock`、`Pdf` 等附加包，
以及 `@template` 和这些控件的复杂模板、NativeAOT、多语言切换 `UseLanguages` 本次都没有验证。

## Arazor 使用三方控件的规则

从这两个库的实际使用可以归纳出：

1. 三方控件按 C# 类型名解析，`@using` 导入命名空间后直接写成标签。类型需要有可用的公开无参构造函数；
   运行时按 `Control` 走控件树和内容槽。
2. 与默认命名空间（如 `Avalonia.Controls`）同名时，用 `@using 别名 = 完整类型名`，标签写别名。标签本身
   不支持 `arc:` 这样的 XAML 前缀。
3. 属性字面量、枚举、附加属性、CLR 事件 `@onXxx` 和 `@bind` 都按控件真实类型绑定；Arazor 不支持的 XAML
   标记扩展和属性元素语法要用 C# 构造。三方控件也能作为 `@style` 规则里的标签（写别名或 `@using` 后的类型名）。
4. 子元素按 `[Content]` 元数据放进 `Content` / `Items` / `Children`。`ItemsControl` 的条目必须是控件；
   非控件的选项对象通过 `ItemsSource` 传入。
5. 主题和资源在 C# 里注册或从 `Application` 资源查找；样式类用 `Classes`，规则写在 `@style` 块里或样式表文件里（也可以照旧用 C# 的 `Styles`）。
6. 需要从组件生命周期里处理三方控件副作用时，`@ref`、`OnMount`、`OnUnmount` 和 C# 事件订阅可用。

## 运行示例

```bash
dotnet run --project samples/SemiAvaloniaDemo/SemiAvaloniaDemo.csproj
dotnet run --project samples/TKCodeArcDemo/TKCodeArcDemo.csproj
```
