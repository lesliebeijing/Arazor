# 接入自己的项目

**新开一个工程**：`dotnet new install Arazor.Templates`，然后 `dotnet new arazor -n Hello`（见[快速开始](/guide/getting-started)）。生成的工程引用与模板包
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
没有这一行就没有[热重载](/reference/hot-reload#热重载)。Arazor 是经别的包间接带进来的也一样，比如一个用 Arazor 写的控件库。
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
[SnippetVault 测试工程](https://github.com/lesliebeijing/Arazor/tree/main/samples/SnippetVault/tests/SnippetVault.Tests)：它构造真实窗口，覆盖编辑、弹窗、快捷键、持久化、
导入导出和 2000 行虚拟化。[FlowDeck 测试工程](https://github.com/lesliebeijing/Arazor/tree/main/samples/FlowDeck/tests/FlowDeck.Tests) 另外覆盖指针拖拽、
右键菜单、多看板、撤销/重做和异步保存。[LogLens 测试工程](https://github.com/lesliebeijing/Arazor/tree/main/samples/LogLens/tests/LogLens.Tests) 覆盖真实临时文件的
后台 tail、批量 UI 追加、暂停/恢复、截断/重现、多标签、筛选、取消和 10,000/100,000 行性能探针，另有不开窗口的 store 测试。
[Branch 测试工程](https://github.com/lesliebeijing/Arazor/tree/main/samples/Branch/tests/Branch.Tests) 覆盖递归组件、keyed 复用、子树卸载、100 层深链和 1000 节点性能探针。
[Lumen 测试工程](https://github.com/lesliebeijing/Arazor/tree/main/samples/Lumen/tests/Lumen.Tests) 用临时生成的 PNG 覆盖异步缩略图服务、虚拟化行租约、自绘滚轮/拖动缩放、多窗口清理、幻灯片和 300 图探针。
[Inkstone 测试工程](https://github.com/lesliebeijing/Arazor/tree/main/samples/Inkstone/tests/Inkstone.Tests) 覆盖 Markdown 解析、实时预览、内联/图片归属、文件读写、dirty 确认和 60KB 文档性能探针。应用会写本地文件时，把数据路径做成可注入的或环境变量，让每个测试用独立的临时目录；如果测试共享
进程级环境变量，要关闭并行。
[GitClient 测试工程](https://github.com/lesliebeijing/Arazor/tree/main/samples/GitClient/tests/GitClient.Tests) 用临时真实 Git 仓库和 headless 窗口覆盖状态读取、
暂存、提交、分支切换、差异面板和提交详情。
[Zipster 测试工程](https://github.com/lesliebeijing/Arazor/tree/main/samples/Zipster/tests/Zipster.Tests) 覆盖 ZIP/TAR/TAR.GZ 往返、7Z/RAR fixture、
Zip Slip 防护、CRC 校验、删除条目，以及 headless 的列表、预览、解压和对话框流程。

在这个 headless 测试驱动里，`DispatcherTimer` 不会随 `RunJobs` + `ForceRenderTimerTick` 自动 Tick。要测试去抖/节流之类的
定时逻辑，用 `Task.Delay` + `Dispatcher.UIThread.Post` 或自己推进测试时钟；Branch 的自动保存和 Lumen 的幻灯片就是这样测试的。这是测试驱动
的限制，不是 Arazor 或应用代码的 bug。

---
