# Arazor for Visual Studio

`.arazor` 在 Visual Studio 2026（18.x）里的支持。语言服务就是 VS Code 扩展用的那一个：Visual Studio 的 LSP
客户端启动随扩展打包的 `server/Arazor.LanguageServer.dll`，会话、绑定、诊断、跳转、引用、重命名都在服务端，
扩展这一头负责把它接到编辑器上。**初版**：语言服务这一层已经能用，VS Code 扩展里的热重载命令、设置界面和
“重启语言服务”命令还没有接过来，见[还没有的](#还没有的)。

能做什么、设置、限制（语言服务本身的）见仓库 README 的[「IDE 支持」](../../README.md#ide-支持)。

## 已经验证过的

在一台 Windows 上，用 Visual Studio Community 2026 18.13.12503.80 和一个 Hello 模版工程的副本（不是原件）
实际验证过：

- 打开 `.arazor` 后的语法着色：标记、指令属性、属性值、注释，以及 `@code` 里的 C#（`[State]`、`public`、`int`、
  `string`、字符串、注释等）和表达式里的 C#。
- 诊断：文件里的 C# 错误（CS0103）波浪线落在名字上，错误列表里是 `.arazor` 的文件和行号；ARZ 诊断走同一条路。
- 悬停：标签名显示类型和 XML 文档。
- 补全：还没闭合的 `<` 之后列出工程里的组件和 Avalonia 控件，带说明（选中时取说明）。
- 跳转定义（F12）：`@code` 里的成员、表达式里的名字跳到本文件；Avalonia 的 `TextBlock` 在一个只读的反编译
  文档里打开，标题是 `TextBlock [Avalonia.Controls].cs`，光标在声明上。
- 查找所有引用（Shift+F12）。
- 重命名（F2）：`@code` 里的成员连同表达式、`@onclick` 里的用法一起改；组件标签改名时连同 `.arazor` 文件一起改，
  引用它的文件也跟着改。
- 项目重载：工程外新建 `.arazor` 文件后，服务端收到文件变化并重新加载工程（`ILanguageClient.FilesToWatch`）。
- 以 `<` 开头的 `.arazor`（演示工程里大部分文件都这样）和以 `@using` 开头的一样接上了语言客户端：用
  `<StackPanel>` 开头的文件验证过着色、诊断和跳转定义。

没有单独验证的：C# 补全及选中时的说明（`completionItem/resolve`）、文档高亮、语言配置的括号匹配/自动闭合/
注释切换、在 `.arazor` 里打断点调试。VS Code 扩展的检查里有这些，服务端也是同一个；接在 Visual Studio 的
客户端上还需要实际点一遍。热重载和重启语言服务两个命令、设置界面还没做。

## 要什么

- Windows。Visual Studio 扩展只能在 Windows 上开发、安装。
- Visual Studio 2026 18.x，amd64。只支持 18.x：VS 18 的 `ILanguageClient` 和 17 的接口不一样，包的目标版本
  写的是 `[18.0,19.0)`。
- .NET SDK 10（仓库的 `global.json` 固定了 10.0.100，允许 roll-forward）。构建需要 NuGet 恢复
  `Microsoft.VisualStudio.SDK`、`Microsoft.VSSDK.BuildTools`，以及语言服务的包。
- 构建还要一个装了 Visual Studio 2026 的机器：扩展把 VS 自带的 C# TextMate 语法抄一份放进包里（见下）。它由
  `scripts/build.ps1` 用 `vswhere` 找到；不在常见位置时可以用环境变量 `ARAZOR_VS_CSHARP_GRAMMAR` 指向那个
  `csharp.tmLanguage` 文件。
- 运行扩展需要 .NET 10 或更新的运行时。扩展先找 PATH 上的 `dotnet`，再找默认安装位置，取第一个带 .NET 10
  运行时的；也可以用环境变量 `ARAZOR_DOTNET` 指定一个。
- 不要求安装 Visual Studio 的「使用 Visual Studio 的扩展开发」工作负载：VSIX 由 NuGet 里的
  `Microsoft.VSSDK.BuildTools` 构建。

## 这个目录里有什么

| | |
|---|---|
| `Arazor.VisualStudio.csproj` | 扩展工程：net472，MEF 组件和 VSIX。语言服务由构建脚本发布进 `server/`（不入库）。 |
| `source.extension.vsixmanifest` | VSIX 清单：名称、安装目标、MEF 资产、两个 pkgdef 资产。 |
| `ArazorLanguageClient.cs` | `ILanguageClient`：找到 `dotnet`，启动语言服务，转发自定义消息。 |
| `ArazorMiddleLayer.cs` | 两件 Visual Studio 客户端不原样接受的事：反编译文档变成临时文件，去掉 `arazor.suggestValue` 命令。 |
| `ArazorContentTypes.cs` | 内容类型 `arazor` 和 `.arazor` 扩展名映射；基类型是语言客户端的 `code-languageserver-preview`。 |
| `ArazorContentTypeFixer.cs` | 兜底：仍被 Visual Studio 当成 XML 打开的 `.arazor`，视图建好后改回 `arazor` 内容类型。见下。 |
| `ArazorPackage.cs` | `AsyncPackage`：让扩展在启动时被加载，也是以后命令和选项页要住的地方。 |
| `ArazorLog.cs` | `%LOCALAPPDATA%\Arazor\logs` 里的扩展日志。 |
| `Arazor.pkgdef` | 把 `.arazor` 交给 Visual Studio 自带的 Source Code (Text) Editor（避开 XML 内容识别），并注册 TextMate 语法库、语言配置。 |
| `Grammars/arazor.tmLanguage.json` | TextMate 语法。从 `ide/vscode/syntaxes` 来，改成 include 包里的 C# 语法，并声明了 `fileTypes`。 |
| `Grammars/csharp.tmLanguage` | 从本机 Visual Studio 2026 抄来的 C# TextMate 语法（scope 改成 `source.cs.arazor`，去掉 `fileTypes`），由构建脚本生成，不入库。 |
| `arazor-language-configuration.json` | 括号、自动闭合、缩进规则，同 VS Code 扩展的 `language-configuration.json`。 |
| `scripts/build.ps1` | 发布语言服务 → 从本机 Visual Studio 抄 C# 语法 → 构建 VSIX → 复制到 `dist/` → 检查包。 |
| `scripts/check-vsix.ps1` | 把包解开检查清单、资产、pkgdef、语法（包括 include 的 C# 规则都在包里）、语言配置，并运行包里的语言服务 `--version`。 |

## 构建和检查

```powershell
powershell -ExecutionPolicy Bypass -File ide\vs\scripts\build.ps1
# 只发布、构建、复制到 dist，不检查包：
powershell -ExecutionPolicy Bypass -File ide\vs\scripts\build.ps1 -NoPack
# 单独检查一个包：
powershell -ExecutionPolicy Bypass -File ide\vs\scripts\check-vsix.ps1 -Vsix dist\arazor-vs-0.1.1.vsix
```

产物是 `dist\arazor-vs-<扩展版本>.vsix`（现在的版本是 0.1.1）。`check-vsix.ps1` 检查的是打出来的包本身，
不是仓库或 `bin/` 里的文件。

## 安装和验证

关掉 Visual Studio，然后：

```powershell
# 双击也可以，或在 扩展 → 管理扩展 → 从 VSIX 安装。
# 要装进实验实例（不碰平时用的 Visual Studio；先运行 devenv /rootSuffix ArazorExp 让它建好）：
& 'C:\Program Files\Microsoft Visual Studio\18\Community\Common7\IDE\VSIXInstaller.exe' /quiet /rootSuffix:ArazorExp dist\arazor-vs-0.1.1.vsix
```

装好以后打开一个带 `.arazor` 的工程（或者直接打开一个 `.arazor` 文件）。用模板生成的 Hello 工程验证时，打开
`MainView.arazor` 看语法着色；把行 18 的 `@Greeting` 改成 `@MissingName` 看诊断（错误列表里是 CS0103）；把光标
放在 `TextBlock` 上按 F12、Ctrl+K Ctrl+I，或在 `<` 后面按 Ctrl+Space 试补全。

日志在 `%LOCALAPPDATA%\Arazor\logs`：

| 文件 | 内容 |
|---|---|
| `language-server.log` | 扩展的启动、退出，语言服务自己的日志（项目加载用了多久、C# 诊断那一轮用了多久）。 |
| `extension.log` | 包加载；被 Visual Studio 当成 XML 的 `.arazor` 改回 `arazor` 的记录。 |
| `lsp.log` | 只有设置了环境变量 `ARAZOR_LSP_LOG=1` 才有：定义、补全、重命名等请求的响应（最多记下前 6000 个字符）。 |

## 实现上的几件事

**语言服务。** 打包的语言服务是 Release 发布的 `Arazor.LanguageServer.dll` 连同依赖，启动参数是
`dotnet server\Arazor.LanguageServer.dll --stdio --dotnet <dotnet> --log <日志>`。扩展本身只引用 Visual Studio
提供的程序集，不把它们打进 VSIX（`IncludeCopyLocalReferencesInVSIXContainer=false`，检查脚本也会看这一点）。

**初始化和文件监视。** 诊断开关（`arazor.diagnostics`）通过 `InitializationOptions` 传进服务端，默认打开。
Visual Studio 的 LSP 客户端不实现 `client/registerCapability`，所以文件监视走 `FilesToWatch` 的旧接口，
模式和服务端要监视的一样。在 Hello 副本里新建 `.arazor` 后服务端确实重新加载了工程。

**被当成 XML 的 `.arazor`。** Visual Studio 对没有语言服务认领的扩展名会看内容：文件以 `<` 开头就交给 XML
编辑器，内容类型变成 `XML`，语言客户端、TextMate 语法和语言配置都不会生效（`demo` 里大部分 `.arazor` 都以
标记开头）。`Arazor.pkgdef` 把 `arazor` 这个扩展名明确映射到 Visual Studio 自带的 **Source Code (Text) Editor**
编辑器工厂（`Editors\{8B382828-…}\Extensions`），内容类型仍由 `ArazorContentTypes.cs` 里的 MEF 文件扩展名映射
给出，是 `arazor`。这样文件从一开始就走语言客户端，不经过 XML 的内容识别；已用 `<StackPanel>` 开头的文件验证
过着色、诊断和 F12（跳进反编译文档）。

`ArazorContentTypeFixer` 是兜底：如果某个 `.arazor` 仍以 `XML` 内容类型打开（例如编辑器映射被别的设置盖过），
它会在视图建好后把缓冲区改成 `arazor`，日志里记一行。这时着色、诊断和文档高亮能接上，但 F12、悬停这类由
编辑器按视图语言服务分发的命令可能仍走 XML 那一套；正常安装不会走到这里。

**引用程序集里的定义。** 服务端返回的是 `arazor-metadata://…` 地址，Visual Studio 只能打开磁盘上的文件。
中间层向服务端的自定义请求 `arazor/metadata` 取文本，写到
`%TEMP%\Arazor\metadata\<地址的散列>\<名字>.cs`（只读；名字保持 `TextBlock [Avalonia.Controls].cs` 的形状），
再把这个定义的地址换成文件地址。临时目录可以删，下次跳转时会重建。

**`arazor.suggestValue`。** 服务端给“接受了带值的属性”之后的补全项带一个重新打开补全列表的命令，VS Code
扩展注册了它；Visual Studio 没有这个命令，中间层把命令去掉。属性值的列表手动触发仍然有，只是接受属性后
不会自己弹出。

**为什么有 `ArazorPackage`。** 扩展要有东西让 Visual Studio 在启动时加载它，并持有生成的 pkgdef（以后也是
命令和选项页的宿主）。包在无解决方案和有解决方案时都后台加载；它的 `InitializeAsync` 现在只写一行
`extension.log`。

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

## 还没有的

- **热重载命令**：VS Code 扩展的 `arazor.hotReload`（`dotnet watch run --project …`）还没有 VS 的版本。
- **设置**：`arazor.dotnetPath`、`arazor.diagnostics`、`arazor.log` 还没有选项页。现在 `dotnet` 自动找，诊断
  默认开，日志固定写到 `%LOCALAPPDATA%\Arazor\logs`；要换 `dotnet` 用环境变量 `ARAZOR_DOTNET`。
- **重启语言服务命令**。
- **在解决方案资源管理器里给 `.arazor` 改名时同步标签**：VS Code 扩展用 `workspace/willRenameFiles`；Visual
  Studio 的 LSP 客户端不支持这个。在编辑器里对组件标签按 F2 改名（连带文件）是可以的，已验证。
- 接受带值的属性后自动弹出属性值列表（见上）。
- 对 C# 补全说明、文档高亮、语言配置、断点调试的实际验证。
- 图标、市场发布、Visual Studio 2022。

## 开发时换包

Visual Studio 对扩展的 MEF 和 pkgdef 有缓存（`%LOCALAPPDATA%\Microsoft\VisualStudio\18.0_<实例>\ComponentModelCache`、
`Extensions\ExtensionMetadata*.mpack`）。用命令行卸掉再装同一个版本号有时会让 Visual Studio 还记着旧路径，
表现为 `.arazor` 打开后扩展不起作用。换包后重启 Visual Studio；还不行就关掉它，删掉这些缓存再启动（Visual
Studio 会重建）。平时用户从扩展管理器安装/更新不会碰到这个。
