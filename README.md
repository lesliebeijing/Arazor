# Arazor — 用 Razor 语法写原生桌面 UI（C# · NativeAOT · Avalonia）

> 📖 **文档站**：<https://lesliebeijing.github.io/Arazor/>（由 [`docs-site/`](docs-site/) 构建）
>
> 同一套 Razor 语法 + Signals 响应式模型：Web 端是 **Jazor**（`.jazor` / JS），桌面端是 **Arazor**（`.arazor` / C#）。
> 两个项目各自独立成库：Web 端 Jazor 在 <https://github.com/lesliebeijing/Jazor>，本仓库是桌面端 Arazor。

![Arazor Playground](artifacts/arazor-mainview.png)

一个 `.arazor` 文件由 Roslyn 源生成器**在编译期**直接变成 Avalonia 控件代码。
没有 XAML、没有 RenderTree、没有包装层、没有反射——生成的就是 `new StackPanel()`、属性赋值和少量 effect：

```csharp
// 由 <Button Content="添加" Padding="16,6" @onClick="Add" /> 生成（节选）
var __c8 = new global::Avalonia.Controls.Button();
__c8.Content = "添加";
__c8.Padding = new global::Avalonia.Thickness(16, 6);
__c8.Click += (__arzSender, __arzArgs) => global::Arazor.Runtime.ArazorHandlers.Invoke(__arzSender, __arzArgs, Add);
```

属性按**真实类型**在编译期转换：枚举成员被限定（`FontWeight.Bold`）、`Width="Auto"` 变成 `double.NaN`、
`Grid.Row="1"` 变成 `Grid.SetRow(c, 1)`、`Foreground="#94A3B8"` 变成 `Color.FromArgb(0xFF, 0x94, 0xA3, 0xB8)`。
写错了会得到指向 `.arazor` 具体行列的诊断，例如 `ARZ0007: 枚举 FontWeight 没有成员 'Boldd'（可用：Thin, ExtraLight, …）`。

---

## 一个完整的组件

```razor
@using Arazor.Demo.Models

<StackPanel Spacing="12" Margin="16">
    <StackPanel Orientation="Horizontal" Spacing="8">
        <TextBox Width="270" PlaceholderText="新增待办事项，按回车添加…"
                 @bind-Text="_draft"
                 @onKeyDown="(_, e) => { if (e.Key == Key.Return) Add(); }" />
        <Button Content="添加" Padding="16,6" @onClick="Add" IsEnabled="@(_draft.Trim().Length > 0)" />
    </StackPanel>

    <TextBlock Text="@($"剩余 {Remaining} 项 / 共 {Items.Count} 项")" Foreground="#94A3B8" />

    @if (Items.Count == 0) {
        <TextBlock Text="暂无任务" />
    } else {
        <StackPanel Spacing="6">
            @foreach (var item in Items) {
                <CheckBox @key="item.Id" Content="@item.Title" @bind-IsChecked="item.Done" />
            }
        </StackPanel>
    }
</StackPanel>

@code {
    // 声明的名字就是响应式的值：像普通字段一样读写。
    [State] internal string _draft = "";

    public ReactiveList<TodoItem> Items { get; } = new() { new(1, "…", false) };

    [Derived] public int Remaining => Items.Count(x => !x.Done);

    private void Add()
    {
        var text = _draft.Trim();
        if (text.Length == 0) return;
        Items.Add(new TodoItem(Items.Max(x => x.Id) + 1, text, false));
        _draft = "";
    }
}
```

## 快速开始

第一次接触 Arazor？快速入门有[中文](getting_started.md)和[English](getting_started.en.md)两个版本：从新建工程讲到响应式状态、事件绑定、组件传值、插槽和回调，并带一个完整的待办清单示例。

**在自己的项目里用**：三条命令得到一个能跑的工程，窗口里显示的就是一个 `.arazor` 文件。项目模板 `Arazor.Templates` 从 0.3.0 起
随版本 tag 发布到 NuGet.org：

```bash
dotnet new install Arazor.Templates
dotnet new arazor -n Hello
cd Hello && dotnet run
```

> **用 Visual Studio 时：** 请用 **文件 → 打开 → 项目/解决方案** 打开生成的 `Hello.csproj`（或 `.sln`），
> 不要用 **打开文件夹**。文件夹视图下，保存 `.arazor` 后点运行可能被当成项目已是最新而跳过编译，仍然启动旧程序；
> 正常项目视图下的 F5 会重新编译。想在窗口不关闭的情况下刷新界面，用 `工具 → Arazor: Run with Hot Reload`。

想要更完整的起点，同一个模板包还有 `dotnet new arazor-app -n MyApp`（侧边栏外壳：store + `[Provide]`/`[Context]`、两个页面、主题切换、
Dialog、Toast、`[Shortcut]`、自带 headless 测试）和 `dotnet new arazor-form -n MyApp`（可编辑联系人表单：`ValidationField`、`AsyncCommand`、
`Toast`、`Dialog.Confirm`、`ReactiveList<Contact>`，也带测试）。

已经有自己的工程的话，加一个 NuGet 包引用 `<PackageReference Include="Arazor" Version="x.y.z" />` 就够了，见[接入自己的项目](https://lesliebeijing.github.io/Arazor/guide/existing-project#接入自己的项目)。

**给它加测试**：同一个模板包里有测试工程的模板。在应用的目录下 `dotnet new arazor-tests -n Hello -o tests` 得到
`tests/Hello.Tests`：应用的无头窗口、一个会通过的冒烟测试，和每个应用都要写的那组辅助（找控件、点击、输入、等待；包 `Arazor.Testing`）。

只想看看示例窗口、不装 .NET：在 [Releases](https://github.com/lesliebeijing/Arazor/releases) 里下载对应平台的 NativeAOT 包
（macOS arm64、Windows x64），解压后运行 `Arazor.Demo` 或 `Arazor.Demo.exe`。两个包都由 GitHub Actions 构建，并在那里通过了
不开窗口的界面检查（见[打包](https://lesliebeijing.github.io/Arazor/guide/packaging#打包)）；想在自己机器上确认包是好的，再跑一次 `--check-window`（见[真实窗口的验证](https://lesliebeijing.github.io/Arazor/guide/real-window#真实窗口的验证)）。

要自己构建需要 **.NET 10 SDK**（本机验证环境：macOS arm64，SDK 10.0.203，Avalonia 12.2.1）。

```bash
cd arazor

dotnet run --project demo/Arazor.Demo            # 运行示例窗口
dotnet watch --project demo/Arazor.Demo          # 同上，带热重载：改 .arazor 存盘就生效，见「热重载」
dotnet test  tests/Arazor.Tests                  # 1084 个测试：48 个响应式核心 + 3 个架构边界 + 103 个生成器 + 14 个热重载 + 9 个绑定器 + 3 个字符串表达式 + 14 个插槽与行协调 + 43 个端到端 + 40 个语法、编译入口、边打边读和片段 + 11 个 @template 行模板 + 15 个样式 + 5 个 @theme + 15 个 store + 12 个上下文与快捷键 + 10 个弹窗 + 4 个内置套件 + 5 个基类和接口 + 14 个泛型组件 + 134 个文档里的代码 + 50 个随机与泄漏 + 511 个语言服务 + 1 个生成器规模基准 + 4 个无障碍与本地化 + 5 个异步命令 + 2 个 effect 追踪 + 5 个表单与提示 + 1 个 DevTools
ARAZOR_BENCH=1 dotnet test tests/Arazor.Tests --filter FullyQualifiedName~GeneratorScaleTests   # 生成器大工程基准，默认不跑

dotnet publish demo/Arazor.Demo -c Release -r osx-arm64 -p:PublishAot=true -p:ArazorHeadlessCheck=true
P=demo/Arazor.Demo/bin/Release/net10.0/osx-arm64/publish/Arazor.Demo
$P --check        # 原生二进制里的响应式核心自检
$P --check-ui     # 不开窗口，用真实 Skia 构建整个界面并模拟点击 / 输入，37 项断言
$P --check-window # 打开一个真实的窗口，走真实的平台和合成器，18 项断言，几秒后自己关掉
$P --bench-lists  # 同一个列表分别用 @foreach 和 @template 写，量首帧、控件数和常驻内存
```

文档里的代码也有人读：`DocumentationTests` 把 README、两份入门指南和 `docs-site/` 的参考页、Cookbook 里的每个 `razor` 代码块交给生成器和 C# 编译器，
`csharp` 块要能解析、`xml` 块要完整，两份入门指南的代码必须一致——文档里的示例写错了，测试就红。

端到端测试用 `Avalonia.Headless` + **真实 Skia 渲染**：向 `TextBox` 打字、按回车、鼠标点击，再对控件树断言。
只为测试而写的组件放在 `tests/Arazor.Tests/Fixtures/`，测试工程自己会编译它们。
截图默认**不落盘**，每次跑测试不会改动仓库里的文件；只有设置了环境变量 `ARAZOR_SCREENSHOTS` 才重新生成
`artifacts/` 下的 PNG（也就是本页上面那张图）：

```bash
ARAZOR_SCREENSHOTS=1 dotnet test tests/Arazor.Tests          # macOS / Linux
$env:ARAZOR_SCREENSHOTS=1; dotnet test tests/Arazor.Tests    # Windows PowerShell
```

`ArazorHeadlessCheck=true` 是可选的发布属性：只有带上它，
示例才多出 `--check-ui`（多一个 `Avalonia.Headless` 包引用），用来验证原生二进制里的界面；平时发布不需要。
`--check-window` 不依赖它，任何构建里都有；`--bench-lists` 和 `--check-ui` 一样只在这种发布里有。

## 文档

完整的语法与运行时参考在文档站：<https://lesliebeijing.github.io/Arazor/>。

- [快速开始](https://lesliebeijing.github.io/Arazor/guide/getting-started) · [模板与项目骨架](https://lesliebeijing.github.io/Arazor/guide/templates) · [Cookbook](https://lesliebeijing.github.io/Arazor/cookbook/) · [参考索引](https://lesliebeijing.github.io/Arazor/reference/)
- 语法与运行时：
  [语法与标记](https://lesliebeijing.github.io/Arazor/reference/syntax) ·
  [响应式状态、store 与上下文](https://lesliebeijing.github.io/Arazor/reference/reactivity) ·
  [列表、虚拟列表与 RowList](https://lesliebeijing.github.io/Arazor/reference/lists) ·
  [组件、插槽、模板与泛型](https://lesliebeijing.github.io/Arazor/reference/components) ·
  [样式与主题](https://lesliebeijing.github.io/Arazor/reference/styles) ·
  [桌面内置套件](https://lesliebeijing.github.io/Arazor/reference/builtin) ·
  [诊断](https://lesliebeijing.github.io/Arazor/reference/diagnostics) ·
  [IDE 支持](https://lesliebeijing.github.io/Arazor/reference/ide) ·
  [热重载](https://lesliebeijing.github.io/Arazor/reference/hot-reload) ·
  [架构](https://lesliebeijing.github.io/Arazor/reference/architecture) ·
  [三方 UI 库支持](https://lesliebeijing.github.io/Arazor/reference/third-party) ·
  [已知限制与路线图](https://lesliebeijing.github.io/Arazor/reference/limitations)
- 构建：
  [NativeAOT](https://lesliebeijing.github.io/Arazor/guide/native-aot) ·
  [真实窗口的验证](https://lesliebeijing.github.io/Arazor/guide/real-window) ·
  [打包](https://lesliebeijing.github.io/Arazor/guide/packaging) ·
  [接入自己的项目](https://lesliebeijing.github.io/Arazor/guide/existing-project)

本文件保留项目介绍和快速开始；原来的完整参考已经迁到文档站，站点上的代码块同样由 `DocumentationTests` 校验。
