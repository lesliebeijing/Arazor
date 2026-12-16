# Semi.Avalonia 主题示例

[Semi.Avalonia](https://github.com/irihitech/Semi.Avalonia) 是 Avalonia 原生控件的主题库，本身不新增控件。这个
Arazor 工程先在 `App.cs` 里加入 `SemiTheme`，再用 Avalonia 自带的 `Button`、`TextBox`、`ComboBox` 等控件写出
一个展示常用组件的页面。

![浅色主题](Screenshot.png)

![深色主题](ScreenshotDark.png)

截图由 Avalonia.Headless + Skia 渲染得到；点击页面右上角的“浅色 / 深色”按钮，应用里会实时切换主题。

## 运行

在仓库根目录执行：

```bash
dotnet run --project samples/SemiAvaloniaDemo/SemiAvaloniaDemo.csproj
```

## 依赖

| 包 | 版本 |
|---|---|
| Arazor | 0.6.1 |
| Avalonia.Desktop / Avalonia.Fonts.Inter | 12.2.1 |
| Semi.Avalonia | 12.1.0.2 |
| .NET | 10 |

## 接入方式

SemiTheme 取代 Fluent 主题，所以工程不引用 `Avalonia.Themes.Fluent`：

```csharp
public override void Initialize()
{
    RequestedThemeVariant = ThemeVariant.Light;
    Styles.Add(new SemiTheme { Locale = CultureInfo.GetCultureInfo("zh-CN") });
}
```

`SemiTheme.Locale` 在 C# 里的类型是 `CultureInfo`；XAML 里写的 `Locale="zh-CN"` 由 XAML 转换器处理。
浅色 / 深色通过 `Application.Current.RequestedThemeVariant` 切换。

## 页面里的组件

- 按钮：`Classes="Primary"`、`Secondary`、`Tertiary`、`Success`、`Warning`、`Danger`、`Small`、`Large`
- 输入：`TextBox` 的 `Bordered`、`clearButton`、`revealPasswordButton`、`TextArea` 样式
- 选择：`ComboBox`、`CheckBox`、`RadioButton`、`ToggleSwitch`
- 数值：`Slider`、确定与不确定进度条
- 标签与文字：`Label` 的 `TagLabel` 主题、`TextBlock` 的 `TitleTextBlock` 与标题 / 强调样式
- 导航与列表：`TabControl`、`ListBox`
- 卡片：`Border` 的 `CardBorder` 主题
- 双向绑定：`TextBox`、`ComboBox`、`Slider`、`TabControl`、`ListBox`

## Arazor 里要注意的地方

Arazor 没有 XAML 的 `{DynamicResource}` / `{StaticResource}` 标记扩展。主题里的 `ControlTheme` 资源（`CardBorder`、
`TitleTextBlock`、`TagLabel`）和样式类用 C# 获取，再通过 `Theme` 属性交给控件：

```csharp
private static ControlTheme? Resource(string key)
    => Application.Current!.TryFindResource(key, out var value) ? value as ControlTheme : null;
```

更完整的调研结论见 [三方 UI 库支持验证](../ThirdPartyUiSupport.md)。
