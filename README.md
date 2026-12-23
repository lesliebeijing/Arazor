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

想要更完整的起点，同一个模板包还有 `dotnet new arazor-app -n MyApp`（侧边栏外壳：store + `[Provide]`/`[Context]`、两个页面、主题切换、
Dialog、Toast、`[Shortcut]`、自带 headless 测试）和 `dotnet new arazor-form -n MyApp`（可编辑联系人表单：`ValidationField`、`AsyncCommand`、
`Toast`、`Dialog.Confirm`、`ReactiveList<Contact>`，也带测试）。

已经有自己的工程的话，加一个 NuGet 包引用 `<PackageReference Include="Arazor" Version="x.y.z" />` 就够了，见[接入自己的项目](#接入自己的项目)。

**给它加测试**：同一个模板包里有测试工程的模板。在应用的目录下 `dotnet new arazor-tests -n Hello -o tests` 得到
`tests/Hello.Tests`：应用的无头窗口、一个会通过的冒烟测试，和每个应用都要写的那组辅助（找控件、点击、输入、等待；包 `Arazor.Testing`）。

只想看看示例窗口、不装 .NET：在 [Releases](https://github.com/lesliebeijing/Arazor/releases) 里下载对应平台的 NativeAOT 包
（macOS arm64、Windows x64），解压后运行 `Arazor.Demo` 或 `Arazor.Demo.exe`。两个包都由 GitHub Actions 构建，并在那里通过了
不开窗口的界面检查（见[打包](#打包)）；想在自己机器上确认包是好的，再跑一次 `--check-window`（见[真实窗口的验证](#真实窗口的验证)）。

要自己构建需要 **.NET 10 SDK**（本机验证环境：macOS arm64，SDK 10.0.203，Avalonia 12.2.1）。

```bash
cd arazor

dotnet run --project demo/Arazor.Demo            # 运行示例窗口
dotnet watch --project demo/Arazor.Demo          # 同上，带热重载：改 .arazor 存盘就生效，见「热重载」
dotnet test  tests/Arazor.Tests                  # 1085 个测试：48 个响应式核心 + 3 个架构边界 + 103 个生成器 + 14 个热重载 + 9 个绑定器 + 3 个字符串表达式 + 14 个插槽与行协调 + 43 个端到端 + 40 个语法、编译入口、边打边读和片段 + 11 个 @template 行模板 + 15 个样式 + 5 个 @theme + 15 个 store + 12 个上下文与快捷键 + 10 个弹窗 + 4 个内置套件 + 5 个基类和接口 + 14 个泛型组件 + 135 个文档里的代码 + 50 个随机与泄漏 + 511 个语言服务 + 1 个生成器规模基准 + 4 个无障碍与本地化 + 5 个异步命令 + 2 个 effect 追踪 + 5 个表单与提示 + 1 个 DevTools
ARAZOR_BENCH=1 dotnet test tests/Arazor.Tests --filter FullyQualifiedName~GeneratorScaleTests   # 生成器大工程基准，默认不跑

dotnet publish demo/Arazor.Demo -c Release -r osx-arm64 -p:PublishAot=true -p:ArazorHeadlessCheck=true
P=demo/Arazor.Demo/bin/Release/net10.0/osx-arm64/publish/Arazor.Demo
$P --check        # 原生二进制里的响应式核心自检
$P --check-ui     # 不开窗口，用真实 Skia 构建整个界面并模拟点击 / 输入，37 项断言
$P --check-window # 打开一个真实的窗口，走真实的平台和合成器，18 项断言，几秒后自己关掉
$P --bench-lists  # 同一个列表分别用 @foreach 和 @template 写，量首帧、控件数和常驻内存
```

文档里的代码也有人读：`DocumentationTests` 把 README、两份入门指南和 `docs-site/` 的 Cookbook 里的每个 `razor` 代码块交给生成器和 C# 编译器，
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

### NativeAOT

| macOS arm64 · .NET 10.0.7 · Avalonia 12.2.1 | 结果 |
|---|---|
| AOT / 裁剪分析告警 | 0（`TrimMode=partial` 与 `full` 都是 0） |
| 原生可执行文件（Mach-O arm64） | 18.00 MB |
| Skia / HarfBuzz / AvaloniaNative 原生库 | 20.2 MB（15.2 + 2.9 + 2.1） |
| `--check`（响应式核心） | OK，`dynamic code: False` |
| `--check-ui`（整个界面 + 交互，无窗口） | 26 / 26 断言通过（含从程序集资源解码图片） |
| `--check-window`（真实窗口，见下一节） | 16 / 16 断言通过 |
| 进程启动 → 完成整个界面检查（构建 + 布局 + 首帧 + 点击/输入 + 截图） | 原生约 750 ms，JIT Release（`dotnet Arazor.Demo.dll`）约 1.2 秒 |
| 进程启动 → 仅响应式核心自检 `--check` | 原生约 6 ms，JIT 约 27 ms |
| 发布产物 | 38.2 MB / 5 个文件，自包含；框架依赖的 JIT 版是 32.0 MB / 38 个文件，另外还需要安装 .NET 10 运行时 |

运行时和生成的代码都不用反射，也不需要动态生成代码，所以 AOT 分析是零告警。唯一的例外是[热重载](#热重载)那一条路
（`HotReload`、`ReusePool`）：它用反射读新版本的组件，方法上都标了 `RequiresUnreferencedCode`，只有 `dotnet watch` 启动的
进程才走得到；NativeAOT 发布里，换实例的那一段被编译器整个去掉（原生二进制里找不到它）。完整裁剪（`-p:TrimMode=full`）
同样零告警，三种检查都通过，体积只差 0.03 MB（可执行文件的大头是 Avalonia 自身，不在裁剪范围内），示例因此保留较保守的 `partial`。

计时是外部计时的中位数（每项 15 次，另有 2 次预热不计入），只说明趋势：界面代码越多，JIT 预热的差距越大。
以上数字在本机测得；Windows 和真实桌面的情况见下一节。

**发布自己的应用**：在应用工程上运行 `dotnet publish MyApp.csproj -c Release -r osx-arm64 -p:PublishAot=true`
（Windows 用 `win-x64`）。Arazor 的运行时和生成代码不需要反射；应用自己用 `System.Text.Json` 等反射机制的地方要按 .NET 的
AOT 指南处理，例如为 DTO 加 `JsonSerializerContext`。完整应用示例是 [SnippetVault](samples/SnippetVault/README.md)，它的
[SnippetJsonContext.cs](samples/SnippetVault/Services/SnippetJsonContext.cs) 演示了 JSON 源生成，并带有
[headless 测试工程](samples/SnippetVault/tests/SnippetVault.Tests)。另一个完整示例是
[FlowDeck](samples/FlowDeck/README.md)：鼠标拖拽、撤销/重做、异步保存和多看板，同样带
[headless 测试工程](samples/FlowDeck/tests/FlowDeck.Tests)。第三个示例
[LogLens](samples/LogLens/README.md) 演示后台流式读取、批量 UI 更新和虚拟化列表。这三个示例用的是这一版的整套写法：[弹窗服务](#弹窗服务)、
[快捷键](#快捷键)、`@style` 样式表，SnippetVault 的列表是 `RowList`，LogLens 的状态和逻辑在一个 [store](#store没有视图的响应式类) 里。第四个示例
[Branch](samples/Branch/README.md) 演示递归组件、层级大纲和 keyed 子组件生命周期。第五个示例
[Lumen](samples/Lumen/README.md) 演示自绘控件、异步图片解码、缩略图缓存和多窗口。第六个示例
[Inkstone](samples/Inkstone/README.md) 演示 `TextBlock` 内联元素、动态图片路径绑定和本地 Markdown 笔记编辑器。
只想看一个控件的用法可以读 [WebViewDemo](samples/WebViewDemo/README.md)（内嵌原生 WebView）和
[VideoDemo](samples/VideoDemo/README.md)（`TKCode.Arc.Video` 的 `VideoPlayer`）。
需要完整的窗口应用示例时，[GitClient](samples/GitClient/README.md) 演示本机 Git 仓库的状态、
暂存、差异、提交、分支、历史和同步操作。
另一个完整示例是 [Zipster](samples/Zipster/README.md)：WinRAR 风格的压缩管理器，浏览、预览和解压
ZIP / TAR / TAR.GZ / GZ / 7Z / RAR，创建 ZIP / TAR / TAR.GZ，删除 ZIP 条目并做 CRC32 校验。

### 真实窗口的验证

不开窗口的检查证明不了「窗口真的出得来」。`--check-window` 补上这一段：在真实的桌面上打开示例自己的主窗口，
经过真实的平台后端、合成器和本机字体，操作一遍后自己关掉。它不需要任何额外依赖，所以**每个构建、每个下载下来的包里都有**：

```bash
./Arazor.Demo --check-window              # macOS
.\Arazor.Demo.exe --check-window          # Windows
```

窗口会在屏幕上出现几秒，输出 18 行 `[PASS]` 和 `result: OK`，并在同目录留下两张截图
（`arazor-window.png`、`arazor-window-dialog.png`，按桌面的缩放比例）。每一项对应一件只有真实窗口才能证明的事：

| 检查 | 只有真实窗口才能证明的部分 |
|---|---|
| 系统建了一个窗口 | 平台句柄（macOS 的 `NSWindow`、Windows 的 `HWND`）、客户区尺寸、桌面的缩放比例 |
| 合成器在出帧 | 头三帧的回调到来（最多等 5 秒，并报出等了多久）；并报出进程启动到第一帧的时间 |
| 页面画得出来，而且停在顶部 | 按桌面缩放比例（如 Retina 的 2×）渲染出的位图不是空白，中文有字形 |
| 操作生效 | 点击、输入、回车、滚动、`Escape` 之后，页面内容随之改变 |
| 弹窗 | 遮罩层盖住整个窗口，`@autofocus` 把焦点交给它；`ShowDialog` 开出第二个带句柄的窗口并带回结果；`Flyout` 开在平台的弹出层里；[弹窗服务](#弹窗服务)的确认框由平台的合成器画出来，点确定之后 `await` 后面那段才运行 |
| 虚拟列表 | 十万条数据的列表在页面里只占一块；跳到最后一行后那一行画在列表里，画面的像素确实换了 |
| 关窗即退出 | `Closed` 事件到达，进程以退出码结束 |

| | 进程启动 → 合成器画出第一帧 | 完成整个 `--check-window`（大部分是固定的等待） |
|---|---|---|
| 原生 | 约 150 ms | 约 3.6 秒 |
| JIT Release | 约 450 ms | 约 3.8 秒 |

这两次测量时窗口都没有成为活动窗口（于是「焦点在弹窗里」那一项被跳过），检查为此固定多等了 1 秒；
窗口照常成为活动窗口时，整个检查短 1 秒左右。

**它不覆盖的**：Avalonia 12 的公开 API 没有向真实窗口注入系统输入的入口，所以鼠标和键盘事件是自检直接派发给控件的，
不经过操作系统和窗口的命中测试。真实鼠标、真实键盘、输入法、多显示器与 DPI 切换仍然要手工点一遍。

目前的覆盖范围：

- **GitHub Actions，三个系统各开一次真窗口**：工作流的 `window` 任务在 macOS arm64、Windows x64、Linux x64 的 runner 上用 JIT 构建示例，
  各跑一遍 `--check`、`--check-ui`、`--check-window`，截图留在那次运行的 Artifacts 里（下载需要登录 GitHub）。Linux 的 runner 没有显示器，
  用 `xvfb` 开一个虚拟的；示例因此第一次在 Linux 上构建并开窗。三个任务各一分半钟左右。
- **macOS arm64**：本地的 JIT 和 NativeAOT 都用 `--check-window` 自动验证（上面和 NativeAOT 一节的数字都来自这台机器）。
- **Windows x64**：除了 CI，在真实的 Windows 桌面上手工运行过下载下来的 NativeAOT 包，窗口和交互都正常。
- **Linux x64**：CI 的虚拟显示器里 18 项全过；真实桌面（X11、Wayland）上没有人看过。

runner 的桌面是虚拟机或没人看的会话，有三样它证明不了：窗口通常不会成为活动窗口（「焦点在弹窗里」那一项因此被跳过）；
合成器要等一会儿才稳定出帧（检查为此最多等 5 秒）；没有输入法。发布前在真机上照下面的清单点一遍：

| 项目 | 怎么点 |
|---|---|
| 输入法 | 在示例的输入框（Echo、待办、新建文件夹）里切到中文 / 日文输入法：候选窗跟着光标走，拼音上屏不重不漏，组合中的字不被 `@bind` 写进状态，`Escape` 清掉组合而不是关掉弹窗 |
| 焦点 | 点到别的应用再点回来：窗口成为活动窗口时 Tab、回车、`Escape` 都到达，弹窗里的 `@autofocus` 再次拿到焦点 |
| 多显示器 | 把窗口拖到另一台缩放比例不同的显示器上（比如 Retina 拖到 1080p）：字号和位图不糊，弹窗仍盖住整个窗口 |
| 高 DPI | 在 150% / 200% 缩放的 Windows 上开一次：布局不挤，`@template` 的行高一致 |
| 弹出层 | 打开 `Flyout`：它出现在鼠标旁，点外面会关掉，关掉前不抢页面的键盘 |
| 右键菜单 | 在第 11 块的列表上右键一行：菜单出现在鼠标旁，点「重命名…」后弹窗的输入框里已有这个名字；点别处菜单关掉，页面不动 |
| 弹窗服务 | 点第 11 块的「清空…」：页面变暗、点不动，`Tab` 只在弹窗里走，`Escape` 之后焦点回到按钮上；弹窗开着时按 Ctrl+L，消息不清空 |
| 剪贴板与撤销 | 输入框里 Ctrl+C / V / Z 正常，各平台的快捷键习惯（macOS 的 Cmd）对得上 |

![真实窗口里的示例，Retina 2×（--check-window 留下的截图）](artifacts/arazor-window.png)

### 打包

```bash
pack/osx-arm64-aot.sh       # 在 macOS 上运行 → dist/Arazor.Demo-osx-arm64-aot.zip（原生，Apple Silicon）
pack/win-x64-jit.sh         # 在 macOS 上运行 → dist/Arazor.Demo-win-x64-jit.zip（Windows 自包含，JIT，不是原生）
pack\win-x64-aot.cmd        # Windows 上运行      → dist\Arazor.Demo-win-x64-aot.zip（原生，x64）
pack/nuget.sh               # 任何系统           → dist/nuget/ 下的 Arazor、Arazor.Testing、Arazor.LanguageClient 和 Arazor.Templates 四个 .nupkg，先按使用者的方式各验证一遍
```

**最省事的出包方式是 GitHub Actions**：推送到 `main`（只改了 `*.md` 或 `LICENSE` 的推送不算），或者在 Actions 页面手动运行
「Native AOT packages」，
[`.github/workflows/native-aot.yml`](.github/workflows/native-aot.yml) 会在 macOS arm64 和 Windows 的 runner 上各跑一遍
上面两个原生包的脚本，把 `Arazor.Demo-osx-arm64-aot.zip` 和 `Arazor.Demo-win-x64-aot.zip` 挂在该次运行页面的
Artifacts 里（下载需要登录 GitHub，保留期默认 90 天，以仓库设置为准）。每个 job 还会把打好的 zip 解开，从解开的目录里
再跑一遍 `--check` 和 `--check-ui`，所以 job 是绿色的就表示包在目标系统上能跑；体积、SHA-256 和构建用的 SDK 版本
写在这次运行的标注（Notice）里。两个 job 各两分钟左右。还有一个 job 在 Linux 的 runner 上跑单元测试（不开窗口）：
它失败了，这次运行就算失败，发布和 Release 也都不进行。还有一组 `window` job，在三个系统的 runner 上各用 JIT 构建示例、开一次真窗口
（见[真实窗口的验证](#真实窗口的验证)）。名字是 `ci-*` 或 `ci/*` 的分支推送时，整个工作流照样跑（打包但不发布）。推送 `0.1.0` 或 `v0.1.0` 这样的版本 tag 时，这两个包和两个 IDE 扩展的 `.vsix` 还会发布成一个
GitHub Release（说明里带 SHA-256）：在仓库的 [Releases](https://github.com/lesliebeijing/Arazor/releases) 页面里（比如
[0.1.0](https://github.com/lesliebeijing/Arazor/releases/tag/0.1.0)），不用登录就能下载，也不会过期。

NativeAOT 不能跨操作系统编译（在 macOS 上发布 `win-x64` 时 SDK 直接报 `Cross-OS native compilation is not supported`），
所以 Windows 的原生包必须在 Windows 上生成。自己构建的话：把工程目录拷过去（去掉 `bin`、`obj`、`dist`），运行 `pack\win-x64-aot.cmd`。那里需要 .NET 10 SDK 和 Visual Studio 2022 的「使用 C++ 的桌面开发」工作负载
（提供 `link.exe` 和 Windows SDK）；脚本在发布后会自动运行 `--check` 和 `--check-ui`，两者都通过才打出 zip。

上面的脚本都带 `ArazorHeadlessCheck=true`，所以两个平台的包验证方式相同（包内有 `README.txt`）；
去掉这个属性就是不含 `--check-ui` 的普通发布（`--check-window` 仍然在）。在 Windows 上 `Arazor.Demo.exe` 是窗口程序，`--check` / `--check-ui`
会把输出写到启动它的那个控制台窗口里。

**NuGet 包用受信任发布（Trusted Publishing），哪里都不用保存 API key。** `nuget` job 在每次运行时都打包：`Arazor` 本身，测试辅助包
`Arazor.Testing`，项目模板 `Arazor.Templates`，以及语言服务的客户端 `Arazor.LanguageClient`（只含客户端程序集，不依赖任何包）。它把 `Arazor` 交给两个只引用了包的工程去用（`tests/Package/`：一个用 Arazor 写的小类库，
一个只通过这个类库拿到 Arazor 的测试工程），再从模板包启动一个应用和它的测试工程、在仓库之外编译一遍并把测试跑一遍（`templates/`），
所以每次推送到 `main` 都会知道这四个包是不是还好的。NuGet.org 上这个仓库的受信任发布策略要认得这四个包 id。
只有版本 tag 才发布：`publish-nuget` job 声明 `id-token: write`，GitHub 给它一个签名令牌，`NuGet/login` 拿它向 NuGet.org 换一个
有效期一小时的临时 API key，然后 `dotnet nuget push`。NuGet.org 登记的受信任发布者认的是工作流文件的名字（`native-aot.yml`），
所以推送的 job 只能放在这个文件里。推到 NuGet.org 的版本收不回来，同版本也不能重传，因此先验证、后发布，GitHub Release 也排在它后面：
一个版本 tag 要么全部发出去，要么重跑。在 Actions 页面手动运行只做到换取 API key 这一步，不推送，可以在花掉一个版本号之前
确认发布者配置是对的。

**IDE 的两个扩展也在这里构建，并随版本 tag 发布。** `vscode-extension` job 在 Linux 的 runner 上运行 `ide/vscode/scripts/build.sh`，
`vs-extension` job 在带 Visual Studio 2026 的 `windows-2025` runner 上运行 `ide\vs\scripts\build.ps1`；两边都是把语言服务发布进扩展、
把包打出来、再解开检查一遍，两个 `.vsix` 每次运行都作为 artifact 上传。只有版本 tag 才发布：`publish-vscode` 用
`vsce publish --oidc`；`publish-vs` 用 `Microsoft.VSSDK.BuildTools` 18.11.1098 里的 `VsixPublisher.exe`，工作流自己用 GitHub 的
OIDC 令牌换一个 15 分钟有效的凭据，再以 `-personalAccessToken` 交给它（18.13 的 VsixPublisher 上传会得到 VS30063，18.12.1606
认证会得到 VsixPub0031，18.11.1098 的 `-oidc` 交换没带 api-version、VsixPub0047）。和 NuGet 一样是受信任发布（job 声明
`id-token: write`，不用保存 PAT）。
在 publisher `lesliebeijing` 的 Trusted Publishing 页面建一条 policy：
Repository owner `lesliebeijing`、Repository `Arazor`、Workflow `native-aot.yml`；两个市场都认它。扩展在
[VS Code Marketplace](https://marketplace.visualstudio.com/items?itemName=lesliebeijing.arazor) 和
[Visual Studio Marketplace](https://marketplace.visualstudio.com/items?itemName=lesliebeijing.lesliefangarazor)，
两个 `.vsix` 也挂在同一个 GitHub Release 上。扩展的版本是各自清单里的（`ide/vscode/package.json` 的 `version`、
`ide/vs/Arazor.VisualStudio/Arazor.VisualStudio.csproj` 的 `Version`，VSIX 清单里的版本一起改），跟 tag 的版本无关：tag 发的是当时
清单里的扩展版本。VS Code 市场里已有的版本会跳过（`--skip-duplicate`），Visual Studio 的同版本会被覆盖，所以重跑同一个 tag 也没有问题。

### 接入自己的项目

**新开一个工程**：`dotnet new install Arazor.Templates`，然后 `dotnet new arazor -n Hello`（见[快速开始](#快速开始)）。生成的工程引用与模板包
同版本的 `Arazor`，带一个 `MainView.arazor` 和把它放进窗口的 `MainWindow.cs`；工程名里的连字符、空格在命名空间里变成下划线
（`my-app` 的命名空间是 `my_app`）。它的测试是另一个模板起的工程：`dotnet new arazor-tests -n Hello -o tests`（见下面）。

**加进已有的工程**：一个包就够，运行时和源生成器都在里面。

```xml
<ItemGroup>
  <!-- 版本号和 Releases 的 tag 一致；已发布的版本见 https://www.nuget.org/packages/Arazor -->
  <PackageReference Include="Arazor" Version="x.y.z" />
  <!-- Arazor 依赖的是 Avalonia 本身；平台后端和主题照 Avalonia 的惯例自己加 -->
  <PackageReference Include="Avalonia.Desktop" Version="12.2.1" />
  <PackageReference Include="Avalonia.Themes.Fluent" Version="12.2.1" />
</ItemGroup>
```

包里带一个属性文件：工程里所有 `**/*.arazor` 都交给生成器，生成器也拿得到 `RootNamespace`（组件的类名是它加上文件所在的文件夹），
不用再写 `AdditionalFiles` 或 `Analyzer`。同一个文件里还有一行 `Watch`：`dotnet watch` 默认只看会被编译的文件，不看 `AdditionalFiles`，
没有这一行就没有[热重载](#热重载)。Arazor 是经别的包间接带进来的也一样，比如一个用 Arazor 写的控件库。
标记里写 `Source="/Assets/logo.png"` 的图片仍然是 Avalonia 资源：`<AvaloniaResource Include="Assets/**" />`。

**从源码用**（改 Arazor 本身的时候）：

```xml
<ItemGroup>
  <PackageReference Include="Avalonia.Desktop" Version="12.2.1" />
  <ProjectReference Include="path/to/Arazor.Runtime/Arazor.Runtime.csproj" />
  <!-- 生成器在编译器进程里运行，不是运行时依赖 -->
  <ProjectReference Include="path/to/Arazor.Generator/Arazor.Generator.csproj"
                    OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
</ItemGroup>

<ItemGroup>
  <AdditionalFiles Include="**/*.arazor" />
  <!-- 要热重载的话：让 dotnet watch 也看这些文件（用包的工程由包里的属性文件带上） -->
  <Watch Include="**/*.arazor" />
  <!-- 标记里写 Source="/Assets/logo.png" 的图片：作为 Avalonia 资源嵌入程序集 -->
  <AvaloniaResource Include="Assets/**" />
</ItemGroup>
```

两种方式下应用都照 Avalonia 的方式启动（纯 C#：`AppBuilder.Configure<App>().UsePlatformDetect()…`），主题用 `Styles.Add(new FluentTheme())`，全程不写 XAML。

**给自己的应用加测试**：`dotnet new arazor-tests` 起测试工程（在模板包 `Arazor.Templates` 里，和应用模板在一起），在应用的目录下运行：

```bash
dotnet new arazor-tests -n MyApp -o tests
dotnet test tests/MyApp.Tests
```

生成的工程引用应用工程和 `Arazor.Testing` 包，带一个会通过的冒烟测试。`-n` 是应用的名字，`-o` 是测试工程放的位置。应用的工程要把这个
目录排除在外（模板起的应用已经写了 `<DefaultItemExcludes>$(DefaultItemExcludes);tests/**</DefaultItemExcludes>`），否则应用会把这些测试
文件也编进去。

`Arazor.Testing` 里是每个应用的测试都要写的那几样：`TestUi` 找控件、点击、输入、等待；`TestApp` 起无头应用；`TempDirectory` 是用完就删的
临时目录。Headless 入口于是只有一行：

```csharp
using Avalonia;
using Avalonia.Headless;
using MyApp;

[assembly: AvaloniaTestApplication(typeof(MyApp.Tests.HeadlessApp))]

namespace MyApp.Tests;

public static class HeadlessApp
{
    public static AppBuilder BuildAvaloniaApp() => TestApp.Build<App>();
}
```

测试用 `[AvaloniaFact]` 标记。`new MainWindow().Show()` 之后 `TestUi.Settle(window)`（运行 dispatcher 的队列和几帧渲染），再用
`TestUi.Click`、`TestUi.Key`、`TestUi.SetText` 模拟操作；`TestUi.Find<T>`、`FindAll<T>`、`ByName<T>`、`Button` 在**可视树**里找控件，
所以 `Dialog` 服务的弹窗也找得到（它在窗口的 adorner 层里，不在逻辑树里：`TestUi.DialogBox`、`HasDialog`、`DialogText`）；
`TestUi.WaitUntil` 把 dispatcher 和渲染定时器一直推到条件成立。下面这些测试工程用的都是它，每个里只剩下自己的那一部分（打开哪个窗口、
找自己的卡片、标签）。完整可运行样板见
[SnippetVault 测试工程](samples/SnippetVault/tests/SnippetVault.Tests)：它构造真实窗口，覆盖编辑、弹窗、快捷键、持久化、
导入导出和 2000 行虚拟化。[FlowDeck 测试工程](samples/FlowDeck/tests/FlowDeck.Tests) 另外覆盖指针拖拽、
右键菜单、多看板、撤销/重做和异步保存。[LogLens 测试工程](samples/LogLens/tests/LogLens.Tests) 覆盖真实临时文件的
后台 tail、批量 UI 追加、暂停/恢复、截断/重现、多标签、筛选、取消和 10,000/100,000 行性能探针，另有不开窗口的 store 测试。
[Branch 测试工程](samples/Branch/tests/Branch.Tests) 覆盖递归组件、keyed 复用、子树卸载、100 层深链和 1000 节点性能探针。
[Lumen 测试工程](samples/Lumen/tests/Lumen.Tests) 用临时生成的 PNG 覆盖异步缩略图服务、虚拟化行租约、自绘滚轮/拖动缩放、多窗口清理、幻灯片和 300 图探针。
[Inkstone 测试工程](samples/Inkstone/tests/Inkstone.Tests) 覆盖 Markdown 解析、实时预览、内联/图片归属、文件读写、dirty 确认和 60KB 文档性能探针。应用会写本地文件时，把数据路径做成可注入的或环境变量，让每个测试用独立的临时目录；如果测试共享
进程级环境变量，要关闭并行。
[GitClient 测试工程](samples/GitClient/tests/GitClient.Tests) 用临时真实 Git 仓库和 headless 窗口覆盖状态读取、
暂存、提交、分支切换、差异面板和提交详情。
[Zipster 测试工程](samples/Zipster/tests/Zipster.Tests) 覆盖 ZIP/TAR/TAR.GZ 往返、7Z/RAR fixture、
Zip Slip 防护、CRC 校验、删除条目，以及 headless 的列表、预览、解压和对话框流程。

在这个 headless 测试驱动里，`DispatcherTimer` 不会随 `RunJobs` + `ForceRenderTimerTick` 自动 Tick。要测试去抖/节流之类的
定时逻辑，用 `Task.Delay` + `Dispatcher.UIThread.Post` 或自己推进测试时钟；Branch 的自动保存和 Lumen 的幻灯片就是这样测试的。这是测试驱动
的限制，不是 Arazor 或应用代码的 bug。

---

## 语法

### 文件结构

```razor
@* 可选：只影响本文件的 C# *@
@using Arazor.Demo.Models

@* 可选：默认是 RootNamespace + 文件夹 *@
@namespace Arazor.Demo.Features

@* 可选：生成类的可见性，默认 public *@
@accessibility internal

@* 可选：基类和接口，见「基类和接口」 *@
@inherits PageBase
@implements IReloadable

@* 可选：类型参数，见「泛型组件」 *@
@typeparam TItem

@* 组件必须是单个根元素 *@
<StackPanel> …模板… </StackPanel>

@* 可选：样式规则，见「样式」 *@
@style {
    <Button Classes="primary" Background="#2563EB" />
}

@code {
    // 普通的 C# 类成员
}
```

- `@@` 转义字面量 `@`；`@* … *@` 是 Razor 注释；HTML 实体（`&quot;` `&amp;` …）会被解码。
- **标记里只有标记和表达式**，C# 的注释和语句都不在这里：`//` 注释会原样显示成文字（警告 ARZ0014）；`@{ … }` 代码块和 `@while` `@do` `@try` `@lock` `@await` `@return` `@throw` 报 ARZ0001，
  消息里说该写在哪。语句写进 `@code` 的方法；可能出错的调用在那里 `try` / `catch`；异步加载写成 `[Effect] async Task` 方法，结果写进状态，标记用 `@if` 显示。
- 指令（`@using` `@namespace` `@accessibility` `@inherits` `@implements` `@typeparam`）的内容读到行尾为止：同一行后面再写 `@* … *@`，注释会被当成指令内容的一部分。
  注释写在上一行。
- 模板里的 C# 出错时，编译器错误会通过 `#line` 指回 `.arazor` 的原始行列。
- Blazor 专有的指令（`@page` `@inject` `@layout` `@rendermode` …）会明确报错：这里没有 RenderTree，也没有依赖注入容器。
- `@style`、`@theme` 和 `@code` 一样只能写在文件顶层，一个文件最多一个。没有根元素、只有 `@style` / `@theme` 的文件不是组件，是
  **样式表**（见[样式](#样式)）；没有标记、只有 `@code` 的文件是 **store**（见[store](#store没有视图的响应式类)）。

### 响应式状态（写在 `@code` 里）

| 写法 | 含义 |
|---|---|
| `[State] private int _count = 0;`<br>`[State] public string Title { get; set; } = "";` | 响应式状态。字段或自动属性都行，**名字和可访问性保持不变**，读写它就像普通成员；实现在幕后是一个隐藏的 `Signal<T>`。 |
| `[Param] public int Step { get; set; } = 1;` | 组件参数：由父组件的标记赋值，两端都是响应式的。 |
| `[Derived] public int Doubled => Count * 2;` | 派生值：惰性求值并缓存，只有它读过的信号真的变了才重算；归组件作用域所有，组件释放时停止订阅。 |
| `[Effect] void Log() { Console.WriteLine(Count); }` | 副作用：挂载时执行一次，之后每次它读过的信号变化就再执行。等价于 Jazor 的 `$effect()`。可以是 `async Task`（带 `CancellationToken`），也可以返回 `IDisposable`，见下文。 |
| `[Provide]` / `[Context]` | 祖先交出来、后代取走的值，不用逐层传：见[上下文](#上下文)。 |

在 effect / `[Derived]` / `[Effect]` 方法里**读**状态会登记依赖，**写**状态只会重跑真正受影响的那几个。

**会报告变化的对象，读到它的地方就跟随它。** 对象实现了 `INotifyPropertyChanged`（或继承 `ReactiveObject`）时，它被 `[State]` / `[Param]` 持有，
或者被一个 `[Derived]` 交出来，读它的 effect / `[Derived]` 就同时依赖于这个对象：它的属性变了，读它的就重跑，哪怕交出来的还是同一个实例。
所以一个 `[Derived]` 经由另一个 `[Derived]` 读对象的属性也是对的：

```csharp
[Derived] public Snippet? SelectedSnippet => _selectedId is Guid id ? Snippets.FirstOrDefault(item => item.Id == id) : null;
[Derived] public bool IsDirty => SelectedSnippet is { } selected && selected.Title != _savedTitle;
```

`selected.Title` 改了，`IsDirty` 跟着改。之前这里是个陷阱：要先绕开 `SelectedSnippet`，直接在 `ReactiveList<T>` 上读条目。

- **跟随到交出来的那个对象为止。** 经由它的属性再拿到的对象不跟随；要跟随，为那个对象写一个 `[Derived]`（`[Derived] public Customer? Buyer => Order.Customer;`），
  读 `Buyer` 的就跟着 `Buyer` 的属性走。
- **不报告变化的对象只能整体替换**：普通的类、record 没有属性变更通知，读 `Person.Name` 的绑定看不到 `Person.Name = …`。
- **不想要跟随时用 `Rx.Untracked` 读**（`var person = Rx.Untracked(() => Person);`）。
- **effect 在自己运行期间改了它读的对象，不会让自己再跑一遍**：自己的修改就是它要的结果，别人改的才是重跑的理由。
  信号不是这样：普通 effect 运行中被写入的信号仍会让它再跑（异步 effect 见下文，它写什么都不让自己重跑）。

`ReactiveList<T>` 的读取（`Count`、索引器、枚举）会被跟踪，集合变化和条目属性变化都会通知；`ReactiveObject` 提供
属性变更通知，由 `ReactiveList` 的条目和 `@foreach` / `@template` 的行监听。

**`[Effect]` 方法可以是异步的，也可以返回要释放的东西。**

| 写法 | 含义 |
|---|---|
| `[Effect] void Log() { … }` | 同步副作用。 |
| `[Effect] IDisposable Watch() { …; return subscription; }` | 返回的东西在下一次运行之前、组件释放时被释放：计时器、订阅、打开的文件。 |
| `[Effect] async Task Follow(CancellationToken token) { … }` | 异步副作用：第一个 `await` 之前读到的是它的依赖；`token` 在它要再运行时和组件释放时被取消。也可以不带参数（`async Task Follow()`），或返回 `ValueTask`。 |

- 依赖跟踪覆盖 effect 同步调用到的代码，到第一个 `await` 为止：之后读到的**不**算依赖。
- 异步 effect 自己写状态不会让自己重跑，第一个 `await` 之前和之后都一样；别人改了它读过的状态才是重跑的理由。重跑时上一次运行先停下
  （`token` 被取消），所以每个 `await` 之后都要能停下来：把 `token` 传给 `Task.Delay`、`await foreach` 这类调用。
- 第一个 `await` 之后抛出的异常交给 `Rx.OnError`（没设置就抛出）；`token` 取消不算错误。
- 在 `OnMount` 里启动、不属于某个 effect 的工作，用 `Scope.CancellationToken`：作用域释放时它被取消（组件被 `@if` / `@foreach` 移除、模板行滚出可视区、窗口关闭）。
- 在 `[Effect]` 里不 `await` 地调用一个 `async` 方法（`_ = LoadAsync();`）时，它在第一个 `await` 之前读的状态仍然算依赖，之后写的状态会让这个 effect 重跑。
  能写成 `async Task` 的 `[Effect]` 就直接写；要延后启动用 `Dispatcher.UIThread.Post`，不应登记依赖的读取用 `Rx.Untracked` 包住。

**这个 effect 为什么又跑了？** 把 `Rx.EffectLog` 设成一个 `TextWriter`，每次运行写一行：哪个 effect、第几次运行、因为什么——哪个状态变了、
从什么变成什么；哪个对象报告了变化；还是第一次运行，或者被人手动 `Run()` 的——末尾是它这次读了什么，新读的、不再读的各是哪个。
生成器给它做出来的东西都起了名：状态和派生值是 `类名.成员`，`[Effect]` 方法是 `类名.方法`，绑定的 effect 是 `类名.属性@行`。

```csharp
Rx.EffectLog = Console.Out;   // 设一次；要自己挑着看的，用 Rx.OnEffectRun 拿到 EffectRun，再用 Rx.Explain(run) 说成一行
```

要做一个诊断面板或让测试看最近的运行，用 `Arazor.Runtime.Diagnostics.EffectTrace`：`EffectTrace.Start(200)` 之后它接上
`Rx.OnEffectRun`，把最近 200 次运行（`EffectRun`、`Rx.Explain` 的一行、时间）留着；`Snapshot()` 拿一份副本，`Recorded`
每记下一次就回调，`Stop()` 把钩子还原，`Clear()` 清空。没有启动时它什么都不做、也不占开销。`DevTools.Show(window)` 打开一个
小诊断窗口：最近的运行新的在前，带每次运行的耗时（`EffectRun.ElapsedMilliseconds`）、按名字或原因的过滤、暂停列表、次数和“清空”；没启动时它自己启动，关窗时还原。

```
Counter.Watch#12 run 1: first run; reads count
Counter.Watch#12 run 2: because count 0 → 1; reads count, show (newly: show)
MainView.Text@17#13 run 2: because what Selected holds reported a change: Snippet#3f1a9c; reads Selected
MainView.Text@9#14 run 2: because Items List`1(3)#1a2b3c → List`1(3)#4d5e6f; reads Items (no longer: Query)
```

最后一行是最常见的那种“明明没变却重跑了”：条目都一样，但列表是新做的一个——末尾的号码不同。`#` 后面是 effect 自己的编号，同名的 effect
（比如每一行里同一个绑定）靠它区分；自己组件的状态只写成员名，别的对象的（store 的）带类名。值是这样说的：字符串带引号，数字、枚举照写，
别的对象写类型、数量和一个号码。一个批次里改了两次以上的状态只说“改了几次、现在是多少”。没设置时不写、也不为它多存什么；
`Rx.Describe(value)` 是说一个值的那条规则。

### store：没有视图的响应式类

状态和逻辑可以搬出视图。只有 `@code`、没有标记的 `.arazor` 不是组件，是 **store**：`[State]` / `[Derived]` / `[Effect]` 的写法和组件里完全一样，只是没有视图。
生成的是 `partial class TodoStore : ArazorStore`（一个 `IDisposable`，有自己的 `Scope`），所以不开窗口就能测。

```razor
@* Stores/TodoStore.arazor *@
@code {
    [State] public string Draft = "";
    public ReactiveList<TodoItem> Items { get; } = new();
    [Derived] public int Remaining => Items.Count(x => !x.Done);

    public void Add()
    {
        var text = Draft.Trim();
        if (text.Length == 0) return;
        Items.Add(new TodoItem(Items.Max(x => x.Id) + 1, text, false));
        Draft = "";
    }
}
```

```razor
@* 视图：每一行都在读 store，用户的操作写它 *@
<TextBlock Text="@($"剩余 {Store.Remaining} 项")" />
<Button Content="添加" @onClick="@(() => Store.Add())" />

@code {
    public TodoStore Store { get; } = new();            // 普通属性
    protected override void OnInit() => Scope.Own(Store);
}
```

- **读写照常被跟踪**：视图里读 `Store.Remaining` 的绑定和 effect，跟踪的是 store 里的信号，不需要任何接线；它们仍然属于视图自己的作用域，在 UI 线程上重跑。
- **store 的 effect 在写状态的那个线程上、写入返回之前跑完**（它的作用域不绑定 UI 线程）：测试里 `new TodoStore()`、调方法、断言，不用窗口。
  不要在 store 的 effect 里改控件。
- **谁创建谁释放**：`Dispose()` 之后它的 effect 和 `[Derived]` 停止订阅。组件建的 store 交给组件的作用域（`OnInit` 里 `Scope.Own(store)`），组件释放时一起释放；
  应用级的 store 不用释放；store 里套着别的 store，在 `OnDispose()` 里释放。两个钩子：`OnInit()`（构造末尾，effect 启动之前）和 `OnDispose()`。
- **热重载时它是普通类**：`dotnet watch` 下改它的方法体，原地更新，store 里的状态原样保留（组件是换成新类型、重建视图）。
- **不能当标签用**：`<TodoStore />` 报 ARZ0013。store 在 `@code` 里 `new`，标记里读它的值。`[Param]` 在 store 里没有意义（没有父级给它赋值），报 ARZ0004。
- 也可以用 C# 手写：继承 `ArazorStore`，在 `__effects()` 的重写里 `Scope.Effect(Observe)`。普通 `.cs` 类里写 `[State]` 仍然不起作用——要响应式的逻辑放进 store 文件。

### 属性

| 写法 | 行为 |
|---|---|
| `FontWeight="Bold"`、`Margin="16,6"`、`Width="Auto"` | **字面量**，按属性的真实类型在编译期转换（见下表）。 |
| `Text="@Title"`、`IsEnabled="@(Items.Count > 0)"`、`Text="剩余 @Remaining 项"` | **绑定**，编译成一个 effect；`string` 类型的属性会自动做文本转换（数字、枚举直接可写）。 |
| `@onClick="Add"`<br>`@onClick="(sender, e) => …"`<br>`@onClick="Count++"` | **事件**。方法组、Lambda 或语句都行；Lambda 支持 `async`。`@on` 后面照类型上声明的写（`@onClick`、`@onKeyDown`；首字母小写的 `@onclick` 是同一个事件）。`@onXxx` 只认类型上声明的 CLR 事件：`Click` 只有 `Button` 这类控件有，`Border` / `Panel` 上用 `@onPointerPressed` / `@onPointerReleased`。 |
| `@bind-Text="_draft"`、`@bind-IsChecked="item.Done"`、`@bind:event="TextChanged"` | **双向绑定**。优先用 CLR 事件 `XxxChanged`，没有的话监听对应的 Avalonia 属性变更。`@bind="x"` 用控件类型的默认属性（`TextBox.Text`、`CheckBox.IsChecked`、`ListBox` / `TabControl` 的 `SelectedIndex` …）。例外是 `TextBox.Text`：Avalonia 12 的 `TextChanged` 要到界面线程的下一轮才触发，绑定它状态会慢一步（输入后立刻回车，读到的是少一个字的文本），所以它监听属性变更；显式写了 `@bind:event="TextChanged"` 则按写的事件来。写在**组件**上时（`<NameBox @bind-Value="_name" />`）：值交给参数 `Value`，并通过组件的回调 `ValueChanged`（或 `OnValueChanged`，最后一个参数是新值）写回来；`@bind="x"` 绑定组件里唯一带这种回调的参数。`@bind:after="Recount()"` 说的是值写回目标之后运行什么（方法名，或几条语句），控件和组件上都行。`@bind:format` 说文本的格式，`@bind:converter` 说怎么转换（见[绑定的格式与转换](#绑定的格式与转换)）。见[组件上的双向绑定](#组件上的双向绑定)。 |
| `Grid.Row="1"` | **附加属性** → `Grid.SetRow(c, 1)`。 |
| `Classes="card primary"`<br>`Classes="card @(Active ? "active" : "")"` | **样式类名**。`Classes` 没有 setter：字面量逐个 `Classes.Add`；带表达式的写法在每次变化时整体替换。样式规则写在 `@style` 块里（见[样式](#样式)），也照旧可以用 C# 写（`Styles.Add(...)`）。 |
| `@ref="field"` | 把控件实例赋给 `@code` 里的字段。 |
| `@template="item"` | **行模板**：写在带 `ItemsSource="@…"` 的 `ItemsControl` 类控件上，子元素是一行的样子，只为可视区里的行创建控件（见[虚拟列表](#虚拟列表)）。行模板根元素上的 `@key` 是行的键：带键的行滚出去还留着，同一个 key 再滚回来还是原来那一行。也写在组件的子元素上，是组件**模板参数**的内容：`@slot` 指明参数，值是行数据的名字（见[模板参数](#模板参数带上下文的插槽)）。 |
| `@autofocus` | 控件**第一次进入窗口时**获得焦点，不带值。Avalonia 只给有尺寸的控件焦点，而控件要布局后才有尺寸，所以聚焦发生在下一轮 UI 线程。`@if` 显示的控件每次都是新建的，弹窗因此每次打开都能拿到焦点；只用 `IsVisible` 切换显示的不会。 |

字面量按属性类型转换：

| 属性类型 | 可写的字面量 | 生成的代码 |
|---|---|---|
| 枚举 | `Horizontal`、`center`（不区分大小写）、`Left, Top`（标志组合） | `global::Avalonia.Layout.Orientation.Horizontal` |
| `bool` | `true` / `True` / `false` | `true` |
| 数值 | `15`、`0.5`；浮点还接受 `Auto`、`NaN`、`Infinity` | `15`、`double.NaN` |
| `string` / `object` | 任何文本（永远按文本处理：`Content="-1"` 就是字符串） | `"-1"` |
| `Thickness` `CornerRadius` `Point` `Size` `Rect` | `16`、`16,6`、`0,0,0,1` | `new global::Avalonia.Thickness(16, 6)` |
| 画刷 | `Red`、`DodgerBlue`、`#RRGGBB`、`#AARRGGBB` | `global::Avalonia.Media.Brushes.Red` / `new SolidColorBrush(Color.FromArgb(…))` |
| `GridLength` | `Auto`、`*`、`2*`、`100` | `global::Avalonia.Controls.GridLength.Auto` |
| `Cursor` | `Hand` | `new Cursor(StandardCursorType.Hand)` |
| `RenderTransform` | `rotate(90deg)`、`translate(8px, 0px)`、`scale(1.5)`、`skew(5deg)`、`matrix(1,0,0,1,8,0)`，空格分隔可组合 | `global::Avalonia.Media.Transformation.TransformOperations.Parse(…)` |
| `Source`（`Image`） | `/Assets/logo.png`（程序集里的 `AvaloniaResource`）、`avares://程序集/路径`、图片文件路径 | `ArazorRuntime.LoadImage(…)`，解码结果在进程内共享 |
| Avalonia 自带 `Parse(string)` 的类型 | `M 0 0 L 10 10`（`Geometry`）、`0 2 4 0 #40000000`（`BoxShadows`）、`Ctrl+S`（`KeyGesture`）、`50%,50%`（`RelativePoint`）、`underline`（`TextDecorations`） | `T.Parse("…")` |
| 有 `string` 构造函数的类型 | `*,Auto` | `new global::Avalonia.Controls.ColumnDefinitions("*,Auto")` |
| 其它 | C# 表达式：`Brushes.Red`、`FontFamily.Default` | 原样 |

带 `@` 的表达式按 C# 的实际类型编译；表达式是 `string`、属性却是有字面量形式的类型（上表的枚举、数值、画刷、`Thickness`、`GridLength`、
有 `string` 构造函数的类型、`Parse` 类）时，这个字符串按字面量的写法在运行时读（数值用不变文化，枚举按名字）。所以
`Foreground="@(Active ? "#38BDF8" : "#94A3B8")"` 可以直接写（生成 `Literals.Brush(…)`），`Padding="@(Pad)"`（`Pad` 是字符串
状态）生成 `Literals.Thickness(Pad)`，组件参数和 `@style` 规则里的属性一样。表达式里写死的颜色现在就查：
`Foreground="@(Active ? "#38BD" : "#94A3B8")"` 报 `ARZ0007`，不用等到运行时。整个表达式就是一个字符串字面量时
（`Foreground="@("#F00")"`），和字面量一样在编译期转换。画刷按颜色缓存，状态来回变不会每次新建一个。
其它类型不对的表达式（`Foreground="@(Count)"`）照旧由 C# 编译器报 `CS0029`。

图片是绑定表达式的一个特例：目标属性类型是 `IImage` 且表达式类型是 `string` 时，生成器生成
`ArazorRuntime.ToImageSource(expr, typeof(组件).Assembly)`。它接受动态文件路径、`avares://` 资源路径（在 Unix 上绝对文件路径
也能用），`null`/空字符串清空 Source；`IImage`/`Bitmap` 表达式仍原样传递，不改变旧的
`Source="@ArazorRuntime.LoadImage(...)"` 写法。它走的是同步解码和进程内长期缓存：大图或频繁变化的图片请用 Bitmap 状态
加自己的异步加载（Inkstone 的 Markdown 图片块就是这种写法）。

`RenderTransform` 的语法在编译期按 Avalonia 的解析规则校验（`translate(8, 0)` 这种漏写单位的会直接报 `ARZ0007`）；
其余 `Parse` 类字面量要到组件构建时才解析，写错会在运行时抛异常，组件显示占位文本并把异常交给 `Rx.OnError`。

### 直接用 Avalonia 的控件

标签名就是类型名，属性、附加属性、事件按真实类型一一对应，只有绑定的写法换成了 Arazor 的：

```razor
@using Avalonia.Controls.Shapes          @* 默认范围之外的命名空间自己导入 *@

<Grid RowDefinitions="Auto,*">
    <ListBox ItemsSource="@Names" ScrollViewer.VerticalScrollBarVisibility="Auto" @onDoubleTapped="Open" />
    <Ellipse Grid.Row="1" Width="12" Height="12" Fill="HotPink" RenderTransform="rotate(45deg)" />
</Grid>
```

- **常用扩展不在默认命名空间里**：剪贴板的 `SetTextAsync` / `GetTextAsync` 需要 `@using Avalonia.Input.Platform`；
  文件选择器的 `StorageProvider`、`FilePickerOpenOptions`、`FilePickerSaveOptions` 需要 `@using Avalonia.Platform.Storage`。
  文件内容通过 `OpenReadAsync` / `OpenWriteAsync` 返回的流读写，不要假设 `IStorageFile` 一定有本地路径。
- **控件**：`Avalonia.Controls` 程序集里的 136 个具体控件，131 个可无参构造的都能直接写成标签——有一个测试把它们逐个写成标签，
  再把生成代码整个编译一遍；其余 5 个是 `AdornerLayer`、`OverlayLayer`、`PopupRoot` 这类框架内部的图层 / 弹层宿主。
  自己写的控件类（继承 `Control`）和第三方控件按同样的规则解析。
- **第三方控件**：`@using` 导入命名空间后直接写类型名；与默认命名空间同名时用 `@using 别名 = 完整类型名`，标签写别名
  （例如 `@using ArcButton = TKCode.Arc.Button`）。非控件的选项对象不能作为标签，通过 `ItemsSource` 传入。
  Semi.Avalonia 和 TKCode.Arc 的接入验证见 [三方 UI 库支持验证](samples/ThirdPartyUiSupport.md)。
- **命名空间**：默认可见 `Avalonia.Controls`、`Avalonia.Controls.Primitives`、`Avalonia.Layout`、`Avalonia.Media`、`Avalonia.Input`、
  `Avalonia.Interactivity`；`Shapes`、`Documents`、`Notifications`、`Presenters` 等在文件顶部 `@using`。
- **内置套件**在 `Arazor.Controls` 里，同样先 `@using Arazor.Controls`：`RowList` 是一个控件，直接写标签（见[虚拟列表](#rowlist点了就报一行不留选中)）；
  `Dialog` 是静态类，在 `@code` 里调用（见[弹窗服务](#弹窗服务)）；`AsyncCommand` 是一个 `ICommand`，给按钮做异步活儿并防止重复点击；`ValidationField<T>` 是表单字段（见[异步命令](#异步命令asynccommand)）；`Toast.Show(...)` 是底部非模态提示（见[异步命令](#异步命令asynccommand)）。
- **子内容放在哪，由 Avalonia 自己的 `[Content]` 元数据决定**：`Panel.Children`、`ContentControl.Content`、`Decorator.Child`、
  `ItemsControl.Items`（`ListBox` / `TabControl` / `Menu` 的子项可以直接写）、`TextBlock.Inlines`（见上面的“TextBlock 内联元素”）。
- **带选中项的 `ListBox` 放进可滚动的页面时**，给它写上 `AutoScrollToSelectedItem="False"`：`ListBox` 默认会把选中项滚进可视区，
  这个请求会一路传到页面的 `ScrollViewer`，窗口一打开就停在列表那里，而不是页面顶部（示例的第 6 张卡片就踩过这个坑）。

#### TextBlock 内联元素

`@using Avalonia.Controls.Documents` 后，可以在 `TextBlock` 里直接写 Avalonia 的内联对象：`Run`、`Bold`、`Italic`、
`Underline`、`Span` 和 `LineBreak`。`Span`/`Bold` 等内联容器可以互相嵌套；只含文本或 `@表达式` 的 TextBlock 仍生成原来的
`Text` 赋值代码，不影响既有文本。

```razor
@using Avalonia.Controls.Documents

<TextBlock>
    <Run Text="普通 " /><Bold><Run Text="@Name" /></Bold><LineBreak />
    <Italic><Span><Run Text="斜体" /></Span></Italic>
</TextBlock>
```

- `Bold`/`Italic`/`Span` 没有 `Text` 属性；文字写在 `Run Text="…"` 或直接作为这些容器的文本内容。
- 内联子内容支持文本、`@表达式` 和 inline 元素；`@if` / `@foreach` 生成 inline 内容、以及把 `Button` 这类 Control 放进文本内容，都会得到 `ARZ0002` 诊断。
- 同一个 `TextBlock` 不要同时写 `Text` 属性和内联子内容（会警告）；两者选一。
- 这些 inline 是构建期静态内容，不参与 `ChildList`/虚拟化；运行时的任意 inline 列表（如 Markdown 预览）仍用 C# 的 `InlineCollection` API 构造。

XAML 里靠标记扩展、属性元素、类型转换器才能写的东西，换成 Arazor 的写法：

| XAML | Arazor |
|---|---|
| `Attribute="字面量"` | 同名属性、同样的字面量，编译期按真实类型转换 |
| `Attribute="{Binding Path}"` | `Attribute="@表达式"`，编译成一个 effect（没有绑定路径和 `DataContext`） |
| `Attribute="{StaticResource X}"`、`{DynamicResource X}` | `Attribute="@字段或属性"`；资源字典用 C# 取 |
| `<Button.Content><StackPanel /></Button.Content>` | 直接写子元素，内容属性不用写出来（属性元素语法不支持） |
| `<Grid.ColumnDefinitions><ColumnDefinition …/></Grid.ColumnDefinitions>` | `ColumnDefinitions="*,Auto"`；其它非内容的复杂属性用 `@(...)` 表达式构造 |
| `<Style Selector="Button.primary"><Setter …/></Style>` | `@style { <Button Classes="primary" Background="…" /> }`，见[样式](#样式)；也可以照旧用 C# `Styles.Add(new Style(...))` |
| `ItemsSource` + `ItemTemplate`（`DataTemplate`） | `ItemsSource="@Items" @template="item"`，子元素是一行（只为可视区里的行创建控件，见[虚拟列表](#虚拟列表)） |
| 没有 `ItemsSource`，逐项写出来 | `@foreach (var item in Items) { … }` |
| `Command="{Binding Save}"` | `@onClick="Save"` |
| `{x:Null}`、`{OnPlatform …}`、`IValueConverter` | C# 表达式：`@((IBrush?)null)`、`@(OperatingSystem.IsMacOS() ? a : b)` |
| `x:Name` | `@ref="field"` |
| `Effect="blur(8)"`、`Transitions`、`Flyout`、`Theme` | 没有字符串形式，用 `@(...)` 表达式构造对象（`Flyout` 也没有标记写法） |
| `ContextMenu` | `<ContextMenu>` 写成元素的子元素，见[右键菜单](#右键菜单)；也可以用 `@(...)` 赋一个在 C# 里建的 |

已端到端验证过（真实 Skia 渲染 + 交互）的有：`StackPanel` `Grid` `Border` `TextBlock` `TextBox` `Button` `CheckBox` `ToggleButton` `Slider`
`ScrollViewer` `ListBox` `ItemsControl` `TabControl` `Image` `PathIcon` `Ellipse`，以及作为宿主的 `Window`；其余控件验证到“生成 + 编译”这一层。

### 样式

样式规则写在标记里。`@style` 块里的一条规则，就是一个带类名的标签加上它要设置的属性：属性名和属性值走和控件属性
一样的编译期检查（`ARZ0006` / `ARZ0007`），补全、悬停、跳转定义、查找引用、重命名也都有。

```razor
<Button Classes="primary" Content="Save" />

@style {
    <Button Classes="primary" Background="#2563EB" Foreground="White" Padding="16,6" CornerRadius="6" />
    <Button Classes="primary:pointerover" Background="#1D4ED8" />         @* 伪类接在类名后面 *@

    <Border Classes="card" Background="#1E293B">                        @* 嵌套：选的是它里面的控件 *@
        <TextBlock Classes="title" FontWeight="Bold" FontSize="16" />
        <StackPanel @child>                                               @* 只选直接子级 *@
            <TextBlock Classes="hint" Foreground="@(Muted)" />            @* 读到状态：变了这条规则就重建 *@
        </StackPanel>
    </Border>

    <TextBox Classes="boxed" @template>                                  @* 选控件模板里的部件 *@
        <Border Name="PART_BorderElement" Background="#F59E0B" />
    </TextBox>
}
```

| 规则里写的 | 选中的是什么 |
|---|---|
| 标签名 | 这个类型及其子类的控件：组件、`@using` 进来的三方控件一样可以。 `<Button>` 也选得到第三方的按钮子类、`RowList`。 |
| `Classes="a b"` | 带这些类名的。每一项是一个类；以 `:` 开头的项是伪类（`:pointerover` `:disabled` `:focus` …），也可以接在类名后面（`primary:pointerover`）。 |
| `Name="PART_X"` | 名字是这个的控件（模板里的部件通常这样选）。它是选择器的一部分，不是赋值。 |
| 嵌套的规则 | 外层规则选中的控件**里面**任意一层的。外层规则自己不设属性时只是个容器，不生成 `Style`。 |
| 外层规则上的 `@child` | 嵌套的规则选的是**直接**放在它选中的控件里的。不带值。 |
| 外层规则上的 `@template` | 嵌套的规则选的是它选中的控件的**模板里**的部件。不带值。 |
| 规则上的 `@when="属性=值"` | 再按一个属性的值选，例如 `@when="IsEnabled=false"`（值按属性类型在编译期读，属性要带 `XxxProperty`）。`|` 连接几个条件表示“或”，`!` 放在条件前取反；同一规则写多个 `@when` 则要求全部成立。 |
| 其它属性 | 要设置的值。字面量按属性类型转换（和控件属性同一张表）；`X="@表达式"` 按它的 C# 类型编译，是 `string` 时按属性的字面量形式读（和[控件属性](#属性)一样）；类型不对，编译期就报错。 |

- **作用域**：组件文件里的 `@style` 只作用于这个组件的视图，按视觉树匹配，子组件里面的控件也算（和 Avalonia 的 `Styles`
  一样）。同一处后写的规则优先；组件里的规则比应用级的近，也优先。
- **样式表**：没有根元素、只有 `@style` / `@theme` 的 `.arazor` 文件是样式表，可以写 `@using` `@namespace` `@accessibility` `@implements`，不能写 `@code`，也不能写 `@inherits` 和 `@typeparam`（样式表的类固定是那个 `StyleSheet`）。
  它生成的类继承 `StyleSheet`，加到哪里就作用于哪里；和任何 `Styles` 一样，一个实例只属于一个宿主：

  ```csharp
  Styles.Add(new FluentTheme());
  Styles.Add(new AppStyles());          // AppStyles.arazor
  ```

- **表达式**：规则里的 `@(...)` 和绑定属性一样是响应式的——读到的状态变了，这一块规则整体重建。组件的 `@style` 读组件自己的
  `[State]`，样式表读静态成员。
- **热重载**：`@style` 跟着视图一起换新；样式表文件改了，已经加在应用（或窗口）上的那个实例原地换成新规则，不用重启；
  `@theme` 里的值改了，读过变量的 effect 重跑（见[热重载](#热重载)）。窗口关掉时，它的样式表的 effect 和组件的一起停掉。
- **写错的报错**：规则里出现文本、`@if`、`@on…`、`@bind`、`@ref`，或者一条规则既不设属性也没有嵌套的规则，是 `ARZ0010`；
  设置一个没有样式属性的普通属性（`[State]` `[Param]`、自己写的 CLR 属性）是 `ARZ0011`；样式表里写 `@code` 是 `ARZ0012`。
  `Classes` 里把类名写错了、和规则要的只差一两个字母（或者类名的规则选的都是别的类型），编译期警告 ARZ0016，规则那边是 ARZ0017；
  一点不相近的查不出来（见[已知限制](#已知限制)）。
- 选择器没有语法层面的括号：`@when` 的优先级是 `!` 高于 `|`，多个 `@when` 之间是“与”。

#### 设计变量与亮 / 暗主题：`@theme`

应用的颜色、间距、圆角写在一处，标记和规则里按名字读。`@theme` 写在样式表文件里（和 `@style` 同一个文件，或者单独一个只有 `@theme`
的文件），`@dark { … }` 里是暗色主题下的值，没写的沿用外面的：

```razor
@* AppStyles.arazor *@
@theme {
    Surface: #FFFFFF;
    Ink: #0F172A;
    Muted: #64748B;
    Line: #E2E8F0;
    Accent: #2563EB;
    Radius: 8;

    @dark {
        Surface: #0B1120;
        Ink: #F1F5F9;
        Muted: #94A3B8;
        Line: #1E293B;
        Accent: #60A5FA;
    }
}

@style {
    <Border Classes="card" Background="var(Surface)" BorderBrush="var(Line)" BorderThickness="1" CornerRadius="var(Radius)" Padding="16" />
    <TextBlock Classes="hint" Foreground="var(Muted)" />
}
```

一行一个变量 `名字: 值`：名字是标识符，值写到行尾（后面带不带 `;` 都行）。读它是 `var(名字)`，标记里的属性和规则里的属性都行：

```razor
<Border Background="var(Surface)" BorderBrush="var(Line)" Padding="16">
    <TextBlock Foreground="var(Ink)" Text="Hello" />
</Border>
```

- **变量的类型跟着属性走。** 变量是字符串，按属性类型的字面量形式读（和[字符串表达式](#属性)同一套）：给画刷读成画刷，给
  `CornerRadius` 读成圆角，给 `Text` 就是文本。所以 `Radius: 8` 既能给 `CornerRadius`，也能给 `Padding`、`Width`、`FontSize`；
  数值按不变文化读，枚举按名字读（`Weight: Bold` 可以给 `FontWeight`）。值在编译期就按属性查过，亮色、
  暗色两个值都查：`CornerRadius="var(Ink)"` 报 `ARZ0007`，消息里说是哪个变量、哪个主题的值读不了。属性类型没有字面量形式的
  （例如控件模板）读不了变量，`Classes` 也不行。
- **换主题不重建界面。** `var(…)` 在组件的 effect 里读：`Application.RequestedThemeVariant` 改了、或者跟着系统变了，读过变量的 effect
  重新跑一遍，只重新赋那几个属性；规则同理重建。控件实例不变。
- **代码里也能读。** `Arazor.Runtime.ThemeVariables.Current` 是正在显示的主题（`ThemeVariant.Light` / `Dark`），`ThemeVariables.Text("Surface")`
  是变量当前的值；读它们同样是响应式的，`[Derived]`、`[Effect]` 里都能用。要按主题换类名，就这样写：

  ```razor
  @using Avalonia.Styling

  <TextBlock Classes="@(Night ? "dim" : "")" Text="Hello" />

  @code {
      [Derived] public bool Night => ThemeVariables.Current == ThemeVariant.Dark;
  }
  ```

- **写错的报错**：`@theme` 写在带标记的文件里是 `ARZ0015`（变量是整个应用的，视图只读它）；同一个变量给同一个主题写了两遍是 `ARZ0002`；
  只在 `@dark` 里有值是 `ARZ0015`；一行读不懂是 `ARZ0001`，报在这一行，块里其余的照常读。工程里有 `@theme`、而 `var(…)` 的名字不在里面，
  是一条**警告** `ARZ0015`（主题也可能写在另一个工程里）。
- **热重载**：改了 `@theme` 里的值，读过变量的 effect 重跑，界面立刻换色（见[热重载](#热重载)）。
- **IDE**：在能读变量的属性值里，补全给出 `@theme` 里每个 `var(名字)`，带着它亮 / 暗两个值。

### 控制流

```razor
@if (Count < 0) {
    <TextBlock Text="负数" />
} else if (Count == 0) {
    <TextBlock Text="零" />
} else {
    <TextBlock Text="正数" />
}

@foreach (var item in Items) {
    <CheckBox @key="item.Id" Content="@item.Title" />
}

@switch (Level) {
    case "low":
        <TextBlock Text="低" />
        break;
    default:
        <TextBlock Text="高" />
        break;
}
```

- `@if`：只重建真正切换的那一个分支，分支内的控件和 effect 随分支一起创建和释放。
- `@foreach`：**键控协调**。集合变化时按 `@key` 复用已有的行（控件实例不变），就地新增 / 删除 / 重排；
  没变的行不重建，行内的绑定也不重跑。
  行内的绑定、`@if` 条件和嵌套循环都跟随该行的数据对象——对象需实现 `INotifyPropertyChanged`（或继承 `ReactiveObject`），
  而且只有这一行会更新；对象不发通知时，改它的属性不会反映到界面上。
  移动条目请用 `ReactiveList.Move`（一次变更通知，行只被重新排列）；先删后插是两次变更，行会重建。不带 `@key` 时按位置对齐。
  带 `@key` 时 key 要稳定且唯一；过滤或排序后的列表也会按 key 复用已有行。
  复用要求 key **和行数据都 `Equals` 相等**：行数据换成新对象时，这一行会重建；外层行重建时，里面的行也一起重建。
  例如用不可变 record 替换整棵状态、而外层 record 的嵌套集合已变化，外层行和其中的子行都会重建。
  要保留子行控件，优先用 `ReactiveList` 的 `Move` / 原地修改，或让需要跨更新保留的行数据对象保持相等。
  每一行都是真实的控件，行数上几百时改用 `@template`（见下一节）。
- 经典 `@for (…; …; …)` 暂不支持，用 `@foreach (var i in Enumerable.Range(0, n))`。`@while`、`@do`、`@try`、`@lock`、`@await` 和 `@{ … }` 代码块也不能写在标记里（ARZ0001）：语句写进 `@code` 的方法，循环用 `@foreach`，按条件显示用 `@if`。

### 虚拟列表

`@foreach` 给每一行都建控件，行数一多，内存和首帧都吃不消。行数上几百时改用 `@template`：写在 `ItemsControl` 类的控件上，
子元素是**一行**的样子，只为可视区里的行创建控件，滚出去就释放。示例窗口的第 10 块（`VirtualList.arazor`）是十万行的列表，
任何时候只有几行有控件：

```razor
<ListBox ItemsSource="@Rows" @template="row" Height="300" AutoScrollToSelectedItem="False">
    <CheckBox @key="row.Id" Content="@row.Title" IsChecked="@row.Done" />
</ListBox>

@code {
    public ReactiveList<TodoItem> Rows { get; } = new();
}
```

- **`@template="名字"`**：名字是行数据的变量，子元素里用它写绑定。同一个元素上要有 `ItemsSource="@表达式"`，
  条目从那里来，表达式的类型也就是行数据的类型。
- **模板有且只有一个根元素**，和组件一样。根元素里面照常写绑定、`@if`、嵌套的 `@foreach` 和组件；
  行内的绑定跟随这一行的数据对象（和 `@foreach` 一样，要求对象发通知）。
- **`@key`：行的键。** 写在行模板的根元素上（`<CheckBox @key="row.Id" … />`）：带键的行滚出可视区时留着——控件、effect、
  对数据对象的订阅都还在——同一个 key、`Equals` 相等的条目再进来时还是原来那一行，展开状态、控件里的东西都跟着在。
  条目从列表里删掉，它的行才释放；列表插入、移动或换了一个装着同样条目的 `ItemsSource`，带键的行也照这样复用。
  没有 `@key` 的行和以前一样，滚走连同 effect、订阅一起释放，滚回来按数据重建一行。key 要稳定、唯一；
  没有行号变量。选中项按序号记，滚走再滚回来还在。
- **留住多少由你定。** 带键的行默认留到它的条目离开列表为止，滚过很多行控件就一直攒着。给列表写
  `ArazorRuntime.MaxKeptRows="200"` 可以设上限：超过时最久没回到视图的那一行被释放，它的条目再回来时按数据重建一行
  （原来那份展开状态、控件里的内容就没了）。`0` 或不写是不设上限，负数同 `0`。
- **列表要有确定的高度**：`Height="300"`，或者放进 `Grid` 的星号行。被外层的 `ScrollViewer` / `StackPanel` 撑开的列表
  同样只建可视区里那几行的控件，只是它自己就不能滚了。
- **集合要在 UI 线程上改**。这是 Avalonia 对 `ItemsSource` 的要求；`@foreach` 没有这个限制，别的线程改了集合，UI 线程会跟上。
  `ReactiveList<T>` 实现了 `IList`，可以直接当 `ItemsSource`。
- **是否虚拟化由控件决定**：`ListBox` 默认虚拟化；`ComboBox` 只为打开的下拉列表建行；`ItemsControl` 要加上
  `ItemsPanel="@ArazorRuntime.VirtualizingPanel()"`；`TabControl` 不虚拟化，写了 `@template` 也是每一项一行。
  这些控件上行的创建和释放都有测试；滚动只在 `ListBox` 上验证过。
- **模板行的根可以是一个组件**：把 `<ThumbnailTile Entry="@entry" … />` 写成行根，组件会随可视行的创建/销毁拿到 `OnMount`/`OnUnmount`。
  `ListBox.SelectedItem` 是 `object`，`@bind-SelectedItem` 到 `ImageEntry?` 这样的类型直接就行：绑定按目标的类型看它是不是一个
  `ImageEntry`，没有选中（null）就清空。
- **行模板可以是外面给的**：`@template` 的值是本视图一个 `Template<T>` 参数的名字时（`<ListBox ItemsSource="@Rows" @template="Row" />`），
  行用那个模板建，模板是 `null` 时一行什么都不显示；参数换了，行跟着重建。参数声明成 `[Param] public Template<TodoItem>? Row { get; set; }`，
  写自己的那种组件（把行的样子交给外面）见[模板参数](#模板参数带上下文的插槽)。

同一个 CheckBox 行的两种写法，`Arazor.Demo --bench-lists` 在这台机器上量的（NativeAOT，每项 15 次取中位数；
数据对象在计时之前建好，不计入）：

| 写法 | 条目数 | 首帧 | 可视树里的控件数 | 常驻内存 | 有控件的行 |
|---|---|---|---|---|---|
| `@foreach` | 1,000 | 226 ms | 12,003 | 102 MB | 1,000 |
| `@template` | 1,000 | 1.3 ms | 107 | 0.9 MB | 5 |
| `@foreach` | 10,000 | 2.5 秒 | 120,003 | 1,024 MB | 10,000 |
| `@template` | 10,000 | 1.4 ms | 107 | 0.9 MB | 5 |
| `@template` | 100,000 | 1.5 ms | 107 | 0.9 MB | 5 |

一个 CheckBox 行展开后是 12 个控件，常驻约 100 KB：`@foreach` 一千行就是 100 MB，一万行是 1 GB。
同样的 CheckBox 不经 Arazor 直接放进 `StackPanel`，数字几乎一样，这是 Avalonia 控件本身的成本。
`@template` 的一行多一层 `ListBoxItem` 容器，约 150 KB，但只有可视区里那几行。

#### RowList：点了就报一行，不留选中

`ListBox` 的选中会留在行上、跟着滚动，行重建后还在。如果列表里的行是“点了就打开、重命名、删除”的东西，用 `RowList`：
鼠标左键点一行抛一次 `RowSelected`，带着条目和它的序号，随即清掉原生选中——没有高亮留下，也不滚动。焦点在列表里时（点过一行就在），
`↑` `↓` `Home` `End` 同样抛 `RowSelected`，并把那一行滚进可视区。它是 `ListBox` 的子类，`@template`、虚拟化和[右键菜单](#右键菜单)都照常。
示例窗口的第 11 块（`KitDemo.arazor`）：

```razor
@using Arazor.Controls

<RowList ItemsSource="@Files" @template="file" Height="120" @onRowSelected="Opened">
    <TextBlock Text="@file" Padding="8,4">
        <ContextMenu>
            <MenuItem Header="重命名…" @onClick="@(() => Rename(file))" />
            <Separator />
            <MenuItem Header="删除" @onClick="@(() => Remove(file))" />
        </ContextMenu>
    </TextBlock>
</RowList>

@code {
    private void Opened(object? sender, RowSelectedEventArgs e) => Status = $"打开了 {e.Item}（第 {e.Index} 行）";
}
```

- 只有**左键点**一行和 `↑` `↓` `Home` `End` 才算：右键是在要这一行的菜单，不抛事件；带着 `Ctrl` / `Alt` / `Meta` 的方向键也不是列表的（留给快捷键）。
  行里有 `TextBox` 时，焦点在输入框里，这四个键是输入框自己的。
- **方向键从 `CursorIndex` 出发**：上一次点的行（点过或按过方向键），没点过是 `-1`，这时 `↓` 去第一行、`↑` 去最后一行；到头了就停，不循环，
  也不为同一行再抛一次。页面不认这一次（比如当前文档没保存、用户选了不离开），把 `List.CursorIndex` 改回还在显示的那一行，下一次按键就从它出发，
  列表也滚回它。
- 要“高亮的当前选中项”这个状态的列表仍然用 `ListBox`，见下一节。

#### 自定义行按钮

如果列表的每一行是带按钮的卡片，鼠标选择由行按钮负责，业务选中态和高亮由页面自己维护，可以把 `ListBox` 只当作虚拟化宿主
（没有要维护的选中态时，上面的 `RowList` 就够了）。Avalonia 12 的 `SelectionMode` 没有 `None`；下面用 `Single`，
但把 `ListBox` 的原生选中项清掉，不让它和业务状态冲突：

```razor
<ListBox @ref="List"
         ItemsSource="@Rows"
         @template="row"
         Height="300"
         SelectionMode="Single"
         AutoScrollToSelectedItem="False">
    <Button Classes="row @(ReferenceEquals(row, _selected) ? "selected" : "")"
            @onClick="() => Select(row)">
        <TextBlock Text="@row.Title" />
    </Button>
</ListBox>

@code {
    [State] private TodoItem? _selected;
    public ListBox? List { get; set; }
    private bool _syncing;

    protected override void OnMount()
    {
        base.OnMount();
        if (List != null) List.SelectionChanged += OnSelectionChanged;
    }

    protected override void OnUnmount()
    {
        if (List != null) List.SelectionChanged -= OnSelectionChanged;
        base.OnUnmount();
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncing || List == null || e.AddedItems.Count == 0 || e.AddedItems[0] is not TodoItem item) return;
        _syncing = true;
        List.SelectedItem = null;
        _syncing = false;
        if (!ReferenceEquals(_selected, item)) Select(item);
    }
}
```

上面的 `Rows` 沿用上一节的 `ReactiveList<TodoItem>` 声明。

`Select` 是页面自己的选择方法（忽略已经选中的项，切换前可以弹未保存确认），`row` / `selected` 是用 C# `Style` 定义的样式类（写进 `@style` 块也一样，见[样式](#样式)）。
`List` 的原生 `SelectedItem` 只负责接住键盘方向键产生的临时选中，随后立刻清空；行按钮产生的高亮始终由 `_selected` 决定。
这样既保留了 `ListBox` 的虚拟化和键盘导航，也不会出现原生选中框和自定义高亮同时对不上的问题。

完整应用见 [SnippetVault 的列表实现](samples/SnippetVault/MainView.arazor) 和它的 [测试](samples/SnippetVault/tests/SnippetVault.Tests)：
“正在编辑哪一个”就是这样的页面状态（行上的 `selected` 类），切换前走同一个未保存确认。它的列表用的是上面的 `RowList`——点一行或按方向键抛
`RowSelected`，被取消的那一次选择把 `CursorIndex` 改回当前片段。上面这段配方留给行里确实有按钮、要自己接住键盘的场合。

### 页签（Tab）

两种写法都已端到端验证，示例窗口的第 8 块（`Tabs.arazor`）就是它们。

**自己的页签条 + `@switch`**：页签是普通按钮，`Classes` 标出当前页，显示哪一页由状态决定；只有被选中的那一页存在于控件树里。

```razor
<StackPanel Orientation="Horizontal" Spacing="4">
    @foreach (var page in Pages) {
        <Button Content="@page" Classes="tab @(Tab == page ? "active" : "")" @onClick="() => Tab = page" />
    }
</StackPanel>
@switch (Tab) {
    case "概览":
        <OverviewPage />
        break;
    case "明细":
        <DetailPage Lines="@Lines" />
        break;
}
```

- 切走的那一页随即释放，切回来是新的实例。要跨切换保留的状态（行数、筛选条件这类）放在**页面的上一层**——
  父组件的 `[State]` 或模型对象里，而不是页面组件自己的 `[State]`。
- 既要自定义页签条，又想切走后保留页面：第一次打开时创建，之后只用 `IsVisible` 切换，页面就不再释放。

  ```razor
  @if (SeenSettings) {
      <SettingsPage IsVisible="@(Tab == "settings")" />
  }
  ```

**原生 `TabControl`**：`<TabItem>` 直接写就是页签，`@bind` 不写属性名时绑定的就是 `SelectedIndex`（和 `ListBox` 一样）。

```razor
<TabControl @bind="Tab">
    <TabItem Header="首页">
        <TextBlock Text="首页内容" />
    </TabItem>
    <TabItem Header="设置">
        <SettingsPage />
    </TabItem>
</TabControl>
```

- 所有页面一开始就全部创建；切走的页只是不显示，实例和没绑定的输入内容都保留。
- 页签也可以用 `@foreach` 从集合生成，运行时增删页签都行，`@bind` 的写法不变。给页签写上 `@key`：增删时其它页签不重建，
  删掉前面的页签后选中项也留在原来那一页（不带 `@key` 按位置对齐，后面的页签都会重建，选中项会跳到第一页）。
  `TabStripPlacement="Left"` 把页签条放到左边。
- `@foreach` 不能直接写在 `<TabItem>` 里（它只接受一个子内容），要包一层 `StackPanel`。

### 组件、插槽、回调

大写开头的未知标签就是 Arazor 组件（同项目或引用程序集里的 `.arazor`，或任何继承 `ArazorComponent` 的类）。

```razor
<Card Header="@HeaderFactory">                      @* 属性 → 组件的 [Param] *@
    <TextBlock Text="标题" @slot="Header" />        @* 具名插槽 → 属性 Header *@
    <TodoApp />                                     @* 没写 @slot 的内容 → 属性 ChildContent *@
</Card>

<Echo @onSend="Receive" />                         @* 回调 → 属性 OnSend（或 Send），须是委托类型 *@
```

子组件一侧：

```csharp
[Param] public Func<Control>? Header { get; set; }        // 具名插槽
public Func<Control>? ChildContent { get; set; }          // 默认插槽
[Param] public Action<string>? OnSend { get; set; }       // 回调
```

插槽内容编译成「控件工厂」：由父组件的子作用域拥有，父组件的状态变化时在子组件内部原地更新。
回调的处理程序同样可以是方法组、Lambda 或语句（语句形式要求委托无参数）。

#### 模板参数：带上下文的插槽

插槽拿不到「这一行是谁」。要写一个自己不决定行长什么样、只负责列出和选中的组件（`Picker<T>`、`DataGrid<T>`、树形容器），
把参数声明成 `Template<T>`：外面写一行的样子，组件对每一个条目调用它。

```razor
@* TemplateList.arazor *@
<StackPanel Spacing="2">
    @foreach (var item in Items)
    {
        @Row(item)                          @* 这一行：条目变了原地更新，控件还是那些 *@
    }
    <Border Child="@Row(Selected)" />       @* 选中的一项：换了一项就重新显示，之前那份连同它的作用域一起释放 *@
</StackPanel>

@code {
    [Param] public System.Collections.Generic.IList<TodoItem>? Items { get; set; }
    [Param] public Template<TodoItem>? Row { get; set; }
    [Param] public TodoItem? Selected { get; set; }
}
```

使用它的视图把模板写在组件的子元素上：`@slot` 说明是哪个参数，`@template` 给行数据起名，这段内容里用它写绑定。

```razor
<StackPanel>
    <TemplateList Items="@Rows" Selected="@Picked">
        <Border @slot="Row" @template="item" Padding="8,2">
            <TextBlock Text="@item.Title" />
        </Border>
    </TemplateList>
</StackPanel>

@code {
    [Param] public ReactiveList<TodoItem> Rows { get; set; } = new();
    [Param] public TodoItem? Picked { get; set; }
}
```

- `@Row(item)` 是一次调用，单独写：作为子内容，或作为 `Child` 这类要一个控件的属性的值；写在更大的表达式里
  （`@(Row(item) as Border)`、`"文字 @Row(item)"`）报 `ARZ0002`。模板没有给（`Row` 是 `null`），或者条目是 `null`，什么都不显示。
- **循环里的那一行原地更新**：条目报告变化（发 `INotifyPropertyChanged`）时，模板里读它的 effect 重跑，控件还是那些，
  行里输入框的焦点、展开状态都留着。`@Row(Selected)` 这样一次显示一项的，也是读它里面的变化原地更新；换了项、或者换了模板才重新显示，
  之前那份连同它的作用域一起释放。
- **模板建在组件交给它的作用域里**（`Template<TItem>` 的第一个参数），里面的 effect 属于这一行，行释放时一起走。
  模板里照常放控件、组件、`@if`、嵌套的 `@foreach`。模板抛异常时和别的构建一样：显示占位文本，异常交给 `Rx.OnError`。
- **模板换了，显示跟着换**：`Row` 是 `[Param]`，把另一个模板交给组件（热重载时父视图重建也是这样），显示着的行按新模板重建。
  手写的 C# 里调用它是 `Row?.Invoke(scope, version, item)`，`version` 是这一行的版本信号，读它的 effect 在条目变化时重跑。
- 默认插槽也可以是模板参数：参数叫 `ChildContent`、类型是 `Template<T>` 时，子内容不写 `@slot` 就是给它的。
  `@template` 写在不是模板参数的插槽上、`@slot` 指的参数不存在、同一个插槽里的 `@template` 起了不同的名字，都报错。

#### 组件上的双向绑定

组件有 `Xxx` 参数和 `XxxChanged`（或 `OnXxxChanged`）回调、回调的最后一个参数是新值时，父组件可以对它 `@bind`，和对控件一样：

```razor
@* NameBox.arazor：一个输入组件 *@
<Border BorderBrush="Gray" BorderThickness="1" Padding="6,2">
    <TextBox Text="@Value" @onTextChanged="Changed" />
</Border>

@code {
    [Param] public string? Value { get; set; }
    [Param] public Action<string?>? ValueChanged { get; set; }      // 最后一个参数是新值

    private void Changed(object? sender, RoutedEventArgs args)
    {
        var text = ((TextBox)sender!).Text;
        if (text != Value) ValueChanged?.Invoke(text);               // 外面给的不再交回去
    }
}
```

```razor
<StackPanel Spacing="6">
    <NameBox @bind-Value="_name" @bind:after="Recount()" />
    <NameBox @bind="_other" @bind:after="_count++" />
    <TextBlock Text="@_count" />
</StackPanel>

@code {
    [State] private string _name = "";
    [State] private string _other = "";
    [State] private int _count;

    private void Recount() { _count++; }
}
```

- 生成的代码和控件的一样是两段：一个 effect 把目标交给参数（`v.Value = _name`），回调里把新值写回目标
  （`v.ValueChanged = (string? value) => { _name = value; Recount(); }`）。回调的参数照它的声明写，最后一个一定是新值；
  回调返回 `Task` / `ValueTask` 时写成 `async`。`@bind:event` 在组件上没有意义，报 `ARZ0002`。
- `@bind` 不写参数名时，绑组件里唯一带这种回调的参数；一个都没有（`ARZ0008`，附怎么声明回调）或者有好几个（让你写明）都报错。
- 回调交回来的类型写不进目标、目标给不了参数，报 `ARZ0007`；回调的最后一个参数不是参数的类型、或者返回的不是 `void` / `Task`，报 `ARZ0008`。
- 输入类的组件只在用户改了的时候回调（上面的 `text != Value`）：外面给的值又交回去，`@bind:after` 会多跑一次。
  `@bind:after` 在控件上同样可用：值写回目标之后运行，写一个方法名或者几条语句。

#### 绑定的格式与转换

绑定的两边不是同一个类型时，生成器在编译期就定下怎么转（不经过反射，也不用写转换表达式）：

```razor
<StackPanel>
    <TextBox @bind-Text="_count" @bind:format="N0" />
    <TextBox @bind-Text="_due" @bind:format="yyyy-MM-dd" />
    <Slider @bind-Value="_count" />
    <ListBox ItemsSource="@_rows" @bind-SelectedItem="_picked" />
</StackPanel>

@code {
    [State] private int _count;
    [State] private DateTime _due;
    [State] private object? _picked;
    private List<object> _rows = new();
}
```

- **一边是文本**（`TextBox.Text` 这类，或者组件的参数是 `string`）：数字、`DateTime`、`DateTimeOffset`、`DateOnly`、`TimeOnly`、`TimeSpan`、`Guid`、`bool`、`char`
  和枚举都能直接绑。往控件写是 `ToString()`，`@bind:format="N0"`、`@bind:format="yyyy-MM-dd"` 交给 `ToString(格式)`；读回来用当前区域
  （`CultureInfo.CurrentCulture`）：数字用 `NumberStyles.Any`，但末尾还是小数点或分组符的（`12.`）不算数字；日期时间 / `Guid` / `TimeSpan`
  有格式时 `TryParseExact`、没有时 `TryParse`，`bool` / `char` / 枚举按名字。
- **读不了就不写**：还没输完的 `12.`、写错的日期，目标保持原值，`@bind:after` 也不运行。可空的目标把空文本当作 `null`（写回空文本），
  没有值时显示为空。输入框有焦点时，目标变了不往框里写——否则输入 `1` 就被 `N0` 改成 `1.00`、光标跑掉——失去焦点时再按目标、按格式显示。
- **数字之间**窄的（`Slider.Value` 是 `double`，目标是 `int`）直接强制转换；`ListBox.SelectedItem` 这样的 `object` 用 `is` 看它装的是不是
  目标的类型，没有选中（null）就清掉可空的目标。`@bind:event` 写的事件照旧，转换也跟着走。
- **转换器**：自己的类型写 `@bind:converter="类型名"`。这个类有两个静态方法：`Convert(目标的值)` 返回控件要的值，`ConvertBack(控件交回的值)`
  返回目标的类型；它抛 `FormatException` 的文本不写回。`@bind:format` 和 `@bind:converter` 只能写一个。
- 组件上照同样的规则：`@bind-Value` 的参数是 `string`、目标是 `int`，或者反过来，生成器在两边转换；`@bind:format`、`@bind:converter`
  也能写。两个类型怎么也说不到一起是 `ARZ0007`（`@bind:converter` 的类型找不到是 `ARZ0005`）。

```razor
<TextBox @bind-Text="_price" @bind:converter="MoneyText" />

@code {
    public readonly record struct Money(decimal Amount);

    public static class MoneyText
    {
        public static string Convert(Money value) => value.Amount.ToString("0.00");
        public static Money ConvertBack(string text) => new(decimal.Parse(text)); // FormatException：不写回
    }

    [State] private Money _price;
}
```

组件的生命周期钩子（在 `@code` 里重写）：

| 钩子 | 何时调用 | 那一刻的注意点 |
|---|---|---|
| `OnInit()` | 构造函数末尾。状态信号已初始化；参数还没赋值，控件还没创建。 | 只适合准备数据。 |
| `OnMount()` | 组件第一次进入可视化树。参数都已赋值，控件树刚刚构建完。 | 适合订阅、启动计时器。**内容此刻还没进可视化树，也没布局**：不能在这里 `Focus()` 或量尺寸，把焦点交给某个控件用 `@autofocus`。 |
| `OnUnmount()` | 组件被释放前：被 `@if` / `@foreach` 从树上移除时，所在的窗口关闭时（根组件和所有子组件，从深到浅）。 | 释放在 `OnMount` 里申请的资源。`Closing` 被取消的窗口不算关闭；不在窗口的可视树上的（Flyout、右键菜单这类弹层里的）不在此列。 |

组件可以在自己的标记里再次使用自己的标签来递归渲染层级（如树、大纲）。递归行也支持 `@key`：keyed 行在
同层插入或 `ReactiveList.Move` 时会保留未改动的组件实例，折叠/删除子树时会释放其组件。完整示例见
[Branch](samples/Branch/README.md)。

普通 Avalonia `Control` 子类也可以直接当标签用，只要 `@using` 它的命名空间。Lumen 的
[ZoomableImage](samples/Lumen/Controls/ZoomableImage.cs) 就是一个用 `Render(DrawingContext)` 自绘、处理滚轮和指针事件的控件；
`StyledProperty<T>` 可以用普通的 `@expression` 绑定。窗口关闭时，里面的组件都会释放（`OnUnmount` 会跑，`Scope.CancellationToken` 被取消）；不属于任何窗口的服务，它的资源仍由服务自己收尾。

### 基类和接口

文件生成的类可以有自己写的基类和接口，写在文件顶上、根元素之前：

```razor
@inherits TitledPage
@implements ILabeled, IReloadable

<StackPanel>
    <TextBlock Text="@Title.Value" />
    <TextBlock Text="@Label" />
</StackPanel>

@code {
    public string Label => "label: " + Title.Value;
}
```

- `@inherits` 写一个**手写的 C# 类**，它要继承 `ArazorComponent`（store 的文件里是 `ArazorStore`）；一个文件最多一条。`@implements` 写接口，
  逗号隔开，可以写好几条。它们就是生成类的基类列表：基类的成员在标记和 `@code` 里直接用，接口的成员在 `@code` 里实现，
  这个组件也能当接口的类型用（`view is ILabeled`）。
- 基类是手写的 C#，所以里面没有 `[State]`（Arazor 只读 `.arazor` 文件）。要响应式的成员，自己写一个 `Signal<T>`：
  `public readonly Signal<string> Title = new("标题", "TitledPage.Title");`，基类和子组件里都读 `Title.Value`、写 `Title.Value = …`，
  和组件的状态一样被跟踪。子组件自己的状态照常写在 `@code` 里。
- 名字要在本文件的范围里：不在的先用 `@using` 引进来。找不到报 `ARZ0005`；`@inherits` 写的类不继承 `ArazorComponent`、写的是另一个
  `.arazor` 文件生成的组件（它的另一半是生成的，会和这里的挤在一起）、`@implements` 写的不是接口、一个文件写了两条 `@inherits`、
  `@inherits` 写在样式表里，报 `ARZ0002`。
- 带类型参数的基类和接口也能写（`@inherits PageBase<T>`、`@implements IComparer<T>`）：文件先写 `@typeparam T`，见[泛型组件](#泛型组件)。
- 改这两行和改标记一样可以热重载：加上、换掉、删掉基类或接口，组件换成一个新类型的实例，状态照旧接管（见[热重载](#热重载)）。

### 泛型组件

组件可以有类型参数（`@typeparam`）：`Picker<TodoItem>`、`DataGrid<Row>` 这类不必把行的类型写死，用的地方给实参。

```razor
@* Cell.arazor *@
@typeparam T

<Border Padding="4">
    <TextBlock Text="@Text" />
</Border>

@code {
    [Param] public T? Value { get; set; }
    [Derived] public string Text => Value?.ToString() ?? "";
}
```

```razor
@* 用它的地方 *@
<StackPanel>
    <Cell T="int" Value="@Count" />
    <Cell Value="@Caption" />
</StackPanel>

@code {
    [State] public int Count = 3;
    [State] public string Caption = "three";
}
```

- `@typeparam T` 写在文件顶上（一个一行，或者逗号隔开，也可以写好几行），生成的类就是 `class Cell<T>`。`@code` 里参数、状态、派生值
  都能用它：`[Param] public T? Value`、`[Param] public IList<T>? Items`、`[Param] public Template<T>? Row`。store 也可以带类型参数。
  约束写在 `@typeparam` 后面，和 C# 一样：`@typeparam T where T : class, new()`；几个类型参数可以写成
  `@typeparam TKey, TValue where TKey : notnull where TValue : class`。约束的写法与所用类型由 C# 编译器照常检查，位置指向这一行。
- 用的地方给每个类型参数一个实参，两种写法。**写在标签上**：属性名就是类型参数名，值是类型名（`T="int"`、`TItem="TodoItem"`），
  和 `@inherits` 一样要在本文件的范围里。**或者不写，由生成器推**：看标签上别的参数给的值——参数的类型就是 `T`
  （`Value="@Count"`，`T` 是 `int`），或者带着 `T`（参数 `IList<T>`、值是 `List<TodoItem>`，`T` 是 `TodoItem`；`Template<T>`、
  `@bind-Value="Selected"` 同理）。字面量值（`Value="7"`）按 `string` 算，只在没有别的可推时才用它。
- 推不出来、或者两处推出来的不一样，报 `ARZ0018`，消息里说是从哪里推的、该在哪里写 `T="类型"`；标签上写的类型找不到报 `ARZ0005`，
  写成 `T="@表达式"` 报 `ARZ0002`。出错的那个标签不生成（位置上是一行占位文字），文件的其余部分照常。
- 泛型组件里再用泛型组件，把自己的类型参数传下去：`<Cell T="T" />`。
- `@style` 规则不能按泛型组件选类型（规则按精确类型选，报 `ARZ0002`：样式写在它自己的文件里，或者给它套一个非泛型的外壳）。
- **热重载下改它要重启应用。** 别的组件一改就是一个新类型，泛型类换不出新类型：`[CreateNewOnMetadataUpdate]` 标在泛型类上，
  `dotnet watch` 在第一次改动时就栈溢出退出；就地更新也不行，同一个文件改到第 3～4 次时运行时会拒绝这次更新
  （`The assembly update failed`），之后这个进程什么都不再应用。所以生成的泛型类不标那个属性、留着版本戳：每次改泛型组件的
  文件，`dotnet watch` 都提示 `Restart is needed`（交互模式下问要不要重启：Yes / No / Always / Never；`--non-interactive` 下自动
  重启），重启后就是新代码。
  改**用它的地方**照旧不用重启：换类型实参（`T="int"` → `T="string"`）、改给它的参数、改父组件，都是新类型、状态接管
  （见[热重载](#热重载)）。

### 上下文

服务和 store 不必一层层往下传。祖先组件用 `[Provide]` 交出来，任意深处的后代用 `[Context]` 取，中间的组件不用知道：

```razor
@* MainView.arazor *@
@code {
    [Provide] public TodoStore Todos { get; } = new();       // 交给里面的一切
    [Provide] [State] public AppStore App { get; set; } = new();  // 和 [State] 同写：交出去的是状态，换成别的实例时后代跟着换
}

@* 任意深处的子组件 *@
@code {
    [Context] public TodoStore Todos { get; set; } = null!;  // 必需：上面没有，视图就建不出来
    [Context] private Theme? _theme;                         // 类型可空 = 可选，没人交就保持 null
}
```

- `[Provide]` 写在实例字段或属性上，按**类型**交：后代要哪个类型，就拿到最近一个提供该类型的祖先的成员当前值。
- `[Context]` 的写法同 `[State]`（字段或自动属性）：视图构建时取最近的提供者交出来的那一个，之后跟着它——提供者把那一项写成别的实例，
  后代手里的跟着换，读了它的标记、`[Derived]`、`[Effect]` 照常重跑。提供者那一项不是状态（普通属性）时，取到的就是那一个值。
  组件自己给 `[Context]` 成员写了值：留着，直到提供者换了交出来的那一个。
- 向上找的是逻辑树（没有逻辑父级时用视觉树）；从弹出层（`Popup`）里出来，落到它挂靠的控件上；到窗口为止。
- 必需的（类型不可空）找不到提供者时，组件显示 `[Arazor] X could not be built: …`，和其它构建异常一样交给 `Rx.OnError`。
- 这不是依赖注入容器：没有注册表，没有构造函数注入，只有“谁在里面谁就能拿到”。要显式传参、每个实例不同的场合仍然用 `[Param]`。
- 两者都只属于组件，写在 store 里报 ARZ0004。

### 快捷键

```razor
@code {
    [Shortcut("Ctrl+S")] void Save() => Document.Save();
    [Shortcut("Ctrl+Shift+K")] async Task Open() => await PickAsync();
    [Shortcut("Delete")] void Remove() => Selected?.Remove();
    [Shortcut("Ctrl+Z"), Shortcut("Meta+Z")] void Undo() => History.Undo();   // 每个平台一个键
}
```

- 写在无参、返回 `void` / `Task` / `ValueTask` 的方法上。手势是“修饰键 + 按键名”：修饰键 `Ctrl` `Shift` `Alt` `Meta`（也认 `Cmd` `Win`），按键名是 `Key` 的成员
  （`S`、`F5`、`Delete`、`Return`…），不分大小写。它在**编译期**校验（写错报 ARZ0007）并直接编译成 `KeyGesture`，运行时不解析字符串。
- **一个方法可以写几个 `[Shortcut]`**：`Ctrl` 和 `Meta` 各是各的，框架不按平台替换，所以两个平台都要的快捷键就写两个手势
  （`[Shortcut("Ctrl+Z"), Shortcut("Meta+Z")]`），按下哪一个都运行它。
- 组件显示在窗口里时生效，离开窗口就不再触发。不用再手写 `MainWindow.KeyDown`，窗口类也不用知道页面有什么快捷键。
- **焦点在哪个组件里，就先问哪个**：两个组件要同一个手势时，焦点所在的最内层那个运行，并把按键标记为已处理；焦点不在任何控件上时，最深的那个先。
- **在 `TextBox` 里，两类手势让位**，按键留给输入框自己：不带修饰键的（如 `Delete`）——那是用户在打字；正好是平台的文本编辑键的——撤销、重做、剪切、复制、粘贴、全选、
  跳到行首 / 行尾 / 文档头 / 文档尾（macOS 是 `Cmd`，别的系统是 `Ctrl`，以平台自己的配置为准）。别的不让：`Ctrl+S`、`Ctrl+F` 在输入框里照常生效。
- **弹窗开着时不触发**：[弹窗服务](#弹窗服务)的弹窗盖在窗口上时，按键是弹窗的（`Escape` 取消、回车确定），页面和组件的快捷键都等它关掉。
- 异步方法抛出的异常交给 `Rx.OnError`。

### 右键菜单

`<ContextMenu>` 写成某个元素的**子元素**时不是它的内容，而是它的右键菜单：生成器照常把它建出来，再赋给父元素的 `ContextMenu` 属性。
父元素只有一个内容名额（`Button`、`Border` 的 `Content` / `Child`）时，菜单不占那个名额。

```razor
<ListBox ItemsSource="@Items" @template="item" Height="300">
    <TextBlock Text="@item.Name" Padding="8,4">
        <ContextMenu>
            <MenuItem Header="打开" @onClick="@(() => Open(item))" />
            <Separator />
            <MenuItem Header="删除" @onClick="@(() => Delete(item))" />
        </ContextMenu>
    </TextBlock>
</ListBox>
```

- 规则只有这一条。写进 `@foreach` / `@template` 里，每一行各有一份菜单，`@onClick` 的闭包捕获的是当行的条目。
- 一个元素里写两个 `<ContextMenu>` 报 ARZ0002。能带子元素的元素都能带菜单，`Image` 这种不放内容的也能——菜单不算内容。
- `MenuItem` 里再放 `MenuItem` 是子菜单；`Header`、`Icon`、`@onClick` 照常写。菜单由主题画，弹在平台的弹出层里。
- `Flyout` 仍然没有标记写法，用 `@(...)` 构造后传给 `Flyout` 属性。

### 弹窗（Dialog）

确认、输入一行字、给一条提示，用**弹窗服务**：一次调用，`await` 答案。自己设计的弹窗也由服务放：一个普通的组件，`Dialog.Show(this, new MyDialog())`
把它盖在窗口上，组件里用 `CloseDialog(结果)` 关掉自己（FlowDeck 的卡片编辑器 [CardEditorDialog.arazor](samples/FlowDeck/Components/CardEditorDialog.arazor)）。
`@if` 显示的组件、自己画遮罩的写法见下面的[自定义弹窗](#自定义弹窗用-if-显示的组件)。示例窗口的第 11 块（`KitDemo.arazor`）用的是服务，第 9 块（`ConfirmDialog.arazor`）是后一种。

#### 弹窗服务

```razor
@using Arazor.Controls

<Button Content="删除…" @onClick="@(() => Delete())" />

@code {
    private async Task Delete()
    {
        if (await Dialog.Confirm(this, "删除这项？", "删除后无法恢复。", confirmText: "删除", danger: true))
            Store.Remove(_selected);
    }
}
```

| 调用 | 返回 |
|---|---|
| `Dialog.Confirm(owner, title, message = "", confirmText = "", cancelText = "", danger = false, closeOnBackdrop = true)` | `Task<bool>`：确定是 `true`；取消按钮、`Escape`、点遮罩都是 `false` |
| `Dialog.Prompt(owner, title, label = "", initialText = "", placeholder = "", confirmText = "", validate = null)` | `Task<string?>`：输入框里的文字原样返回（不 trim）；取消是 `null` |
| `Dialog.Message(owner, title, message = "", okText = "")` | `Task`：只有一个按钮 |
| `Dialog.Show(owner, content)` | `DialogSession`：`Result` 是 `Task<object?>`，`Close(result)` 关它；`content` 是自己的组件或控件 |

- `owner` 是弹窗所属的控件，通常写 `this`。弹窗盖住它所在的**整个窗口**（放在窗口的装饰层里）：鼠标和键盘只到弹窗，到不了后面的页面，
  页面和组件的[快捷键](#快捷键)也等着。`owner` 还没显示在窗口里时抛 `InvalidOperationException`。
- 进去时焦点交给输入框，没有输入框就交给第一个按钮；Tab 只在弹窗里循环；关掉后焦点回到原来那里。几个弹窗可以叠放，最上面的先答。
- 回车等于点确定，`Escape` 等于取消。`Prompt` 的 `validate` 收到输入的文字：返回一句错误就写在弹窗里、弹窗不关，返回 `null` 才带着答案关掉。
- `danger: true` 给确定的按钮加上类 `danger` 和红底，给收不回来的操作用。`closeOnBackdrop: false` 让点遮罩不关。
- 按钮上的字在 `Dialog.Text.Ok` / `Dialog.Text.Cancel` 里改，默认是“确定 / 取消”。
- 自己的弹窗是一个普通的组件，用 `CloseDialog(result)` 关掉自己：

```razor
@* NamePrompt.arazor *@
<StackPanel Spacing="8">
    <TextBox @bind-Text="_name" PlaceholderText="名字" />
    <Button Content="确定" @onClick="@(() => CloseDialog(_name))" />
    <Button Content="取消" @onClick="@(() => CloseDialog())" />
</StackPanel>

@code {
    [State] private string _name = "";
}
```

```csharp
string? name = await Dialog.Show(this, new NamePrompt()).Result as string; // 取消是 null
```

- **关掉就释放**：弹窗关闭时，作为 `content` 的组件随之释放（和 `@if` 撤掉它一样），里面起的东西在 `OnUnmount` 里收尾；
  被释放的组件不再显示，要再开一次就再 `new` 一个。
- **换肤**：弹窗的每个部分带一个类——`dialog-backdrop`（遮罩）、`dialog-box`（框）、`dialog-title`、`dialog-message`、`dialog-label`
  （输入框上面那行）、`dialog-input`、`dialog-error`、`dialog-confirm`、`dialog-cancel`，`danger` 另加在确定的按钮上。运行时给的默认外观
  （深色的框、变暗的页面）排在样式之下，样式表里一条规则就能改：

```razor
@* AppStyles.arazor *@
@style {
    <Border Classes="dialog-box" Background="#FFFFFF" BorderBrush="#E2E8F0" />
    <TextBlock Classes="dialog-title" Foreground="#0F172A" />
    <TextBlock Classes="dialog-message" Foreground="#334155" />
}
```

  新建工程的样式表里写着全部默认规则（模板的 `AppStyles.arazor`，用 `@theme` 的变量写的：`var(Face)`、`var(Ink)`…，亮色、暗色主题各一套
  颜色，见[设计变量与主题](#设计变量与亮--暗主题theme)）。运行时的默认是深色的，不用变量的工程照上面这样换成自己的颜色。

#### 自定义弹窗：用 `@if` 显示的组件

Arazor 没有专门的弹窗语法：弹窗是一个用 `@if` 显示的组件，放在**根 `Panel` 的最后一个子元素**上，
盖住整个页面。服务之外的样子——带插槽的正文、自己的布局——这样写：

![弹窗](artifacts/arazor-dialog.png)

```razor
<Panel>
    <ScrollViewer>
        …页面内容…
    </ScrollViewer>

    @* 弹窗层：根 Panel 的最后一个子元素。打开和关闭只是一个状态。 *@
    @if (Dialog == "delete") {
        <ConfirmDialog Title="删除这项？" Message="删除后无法恢复。" ConfirmText="删除"
                       @onConfirm="ConfirmDelete" @onCancel="CancelDialog" />
    }
</Panel>
```

弹窗组件本身是两层 `Border`。让它成为“模态”的是两件事，挡住鼠标和键盘：

```razor
<Border Background="#99000000" KeyboardNavigation.TabNavigation="Cycle"
        @onKeyDown="OnKey" @onPointerReleased="ReleasedOnBackdrop">
    <Border Width="360" Padding="20" CornerRadius="12" Background="#1E293B"
            HorizontalAlignment="Center" VerticalAlignment="Center" @onPointerReleased="ReleasedOnBox">
        @* 标题、正文、按钮 *@
        <Button Content="取消" @onClick="Cancel" @autofocus />
    </Border>
</Border>
```

- **挡鼠标**：遮罩 `Border` 有背景，页面上的点击都落在它上面，到不了下面的控件。在它上面处理 `@onPointerReleased`
  可以做到“点遮罩关闭”（`Border` 没有 `Click` 事件），弹窗框自己把这个事件标记为已处理，点框本身就不会关。
- **挡键盘**：遮罩挡不住 Tab 和回车。弹窗里的按钮写 `@autofocus`，出现时焦点进入弹窗；加上
  `KeyboardNavigation.TabNavigation="Cycle"`，Tab 只在弹窗内循环；焦点在弹窗里，`Escape` 就能在弹窗的 `@onKeyDown` 里处理。
- **正文**：写在组件标签之间的内容是它的默认插槽，可以直接绑定父页面的状态（示例里的“新建文件夹”）。
- **状态**：弹窗每次打开都是新实例，写在自己 `[State]` 里的内容关闭即丢；要保留的放在父页面。

以上行为都有端到端测试。另外几种形式也实测能跑通，没有收进示例和测试：

- **独立窗口**：`new Window { Content = new SettingsPage { … } }`，`await dialog.ShowDialog<string>(owner)`。
  窗口里就是普通组件，用 `Close(结果)` 把结果带回去；后面窗口点不动由操作系统保证。
- **`Popup`**：`IsOpen="@Open"` 跟随状态。Avalonia 12.2.1 的 `Popup` 没有“点外面自动关闭”，要自己用状态做。
- **Flyout**：没有标记写法，用 `@(...)` 构造后传进去（`Flyout="@Menu"`）；右键菜单有标记写法，见[右键菜单](#右键菜单)；
  `ToolTip.Tip="…"` 可以直接写。
- **系统文件选择框**：在 `@code` 里调 `TopLevel.GetTopLevel(this).StorageProvider`；文件选择器类型在 `Avalonia.Platform.Storage`
  命名空间里。导入/导出建议使用 `OpenReadAsync` / `OpenWriteAsync` 返回的流；[SnippetVault 示例](samples/SnippetVault/MainView.arazor)
  有完整写法。原生打开/保存对话框本身尚未做自动化测试。

### 异步命令（AsyncCommand）

`Arazor.Controls.AsyncCommand` 是给按钮用的 `ICommand`：`new AsyncCommand(() => SaveAsync())`，或者接一个
`Func<CancellationToken, Task>`；`CanExecute` 可以另给一个条件。运行期间 `IsRunning` 是 true（它由 `Signal<bool>` 读出，
可以写 `IsVisible="@_save.IsRunning"` 驱动转圈或文字），`CanExecute` 变成 false，按钮不能点第二次。`Cancel()` 取消当前这次；
`Error` 留着最近一次异常（取消不算），通过 `Execute` 从按钮触发时异常还会交给 `Rx.OnError`，直接 `await ExecuteAsync()` 则原样抛出。
它是普通类：不用控件，也不用窗口就能测。

`Arazor.Controls.ValidationField<T>` 是一个表单字段的值加错误：`Value` 和 `Error` 都是可跟踪的（`HasError` 也读得到），
在构造函数里给规则（`Func<T, string?>`，返回消息或 null），`Validate()` 按顺序跑到第一条不通过为止并把消息放进 `Error`，
`ClearError()` 清掉；也可以 `Validate(rule)` 只跑本次的规则。`Validators.Required()`、`MinLength(n)`、`MaxLength(n)`、
`Pattern(regex)` 返回这样的一条规则。值用 `@bind-Text="_email.Value"` 写，错误用 `Text="@(_email.Error)"` 显示；值改变不会自动校验，
由提交按钮或 `[Effect]` 调用 `Validate()`。它是普通类，可以脱离窗口做测试。

`Arazor.Controls.Toast.Show(owner, message, kind = ToastKind.Info, duration = null)` 在窗口底部弹出一条非模态的消息：不挡点击、可叠放，
默认三秒后自己关（`TimeSpan.Zero` 则等 `ToastSession.Close()`），返回的 `ToastSession` 有 `Content` 和 `IsOpen`。四个 kind 是
`Info` / `Success` / `Warning` / `Error`，对应类 `toast` 和 `toast-info` 等，文字是 `toast-message`；默认外观在样式之下所以样式表能换肤。
它是无障碍的 live region（错误用 assertive，其余 polite），可访问名是消息文本。

### 诊断

| 编号 | 含义 |
|---|---|
| ARZ0001 | 解析错误（标签没闭合、表达式没闭合…）；C# 的语句写在了标记里：`@while` `@do` `@try` `@lock` `@await` `@return` `@throw` 和 `@{ … }` 代码块（报在那个 `@` 上，消息里说该写在哪，文件的其余部分照常分析） |
| ARZ0002 | 用法错误（`@key` 位置不对、只能有一个子内容、一个元素里写了两个 `<ContextMenu>`、`@autofocus` 带了值、`@inherits` 写了两条或者写的不是能当基类的类、`@implements` 写的不是接口或者逗号之间是空的、`@template` 没有写 `ItemsSource` 或者根不止一个元素、同一个元素上一个属性或 `@key` 写了两次、`@theme` 里一个变量给同一个主题写了两遍、泛型组件标签上的类型实参写成了 `T="@表达式"`、`@style` 规则选泛型组件、样式表里写 `@typeparam`…） |
| ARZ0003 | 模板结构错误（根必须是单个元素——没有标记的文件要么只有 `@style` / `@theme` 是样式表，要么只有 `@code` 是 store——闭合标签不匹配） |
| ARZ0004 | `[State]` / `[Param]` / `[Derived]` / `[Effect]` / `[Provide]` / `[Context]` / `[Shortcut]` 用在了不适用的成员上；`[Param]`、`[Provide]`、`[Context]`、`[Shortcut]` 用在了 store 里 |
| ARZ0005 | 找不到标签对应的类型；找不到 `@inherits` / `@implements` 写的名字；`@bind:converter` 写的类型找不到；标签上写的类型实参找不到（`T="TodoItm"`） |
| ARZ0006 | 类型上没有这个属性 / 事件 / 回调 |
| ARZ0007 | 字面量无法转换成属性类型（会列出可用的枚举成员等）；`@bind` 两边的类型之间没有转换，或者 `@bind:converter` 的 `Convert` / `ConvertBack` 收不了、给不了那个类型；`[Shortcut]` 的手势写错（不是修饰键、不是按键名、不是字符串字面量）；`var(…)` 读不了：属性的类型没有字面量形式，或者变量的值（亮色的、暗色的）读不成它 |
| ARZ0008 | `@bind` 的问题（没有默认属性、没有变更通知…） |
| ARZ0009 | 该控件不能包含子内容 |
| ARZ0010 | `@style` 规则的写法错误（规则里有文本、`@if`、`@on…`、`@bind`、`@ref`；`@child` / `@template` 写在没有嵌套规则的规则上或两个都写；一条规则既不设属性也没有嵌套） |
| ARZ0011 | 样式规则里不能设置这个属性：它不是样式属性（`[State]` `[Param]`、自己写的 CLR 属性，没有 `XxxProperty`） |
| ARZ0012 | 样式表文件（只有 `@style` / `@theme` 的 `.arazor`）里不能有 `@code` |
| ARZ0013 | 标签不是控件：它是一个 store，或者一个既不是界面控件也不是组件的类 |
| ARZ0014 | **警告**：标记里写了 C# 的注释（`//` 或 `/*`，独占一行，或跟在标签、表达式后面的行尾）。它会原样显示成文字；注释写 `@* … *@` |
| ARZ0015 | `@theme` 写在了带标记的文件里（变量只在样式表里定义，视图用 `var(…)` 读）；`@theme` 里一个变量只在 `@dark` 里有值。**警告**：`var(…)` 的名字没有哪个 `@theme` 定义（工程里有 `@theme` 时才报） |
| ARZ0016 | **警告**：元素上 `Classes` 里的类名没有哪条 `@style` 规则选中它，而规则里有名字相近的（`primry` → 是不是 `primary`），或者选这个类名的规则选的都是别的类型（规则的类型写错了，或者这个元素不该写它）。工程里没有规则问任何类名时不说；类名没有规则问、也没有相近的，也不说——那多半是给代码找控件用的标记，或者规则在 XAML、别的工程里 |
| ARZ0018 | 泛型组件的类型实参推不出来（标签上没写，也没有哪个参数的值能说明它），或者两处说的不一样。消息里说是哪个类型参数、从哪里推的、该在哪里写 `T="类型"` |
| ARZ0017 | **警告**：`@style` 规则选的类名没有任何元素写它，而某个元素写了一个相近的、也没有规则选中的类名：规则和元素必有一边写错了，报在规则上。只是没有元素写的规则不说（类名可能是代码里加的，规则也可能是给别的工程用的） |
| ARZ0019 | **警告**：`Button`（及其子类）的内容只有图形标记，没有可访问名称。写 `AutomationProperties.Name="…"` 或给按钮文字 |
| ARZ0999 | 生成器内部错误（此时会自动退回无类型模式继续生成） |

ARZ 里有五条是警告：ARZ0014、ARZ0015 里“变量没有定义”的那一条、ARZ0016、ARZ0017、ARZ0019；其余都是错误。ARZ0014 不拦构建，因为那也可能是要显示的文字——
但它会原样显示出来。真要显示以 `//` 开头的文字，把斜杠写成 `&#47;`。ARZ0016、ARZ0017 只在规则自己说明了有错时才出声：写错的和规则要的只差一两个
字母（或者只差大小写、两个字母换了位置），或者类名的规则选的都是别的类型；单纯“没有规则选这个类名”不出声。
构建输出里它们是 `warning ARZ001x: …`，`--check` 把它们算进警告、退出码仍是 0；工程开了 `TreatWarningsAsErrors` 时和别的警告一样变成错误。


文件里写的 C#（`@code`、表达式）出错时，报的是 C# 编译器自己的诊断（`CS0103`、`CS1061` …），位置指向 `.arazor` 文件。

### 无障碍与本地化

- Avalonia 的 `AutomationProperties` 直接用：先 `@using Avalonia.Automation`，再写
  `<Button AutomationProperties.Name="关闭图标" … />`；`LabeledBy`、`HelpText`、`AutomationId` 同样可用。
  图标按钮的内容只有图形时，没有 `AutomationProperties.Name`（或 `LabeledBy`）会得到 **ARZ0019 警告**；有文字内容、
  动态 `Content="@…"` 或 `AutomationProperties.Name` 的按钮不说，`@style` 规则里的按钮也不是控件、不会被说。
  Avalonia 的其它 `AutomationProperties`（`HelpText`、`AccessibilityView` 等）照常可用。
- `Arazor.Runtime.Localization` 是应用当前的文化和文本入口：设置 `Localization.Lookup = (key, culture) => …` 给出
  查表（比如资源管理器），读 `Localization.Text("save")` 或 `Localization.Format("hello", name)`。这两个读取是响应式的：
  `Localization.SetCulture("en-US")` 会同时设置 `CultureInfo.CurrentCulture` / `CurrentUICulture`，读过它的绑定和 effect 重跑；
  不重建控件。`Localization.Current` 是当前文化。没有内置字符串目录，也没有内置翻译：应用自己的 `.resx` 或字典就是 lookup。
- 测试里 `TestUi.ByAccessibleName<T>(root, "Save")` / `TestUi.FindAllByAccessibleName<T>(root, "Save")` 按
  `AutomationProperties.Name` 找控件，和无障碍工具看到的名字一致。

## IDE 支持

`.arazor` 有了语言服务（LSP）。先是 VS Code 扩展；Visual Studio 2022 和 2026 的扩展也接同一个服务端，Rider 之后接。打开一个 `.arazor`：

- **语法着色**：标记、指令属性（`@onClick` `@bind` `@ref` …）、属性值各有颜色，`@style` 块里的规则按标记着色；其中的 C#（`@code` 块、
  `@(...)`、`@表达式`、`@if` 的条件）交给编辑器自带的 C# 着色。
- **诊断**：边写边出。标记这一层的（ARZ0001–0018）和 `dotnet build` 报的是同一段代码算出来的，编号、文字、行列都一样；波浪线画在
  整个名字上（属性名、标签名、`@if` 这类关键字）。写在文件里的 C# 也看——`@code`、`@(...)`、`@表达式`、`@if` / `@foreach` / `@switch`
  的条件、`case` 后面的、`@onClick` 的处理器、`@bind` 的目标：名字不存在、类型不对、成员少个分号、该警告的（用了标了 `[Obsolete]`
  的成员、声明了没用的变量…）。
  波浪线正好落在写它的那几个字符上，警告是黄色；和构建报的是同一批。
  **没写完的文件也读**：一个调用、一个块、一个标签还没闭合时，除了那一条 ARZ0001，文件的其余部分照常分析——补全、大纲、悬停、跳转都有，
  不用先把文件写完整。
- **悬停**：标签名 → 解析到的类型（组件还说明来自哪个 `.arazor`）；属性名 → 属性或事件的签名和 XML 文档，附加属性给
  `Grid.SetRow` 这样的静态方法；`@onClick` → 事件；`@ref` `@key` `@bind` `@slot` `@content` `@template` `@autofocus` → 一句说明；
  `@style` 块里的标签和属性名同上，`Classes` / `Name` → 它选中的是什么，规则上的 `@child` / `@template`、`@style` 这个词本身 → 一句说明；
  `@using` / `@namespace` 里的命名空间 → 是哪个命名空间、来自哪些程序集；`@inherits` / `@implements` 里的名字 → 它是哪个类、哪个接口；泛型组件标签上的 `T="int"`、`@typeparam T` 里的 `T` → 它是哪个类型参数。
  文件里的 C#：`@code` 里的名字、表达式里的名字（`@count`、`@item.Title`、`@Math.Max(…)`）→ 编译器把它绑定到的东西（签名和 XML 文档），
  `[State]` `[Param]` `[Derived]` 说明是 Arazor 的哪一种；`.cs` 文件里同 C# 扩展。
- **签名帮助**（光标在调用的括号里，打 `(` `,` 时也弹）：方法每一种重载的签名和现在所在的那个参数；`new Foo(…)` 的构造函数、`list[…]`
  的索引器也有。表达式里、`@code` 里、`.cs` 文件里都有。
- **大纲和面包屑**（资源管理器的“大纲”视图、编辑器上方的那条路径）：视图按它的块列——`@if` 的每个分支、`@foreach`、`@switch` 的每个 `case`，
  `@style` 的规则（名字是选择器，说明里是它设的属性），`@theme` 的变量（深色的标出来），`@code` 的成员（说明里是特性和签名，`enum` 的成员
  在里面）；样式表、store 同理；`.cs` 文件按它声明的。只看文本，写到一半就有。
- **跳转定义**（F12、Ctrl+点击、Peek Definition）：跳到名字声明的地方，位置精确到那几个字符。组件标签（闭合标签也算）→ 它的
  `.arazor`；工程里自己写的控件 → 它的类；组件上的属性名、回调名 → 组件文件 `@code` 里的声明；`@count`、`@item.Title`、
  `@onClick="Enter"`、`@bind-Text="name"`、`@ref`、`@code` 里的任何名字、`@switch` 的条件和 `case` 后面的 → 本文件的 `@code`，
  或者工程自己的 `.cs` 文件里的那一行那一列；`@foreach` 的循环变量、`@template` 的行变量 → 写着它的那一处。
  引用的程序集里的（Avalonia、.NET、别的工程编译出来的）→ 一个只读文档，里面是**反编译**出来的 C#，标题像 `Button [Avalonia.Controls].cs`，
  光标落在声明的那一行——是反编译出来的，不是原始源码；但引用的**工程**（`.csproj` 里 `ProjectReference` 的那些）里的名字 → 那个工程里
  声明它的源文件，第一次问到时那个工程被加载。`@using` / `@namespace` 里的命名空间 → 工程里声明的，去 `.cs` 里的声明；
  程序集里的，去一个列出它里面有哪些类型的文档，标题像 `System [namespace].cs`；`@inherits` / `@implements` 里的名字 → 声明它的 `.cs`；泛型组件标签上的 `T="int"` → 组件文件里 `@typeparam T` 的那一处。
  `.cs` 文件里的名字同样跳。
- **查找所有引用**（Shift+F12、Peek References）：光标在哪个名字上，就列出工程里用到它的全部地方。组件标签 → 其它文件里的
  `<Counter` `</Counter>`，C# 里的 `new Counter()`；组件上的属性、回调 → 声明、所有父文件里的这个属性、C# 里的 `new Counter { Title = … }`；
  `@code` 里的成员、方法、局部变量、参数 → 声明（可开关）、表达式、`@bind-X` 的目标、`@onClick="…"` 的处理器名、`@if` 的条件里；
  `@foreach` 的循环变量、`@template` 的行变量 → 写着它的那一处和块里用到的地方；Avalonia 控件的标签、属性 → 工程里用到它的地方；
  `@using` 里的命名空间 → `.cs` 里的声明和 `using`、`.arazor` 里的 `@using` / `@namespace` 行；`@inherits` / `@implements` 里的类和接口 →
  它的声明、这些行，和 C# 里写到它的地方；类型参数 → `@typeparam` 那一行、`@code` 里用到它的地方，和各个父文件里 `T="…"` 的属性名
  （重命名一起改）。生成代码里写了两遍的同一处
  （`@bind` 读一次写一次）只列一次。名字是引用的工程里声明的（或者它那边也写到）→ 那个工程的全部 `.arazor` 和 `.cs` 一起查，
  没打开的文件也在内；在 `.cs` 文件里问同样答。
- **调试**：`@code` 里的语句能和 `.cs` 一样打断点，用 C# 调试器按 F5 跑 Debug 构建就停；生成器用 `#line` 把生成代码的行
  指回 `.arazor`，PDB 里也是那个文件，见[扩展的说明](ide/vscode/README.md#断点调试)。热重载的命令不带调试器。
- **重命名**（F2）：改的就是上面列出的那些地方，没打开的文件也一起改；改到多个文件时编辑器随即存盘，只改当前文件时
  和普通编辑一样等你保存。组件的名字就是文件名：在标签上 F2，标签和文件一起改；在资源管理器里改文件名，用到它的标签
  和 C# 跟着改，改到的文件也跟着存盘（之前就有未保存内容的留给用户）。回调属性改名，`@onX` 跟着推出来：`OnTick` → `OnTap`，
  父文件里 `@onTick` → `@onTap`。跨工程：从声明它的工程里发起，引用它的工程里写到它的地方一起改；从引用它的工程里发起不给改
  （名字是引用来的程序集的），说去写它的工程里改。
- **文档高亮**：光标停在一个名字上，同一个文件里它的其它出现处都标出来；`.cs` 文件里也有。
- **代码操作**（灯泡、Ctrl+.）：写错了、而改法是确定的那几种，旁边给出改法。`@code` 或表达式里 C# 找不到的类型（CS0246）或名字（CS0103），
  项目引用的程序集或工程里正好有同名类型时，给一条“添加 @using 命名空间”（同名类型在几个命名空间里各有动作）。
  标记里的 `//` / `/*` 注释改成 `@* … *@`（ARZ0014）；
  根不止一个 → 用一个 `StackPanel` 包起来，`@style` / `@theme` / `@code` 留在外面（ARZ0003）；闭合标签写错 → 改成对应的那个（ARZ0003）；
  同一个属性或 `@key` 写了两次 → 删掉后写的（ARZ0002）；属性名拼错、大小写不对 → 改成类型上最接近的那个，最多三个
  （ARZ0006，`Foregroud` → `Foreground`）。每一条带着它要消掉的那条诊断，编辑器把它列在那条诊断下面。改法要靠猜的（标签名写错、
  字面量读不了、`@theme` 写错了地方…）不提供。
- **格式化**（格式化文档 Shift+Alt+F，格式化选中区域 Ctrl+K Ctrl+F）：标记按嵌套深度缩进（4 个空格，或编辑器自己的缩进设置）；
  `@code` 块交给 Roslyn 的 C# 格式化器（和 C# 扩展用的是同一个，默认规则——例如方法上的 `[Effect]` 会被放到自己的一行，单行的属性不会）；
  `@style` `@theme` 块、`@if` / `@foreach` / `@switch` 的花括号和 `case` 都按标记算，写在多行上的属性对齐到标签的第一个属性。只动空白：元素里的文字、多行注释、跨行的表达式保持原样（只去掉行尾空白），不合并、不拆分任何一行，所以格式化一段
  和格式化整个文件的结果一样。Visual Studio 的扩展接的是同一个服务端，这两项在那里还没有单独验证过。
- **C# 的 `override` 与参数名补全**：在类成员处开始写 `override` 时，补全列出基类可覆盖的方法（只列可重写的），选一个得到 `protected override void OnMount() { … }`
  这样完整的声明（`$0` 是方法体的位置，且不会补已经重写过的方法）。在方法调用或构造的参数表里，补全给出还没用过的参数名（`who: $0`）；
  已经用命名的参数不再给出，写了前缀就按前缀筛。
- **补全**（写到一半就有）：
  - 标记这一层：
    - `<` 后面是工程里的组件和 Avalonia 的控件，组件排前面，右边标出来自哪个 `.arazor`。标签还没闭合时接受一个，出来的是成对的一对，
      光标在中间。
    - 标签里空格之后是这个元素能写的属性（已写过的不再出现）、`@on` 开头的事件、`@bind` `@content` `@ref` `@autofocus` 这类指令属性
      （在 `@style` 的规则里只有 `Classes` `Name`、能按选择器设置的属性，和 `@child` `@template`）；
      写了 `Grid.` 之后是它的附加属性。接受一个带值的属性，名字和一对引号一起出来，光标在引号里；值填完按 Tab 跳到引号后面。
    - 属性的值是一个固定的列表时——枚举成员、`True` / `False`、画刷的名字、`@content` `@bind:event` `@slot` 的取值——写完属性名列表就
      出来了；`="` 之后也出。
    - `Classes` 的值是文件里已经在用的类名：视图里的控件给的是 `@style` 规则选中的类，规则里给的是视图里控件带上的类。
    - 能读设计变量的属性值里（画刷、`Thickness`、`CornerRadius`、文本这些有字面量形式的类型），`="` 之后是 `@theme` 里每个变量的
      `var(名字)`，说明里是它亮 / 暗两个值；工程里没有 `@theme` 时不出现。
    - `@using` 这一行：`@using ` 之后是命名空间（工程自己的排前面），`.` 之后是下一级，`static` 和别名 `=` 后面是类型。
      `@using System.Li` 接受后连后面的字母一起补上；行尾的 `;` 跟着文件里其它行的写法。类型不在作用域里也给：写了 3 个字母以上
      才出现（`@Str` → `StringBuilder`），排在作用域里已有的后面，接受时在最后一个 `@using` 后面加一行（没有就加在文件开头）；
      `<` 之后写控件同理。
    - `@inherits` 这一行是文件的范围里能当基类的手写类（组件的是继承 `ArazorComponent` 的，store 的是继承 `ArazorStore` 的），`@implements` 这一行
      是接口，`,` 之后是下一个；行尾的 `;` 同样跟着文件里其它行的写法。
    - 泛型组件的标签里，类型参数和参数一起列出来（`T=""`，右边写着“类型实参”）；引号里是文件能写的类型名。
  - 文件里的 C#（属性值里的表达式、`@表达式`、`@if` / `@foreach` / `@switch` 的条件、`case` 后面的、`@code`），名字来自编译器：
    - `@` 之后是这里能写的名字：周围的变量、组件自己的成员（`[State]` `[Param]` 的和私有的都在内）、工程里的类型、关键字
      （`new` `null` `nameof` `typeof` 这些，常写的在前），离光标近的排前面；`@code` 的方法体里还有 `if` `foreach` `return` `var`
      这些开头的词。类型按写出来的名字给
      （`int` `string`，不是 `Int32`），右边标着它来自哪（`System.Math`、`App.Views.Page.Row`）。文本里 `@` 之后还有 Arazor 的块，
      接受后光标停在条件上。
    - `.` 之后是前面那个东西有的：值的成员（`@item.Title`、`@Rows.Count`）、类型的静态成员（`@Math.Max`）、命名空间里的类型。
      `@using System.Linq` 之后扩展方法也在。方法右边是签名，重载写着“+2 overloads”。
    - 写在哪就给哪种：写类型的地方（参数、`is` / `as`、强制转换、`catch`）给类型，声明成员的地方（`private ` 后面）还给 `static`
      `void` 这些词，`new` 之后只给能构造的；
      `[` 之后给特性，按写出来的名字（`State`，不是 `StateAttribute`）；`new Row { … }` 的大括号里给能设置的属性。
      声明名字的地方、字符串里、注释里不给。
    - 选中一项时右边的说明（完整的声明和 XML 文档）这时才取：一千多项的列表不带它。

  标记这一层给的都是构建接受的，会报 ARZ 的不给：组件上没有 `@bind`，`@key` 只在 `@foreach` 的根元素上，`@slot` 只在组件里，`@template` 只在
  `ItemsControl` 上，`@child` 和不带值的 `@template` 只在 `@style` 的规则里。标记没写完也能用：光标在哪是从文本本身看出来的，不看解析结果。C# 也一样：文件读到光标为止，再按光标所在的位置
  补上还没写的闭合（引号、`>`、`}`），拿去生成这个文件的类，所以写到一半就有。

它报的就是构建会报的：语言服务用你自己的 `dotnet` 对文件所在的工程做一次设计时求值（和构建用的是同一套 SDK、MSBuild、targets），
拿到引用、源文件、分析器（源生成器就在其中）和编译选项，再走和编译期相同的解析与绑定。生成的 C# 也真的编译一遍：工程自己的 C#，
加上别的源生成器的产出（Avalonia 的也在内），加上这些生成的类，拿去向语言服务自带的 C# 编译器要诊断——`NoWarn`、
`TreatWarningsAsErrors`、`Nullable` 这些设置都照工程的来。每次改动后：示例的 10 个组件重新绑定约 20 ms（100 个组件约 100 ms），
再把打开的文件编译、向编译器要诊断约 40 ms——这一段只算打开的文件，不随工程大小变；第一次约 1.5 秒，其中在语言服务里加载并运行
工程自带的源生成器约 0.4 秒。补全不用等这些（只有工程还没加载完的第一次等，最多 2 秒）：`<` 之后整列标签
第一次几十毫秒，之后 1 毫秒以内。跳转定义用的是 C# 诊断那一轮的编译结果，不再另算：工程加载完之后每次 2 毫秒以内。
C# 补全用的也是那份编译结果，加上把文件读到光标为止生成一遍类（示例工程里 2 毫秒）：`@` 之后整列（一千多项）第一次约 250 毫秒，
之后 70–110 毫秒；`.` 之后、已经输入几个字母之后 5–45 毫秒；选中一项再取它的说明 5 毫秒左右。
查找所有引用用的也是那份编译结果（Roslyn 自己的 `SymbolFinder`）：示例工程里第一次约 40 毫秒，之后 5 毫秒以内；重命名几十到
两百毫秒。跳进引用的程序集第一次约 0.8 秒（要反编译那个类型，每个类型只反编译一次），之后 30 毫秒左右。悬停、文档高亮、补全
等改动后的分析最多等 2 秒；F12、Shift+F12、F2 是点名要的，最多等 10 秒（比如刚打开编辑器、工程还在加载）；编辑器放弃了
（按 Esc），服务端也就不等了。

**安装**：扩展在扩展市场里，搜 “Arazor”（[lesliebeijing.arazor](https://marketplace.visualstudio.com/items?itemName=lesliebeijing.arazor)）。
也可以自己打包（需要 .NET 10 SDK 和 Node.js）：

```bash
sh ide/vscode/scripts/build.sh      # 发布语言服务、打包成 dist/arazor-vscode-<版本>.vsix，再把包解开检查一遍
```

再到 VS Code 的扩展面板里「… → 从 VSIX 安装」。运行扩展需要 .NET 10 或更新的运行时（[下载](https://dotnet.microsoft.com/download)）。

| 设置 | 默认 | 作用 |
|---|---|---|
| `arazor.diagnostics` | `true` | 边写边出诊断：Arazor 自己的（ARZ），和文件里 C# 的错误、警告。关掉只剩语法着色、悬停、跳转定义、查找引用、重命名和补全——比如 C# 扩展已经把同一批 ARZ 诊断报了出来。 |
| `arazor.dotnetPath` | 空 | 用来启动语言服务、由它去询问工程的 `dotnet`；[热重载](#热重载)的命令也用它。留空先找 PATH 上的，再找默认安装位置，取第一个带 .NET 10 及以上运行时的。 |
| `arazor.log` | `false` | 把语言服务的日志写进扩展的全局存储目录；排障用。 |

命令面板里的 **Arazor: Run with Hot Reload** 带[热重载](#热重载)运行工程（扩展 0.11.0 起），
**Arazor: Restart Language Server** 重启语言服务。

不开编辑器时，`--check` 把整个工程的诊断按 csc 的格式打出来，给脚本和 CI 用：ARZ 的，和文件里 C# 的错误、警告，一条一行，
`文件(行,列): error|warning 编号: 说明`。C# 那部分的行列是精确的（`dotnet build` 靠 `#line` 换算，行是准的，列不是）。退出码：
0 没有错误（有警告也是 0），1 有错误，2 看不了工程。

```bash
dotnet run --project src/Arazor.LanguageServer -- --check demo/Arazor.Demo/Arazor.Demo.csproj
```

**限制**

- 诊断、补全只看 `.arazor` 所在的那一个工程；它引用的其它工程用的是已生成的程序集，所以要先 build 过。查找引用、跳转定义、重命名
  会顺着 `ProjectReference` 把引用的工程也加载了，跨到那里去；没有引用关系的工程不加载。
- 文件有致命的解析错误（引号没闭合之类）时，只剩那一条诊断。
- C# 诊断只问打开的文件（`--check` 问全部）；不跑分析器，所以没有 IDE 的那一类诊断（IDExxxx）。
- C# 诊断只说落在你写的那几个字符上的：关于包装代码的不说（比如标签对应的组件找不到时，编译器对那个标签的抱怨——Arazor 自己的
  ARZ0005 已经说了）；`@code` 整块不是合法 C# 时，只报 `@code` 里的。
- 一个文件坏了，用到它的文件也会报编译器的错，和构建一样。
- 工程里有别的源生成器加载不了或者运行出错时，这个工程的 C# 诊断整个不报，并提示一次——它生成的东西缺了，报出来的一定是错的；
  C# 补全和 C# 那一层的跳转定义也一起没有，只剩标记这一层的补全和“组件标签 → 它的文件”。
  生成器在语言服务里加载一次之后不会重新加载：自己写的生成器改了，要重启语言服务。
- 服务端的 Roslyn 固定在 5.0.0（.NET 10 SDK 自带的是 4.14）。工程的 `LangVersion` 比它认识的最新的 C#（14）还新时（更新的 SDK），
  文件里的 C# 不报、不补全、不能跳转定义（除了“组件标签 → 它的文件”），并提示一次；标记这一层的诊断和补全不受影响。
- 跳进引用的程序集里打开的是**反编译**出来的 C#（ILSpy 的引擎），不是原始源码：只读，里面不能再跳转、不能查找引用。
  别的源生成器产出的类型不去。这些文档的语言是编辑器按名字给的（“名字 + 空格 + 一对方括号 + `.cs`”），名字恰好也是这个形状的普通
  文件会被同样着色；要改回去，在 `files.associations` 里写一条。
- 重命名只在 `.arazor` 文件里发起（从 `.cs` 文件里发起是 C# 扩展的事）；跨工程只到互相引用、都加载着的工程之间。不给改的：引用的
  程序集里的名字（Avalonia、.NET 的控件、属性、事件）、命名空间、`@key` `@ref` `@slot` 这类指令的名字。新名字只查：是不是合法的 C# 名字、同一个
  类型里有没有同名成员、同一层有没有同名的类型或命名空间、局部变量和周围的撞名；不做 Roslyn 那种全量检查（新名字遮住了别的
  名字这类不查），改完诊断立刻会显示。文件的 C# 读不通时（引号没闭合、`@code` 里有语法错）不给改，说先修好。
- 写在文件里的 C#（`@code`、表达式里的名字）里目前只有“找不到类型（CS0246）或名字（CS0103）时添加 @using”这一条代码操作。
- C# 补全给的是名字：`.` 之后的成员、写类型的地方的类型、周围能写的变量和成员；在类里打 `override` 时补全基类可覆盖的方法（带完整签名和空方法体），
  在调用的参数表里补全命名参数的名称（`who: $0`）；`@code` 里还没写出来的成员自然也没有。
- C# 补全把文件读到光标为止，光标后面没闭合的不要紧；光标前面有没闭合的引号时，它之后的会被当成那个属性的值，这时补全给的是
  标记这一层的（和构建报的“引号没闭合”是同一回事），把引号闭合就好了。
- 附加属性要写出 `Grid.` 才有。
- `.arazor` 不在任何工程里时只做语法诊断，并提示一次。

扩展自己的说明（构建、检查、F5 调试）在 [`ide/vscode/README.md`](ide/vscode/README.md)。

**Visual Studio**：Visual Studio 2022（17.x）和 2026（18.x）的扩展在 [`ide/vs/README.md`](ide/vs/README.md)，用的是
同一个语言服务；扩展对着 VS 2022 的 SDK 编译，Windows 上的验证是在 VS 2026 上做的。除了 VS Code 扩展的那些
（着色、诊断、悬停、补全、跳转定义——包括反编译文档、查找所有引用、重命名），Visual Studio 里还有接受带值属性后
弹出的属性值列表、`工具` 菜单里的热重载和重启语言服务命令、`工具 → 选项 → Arazor` 的设置（dotnet 路径、诊断、日志），
在解决方案资源管理器里改 `.arazor` 文件名时同步标签和其他引用。还没有在 VS 2022 上实际装过；细节和限制见那份说明。

**嵌进自己的编辑器**：语言服务是 [`src/Arazor.LanguageServer`](src/Arazor.LanguageServer) 里的 `ArazorSession`——给它工程的快照和文件的内容，
它答悬停、补全、定义、引用、签名帮助、大纲、重命名和诊断，不走 LSP、不起进程，`--check` 和测试用的就是它；外面那层 LSP
（`Server/` 里的那些处理器）只是把请求转给它。不想把它编进自己程序的，用 [`src/Arazor.LanguageClient`](src/Arazor.LanguageClient)：一个只靠
BCL 的客户端（.NET 8 起），把服务端当子进程起、经管道说 LSP，答的是普通的对象（`LspHover`、`LspCompletionItem`…），服务端没了时等着的问题
以 `LspRequestException` 结束。客户端是 NuGet 包 `Arazor.LanguageClient`（`dotnet add package Arazor.LanguageClient`，和 Arazor 同一次打包、
同一个版本，不依赖任何包）；服务端不在包里，也不单独发布：用 `dotnet publish src/Arazor.LanguageServer -c Release` 自己发布，把它的路径交给
客户端。`ArazorSession` 在语言服务那个工程里，用项目引用：

```csharp
await using var client = await LanguageServerClient.StartAsync(new LanguageServerStart(workspacePath, "dotnet", serverPath), cancellation);
await client.DidOpenAsync(file, text, 1, cancellation);
var hover = await client.HoverAsync(file, new LspPosition(line, character), cancellation);
```

`serverPath` 是 `Arazor.LanguageServer.dll`（`dotnet publish src/Arazor.LanguageServer -c Release` 的产物），`dotnet` 是启动它的
`dotnet`。不想自己找的，`LanguageServerLocator.FindServer()` / `FindDotnet()` 替你找：先看环境变量 `ARAZOR_LANGUAGE_SERVER`、
`ARAZOR_DOTNET`，再看程序旁边的 `server/`、`lsp/` 文件夹、`DOTNET_ROOT` 和 PATH。

---

## 热重载

应用跑着的时候改 `.arazor`，存盘就生效：窗口不关，不用切回去。

```bash
dotnet watch --project demo/Arazor.Demo          # 示例；自己的工程换成它的 .csproj
```

VS Code 里是命令面板的 **Arazor: Run with Hot Reload**（扩展 0.11.0 起）：在工作区里找能运行、带 `.arazor` 的工程，
在终端里跑 `dotnet watch run`。有几个时取当前文件所在的那个，否则问一次，之后记住这个选择；再执行一次只是切回那个终端。
用包的工程不用配什么（包里的属性文件已经让 `dotnet watch` 看 `.arazor`），从源码引用的要自己加一行 `Watch`
（见[接入自己的项目](#接入自己的项目)）。

| 改动 | 结果 |
|---|---|
| 标记：文字、颜色、布局、加减元素、`@if` / `@foreach` / `@switch` | 视图换新，状态留着 |
| `@style` 块；样式表文件（只有 `@style` 的 `.arazor`） | 组件的规则跟着视图换新；样式表已经加在应用（或窗口）上的那个实例原地换成新规则 |
| store 文件（只有 `@code` 的 `.arazor`） | 当普通类原地更新，方法体换成新的，store 里的状态原样保留；没有组件换新 |
| `@code` 里改方法体、加处理方法、加 `[State]` / `[Param]` / `[Derived]` | 不重启；新加的状态是初始值 |
| `@inherits` / `@implements` 行：加、换、删基类或接口 | 不重启；组件换成一个新类型的实例，状态照旧接管（见[基类和接口](#基类和接口)） |
| 给 `[State]` / `[Derived]` 改名字、改类型 | 不重启；改了名字的是一个新状态，从初始值开始 |
| 父组件的文件 | 它换新，里面的子组件**原实例**接管，计数、输入内容都留着 |
| 子组件的文件（带插槽的也算） | 它换新，包含它的组件也换新；插槽里的组件原实例接管 |
| 存盘时文件还解析不了 | 窗口里那个组件的位置显示一行“没能解析”的占位文字，应用不崩；改好之后状态照旧 |
| 手写的组件（C# 里继承 `ArazorComponent` 的） | 视图重建，实例不变 |
| 泛型组件的文件（带 `@typeparam` 的） | 要重启应用：`dotnet watch` 提示 `Restart is needed`（交互模式下问 Yes / No / Always / Never，`--non-interactive` 下自动重启）；改用它的地方照旧，不用重启（见[泛型组件](#泛型组件)） |
| 其余的 `.cs` | 和普通的 .NET 热重载一样，就地更新 |

**留不住的**（和 Avalonia 的热重载一样）：视图换新的那一部分里，焦点、滚动位置、没绑状态的输入框文字会重置；
标记里删掉的组件，它的状态随之回收，再加回来是新实例；新标记不再给子组件写某个插槽时，那个插槽留着旧内容；
你的 C# 里存着的组件引用，换实例后指向旧实例。手写代码里 `new` 出来的 `.arazor` 组件会就地换新，但那段 C# 自己不被
重新编译的话，之后再 `new` 出来的还是它当初编译时的那个版本——要全换成新的，得重启。只有 Debug 构建、在 `dotnet watch`
（或调试器的“应用更改”）下才有；NativeAOT 没有热重载，发布流程不变。

**怎么做的。** 接在 .NET 自己的热重载管线上（`dotnet watch` 监听文件 → 重新编译 → 把增量送进运行中的进程），没有另造
一套；Avalonia 官方的热重载也是建在这条管线上的。一个 `.arazor` 生成一个类，整份标记是 `Build()` 的方法体。.NET 的就地
更新对它不合适：标记一改，里面的 lambda 全部重新编号，旧视图撤下时会调到已被删掉的那个，这接不住，`dotnet watch` 会
直接重启进程（实测过）。所以：

- **整类替换。** 生成的类都标了 `[CreateNewOnMetadataUpdate]`（泛型组件除外，见[泛型组件](#泛型组件)）：文件一改就是一个新类型，旧类型原样留着，由运行时
  （`Arazor.Runtime.HotReload`，一个 `[MetadataUpdateHandler]`）把活着的旧实例换成新实例——.NET 给 Blazor 组件开的那条路。
- **版本戳。** 只有改过的文件才生成新类型，没改的父组件照样 `new` 旧的子类型。所以每个生成的类里有一个 `__arzVersion`：
  自己生成的代码加上它用到的组件文件的版本，算到不再变为止。父组件的版本因此跟着变，它的新代码引用的才是新的子类型。
- **状态跟着走。** 新实例按“同名、同类型”的字段接管旧实例的（`[State]`、`[Param]` 和普通字段；`[Derived]` 重新算）。
- **复用。** 父组件的视图重建时，新视图建子组件的地方（标记里、`@if` / `@foreach` 里、插槽里）不再直接 `new`，而是从旧视图
  里按类型和顺序接管还没释放的旧实例；新视图里没有的才回收（`ReusePool`）。
- **打到一半也不丢。** 文件解析不了时生成器给出一个兜底类，它没有任何字段；旧实例的状态先由运行时寄存着，等文件改好、
  字段回来了再还回去。
- **实例登记**只在进程支持热重载时才有（`dotnet watch` 启动时；弱引用），平时每个组件的构造函数里只多一次布尔判断。
  这一条路用反射（方法上都标了 `RequiresUnreferencedCode`），其余照旧不用。

**对不热重载的构建和运行的影响。** 入口只有一个（.NET 在应用了更新之后调用的 `UpdateApplication`），不是 `dotnet watch`
起的进程里没有任何东西调它：`dotnet watch` 靠环境变量 `DOTNET_MODIFIABLE_ASSEMBLIES` 打开元数据更新，别的启动方式下它是关的，
运行时第一次被问到时看一次就记住了。留在每次构建里的是这些，都不改变行为：

- 生成的类上多一个 `[CreateNewOnMetadataUpdate]`、一个 `__arzVersion` 常量；建子组件的地方是 `__reuse<T>(() => new T())`
  而不是 `new T()`，写插槽的地方经过 `__slot`。前两样只是元数据；后两处在没有热重载时各多一次读一个静态字段，
  `__reuse` 把构造包在委托里调一次（委托不捕获任何东西，编译器缓存着）。都发生在建视图的时候，不多分配对象，也不多留任何引用。
- 包里的 `Watch` 项只有 `dotnet watch` 读，`dotnet build` / `run` / `publish` 不看它。
- 运行时程序集多了 `HotReload`、`ReusePool` 两个类，和对测试工程的 `InternalsVisibleTo`。Release 构建里
  `MetadataUpdater.IsSupported` 是编译期常量 `false`。NativeAOT 发布里换实例的那一段被编译器去掉。
- 体积（示例，Release，热重载之前 → 之后）：`Arazor.Runtime.dll` 49 → 63 KB，生成代码多的 `Arazor.Demo.dll` 81 → 85 KB，
  NativeAOT 的二进制 17.999 → 18.032 MB（+0.18%）。Release 构建和 NativeAOT 发布（`TrimMode=partial` 和 `full`）都还是 0 告警。

示例上实测（`dotnet watch`，Debug）。从存盘到生效：改 `Counter.arazor` 的字体颜色，第一次 0.8 s，之后 0.3 s 左右，
其中 `dotnet watch` 报的“已应用”是 0.04–0.14 s，运行时换实例用 10–30 ms。同样的改动不热重载：增量构建 1.1 s，加上
应用启动到第一帧 1 s 多。改 `MainView.arazor`，1 个换新、16 个接管；改 `Card.arazor`，
9 个 `Card` 和 `MainView` 换新，插槽里的 `TodoApp`、`Echo`、`Tabs` 等 6 个原样接管；三个文件一起存盘，运行时 15 ms。
每次在终端里打一行：`[arazor] hot reload: Counter ×1, MainView ×1 (2 replaced, 15 taken over, 0 gone) in 29 ms`。

---

## 架构

```
.arazor 文件
   │  ① 解析（逐文件缓存；C# 词法感知，字符串 / 插值 / Lambda 里的 {} 不会被误判）
   ▼
语法树  ──② 类外壳（只有成员，没有 Build 体）──▶ 加入用户编译产物的「副本」
   │                                                  │
   │  ③ 语义绑定：标签 → 类型，属性 → 真实属性符号，字面量 → 按类型转换     │
   ▼                                                  ▼
生成的 partial class ◀── ④ 发射（#line 映射回 .arazor）──────────────────┘
   • [State]/[Param]/[Derived] 成员变换
   • protected override Control Build()：构建控件树（一次；热重载时重建）
```

源生成器拿不到「包含自己生成代码」的编译产物，所以把所有 `.arazor` 的类外壳加进一份**编译产物副本**里做查找——
这样组件的 `[Param]` 和 Avalonia 控件的属性就能在同一趟里按真实类型解析。副本只用于查找，不会进入用户的编译。

**解析与绑定、发射之间有一条线。** ① 解析出来的语法树只知道「标记和 C#」，不知道 Avalonia：`Lexer`、`ArzParser`、`Model`、`Code`
四个文件连 Roslyn 都不依赖。标签是什么类型、字面量怎么转换、生成的代码里写哪些类型，这些对目标的假设只放在生成器的
`Target.cs`（`ArzTarget`）一处，绑定和发射都去那里取。`ArchitectureTests` 把这四个文件单独拿去只用 BCL 编译，并检查其它文件里
不再出现 `Avalonia`。这样分不是为了预留别的后端，是为了让「哪些是语法、哪些是 Avalonia」一眼能看出来。

### 运行时（约 5200 行，其中 575 行是热重载、520 行是内置套件；热重载那一条路用反射，其余不用）

| 概念 | 作用 |
|---|---|
| `Signal<T>` | 可写值。读它时如果正处于 effect / 派生值中，就登记依赖。 |
| `Computed<T>` | 惰性、带缓存的派生值（`[Derived]` 的底座），只在依赖真的变了才重算，从不发布中间值。 |
| `Effect` | 依赖变化时重跑的副作用；同一轮调度里合并成一次。可以返回要释放的东西，也可以是异步的（见「响应式状态」）。 |
| `Rx.Batch` / `Rx.Untracked` | 合并多次修改 / 读而不登记依赖。 |
| `Rx.OnError` / `Rx.OnEffectRun` | effect 抛出的异常交给谁（默认重新抛出）；每次 effect 运行之后调用的钩子，带上是它读过的哪些依赖变了才运行（`EffectRun`；`Effect.RunCount` 是运行次数）。默认都不设，不设时只多一次判断。 |
| `ReactiveScope` | 拥有 effect、派生值、子作用域和槽位；释放一个作用域就释放它拥有的一切。它给出的 `CancellationToken`（`Scope.CancellationToken`）在释放时取消。 |
| `ReactiveList<T>` | 读取（`Count`、索引器、枚举）会被跟踪；集合变化和条目属性变化都会通知。 |
| `ReactiveObject` | 最小的 `INotifyPropertyChanged` 基类；`ReactiveList` 的条目和 `@foreach` / `@template` 的行监听它来响应属性变化。 |
| `Slot` / `ChildNode` / `ChildList` | 模板里的动态区间（`@if` 分支、`@foreach` 行）。控件树只构建一次，之后只是在这些区间里插入 / 移除 / 复用。 |
| `RowTemplate<TItem>` | `@template` 生成的行模板，交给 `ItemsControl.ItemTemplate`。Avalonia 为进入可视区的行调用它建一行；行离开时把这一行的作用域整个释放。 |
| `ArazorComponent` | 组件基类（一个 `ContentControl`）：首次挂载时 `Build()`，释放时释放作用域。热重载时由它重建视图、按名字登记每个插槽显示的是什么。 |
| `ArazorStore` | store 文件生成的类的基类，不引用任何控件：有自己的 `ReactiveScope`（不绑定 UI 线程），构造时先 `OnInit()` 再启动 `[Effect]` 方法，`Dispose()` 时让它们停止。 |
| `Dialog` | [弹窗服务](#弹窗服务)（命名空间 `Arazor.Controls`）：确认、输入、提示是一次 `await` 的调用，`Show(owner, content)` 放自己的控件。弹窗放在窗口的装饰层里，拿走鼠标和键盘；默认外观排在样式之下，样式表的规则改得动。 |
| `RowList` | `ListBox` 的子类（命名空间 `Arazor.Controls`）：左键点一行、或焦点在列表里按 `↑` `↓` `Home` `End`，抛 `RowSelected`，原生选中随即清掉；方向键从 `CursorIndex` 出发。 |
| `HotReload` / `ReusePool` | [热重载](#热重载)：登记活着的实例，收到 .NET 的更新后把旧实例换成新版本的，新视图从旧视图里接管子组件。只在 `dotnet watch` 启动的进程里走得到。 |
| `StyleSheet` | 样式表文件生成的类的基类（它自己就是一个 `Styles`）：`Fill()` 是文件的规则，在一个 effect 里展示，读到状态变了就重建；热重载时实例留在宿主里，由新版本的类重新填充。 |

**响应式核心不依赖控件。** 上表从 `Signal<T>` 到 `ReactiveObject` 的那几行，连同 `[State]` 等特性，都在 `Signals.cs`、`ReactiveCollections.cs`、
`Attributes.cs`、`ItemListener.cs` 四个文件里（store 的基类 `ArazorStore` 在 `ArazorStore.cs`），不引用任何 Avalonia 类型，也不引用 `Control`；`ArchitectureTests` 把它们单独拿去只用 BCL 编译。
核心和 UI 线程之间只隔着一个两方法的接口 `IReactiveDispatcher`（`CheckAccess` / `Post`）：`ArazorComponent` 把自己的作用域绑定到
Avalonia 的 UI 线程（`UiDispatcher`），调度器只认这个接口，所以核心在没有 UI 框架的地方（控制台程序、单元测试）照样能跑。
其余几个（`Slot`、`RowTemplate<T>`、`ArazorComponent`、`HotReload`）是控件层，本来就是 Avalonia 的。

没有虚拟 DOM，也没有 diff：每个绑定就是一个直接写控件属性的 effect，信号变化时精确地重跑受影响的那几个。

**状态可以在任何线程上写。** 组件的 effect（绑定、`[Effect]`）会改控件，所以只在 UI 线程上运行：别的线程写了状态，
它们等 UI 线程来跑，不需要自己 `Dispatcher.UIThread.Post`。不带组件的普通 `ReactiveScope` 没有控件，它的 effect
仍在写它的那个线程上、写入返回之前同步运行（控制台程序和单元测试就是这样用的）；只有另一个线程正在跑这个 effect、
或正在跑同一轮里其它 effect 的时候例外：写入不等它，由那个线程接着把它跑完。两点要留意：`ReactiveList`
内部加锁，别的线程读到的总是一致的内容，但多个操作连在一起时的一致性要自己保证；`CollectionChanged` /
`PropertyChanged` 事件仍在写入线程上触发，订阅它们时不要直接改控件。

### 与 Jazor 的对应

| 概念 | Jazor（Web / JS） | Arazor（桌面 / C#） |
|---|---|---|
| 状态 | `$state(0)` | `[State] int _count = 0;` |
| 派生 | `$derived(() => …)` | `[Derived] int X => …;` |
| 组件入参 | `$props()` | `[Param]` 属性 |
| 副作用 | `$effect(() => …)` | `[Effect] void M() { … }` |
| 条件 / 分支 / 循环 | `@if` `@switch` `@for` + `@key` | `@if` `@switch` `@foreach` + `@key` |
| 虚拟列表 | 还没有 | `ItemsSource="@Rows" @template="row"` |
| 双向绑定 | `@bind` `@bind:event` | `@bind-Prop` `@bind:event` |
| 插槽 | `@slot="name"` / `@children` | `@slot="name"` / `ChildContent` |
| 开发时的热更新 | 还没有（Web 上是 Vite 的 HMR，另一套机制） | `dotnet watch`（见[热重载](#热重载)）。思路是一样的：视图重建，状态留着 |
| 渲染目标 | DOM | Avalonia 控件 |

---

## 三方 UI 库支持

Arazor 的标签就是 C# 类型名，三方 UI 库的控件和 Avalonia 自带控件走同一套规则：`@using` 导入命名空间后直接写成标签，
同名控件用 `@using 别名 = 完整类型名`，属性、事件、`@bind`、子内容和样式类都按控件真实类型解析。主题与控件库的注册仍写在
C# 里（`App.cs` 的 `Styles` 或 `Program.cs` 的 `AppBuilder`）。`@template`、XAML 标记扩展等 Arazor 自身的边界，
对三方控件同样适用。

已经用两个常用开源库做了接入验证，并各自提供了可运行示例：

- **Semi.Avalonia**（Avalonia 控件的主题）：[samples/SemiAvaloniaDemo](samples/SemiAvaloniaDemo/README.md)
- **TKCode.Arc**（原生 Avalonia 控件库）：[samples/TKCodeArcDemo](samples/TKCodeArcDemo/README.md)
- 完整调研结论、支持范围和差异点见 [samples/ThirdPartyUiSupport.md](samples/ThirdPartyUiSupport.md)。

主要结论：Semi.Avalonia 的主题直接作用于 Avalonia 控件，Arazor 页面几乎不用改写法；TKCode.Arc 的常用控件可以直接写标签，
`Button` / `Slider` / `TabItem` 等同名控件用别名，`RadioOption`、`SegmentedOption` 这类非控件的选项对象通过 `ItemsSource` 传入。

---

## 已知限制

这些是当前 MVP 的真实边界，不是没写进文档的功能：

- **不是 Blazor**：没有 `RenderTree`、`ComponentBase`、路由、依赖注入（级联值的对应是[上下文](#上下文)）。`.arazor` 生成的是 Avalonia 控件类。
- **根元素必须是单个元素**；`@for (…; …; …)` 不支持（用 `Enumerable.Range`）；`@style` 规则选不了泛型组件，
  `dotnet watch` 下改泛型组件的文件要重启应用（见[泛型组件](#泛型组件)）。
- **`TextBlock` 内联只支持构建期的直接内容**：`<Run>` / `<Bold>` / `<Italic>` / `<Underline>` / `<Span>` / `<LineBreak>` 可用，
  但 inline 里不能写 `@if` / `@foreach`，也不能放 `Button` 这类 Control；运行时生成的 inline 列表用 C# `InlineCollection` API 构造。
- **`@foreach` 没有虚拟化**：每一行都是真实的控件，一个 CheckBox 行展开后是 12 个控件、常驻约 100 KB，一千行约 100 MB、首帧约 0.2 秒，
  一万行约 1 GB、约 2.5 秒。行数上几百就用 `@template`（见[虚拟列表](#虚拟列表)）。
- **`@template` 只有这一种形式**：没有行号变量；`ItemsSource` 的集合要在 UI 线程上改；
  `TabControl` 这类不虚拟化的控件上，写了也照样每一项一行。带 `@key` 的行留着有代价：行对应的条目还在列表里就一直有控件，
  滚过很多行以后内存跟着长（不写 `@key` 就只有可视区里那几行）；用 `ArazorRuntime.MaxKeptRows` 给列表设上限，超过时最久没回到
  视图的那一行被释放、再回来按数据重建。模板参数（`Template<T>`）在热重载下换了模板的那一步没有单独测过，
  走的是运行时换参数的同一条路。
- **没有标记扩展**：`.arazor` 里不能写 `{Binding}`、`{StaticResource}`、`{DynamicResource}`、`{OnPlatform}`。
  样式写在 `@style` 块里（见[样式](#样式)），或照旧用 C#（`Styles.Add`，在窗口显示前加好），标记里用 `Classes="…"` 加入；资源、转换器、
  `Effect`、`Transitions`、`Flyout` 用 `@(...)` 表达式构造。
- **样式规则能选的有限**：按类型、类名、伪类、名字，嵌套（里面的任意一层 / 直接子级 / 模板里）。`Or` / `Not` 和按属性值选择写在规则上的 `@when`。
  设计变量（`@theme`）按属性的字面量形式读，所以有字面量形式的类型（文本、画刷、数值、枚举…）才能用 `var(...)`；没有字面量形式的
  属性读不了，`Classes` 也不行（见[设计变量与主题](#设计变量与亮--暗主题theme)）。
  `Classes` 里写错的类名编译期查得出一部分（ARZ0016、ARZ0017：和规则要的只差一两个字母，或者类名的规则选的都是别的
  类型）；给代码找控件用的标记类名、规则在 XAML 或别的工程里的，查不出；规则里的 `@(...)` 变化时整块规则重建，不是只改那一个值。
- **动态图片字符串绑定是同步实现**：`Source="@path"` 现在可以直接写，但走 `ArazorRuntime.ToImageSource` 的同步解码与进程内长期缓存；
  大图、频繁变化的图片或需要取消/释放的场景，请改用 `Bitmap` 状态和异步加载，不要把它当图片管线。
- **只回收，不重挂**：组件从树上移除即被释放（作用域、effect、槽位一起），不支持把同一个实例重新插回。
  （[热重载](#热重载)里的“接管”是另一回事：视图重建的那一刻，把还没释放的实例原样放进新视图。）
- **事件处理器不单独退订**：控件树是整体丢弃的，处理器随控件一起被回收；只有脱离控件树长期存活的订阅才需要手工管理。
- **调度队列整个进程只有一个**：不带组件的普通作用域，effect 在写入它的线程上、写入返回之前运行；别的线程同时写信号时，那边的 flush 也会把队列里
  这样的 effect 拿去跑。一个 effect 正在别的线程上运行时又被写，两次写入合并成一次运行（值不丢，只是少跑一次）；一个线程还在 `Rx.Batch` 里时，
  别的线程的 flush 可能在这个批次中间跑到它的 effect。组件的 effect 只在 UI 线程上运行，`Rx.Batch` 也写在 UI 线程上时，批次中间不会被插入。
- **IDE 增量性**：生成器的解析阶段是逐文件缓存的，但语义绑定只要编译产物变化就会对全部 `.arazor` 重跑（绑定结果本身有缓存）。
  语言服务里量过（见[IDE 支持](#ide-支持)）：10 个组件的工程每次改动重新绑定约 20 ms，再加上向 C# 编译器要诊断约 40 ms
  （只算打开的文件）；100 个组件重新绑定约 100 ms。生成器的合成链路基准（`ARAZOR_BENCH=1 dotnet test ... GeneratorScaleTests`）
  可以量 100 / 500 / 1000 个组件的解析、绑定和生成耗时；它还不是增量绑定。
- **`@code` 里的 `#if`**：被 Arazor 特性标记的成员在预处理阶段不做条件编译判断。
- **热重载只到 `dotnet watch` 下的 Debug 构建**：NativeAOT 没有；视图换新的那一部分里焦点、滚动位置会重置；手写的 C# 里
  再 `new` 出来的还是当初编译时的版本，要重启才全换过来（见[热重载](#热重载)）。
- **IDE 里的 C# 有诊断、跳转定义、查找引用、重命名、悬停和签名帮助，补全只到名字**：表达式和 `@code` 里能补全的是名字——`.` 之后的成员、
  写类型的地方的类型、周围能写的变量和成员；`@code` 里的名字上只有 CS0246 / CS0103 的添加 @using，`override` 之后也还没有可覆盖方法的列表
  （见[IDE 支持](#ide-支持)）。
- **平台**：GitHub Actions 在 macOS arm64、Windows x64、Linux x64 三个 runner 上各开一次真窗口（`--check-window`，Linux 用虚拟显示器），
  NativeAOT 包在 macOS 和 Windows 上构建并验证。人工在真桌面上验证过的只有 macOS arm64（JIT + NativeAOT）和一次 Windows x64 的
  NativeAOT 包；Linux 的真实桌面（X11 / Wayland）、输入法、多显示器和高 DPI 没有人工验证过，runner 上也没有输入法可用。

## 路线图

1. 泛型组件里从 `@template` / `@slot` 的模板推类型实参（泛型组件、`@inherits` / `@implements` 有了，见[泛型组件](#泛型组件)、[基类和接口](#基类和接口)）。
2. `TextBlock` 内联内容里的 `@if` / `@foreach`、`InlineUIContainer` 子控件和更多 inline 属性覆盖。
3. 把 `Parse` 类字面量的校验前移到编译期（`RenderTransform` 已经这样做）；`Effect` / `Transitions` 的字符串形式。
4. IDE：VS Code 里已有语法着色、诊断（标记这一层的，和文件里的 C#）、悬停、跳转定义（包括跳进引用的程序集）、查找所有引用、
   重命名和补全（标记这一层的、`@using`，和文件里的 C#）、代码操作和格式化（见[IDE 支持](#ide-支持)），扩展在扩展市场里；[热重载](#热重载)有了
   （`dotnet watch`，扩展里有一条命令）。Visual Studio 2022/2026 的扩展也接了同一个语言服务（着色、诊断、悬停、补全、
   跳转定义、查找引用、重命名），另外有热重载、设置、重启语言服务命令、资源管理器里改 `.arazor` 文件名时同步，以及属性值
   列表（见 [`ide/vs/README.md`](ide/vs/README.md)）。`@code` 和表达式里的悬停、签名帮助、大纲、跨工程的引用与定义有了，
   文件写到一半也读；`Arazor.LanguageClient` 让别的编辑器接得上。接下来是 Rider，以及 Visual Studio 里还没单独验证的 C# 补全说明、
   文档高亮、语言配置和断点；再往后是 `@code` 里更多的代码操作，反编译文档里的跳转。
5. 增量绑定（把语义绑定拆成逐文件可缓存的步骤），大项目性能基准。
6. `--check-window` 已在 GitHub Actions 的三个系统上跑通（Windows 和 Linux 是第一次）。剩下的是用系统级的输入自动化（真实鼠标、
   键盘、输入法）补上它不覆盖的那一段，Linux 的 NativeAOT 包，以及 Skia 直绘后端的可行性评估。

