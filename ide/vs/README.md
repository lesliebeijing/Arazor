# Arazor for Visual Studio

`.arazor` 在 Visual Studio 2022（17.x）和 Visual Studio 2026（18.x）里的支持。语言服务就是 VS Code 扩展用的那一
个：Visual Studio 的 LSP 客户端启动随扩展打包的 `server/Arazor.LanguageServer.dll`，会话、绑定、诊断、跳转、引用、
重命名都在服务端；扩展这一头负责把它接到编辑器上，再加上热重载、设置、重启语言服务和解决方案资源管理器里的改名。

扩展用 Visual Studio 2022（17.0）的 SDK 编译，清单的目标版本是 `[17.0,18.0)`，架构是 `amd64` 和 `arm64`：
VS 2022 直接支持；VS 2026 按它的 API 版本兼容模型加载 17.x 的扩展，不看区间的上界。构建和实际验证是在一台
Windows 的 Visual Studio Community 2026 18.13 上做的（见[还没有的](#还没有的)）。

能做什么、设置、限制（语言服务本身的）见文档站的[「IDE 支持」](https://lesliebeijing.github.io/Arazor/reference/ide#ide-支持)。

## 已经验证过的

用 Visual Studio Community 2026 18.13.12503.80 和一个 Hello 模版工程的副本（不是原件）实际验证过：

- 打开 `.arazor` 后的语法着色：标记、指令属性、属性值、注释，以及 `@code` 里的 C#（`[State]`、`public`、`int`、
  `string`、字符串、注释等）和表达式里的 C#。
- 诊断：文件里的 C# 错误（CS0103）波浪线落在名字上，错误列表里是 `.arazor` 的文件和行号；ARZ 诊断走同一条路。
- 悬停：标签名显示类型和 XML 文档。
- 补全：还没闭合的 `<` 之后列出工程里的组件和 Avalonia 控件，带说明（选中时取说明）。接受带值的属性
  （例如 `<StackPanel ` 的 `Orientation`）后，光标在引号之间，属性值列表（`Horizontal` / `Vertical`）自己弹出。
- 主题变量：`@theme` 块里的 `@theme` / `@dark` 关键字、变量名、冒号和值都有颜色；在 `var(Accent)` 上按 F12 会跳到
  同一个文件 `@theme` 里 `Accent` 的亮色声明（在 VS 2026 上实际验证过）。
- 跳转定义（F12）：`@code` 里的成员、表达式里的名字跳到本文件；Avalonia 的 `TextBlock` 在一个只读的反编译
  文档里打开，标题是 `TextBlock [Avalonia.Controls].cs`，光标在声明上。
- 从 C# 跳回 Arazor 源：在 `App.cs` 的 `AppStyles` 上按 F12、Ctrl+点击，或按住 Ctrl 悬停（出现下划线），
  打开 `AppStyles.arazor` 的第一行，不会落到 `AppStyles.*.g.cs` 的生成文档（那里可能只显示“该项目不再存在，
  重新运行生成器”）；普通的 C# 名字（例如 Avalonia 的 `FluentTheme`）仍由 Roslyn 打开它自己的文档。
- 查找所有引用（Shift+F12）。
- 重命名（F2）：`@code` 里的成员连同表达式、`@onclick` 里的用法一起改；组件标签改名时连同 `.arazor` 文件一起改，
  引用它的文件也跟着改。
- 项目重载：工程外新建 `.arazor` 文件后，服务端收到文件变化并重新加载工程（`ILanguageClient.FilesToWatch`）。
- 以 `<` 开头的 `.arazor`（演示工程里大部分文件都这样）和以 `@using` 开头的一样接上了语言客户端：用
  `<StackPanel>` 开头的文件验证过着色、诊断和跳转定义。
- `工具 → Arazor: Run with Hot Reload`：工程用 `dotnet watch run` 在 Visual Studio 自己的终端标签里跑起来，
  Hello 的窗口打开；再按一次命令会把那个终端叫到前面，不会开第二个。
- `工具 → Arazor: Restart Language Server`：语言服务的进程结束、重新启动，日志里是新的进程号和一次新的初始化。
- 设置：`工具 → 选项 → Arazor → General` 能打开（VS 2026 的统一设置页里显示为 Arazor 下的一页，旧的选项对话框
  由链接打开）。改了 `log` 并确定后，设置写进 `%LOCALAPPDATA%\Arazor\settings.json`，语言服务自动重启，启动参数
  带上 `--log`，`language-server.log` 开始有内容。
- 在解决方案资源管理器里把 `Counter.arazor` 改名为 `Tally.arazor`：`MainView.arazor` 的 `<Counter />` 变成
  `<Tally />`，`MainWindow.cs` 里的 `Counter` 也改成 `Tally`，两个文件都存盘。
- `dotnet` 的查找顺序：设置里的 `dotnetPath`、`ARAZOR_DOTNET`、PATH、常见安装位置；构建和运行时都在日志里看到了
  选中的那个。

没有单独验证的：在 Visual Studio 2022（17.x）上实际安装和运行（代码对着 17.0 的 SDK 编译，界面和命令用到的
API 都是 17.0 有的）；ARM64 的 Windows；C# 补全的选中说明、文档高亮、语言配置的括号匹配/自动闭合/注释切换、
在 `.arazor` 里打断点调试；主题变量名的悬停和 `var(` 后的补全弹窗（服务端测试 ThemeLanguageTests 覆盖）。
VS Code 扩展的检查里有这些，服务端也是同一个；接在 Visual Studio 的客户端上还需要实际点一遍。

## 要什么

- Windows。Visual Studio 扩展只能在 Windows 上开发、安装。
- Visual Studio 2022（17.0 或更新）或 Visual Studio 2026（18.x）。清单给 Visual Studio 的 Community、Pro、
  Enterprise 都声明了 `amd64` 和 `arm64`。Visual Studio 2022 以后只有 64 位版本，没有 32 位（x86）的 Visual
  Studio；AMD 和 Intel 的 x64 CPU 都算 `amd64`。扩展是 AnyCPU，语言服务是 .NET 10 的跨架构发布。
- .NET SDK 10（仓库的 `global.json` 固定了 10.0.100，允许 roll-forward）。构建需要 NuGet 恢复
  `Microsoft.VisualStudio.SDK`（17.0.32112.339，最低支持的 Visual Studio）、`Microsoft.VSSDK.BuildTools`
  （18.13.1091，负责打包 VSIX），以及语言服务的包。
- 构建还要一个装了 Visual Studio 2026 的机器：扩展把 VS 自带的 C# TextMate 语法抄一份放进包里（见下）。它由
  `scripts/build.ps1` 用 `vswhere` 找到；不在常见位置时可以用环境变量 `ARAZOR_VS_CSHARP_GRAMMAR` 指向那个
  `csharp.tmLanguage` 文件。
- 运行扩展需要 .NET 10 或更新的运行时。扩展先用 `工具 → 选项 → Arazor → General` 里的 `dotnetPath`，没填时
  用 `ARAZOR_DOTNET`，再找 PATH 和常见安装位置，取第一个带 .NET 10 运行时的；都没有就用 PATH 上的 `dotnet`，
  由服务端说缺了什么。
- 不要求安装 Visual Studio 的「使用 Visual Studio 的扩展开发」工作负载：VSIX 由 NuGet 里的
  `Microsoft.VSSDK.BuildTools` 构建。

## 这个目录里有什么

| | |
|---|---|
| `Arazor.VisualStudio.csproj` | 扩展工程：net472，MEF 组件和 VSIX。语言服务由构建脚本发布进 `server/`（不入库）。 |
| `source.extension.vsixmanifest` | VSIX 清单：名称、安装目标（2022/2026、amd64/arm64、Community/Pro/Enterprise）、MEF 资产、两个 pkgdef 资产。 |
| `vs-publish.json` | Marketplace 的发布清单（`VsixPublisher.exe` 的 `-publishManifest`）：publisher `lesliebeijing`、`internalName` `lesliefangarazor`、overview 指向旁边的 `MARKETPLACE.md`。 |
| `MARKETPLACE.md` | Marketplace 页面上的 overview，给用户看的那一份；这个 README 是开发说明。 |
| `ArazorLanguageClient.cs` | `ILanguageClient`：按设置启动语言服务，日志开关，记住当前的连接，提供重启。 |
| `ArazorMiddleLayer.cs` | 编辑器不原样接受的两件事：反编译文档变成临时文件；补全项里的 `arazor.suggestValue` 命令和片段改成 Visual Studio 能用的纯文本与光标位置。 |
| `ArazorNavigation.cs` | 从 C# 的 F12、Ctrl+点击 / Ctrl+悬停跳回声明它的 `.arazor`：问语言服务（`arazor/definitionInCSharp`），是 `.arazor` 就打开它，不是就交给 Roslyn，和原来一样。 |
| `ArazorDotnet.cs` | 找 `dotnet`（设置、环境变量、PATH、常见位置，检查 .NET 10 运行时）。 |
| `ArazorCompletion.cs` | 接受带值属性后，在引号中间打开属性值列表（`IAsyncCompletionBroker`）。 |
| `ArazorSettings.cs` | `%LOCALAPPDATA%\Arazor\settings.json` 的读写；dotnet path、诊断、日志。 |
| `ArazorOptionsPage.cs` | `工具 → 选项 → Arazor → General` 的选项页。 |
| `ArazorPackage.cs` | `AsyncPackage`：启动时加载，注册命令和选项页，监听解决方案资源管理器里的文件改名。 |
| `ArazorCommands.vsct` | 命令表：`工具` 菜单里的 `Arazor: Run with Hot Reload` 和 `Arazor: Restart Language Server`。 |
| `ArazorHotReload.cs` | 选要运行的工程（活动文件的工程、资源管理器里选中的、启动工程、唯一的候选）。 |
| `ArazorTerminal.cs` | 在 Visual Studio 终端里运行 `dotnet watch run`（VS 2026 的终端通过反射调用）；没有时开一个控制台窗口。 |
| `ArazorRenameSync.cs` | 资源管理器里的 `.arazor` 改名：问服务端要修改，再应用到打开的文件和磁盘。 |
| `ArazorWorkspaceEdit.cs` | 把服务端返回的 `WorkspaceEdit` 应用到编辑器的文本缓冲区和磁盘。 |
| `ArazorUi.cs` | 消息框的小工具。 |
| `ArazorContentTypes.cs` | 内容类型 `arazor` 和 `.arazor` 扩展名映射；基类型是语言客户端的 `code-languageserver-preview`。 |
| `ArazorContentTypeFixer.cs` | 兜底：仍被 Visual Studio 当成 XML 打开的 `.arazor`，视图建好后改回 `arazor` 内容类型。见下。 |
| `ArazorLog.cs` | `%LOCALAPPDATA%\Arazor\logs` 里的扩展日志。 |
| `Arazor.pkgdef` | 把 `.arazor` 交给 Visual Studio 自带的 Source Code (Text) Editor（避开 XML 内容识别），并注册 TextMate 语法库、语言配置。 |
| `Grammars/arazor.tmLanguage.json` | TextMate 语法。从 `ide/vscode/syntaxes` 来，改成 include 包里的 C# 语法，并声明了 `fileTypes`。 |
| `Grammars/csharp.tmLanguage` | 从本机 Visual Studio 2026 抄来的 C# TextMate 语法（scope 改成 `source.cs.arazor`，去掉 `fileTypes`），由构建脚本生成，不入库。 |
| `arazor-language-configuration.json` | 括号、自动闭合、缩进规则，同 VS Code 扩展的 `language-configuration.json`。 |
| `scripts/build.ps1` | 发布语言服务 → 从本机 Visual Studio 抄 C# 语法 → 构建 VSIX → 复制到 `dist/` → 检查包。 |
| `scripts/check-vsix.ps1` | 把包解开检查清单（17.0、amd64/arm64）、资产、pkgdef、菜单和选项页注册、语法（包括 include 的 C# 规则都在包里）、语言配置，并运行包里的语言服务 `--version`。 |

## 构建和检查

```powershell
powershell -ExecutionPolicy Bypass -File ide\vs\scripts\build.ps1
# 只发布、构建、复制到 dist，不检查包：
powershell -ExecutionPolicy Bypass -File ide\vs\scripts\build.ps1 -NoPack
# 单独检查一个包：
powershell -ExecutionPolicy Bypass -File ide\vs\scripts\check-vsix.ps1 -Vsix dist\arazor-vs-0.5.4.vsix
```

产物是 `dist\arazor-vs-<扩展版本>.vsix`（现在的版本是 0.5.4）。`check-vsix.ps1` 检查的是打出来的包本身，
不是仓库或 `bin/` 里的文件。

## 发布

扩展在 [Visual Studio Marketplace](https://marketplace.visualstudio.com/items?itemName=lesliebeijing.lesliefangarazor)，市场里
的标识是 `lesliebeijing.lesliefangarazor`（`vs-publish.json` 的 `internalName` 是 `lesliefangarazor`；VSIX 清单的
Identity Id 仍是原来那个，装过的扩展靠它更新）。`vs-publish.json` 和旁边的 `MARKETPLACE.md` 是 `VsixPublisher.exe`
发布时用的 manifest 和 overview。

GitHub Actions 的 `native-aot.yml` 每次运行都在 `windows-2025`（带 Visual Studio 2026）上跑 `build.ps1`（`vs-extension` job），
把 `dist\arazor-vs-<版本>.vsix` 作为 artifact 上传；推送版本 tag 时 `publish-vs` job 发布它：用 GitHub 的 OIDC 令牌换一个
15 分钟有效的市场凭据（和 vsce 同一套交换），再以 `-personalAccessToken` 交给 `VsixPublisher.exe`（不要 PAT）。GitHub Release
也挂着这个 `.vsix`。VsixPublisher 用 `Microsoft.VSSDK.BuildTools` 18.11.1098 里的那一份：VS 2026 里自带的 18.13 每次上传
都会得到 `VS30063`，18.12.1606 认证时会得到 `VsixPub0031`（它的 VsixPublisher.exe.config 少了 Microsoft.Identity.Client
的绑定重定向），而 18.11.1098 自己的 `-oidc` 交换没带市场要求的 api-version（VsixPub0047），所以凭据由 job 自己换。
扩展的版本是 `Arazor.VisualStudio.csproj` 的 `Version`，和 VSIX 清单里的 `Version` 一起改；它和仓库 tag 的版本无关。
市场已经有同版本时，VsixPublisher 会覆盖它，所以重跑同一个 tag 没有问题。

受信任发布认的是 publisher `lesliebeijing` 的 Trusted Publishing policy（Repository owner `lesliebeijing`、Repository
`Arazor`、Workflow `native-aot.yml`，和 VS Code 扩展共用）。清单里的 `Description` 要在 280 个字符以内（VsixPublisher 的
VsixPub0024）。

## 安装和验证

关掉 Visual Studio，然后安装：

```powershell
# 双击也可以，或在 扩展 → 管理扩展 → 从 VSIX 安装。
# VS 2026：
& 'C:\Program Files\Microsoft Visual Studio\18\Community\Common7\IDE\VSIXInstaller.exe' dist\arazor-vs-0.5.4.vsix
# VS 2022 的路径形如：
& 'C:\Program Files\Microsoft Visual Studio\2022\Community\Common7\IDE\VSIXInstaller.exe' dist\arazor-vs-0.5.4.vsix
# 要装进实验实例（不碰平时用的 Visual Studio；先运行 devenv /rootSuffix ArazorExp 让它建好）：
& 'C:\Program Files\Microsoft Visual Studio\18\Community\Common7\IDE\VSIXInstaller.exe' /quiet /rootSuffix:ArazorExp dist\arazor-vs-0.5.4.vsix
```

已经装过旧版时，关掉 Visual Studio 后直接装新的；VSIXInstaller 会升级。如果“管理扩展”里还是旧版，先在
那里卸载旧版，再装新版。

装好以后打开一个带 `.arazor` 的工程（或者直接打开一个 `.arazor` 文件）。用模板生成的 Hello 工程验证时，打开
`MainView.arazor` 看语法着色；把行 18 的 `@Greeting` 改成 `@MissingName` 看诊断（错误列表里是 CS0103）；把光标
放在 `TextBlock` 上按 F12、Ctrl+K Ctrl+I，或在 `<` 后面按 Ctrl+J（或 Ctrl+Space）试补全。

> **用项目和解决方案方式打开，不要用“打开文件夹”。** 在文件夹视图下，Visual Studio 不会把保存后的 `.arazor`
> 当成需要重新生成的输入：点运行仍会启动旧程序。请用 **文件 → 打开 → 项目/解决方案** 选择 `.csproj`（或 `.sln`），
> 此时 F5 会重新编译；想在窗口不关闭的情况下更新界面，用 `工具 → Arazor: Run with Hot Reload`。

其它几样在实际操作里是这样：

- 热重载、重启语言服务在 `工具` 菜单里：`Arazor: Run with Hot Reload`、`Arazor: Restart Language Server`。
- 设置：`工具 → 选项 → Arazor → General`。VS 2026 把它放在“所有设置 → Arazor”下面，显示“这些设置尚未迁移”，
  点 `General` 链接会打开旧的选项对话框。`dotnetPath` 留空就自动找；`diagnostics` 默认开；`log` 默认关。点确定后
  设置写入 `%LOCALAPPDATA%\Arazor\settings.json`，语言服务自动重启。
- 热重载：选中的是活动 `.arazor` 所在的工程，其次是解决方案资源管理器里选中的工程、启动工程、唯一的可运行
  候选。先找能运行的（`Exe` / `WinExe`）且有 `.arazor` 的工程。VS 2026 里它在 Visual Studio 的终端标签
  （`Arazor Hot Reload: <工程名>`）里运行；VS 2022 或终端服务不可用时开一个控制台窗口。再按一次会把已经开着的
  那个叫到前面。
- 在解决方案资源管理器里改 `.arazor` 文件名会同步标签和其它引用，但需要语言服务已经在运行（之前打开过
  `.arazor` 文件）。没有运行时会提示“语言服务没有运行，引用没有更新”。
- 接受一个带值列表的属性后，属性值列表自己弹出；值还没有列表的属性（例如 `Content`）插入后只有一对引号。

日志在 `%LOCALAPPDATA%\Arazor\logs`：

| 文件 | 内容 |
|---|---|
| `extension.log` | 总是写：包加载，启动 / 结束语言服务，设置改变，热重载和改名同步的结果。 |
| `language-server.log` | 只有打开了 `log` 才有：语言服务自己的日志（项目加载用了多久、C# 诊断那一轮用了多久）。 |
| `lsp.log` | 只有设置了环境变量 `ARAZOR_LSP_LOG=1` 才有：定义、补全、重命名等请求的响应（最多记下前 6000 个字符）。 |

## 实现上的几件事

**语言服务。** 打包的语言服务是 Release 发布的 `Arazor.LanguageServer.dll` 连同依赖，启动参数是
`dotnet server\Arazor.LanguageServer.dll --stdio --dotnet <dotnet>`，只有设置里打开了 `log` 才再加
`--log <日志>`。扩展本身只引用 Visual Studio 提供的程序集，不把它们打进 VSIX
（`IncludeCopyLocalReferencesInVSIXContainer=false`，检查脚本也会看这一点）。

**初始化和设置。** 诊断开关由 `InitializationOptions` 传进服务端（默认打开）；`dotnetPath` 决定启动服务端的
`dotnet`；`log` 决定有没有 `--log`。改了设置后 `ArazorLanguageClient.RestartIfRunningAsync` 通过
`ILanguageClient` 的 `StopAsync` / `StartAsync` 事件让 Visual Studio 停掉再启动服务端。设置存在
`%LOCALAPPDATA%\Arazor\settings.json`，选项页在 `SaveSettingsToStorage` 里写入并触发重启。Visual Studio 的
LSP 客户端不实现 `client/registerCapability`，所以文件监视走 `FilesToWatch` 的旧接口，模式和服务端要监视的一样。

**命令和选项页。** `ArazorCommands.vsct` 的按钮放在 `工具` 菜单里，`ArazorPackage` 在 `InitializeAsync` 里用
`OleMenuCommandService` 注册处理函数；`[ProvideMenuResource("Menus.ctmenu", 1)]` 和
`[ProvideOptionPage(typeof(ArazorOptionsPage), "Arazor", "General", …)]` 让生成的 pkgdef 里出现菜单和选项页的注册。
包在无解决方案和有解决方案时都后台加载。

**热重载。** 工程的选择和 VS Code 扩展一样按“能运行、有标记”排序。`Microsoft.VisualStudio.Terminal.dll` 没有 NuGet
包，所以 `ArazorTerminal` 按名字反射找 `SVsTerminalService` / `ITerminalService` / `TerminalWindowOptions`，在
VS 2026 的终端里用 `cmd.exe /K` 跑 `dotnet watch run --project "<csproj>"`；VS 2022 和更早的 VS 没有这个经典
服务，于是打开一个控制台窗口运行同一条命令。终端和窗口按工程路径记住，再按一次命令时先把它叫到前面。

**属性值列表。** 服务端给带值列表的属性补全项带 `arazor.suggestValue` 命令，文字是一个片段，光标落在引号中间。
Visual Studio 没有这个命令；而且片段模式下它的补全 broker 不会开始新的补全。中间层因此把这类项的文字改成
`Name=""` 的纯文本，把命令的参数写成光标该在的位置以及服务端要执行的命令名；`ArazorPackage` 的中间层在
`workspace/executeCommand` 里截住这个命令，把光标移到引号中间，再调用 `IAsyncCompletionBroker.TriggerCompletion`
和 `OpenOrUpdate`，等接受属性的那次补全会话真正结束之后才开新的列表。服务端另外注册一个 `ExecuteCommandHandler`
声明它接受这个命令，Visual Studio 才会把补全项的 `workspace/executeCommand` 发出来。这个列表是服务端对那个
位置给出的属性值，和 VS Code 里的是同一批。

**解决方案资源管理器里的改名。** Visual Studio 的 LSP 客户端不支持 `workspace/willRenameFiles`。`ArazorPackage` 用
`DTE.Events2.ProjectItemsEvents.ItemRenamed` 收到 `.arazor` 的改名，通过中间层的连接调用服务端已有的
`workspace/willRenameFiles`；服务端的 `WillRenameFilesHandler` 被显式注册为串行请求（`RequestProcessType.Serial`），
因为改名发生在文件已经改完之后，文件监视的重新加载请求可能已经排上了队，并行请求会被 OmniSharp 以
`Content Modified` 丢掉，而串行请求拿到的还是改名前的那一份快照。返回的 `WorkspaceEdit` 由
`ArazorWorkspaceEdit` 应用：打开的文件走编辑器文本缓冲区（原本没改的存盘，原本有未保存修改的留给你），没打开的
文件直接改磁盘。服务端没有运行时只提示，不能同步。

**被当成 XML 的 `.arazor`。** Visual Studio 对没有语言服务认领的扩展名会看内容：文件以 `<` 开头就交给 XML
编辑器，内容类型变成 `XML`，语言客户端、TextMate 语法和语言配置都不会生效。`Arazor.pkgdef` 把 `arazor` 这个
扩展名明确映射到 Visual Studio 自带的 **Source Code (Text) Editor** 编辑器工厂（`Editors\{8B382828-…}\Extensions`），
内容类型仍由 `ArazorContentTypes.cs` 里的 MEF 文件扩展名映射给出，是 `arazor`。`ArazorContentTypeFixer` 是兜底：
如果某个 `.arazor` 仍以 `XML` 内容类型打开，它会在视图建好后把缓冲区改成 `arazor`，日志里记一行；这时着色、
诊断和文档高亮能接上，但 F12、悬停这类由编辑器按视图语言服务分发的命令可能仍走 XML 那一套。

**引用程序集里的定义。** 服务端返回的是 `arazor-metadata://…` 地址，Visual Studio 只能打开磁盘上的文件。
中间层向服务端的自定义请求 `arazor/metadata` 取文本，写到
`%TEMP%\Arazor\metadata\<地址的散列>\<名字>.cs`（只读；名字保持 `TextBlock [Avalonia.Controls].cs` 的形状），
再把这个定义的地址换成文件地址。临时目录可以删，下次跳转时会重建。

**从 C# 跳回 `.arazor`。** `.cs` 文件里的 F12 和 Ctrl+点击由 Roslyn 回答，Arazor 的语言客户端只挂在 `arazor`
内容类型上，所以一个由 `.arazor` 生成的类型（`Styles.Add(new AppStyles())` 里的 `AppStyles`）会被带到源生成
文档。扩展在 C# 视图上先问服务端：自定义请求 `arazor/definitionInCSharp` 带着编辑器里的文本和位置，服务端用
和 `.arazor` 里一样的映射回答；位置在 `.arazor` 文件里就打开它，否则把 F12 交给下一个命令目标、把导航符号
交给 Roslyn 原来的 Provider（`ArazorGoToDefinitionCommandFilterProvider`、`ArazorNavigableSymbolSourceProvider`）。
这个请求不把 C# 文件当成打开的文档留在会话里，也不为它发诊断。

**语法文件为什么和 VS Code 的不完全一样。** 先是两处适配：Visual Studio 自带的 C# 语法（`source.cs`）比
VS Code 的旧，没有 `class-or-struct-members`、`raw-string-literal`、`raw-interpolated-string` 这三条规则，
所以 `@code` 里 include 的是 `class-members`，去掉了两条原始字符串 include；另外加了
`"fileTypes": [ "arazor" ]`，VS 的 TextMate 服务靠它认扩展名。

更关键的是 include 的来源。Visual Studio 按 TextMate 仓库（`Grammars` 文件夹）分别加载语法，一个仓库里的
语法不能 include 另一个仓库里的某条规则；Arazor 的仓库里只有自己的语法，所以 include 编辑器自带的
`source.cs#…` 会落空，`@code` 里就什么也没有颜色。构建脚本因此从本机 Visual Studio 2026 的
`CommonExtensions\Microsoft\TextMate\Starterkit\Extensions\csharp\Syntaxes\csharp.tmLanguage` 抄一份 C# 语法到
`Grammars/csharp.tmLanguage`，把它的 scope 改成 `source.cs.arazor`，去掉 `fileTypes`（它只用于被 include），
`arazor.tmLanguage.json` 的 include 也就改成 `source.cs.arazor#…`。两份在同一个仓库里，规则就能找到了。

**VS 2022 和 2026。** 扩展编译引用的是 `Microsoft.VisualStudio.SDK` 17.0；打包用的是
`Microsoft.VSSDK.BuildTools` 18.13。VS 2026 的 `ILanguageClient` 在 17.x 里也有，接口签名一致；清单只写
`[17.0,18.0)` 和两个架构，VS 2026 按 API 版本兼容模型加载它，实际在 18.13 上验证过。`Microsoft.VisualStudio.Terminal.dll`
是 VS 2026 才有的终端服务，因此在 VS 2022 上热重载会在外面的控制台窗口里跑，其它功能用的是 VS 2022 就有的 API。

## 还没有的

- 在 Visual Studio 2022 上实际安装和运行，以及在 Windows ARM64 上运行。
- C# 补全的选中说明（`completionItem/resolve`）、文档高亮、语言配置的括号匹配/自动闭合/注释切换、在 `.arazor`
  里打断点调试，还没有在 Visual Studio 的客户端上逐项点过（服务端和 VS Code 扩展里是同一份）。
- 在解决方案资源管理器里改 `.arazor` 文件名时，语言服务没有运行（之前没打开过 `.arazor`）就无法同步；这时扩展
  会提示，但不会替你启动服务。
- 在 VS 2022 上热重载使用外部控制台窗口，而不是 Visual Studio 自己的终端。
- VS 2026 把经典选项页列在统一设置里，显示“这些设置尚未迁移”，需要再点一次链接打开旧对话框。
- 图标。

## 开发时换包

Visual Studio 对扩展的 MEF 和 pkgdef 有缓存（`%LOCALAPPDATA%\Microsoft\VisualStudio\17.0_<实例>` 或
`18.0_<实例>` 下的 `ComponentModelCache`、`Extensions\ExtensionMetadata*.mpack`）。用命令行卸掉再装同一个版本号
有时会让 Visual Studio 还记着旧路径，表现为 `.arazor` 打开后扩展不起作用。换包后重启 Visual Studio；还不行就关掉
它，删掉这些缓存再启动（Visual Studio 会重建）。平时用户从扩展管理器安装/更新不会碰到这个。
