# TKCode.Arc 控件示例

[TKCode.Arc](https://github.com/AIDotNet/TKCode.Arc) 是面向 Avalonia 12 的原生组件库，自带设计令牌、主题、弹簧动效
和控件。这个 Arazor 工程在 `Program.cs` 里注册 Arc，然后用 Arc 标签展示常用组件。

![浅色主题](Screenshot.png)

![深色主题](ScreenshotDark.png)

截图由 Avalonia.Headless + Skia 渲染得到；点击右上角的 `ThemeSwitcher` 可以切换浅色 / 深色。示例的
`Program.cs` 使用 `ArcAppearance.System` 跟随系统，截图时为对比固定了浅色和深色。

## 运行

在仓库根目录执行：

```bash
dotnet run --project samples/TKCodeArcDemo/TKCodeArcDemo.csproj
```

## 依赖

| 包 | 版本 |
|---|---|
| Arazor | 0.7.0 |
| Avalonia.Desktop / Avalonia.Fonts.Inter | 12.2.1 |
| TKCode.Arc | 1.3.4 |
| .NET | 10 |

## 接入方式

Arc 在 `AppBuilder` 上注册，`App` 类不需要继承 Arc 的类型：

```csharp
AppBuilder.Configure<App>()
    .UsePlatformDetect()
    .WithInterFont()
    .UseArc(arc => arc
        .UseArcControls()
        .WithTheme(t => t.Appearance(ArcAppearance.System).Accent(ArcAccentPreset.Blue)))
    .LogToTrace();
```

## 页面里的组件

`Avatar`、`Badge`、`Card`、`Button`、`Input`、`Textarea`、`Select`、`DatePicker`、`Checkbox`、`Switch`、
`RadioGroup`、`SegmentedControl`、`Alert`、`Progress`、`Slider`、`Accordion`、`Tabs`、`ThemeSwitcher` 和文本控件。
开关、复选框、输入框、选择器等绑定了 `@code` 里的状态；`Button` 展示了 Primary / Secondary / Ghost / Danger /
Text 和加载状态。

## 同名控件

Arc 的 `Button`、`DatePicker`、`Slider`、`TabItem` 等类型名和 `Avalonia.Controls` 相同。`.arazor` 里没有 XAML
前缀，改用 `@using` 别名，标签就写别名：

```razor
@using ArcButton = TKCode.Arc.Button
@using ArcDatePicker = TKCode.Arc.DatePicker
@using ArcSlider = TKCode.Arc.Slider
@using ArcTabItem = TKCode.Arc.TabItem
```

Arc 文档列出的同名类型还有 `Calendar`、`Carousel`、`ContextMenu`、`SplitButton`、`TimePicker`、`TreeView`、
`TreeViewItem`；原理相同。

## 选项对象与滚动

- `RadioOption`、`SegmentedOption` 不是控件。它们不能直接写成 `.arazor` 标签（会编译失败），示例通过
  `ItemsSource` 传入。`Tabs` 的 `TabItem`、`Accordion` 的 `AccordionItem` 是控件，可以直接写成标签。
- Arc 的 `RadioGroup` / `SegmentedControl` 会把选中项滚入可视区。Arazor 在挂载后应用 `@bind` 的初始值时，
  这会让外层 `ScrollViewer` 打开时停在选中项处。示例在根 `ScrollViewer` 上用了 `@ref`，并在 `OnMount` 里用
  `Dispatcher.UIThread.Post` 把滚动位置重置到顶部。
- Arc 的 XAML 标记扩展（如 `ArcDesignTokenResource`）在 `.arazor` 里没有对应语法；需要时在 C# 里使用
  `ArcTokens` 或查找资源。

更完整的调研结论见 [三方 UI 库支持验证](../ThirdPartyUiSupport.md)。
