# 快速开始

Arazor 是给 .NET 的桌面 UI 框架：`.arazor` 文件里写 Razor 标记和 C#，Roslyn 源生成器在编译期把它们变成普通的 Avalonia 控件。
没有 XAML、没有运行时绑定，正常路径不需要反射。

## 准备

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- 任意编辑器：VS Code（安装 Arazor 扩展）或 Visual Studio 2026

## 第一个窗口

```bash
dotnet new install Arazor.Templates
dotnet new arazor -n Hello
cd Hello
dotnet run
```

模板里有一个 `MainView.arazor` 和一个把它放进窗口的 `MainWindow.cs`。打开 `MainView.arazor` 修改文字，再运行一次。

更多起点（都自带 `tests/`；三种模板的对比见[模板与项目骨架](/guide/templates)）：

```bash
dotnet new arazor-app -n MyApp    # 侧边栏外壳：导航、设置、主题切换、Dialog、Toast、快捷键
dotnet new arazor-form -n MyApp   # 可编辑联系人表单：校验、异步保存、提示、删除确认
```

## 加一点状态

把下面这个组件放进 `MainView.arazor`：

```razor
<StackPanel Spacing="12" Margin="16">
    <TextBlock Text="@($"Count: {Count}")" />
    <Button Content="+1" @onClick="Count++" />
</StackPanel>

@code {
    [State] public int Count { get; set; }
}
```

`[State]` 是响应式的值。标记里读它，写入后读到它的那几处会重新运行；不需要 `INotifyPropertyChanged` 或手工订阅。

## 运行带热重载

```bash
dotnet watch
```

在 `dotnet watch`（Debug 构建）下改 `.arazor` 文件并存盘，窗口不关，视图就换新；`[State]` 的值保留。
也可以在 VS Code 里用命令面板的 **Arazor: Run with Hot Reload**。

## 加测试

```bash
dotnet new arazor-tests -n Hello -o tests
dotnet test tests/Hello.Tests
```

测试工程用 `Avalonia.Headless` 驱动真实窗口，带一个会通过的冒烟测试。

## 发布成原生可执行文件

```bash
dotnet publish -c Release -r osx-arm64 -p:PublishAot=true
```

Windows 用 `-r win-x64`。生成的项目和语言服务不需要反射；工程里自己的 JSON 之类如果需要反射，按 .NET 的 AOT 指南写源生成上下文。

## 接下来

- [参考索引](/reference/)：语言、样式、组件、内建套件和诊断
- [完整入门（GitHub）](https://github.com/lesliebeijing/Arazor/blob/main/getting_started.md)：从状态、事件、组件传值、插槽到完整的待办清单
- [示例](https://github.com/lesliebeijing/Arazor/tree/main/samples)：GitClient、Zipster、FlowDeck 等完整应用
- [构建与发布](/guide/native-aot)：NativeAOT、真实窗口的验证、打包和接入现有项目
- [Cookbook](/cookbook/)：按任务找的短做法
