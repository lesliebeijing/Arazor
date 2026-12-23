# 三方 UI 库支持

Arazor 的标签就是 C# 类型名，三方 UI 库的控件和 Avalonia 自带控件走同一套规则：`@using` 导入命名空间后直接写成标签，
同名控件用 `@using 别名 = 完整类型名`，属性、事件、`@bind`、子内容和样式类都按控件真实类型解析。主题与控件库的注册仍写在
C# 里（`App.cs` 的 `Styles` 或 `Program.cs` 的 `AppBuilder`）。`@template`、XAML 标记扩展等 Arazor 自身的边界，
对三方控件同样适用。

已经用两个常用开源库做了接入验证，并各自提供了可运行示例：

- **Semi.Avalonia**（Avalonia 控件的主题）：[samples/SemiAvaloniaDemo](https://github.com/lesliebeijing/Arazor/blob/main/samples/SemiAvaloniaDemo/README.md)
- **TKCode.Arc**（原生 Avalonia 控件库）：[samples/TKCodeArcDemo](https://github.com/lesliebeijing/Arazor/blob/main/samples/TKCodeArcDemo/README.md)
- 完整调研结论、支持范围和差异点见 [samples/ThirdPartyUiSupport.md](https://github.com/lesliebeijing/Arazor/blob/main/samples/ThirdPartyUiSupport.md)。

主要结论：Semi.Avalonia 的主题直接作用于 Avalonia 控件，Arazor 页面几乎不用改写法；TKCode.Arc 的常用控件可以直接写标签，
`Button` / `Slider` / `TabItem` 等同名控件用别名，`RadioOption`、`SegmentedOption` 这类非控件的选项对象通过 `ItemsSource` 传入。

---
