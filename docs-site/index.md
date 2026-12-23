---
layout: home
hero:
  name: Arazor
  text: 用 Razor 语法写原生桌面 UI
  tagline: C# · 编译期生成 · 没有 XAML 和 RenderTree · NativeAOT 友好
  image:
    src: /arazor-mainview.png
    alt: Arazor 示例窗口
  actions:
    - theme: brand
      text: 快速开始
      link: /guide/getting-started
    - theme: alt
      text: 语言参考
      link: /reference/
    - theme: alt
      text: GitHub
      link: https://github.com/lesliebeijing/Arazor
features:
  - title: 编译期，零包装
    details: .arazor 的标签直接变成 Avalonia 控件；属性、事件和字面量在编译期绑定到真实类型，写错时行列精确到字符。
  - title: Signals 响应式
    details: "[State]、[Derived]、[Effect]、ReactiveList 和 store，让状态到控件的更新是普通的 C# 控制流，不是运行时差异比较。"
  - title: 桌面该有的都有
    details: 样式与亮暗主题、虚拟列表、模板参数、对话框与 Toast、表单校验、快捷方式、上下文、热重载和稳定的语言服务。
  - title: NativeAOT 一等的
    details: 生成的就是 new StackPanel()、属性赋值和少量 effect。没有反射绑定，发布出来是一个自包含的原生可执行文件。
---

## 三十秒看一眼

```bash
dotnet new install Arazor.Templates
dotnet new arazor -n Hello
cd Hello
dotnet run
```

一个 `.arazor` 文件就是「Razor 标记 + C#」：标签是真实的 Avalonia 类型，`@code` 里的 `[State]` 就是响应式的值。

```razor
<StackPanel Spacing="12" Margin="16">
    <TextBlock Text="@($"Count: {Count}")" />
    <Button Content="+1" @onClick="Count++" />
</StackPanel>

@code {
    [State] public int Count { get; set; }
}
```

下一步：[快速开始](/guide/getting-started) · [模板](/guide/templates) · [Cookbook](/cookbook/) · [参考索引](/reference/) · [GitHub 上的完整文档](https://github.com/lesliebeijing/Arazor/blob/main/README.md)
