# Forge — RECORD

## M0 — 2026-12-17

**状态：完成，决定 GO → M1。** 所有 Gate 都有结果；没有需要先修改 Arazor 生成器/语言服务器才能继续的阻塞。少量非 Gate 的稳定性、性能和平台项留给 M1/M5（见最后）。

### 环境

| 项 | 值 |
|---|---|
| Repository HEAD | `809db62`（Forge 文件均为未提交的新增文件） |
| OS / arch | macOS 26.6.2 / arm64 |
| .NET SDK | 10.0.405；运行时 10.0.16 |
| Avalonia / Arazor | 12.2.1 / 当前仓库 0.7.0 源码 |
| Arazor.LanguageServer | `--version` → `0.7.0-preview`；Debug `bin` = 32 MB，116 个文件 |
| AvaloniaEdit | `Avalonia.AvaloniaEdit` 12.0.0；`AvaloniaEdit.TextMate` 12.0.0；TextMateSharp/Grammars 2.0.3（传递依赖） |
| 调试器 | [Samsung/netcoredbg](https://github.com/Samsung/netcoredbg) release `3.2.0-1092`；二进制自报 `3.2.0-1 (9744e1f, Release)`；MIT |
| netcoredbg 包 | `netcoredbg-osx-arm64.zip`，3,389,504 bytes，SHA-256 `f4fa33b3ff874910cc184b4bb3b9c56d0abdf5c6521cee0b144d7c6e4a6e59ea`（与 GitHub API 的 digest 一致） |

netcoredbg 从官方 release 下载到 `/tmp/forge-m0-tools/netcoredbg`，未加入仓库；测试通过环境变量 `FORGE_NETCOREDBG` 指向它。不设置该变量时，两个 netcoredbg 测试用 `Assert.Skip` 跳过。**未使用 vsdbg。**

### 自动化结果

```
dotnet test samples/Forge/tests/Forge.Tests/Forge.Tests.csproj \
  -p:NuGetAudit=false  (FORGE_NETCOREDBG=.../netcoredbg)
通过 12/12；总耗时约 5.4 s；0 构建警告
```

探针工程和测试位于：

- `samples/Forge/Probes/Forge.Probes.csproj` — Arazor + AvaloniaEdit 最小窗口、App.axaml 主题、`ProbeView.arazor`
- `samples/Forge/Probes/Fixtures/Forge.DebugFixture/` — `.arazor` + C# 调试目标
- `samples/Forge/tests/Forge.Tests/` — Editor / TextMate / LSP / DAP / decoration / perf 探针

关键输出（可重现，不是静态数字）：

- LSP initialize：**384 ms**；首个 diagnostics：**42 ms**；诊断 `ARZ0001`。
- LSP 带项目：hover / definition / references / documentHighlight / prepareRename / rename 六个往返合计 **434 ms**。
- LSP copied output  relocate 到含空格和中文的临时目录后：initialize 成功（116 个文件）。 
- `.arazor` 断点（ProbeComponent.arazor:6）hit；栈顶 `Forge.DebugFixture.ProbeComponent.Compute()`；`Locals` 有 `a=2`, `b=3`, `sum=0`；`evaluate("a + b")` = `5`；Step Over 到 line 7，`sum=5`；之后命中的 C# 断点（Program.cs:5）；exit code 0。
- 实际 Avalonia 窗口（`Forge.Probes`）的 `ProbeView.OnMount` line 27 被断点命中；之后 `disconnect { terminateDebuggee: true }` 结束目标，目标 PID 消失。
- NativeAOT：`Forge.Probes` 29,875,216 bytes（约 28.5 MiB），0 警告，启动后打印 `ForgeProbeTextMate: OK source.arazor`。
- 性能基线（不设 gate）：仓库文件枚举 604 个（排除 bin/obj/.git）= **63 ms**；5.28 MB、60,000 行文本 set + layout tick = **95 ms**（未装 TextMate 的 headless baseline）。

### Gate 结论

| Gate | 结果 | 证据摘要 |
|---|---|---|
| **G1** AvaloniaEdit + NativeAOT | **通过** | Arazor `.arazor` 中的 `TextEditor` 可编辑/选择/Undo/Redo；headless 测试通过；最终 NativeAOT publish 0 警告并可启动 |
| **G2** Arazor LSP 子进程 | **通过** | `dotnet Arazor.LanguageServer.dll --stdio` initialize 返回 capabilities；didOpen/didChange 发布诊断并清除；completion、hover、definition、references、highlight、rename 都返回了有效结果 |
| **G3** dotnet build | **通过** | `dotnet build ... -getProperty:TargetPath` 返回存在的 DLL；Debug 构建成功并可运行（AvaloniaApp debug 目标也已构建） |
| **G4** netcoredbg DAP | **通过** | 3.2.0-1092 在 .NET 10/macOS arm64 上完成 initialize/launch/setBreakpoints/configurationDone/stopped/stack/变量/evaluate/step/continue/exit |
| **G5** `.arazor` 源行断点 | **通过** | `ProbeComponent.arazor:6` / `ProbeView.arazor:27` 都 verified 并命中，stackTrace 的 source.path 与 line 正确 |
| **G6** 生命周期 | **通过（部分）** | LSP shutdown/exit 与 DAP 正常退出/断开已测；**只杀 netcoredbg 会留下 debuggee，必须 `disconnect`（terminateDebuggee=true）再清理**；构建中途取消/LSP 崩溃重启未测 |

### 被探针改变/确认的实现决定

1. **AvaloniaEdit 主题必须走编译时 XAML，不能从 C# 直接 `new StyleInclude`。**
   最初在 `App.OnFrameworkInitializationCompleted` 里加 `Styles.Add(new StyleInclude(...Fluent/AvaloniaEdit.xaml))`：headless/JIT 能用，但 NativeAOT publish 报 IL2026，运行时抛
   `XamlLoadException: No precompiled XAML found for avares://AvaloniaEdit/Themes/Fluent/AvaloniaEdit.xaml`。
   改成 `App.axaml`（`x:Class`）里 `<StyleInclude Source="avares://AvaloniaEdit/Themes/Fluent/AvaloniaEdit.xaml" />`，并在 `Initialize` 调 `AvaloniaXamlLoader.Load(this)` 后，publish 0 警告且可运行。
   **Forge 的 App 也要用可被 Avalonia XAML 编译的 App.axaml，不能退回 C# StyleInclude。**

2. **自定义断点边栏可用，但点击命中需要给定非空/透明绘制面。**
   `TextArea.LeftMargins.Insert(0, margin)`（自定义 `AbstractMargin`）和 `TextArea.TextView.BackgroundRenderers` 已通过 headless 测试；pointer 能拿到正确行号 3；编辑器继续可编辑。
   初始 margin 的 Render 只画断点圆圈、没有填充，点它收不到 pointer；在 Render 里 `FillRectangle(Brushes.Transparent, new Rect(Bounds.Size))` 后命中。当前行高亮可用 `TextView.BackgroundRenderers`/`HighlightedLine`。最终实现应采用这些扩展点，不要改文本控件内部结构。

3. **`.arazor` TextMate 语法可加载。**
   `RegistryOptions.LoadFromLocalFile("arazor", <package.json>, true)` 在构建出的临时 package 中加载仓库 `arazor.tmLanguage.json` 后，`GetGrammar("source.arazor")` 和内置 `source.cs` 都存在；`InstallTextMate` 后 `SetGrammar("source.arazor")` 成功。AOT 中也验证了：`ForgeProbeTextMate: OK source.arazor`。
   **不要为了高亮把 `.arazor` 语法改写为另一种格式或复制 C# grammar。**

4. **Arazor LSP 不依赖 `workspaceFolders`/`rootUri` 来推导项目。**
   参照 VS Code 扩展，initialize 发 `rootUri: null`、`workspaceFolders` 是可选上下文、`initializationOptions: { arazor: { diagnostics: true } }`；服务器从文件的绝对路径推导项目。探针在 `rootUri:null` 且打开 `samples/Inkstone` 内文件时正常工作。
   Initialize 的 capabilities 实际键：`textDocumentSync`, `hoverProvider`, `completionProvider`, `definitionProvider`, `referencesProvider`, `documentHighlightProvider`, `renameProvider`, `executeCommandProvider`, `experimental`, `workspace`。没有 codeAction/formatting/signatureHelp/documentSymbols/semanticTokens。
   服务器在没有项目时对 hover/definition 等诚实返回 null；不要伪造结果。

5. **AvaloniaEdit.TextMate 12.0.0 和 AOT 可以共存**（在已解决 StyleInclude 的前提下）。AOT 二进制从没有主题的 21 MB / 崩坏状态，到带主题和 TextMate 的 29.9 MB 可运行状态；不要仅因为 bundle 大小就决定降级。

6. **netcoredbg 的实际启动/停止契约。**
   - 用 `--interpreter=vscode`，DAP 消息走 stdio（Content-Length framing）。
   - `initialize` 前/附近会先来 `capabilities` event；事件与 response 可能交错，客户端要事件驱动，不能假设严格的一来一回。
   - `setBreakpoints` 在 `configurationDone` 前可能先返回 `verified:false`（`The breakpoint is pending...`），等模块加载后通过 `breakpoint` event 才变 `verified:true`；UI 不能把初始 false 当失败。
   - 实际验证：`initialize` → `launch { program = <built dll>, cwd, args, justMyCode:false }` → `initialized` event → `setBreakpoints` → `configurationDone` → `process` → `stopped` → ...
   - **仅终止 adapter 进程不能保证终止 debuggee**：Python 探针在断点处 `terminate()` netcoredbg 后留下了 `dotnet Forge.Probes.dll` / `Forge.DebugFixture.dll` 孤儿进程。显式 `disconnect { restart:false, terminateDebuggee:true }` 返回成功，发出 `exited`/`terminated`，目标 PID 消失，adapter 退出。
   - Forge 的 Stop 必须优先发 `disconnect`（terminateDebuggee=true），再对 adapter/debuggee 做超时后的进程树清理；不能只 `Kill()` adapter。
   - netcoredbg 可以调试实际 Avalonia 窗口应用的 `OnMount` 断点，栈里能同时看到 `.arazor` 源、Arazor 运行时和 Avalonia 内部帧；没有遇到 macOS 权限/签名阻塞。

7. **Build 与启动路径**
   - `dotnet build <project> -c Debug --nologo -getProperty:TargetPath` 能产出构建并给出 `.../bin/Debug/net10.0/Forge.DebugFixture.dll`；Forge 可以据此给 DAP 的 `program`，不需要硬编码 glob。
   - Debug 构建和直接 `dotnet <dll>` 都成功；stdout 符合预期。

### 性能与稳定性（P1 部分）

- 仓库文件枚举（排除 bin/obj/.git）604 文件 / 63 ms；未做实际 UI 文件树性能。 
- headless AvaloniaEdit 设置 5.28 MB、60,000 行文本，然后一次 render tick：95 ms；状态栏断言不崩溃，文档 60,001 行（末尾换行）。这是**未装 TextMate 语法**的基线，不能当作 TextMate 大文件性能。
- LSP 启动/首个诊断前的延迟已在上面记录。未做 `didChange` 大文件延迟、频繁编辑的 debounce/取消压力测试。
- 未做 10 万行 build 输出在 Output 面板的 UI 性能测试。
- 经过测试后确认无残留 `Forge.Probes` / `Forge.DebugFixture` / `netcoredbg` 进程；所有测试结束后的 `pgrep` 为空。

### 尚未覆盖 / 留待

- **UTF-16 行列转换**：已由 LSP 的 ASCII 诊断/导航位置验证基本往返，但中文、emoji、CRLF、BOM 的边界没有专门测试；M2 前要作为独立单元测试加进来。
- LSP `workspace/didChangeWatchedFiles`、LSP 崩溃重启/旧请求取消：M0 未做端到端；服务器有 handler，M2 实现时验证。
- Build 中途取消、build 进程树清理；M3 做。
- debugger `attach`、异常断点、条件断点、watch 展开：M0 只做了基本 launch/断点/step/变量/evaluate；异常过滤器能力在 initialize capabilities 里有，但未跑通。
- Windows/Linux；不在 v1 验收。
- Forge 正式 UI、持久化、文件树、workspace search 等未开始（M1）。

### 复现命令摘要

```bash
# M0 probe + tests (requires built LanguageServer and Forge.Probes)
dotnet build src/Arazor.LanguageServer/Arazor.LanguageServer.csproj -p:NuGetAudit=false
dotnet build samples/Forge/Probes/Forge.Probes.csproj -p:NuGetAudit=false
FORGE_NETCOREDBG=/tmp/forge-m0-tools/netcoredbg/netcoredbg/netcoredbg \
  dotnet test samples/Forge/tests/Forge.Tests/Forge.Tests.csproj -p:NuGetAudit=false

# NativeAOT
dotnet publish samples/Forge/Probes/Forge.Probes.csproj -c Release -r osx-arm64 \
  --self-contained true -p:PublishAot=true -p:NuGetAudit=false
FORGE_PROBE_TEXTMATE=1 \
FORGE_PROBE_ARAZOR_GRAMMAR=/tmp/forge-arazor-grammar/package.json \
  samples/Forge/Probes/bin/Release/net10.0/osx-arm64/publish/Forge.Probes
```

- `FORGE_PROBE_ARAZOR_GRAMMAR` 指向临时目录的 `package.json`；其中 `contributes.grammars` 指向复制过来的 `arazor.tmLanguage.json` 和 `scopeName: source.arazor`。
- `FORGE_NETCOREDBG` 指向解压后的 `netcoredbg`；未设置时 netcoredbg 测试跳过。
- 未提交、未推送；所有 Forge 文件均为工作区新增文件。后续里程碑没开始。

## M1 — 2026-12-17

**状态：完成。** 产品工程已建立，可从空状态打开工作区、编辑并保存文件。下一阶段为 M2（Arazor LSP）。

### 已落地

- `Forge.csproj` + `App.axaml`（AvaloniaEdit Fluent 主题编译时引入）+ `Program.cs` + `MainWindow.cs`。
- `MainView.arazor`：暗色 shell、工作区欢迎页、文件树、标签条、AvaloniaEdit、状态栏、外部修改 banner、命令面板/快速打开 overlay。
- `Models/EditorTab.cs`：每个标签持有自己的 AvaloniaEdit `TextDocument`；脏标记是 `Signal<bool>`；文本变化经 Document 事件驱动。
- `Services/WorkspaceTree.cs`：排除 `.git`/`bin`/`obj` 的目录扫描、可展开节点、flat rows、AllFiles 供快速打开；保留折叠/展开状态。
- `Services/WorkspaceWatcher.cs`：FileSystemWatcher + 220 ms 防抖。干净文件外部修改自动重载；脏文件标出冲突并保留编辑文本；提供“重新加载”/“覆盖保存”。
- `Services/ForgeStateStore.cs`：source-generated JSON（AOT 友好），保存 last workspace、recent、打开文件、活动文件、展开目录、窗口尺寸；`RestoreStateAsync` 恢复。
- `Services/CommandRegistry.cs`：命令注册/启用条件/执行；M1 命令有打开工作区、刷新文件树、保存、强制保存、从磁盘重新加载、关闭标签、快速打开、命令面板。
- 语法高亮：`Assets/arazor-package.json` 加载仓库 `.arazor` TextMate 语法；`AvaloniaEdit.TextMate` 按标签扩展切换 grammar（`.arazor` = `source.arazor`，`.cs` 等走 TextMateSharp 内建语言）。
- 窗口级快捷键用 `Window.AddHandler(KeyDownEvent, ..., Tunnel)`；只挂在 MainView 上时 headless 测试里 Ctrl+P 不会经过它，挂到 Window 后通过。
- headless 测试：`ForgeM1Tests` 6 个 + `ScreenshotTests` 1 个（仅 `FORGE_SCREENSHOT_PATH` 时写 png）。覆盖文件树展开、编辑/保存、脏标签拒绝关闭、快速打开与命令面板键盘操作、状态恢复、文件监视/冲突、`.arazor` grammar 激活。

### 验证

```
FORGE_NETCOREDBG=... dotnet test samples/Forge/tests/Forge.Tests/Forge.Tests.csproj -p:NuGetAudit=false
通过 19/19（12 个 M0 + 7 个 M1）；0 warnings
dotnet publish samples/Forge/Forge.csproj -c Release -r osx-arm64 --self-contained true -p:PublishAot=true
publish 成功、0 警告；产物 ~29 MB；以 FORGE_STATE_FILE 隔离状态启动 4 秒仍存活
```

截图检查：`FORGE_SCREENSHOT_PATH=/tmp/forge-m1.png` 下的 1360×860 headless画面显示暗色 shell、文件树、展开的 sub、活动标签、`.arazor` 高亮、状态栏。截图不是 M1 必须提交物（最终版仍会更新）。

### M1 的边界/未做

- 不做文件“新建/重命名/删除”UI；三个文件操作留给后续里程碑。语义上工作区树和打开/保存已可用。
- 未做保存前的未保存确认弹窗：当前策略是拒绝关闭脏标签并显示状态，不会静默丢失改动。
- 未做“另存为”命令、workspace-level `forge.json` 解析、搜索（M3）、构建/运行（M3）、调试（M4）。
- M1 的窗口/打开文件/恢复/冲突走真实文件系统（FileSystemWatcher 测试用临时目录），但没有多窗口/多根 workspace。

## M2 — 2026-12-17

**状态：完成。** Forge 现在通过 Arazor 自己的语言服务器使用 LSP；下一阶段是 M3（构建/搜索/Output），尚未开始。

### 已落地

- `Lsp/LanguageServerSession.cs`：Content-Length JSON-RPC、`initialize`/`initialized`、请求/通知、服务器请求应答、`shutdown`/`exit` 与子进程清理；`textDocument/didOpen|didChange|didSave|didClose`、`workspace/didChangeWatchedFiles`；diagnostics / hover / definition / references / documentHighlight / completion / prepareRename / rename 的解析。任何 DOM/JSON 构造都避免反射型序列化；修复了 `JsonArray.Add<T>` 的 NativeAOT 警告（显式使用 `Add(JsonNode)` 重载）。
- `Lsp/LspModels.cs` + `Lsp/LanguageServerLocator.cs`：LSP 数据模型；服务器发现顺序：`FORGE_ARAZOR_LSP` → `<app>/lsp/Arazor.LanguageServer.dll` → 向上找到 `Arazor.slnx` 后的 `src/Arazor.LanguageServer/bin/{Debug,Release}/net10.0`。dotnet 发现 `FORGE_DOTNET_PATH` → `DOTNET_ROOT` → `PATH`。
- `Editor/TextLayers.cs`：当前文档的 LSP diagnostics 波浪下划线（按严重级颜色）与 documentHighlight 背景；`IBackgroundRenderer` 接在 `TextView.BackgroundRenderers`。
- MainView M2 接入：LSP 状态栏，Problems 面板/诊断计数，按 .arazor 文件的 160 ms didChange 防抖与版本号，保存/关闭同步，文件监听通知，LSP 重启与日志命令，悬停信息层，转到定义、查找引用 quick-pick、补全 quick-pick、重命名输入框。
- 命令：`lsp.definition` (F12)、`lsp.references` (⇧F12)、`lsp.hover`、`lsp.completion` (Ctrl+Space)、`lsp.rename` (F2)、`lsp.restart`、`lsp.log`、`view.problems`。悬停还挂在编辑器 pointer move 的 350 ms 防抖上。
- 只向语言服务器同步 `.arazor` 文档（与 VS Code 扩展的 document selector 一致）；`.cs` 只作为 watched file 通知。`didChange` 发送全量文本（M0 探针已验证服务器接受），版本号只在真正发送时递增；`:version` 更旧的 diagnostics 被丢弃。
- 测试：`LanguageServerSessionTests` 1 个（真实服务器/真实 demo 工程的 diagnostics、hover、definition、references、highlight、prepareRename、completion）；`ForgeM2Tests` 3 个（真实 headless Forge/LSP：diagnostics+Problems+悬停+定义+引用+highlight；补全与重命名 UI；杀掉进程后重启与日志）；全量 **23/23**，约 19 s。
- 悬停 UI 的文本层测试、Problems 列表、诊断渲染在 headless 下走真实 LSP（demo/Arazor.Demo）。重命名在 Forge.DebugFixture 的 `sum → total` 上验证：内存中的两处都被改写、文件没有被自动写盘（未保存编辑）。

### 实际验证的关键点

- 首轮 LSP 启动后 `LspStatus` 为 `LSP: 就绪 0.7.0-preview`；初始 `publishDiagnostics` 可能先给出空列表，之后项目加载完才给非空诊断（测试必须等非空，不能把第一次空结果当最终答案）。
- Forge 对当前文件的 diagnostics 按 file path 过滤；Problems 面板的列表和诊断计数来自同一份数据；切换活动标签会换掉下划线层。
- `textDocument/definition` 的实际结果能把 `Card.arazor` 里的 `<Counter` 打开到 `Counter.arazor`；`references` 返回多个文件位置并进入 quick-pick。
- 失败恢复：杀掉 `netcoredbg` 无关；对语言服务器直接 `Process.Kill()` 后，`LspStatus` 变为 `LSP: 已退出`，`RestartLanguageServerAsync` 能启动新会话（`LanguageServer` 对象不同），随后能打开日志命令。
- 以 `FORGE_SCREENSHOT_PATH` 的 M1 截图仍可生成；M2 的 Problems 面板默认收起，按 F1/命令面板的“切换‘问题’面板”显示。

### 还没做/边界

- `WorkspaceEdit` 的回退文件操作（rename file/create/delete）当前只识别 `HasFileOperations=true` 并明确拒绝应用；支持普通文本重命名（包括多文件文本编辑），不应用组件文件重命名。这是 M2 的已知收缩。
- completion 需要手动 Ctrl+Space，尚未在 `.`/`@` 后自动触发；不支持 `additionalTextEdits` 和完整 snippet 语义（只去掉简单 `$1`/`${1:...}` 占位）。
- 未做 M3 的构建/运行、全工作区搜索、Output/Problems 构建错误；未做 M4 调试器。文件新建/重命名/删除 UI 也仍待后续。
- LSP 服务器与 netcoredbg 还没有随应用打包；当前开发运行从仓库构建产物或环境变量定位（M6 再打包）。
- 工作区改变、应用关闭会停止 LSP；UI 通知失败只显示状态，不重试网络请求。

### M2 的最终 AOT 检查

- `dotnet publish samples/Forge/Forge.csproj -c Release -r osx-arm64 --self-contained true -p:PublishAot=true`：0 警告，`Forge` 为 31,152,280 bytes。
- 以 `FORGE_STATE_FILE=/tmp/forge-m2-state.json` 恢复 `demo/Arazor.Demo`，并打开 `Components/Card.arazor` 后运行 8 秒：应用保持运行，出现 `Arazor.LanguageServer.dll --stdio --dotnet ... --log .../arazor-lsp.log` 子进程，日志文件写入成功；结束后无残留语言服务器进程。

## M3 — 2026-12-17

**状态：完成。** 构建/运行、`forge.json` 启动配置、Output 面板和全工作区搜索已落地；下一阶段是 M4 调试器 UI。

### 已落地

- `Models/ForgeSettings.cs` + `Services/ForgeSettingsStore.cs`：source-generated JSON 读取 workspace 根 `forge.json`；支持 `startupProject`、`debug.args`、`debug.env`、`debug.workingDirectory`、`debug.stopAtEntry`；解析失败有可见状态，不崩。
- 启动项目发现：`forge.json` → 工作区唯一 `.csproj` → 命令面板的“选择启动项目…”；选中的项目会随状态文件恢复（`ForgeState.StartupProject`）。顶部栏显示启动项目名。
- `Services/DotnetBuildService.cs`：用 `ProcessStartInfo.ArgumentList` 调 `dotnet build <project> -c Debug --nologo -getProperty:TargetPath -p:NuGetAudit=false`，逐行回调 stdout/stderr，支持取消并终止构建树；从输出中取 TargetPath。`RunAsync` 用 `dotnet <target.dll>` 启动，支持 args/env/cwd、逐行输出、取消/杀进程树。
- Output UI：底部面板可切换“问题 / 输出 / 调试控制台”。Output 有 Build/Run 两个 channel，ListBox 虚拟化显示，每个缓冲最多保留 4000 行；构建/运行启动时会自动打开对应 channel。ProblemsVisible 仍表示底部面板可见。
- 命令：`build.project` (⇧⌘B)、`build.cancel`、`run.project` (⌃F5)、`run.stop`、`workspace.search` (⇧⌘F)、`workspace.selectStartup`、`view.output`；顶部栏有搜索/构建/运行按钮。运行与构建基于 `BuildTargetPath`，构建失败不会启动程序。
- 全工作区搜索：`Services/WorkspaceSearchService.cs` 在 `Task.Run` 中逐行扫描 `_tree.AllFiles`，支持区分大小写、全词、正则（Regex，2 秒超时）；过滤二进制扩展名和空行，最多 500 条；Edit 输入按 200ms 防抖、取消上一搜索。结果进入共享 quick-pick overlay，按文件路径排序，显示 `相对路径:行:列`，Enter 打开并定位；搜索选项中切换会重新搜索。搜索失败（如非法正则）显示状态。
- 状态测试：构建 + 运行真实 Forge.DebugFixture（输出 `result=10 after=11`），TargetPath 为实际存在的 DLL；构建中途取消测试；工作区搜索 UI + 服务选项测试；`forge.json` 相对路径和项目切换测试。
- 全量测试 **28/28** 通过；NativeAOT publish 在 M3 代码后 0 警告。

### M3 已知边界

- 构建固定 Debug、单个 `startupProject`；不构建整个 solution，也不解析 MSBuild 错误成结构化 Problems（错误显示在 Output）。
- `forge.json` 的 `startupProject` 只读取；用户从命令面板改启动项目时写入 Forge 状态文件，不写回 `forge.json`。
- 搜索只做文本文件，跳过二进制扩展名；没有 include/exclude glob，也没有替换操作；最多 500 个结果。
- 运行不使用 DAP；M4 将加 F5 调试器与断点/变量/调用栈界面。

## M4 — 2026-12-17

**状态：完成。** netcoredbg DAP 调试器已接到 Forge UI：`.arazor` 断点、暂停、单步、继续、停止、线程/调用栈/变量/断点/调试控制台及简单求值均可用。

### 已落地

- `Debugging/DebugSession.cs`：DAP 子进程（`netcoredbg --interpreter=vscode`）的 framing、initialize/launch/configurationDone、setBreakpoints、threads/stackTrace/scopes/variables/evaluate、continue/next/stepIn/stepOut/pause、disconnect；事件 Forward（stopped/output/breakpoint/exited/terminated/connection-lost）；取消/退出清理。`Debugging/NetcoredbgLocator.cs` 支持 `FORGE_NETCOREDBG`、应用 `tools/netcoredbg`、PATH。
- `Editor/BreakpointMargin.cs`：左侧断点 gutter；透明填充保证点击命中，点击切换行断点；编辑器行号边栏前面插入。`EditorTab` 的文档行号用 1-based 断点接口；`F9` 切换当前行。
- 断点状态：路径→行号字典，持久化到 Forge 状态文件的 `breakpoints`；切换标签时刷新 gutter；调试时新增/删除会向 DAP 重新 `setBreakpoints`；DAP `breakpoint` 事件更新 `Verified/Message`（配置早期 pending、之后 bound）。
- 调试启动：F5/命令面板触发；先构建当前 `startupProject`，成功后才启动；把当前所有断点随 launch 发给 netcoredbg；调试目标必须是 Debug/JIT 构建。
- 调试 UI（底部“调试控制台”页）：继续/F5、单步跳过/F10、单步进入/F11、单步跳出/Shift+F11、停止/Shift+F5 按钮；线程列表、调用栈列表（选择会刷新变量）、变量列表、断点列表、Debug Console，以及“求值 / 监视”输入框。调试暂停会在编辑器里显示当前执行行高亮；目标退出后清理会话、线程/栈/变量和当前行。
- 关键 bug（已修）：DAP 栈顶 frame id 可以是 **0**，不能把 0 当“没有帧”；用 -1 作为无帧哨兵。之前 `if (_debugFrameId > 0)` 导致 scopes/variables 从不请求。
- 测试：`ForgeM4Tests` 3 个（真实 headless Forge + netcoredbg：`.arazor:6` 断点、F9、调用栈、局部变量、`a + b`=5、Step Over 后 line 7 / sum=5、Continue 到退出、进程消失；暂停后 Stop 杀 debuggee/清 session；断点状态持久化）。全量 **31/31** 通过；M4 后 NativeAOT publish 0 警告。

### M4 已知边界

- 只有本机 Debug launch（无 attach、无 NativeAOT 调试、无热重载、无远程）。
- 条件断点、logpoint、异常过滤器 UI、Watch 表达式持久化、变量对象展开尚未做；变量只显示当前选中帧的 scopes 顶层字段，嵌套对象需后续展开。简单求值/watch 输入已可用。
- 断点绑定以行号为主；编辑导致的行位移不自动移动断点（源码位置变化需要用户重新设置）。多线程只显示线程列表，未做线程切换 UI。
- 调试 UI 的“求值 / 监视”输入和 console 暂不持久化；这些不是 M4 的阻塞项。

## M5 — 2026-12-17

**状态：完成。** Forge 能打开自己的工作区，用 Forge 的 headless 窗口编辑 `MainView.arazor` 并拿到真实 Arazor LSP
diagnostics；也通过了快速的连续编辑和最终验证。

### Dogfooding / 稳定性结果

- `ForgeM5Tests.Forge_dogfoods_its_own_MainView_with_the_arazor_language_server`：用真实 Forge 窗口打开
  `samples/Forge`（工作区内有 Forge、Forge.Tests、Probes 多个工程与多个 .csproj），打开自己的
  `MainView.arazor`，临时加一个 `<BrokenForgeDogfoodProbe />` 后得到真实 LSP diagnostics；随后恢复原文本。
- `Rapid_edits_keep_the_view_responsive_and_lsp_diagnostics_current`：对 `Forge.DebugFixture` 的
  `ProbeComponent.arazor` 做 30 次“坏文本→原文”快速整文档替换，Avalonia 调度器保持响应，LSP 仍是就绪、
  `LanguageServer.IsRunning` 为 true；测试断言 30 次编辑 < 15 s。
- 全量测试 **33/33** 通过，约 29 s。M5 没有修改 framework；在最终 M4 状态的 NativeAOT publish 0 警告。
- M0 已有的性能基线继续有效：604 文件枚举 63 ms（不含 bin/obj/.git）；5.28 MB、60,000 行文本 set + layout tick 95 ms
  （当时为未装 TextMate 的基线）。M5 没有重新做 TextMate 大文件、IME、2000 文件 UI 的严格基准；这些仍是后续 hardening 项。

### 已确认的限制 / 后续 hardening

- IME 组合输入未在 macOS 真实键盘做专门 stress；M0 只从 AvaloniaEdit/headless 与 TextMate 角度验证。
- 没有专门的大 workspace（>1000 文件）UI 滚动/刷新基准，也没有 TextMate 全量 tokenization 的 5 MB 基线。
- M6 的正式分发打包（服务器 + netcoredbg 随安装包）未做；当前开发版从仓库构建产物或环境变量找依赖。
- M0–M4 记录里的范围限制仍有效（rename 文件操作、completion 手动触发、无 attach/条件断点/对象展开等）。

## M5 follow-up — C# 悬停与变量跳转（2026-12-19）

**状态：完成。**

用户报告 Forge 中的 `.cs` 文件不能悬停、变量不能跳转。根本原因是 Forge 只向语言服务器同步 `.arazor`
文档；Arazor 语言服务器的 selector 也只接受 `arazor`，`Session.HoverAsync` / `DefinitionAsync` 会从
`.arazor` 的标记快照里找工作区文件，而 `.cs` 在项目里只有 C# 语法树。修复分两层：

- **Forge**：开放 `.arazor` 和 `.cs` 的文档同步（didOpen / didChange / didSave / didClose、重连后 resync，
  变更仍在 160 ms 防抖后下发）。悬停/转到定义对 `.cs` 生效；文档高亮、补全、引用、
  rename 仍只对 `.arazor` 发请求，避免向不支持的文档发无意义请求。
- **语言服务器**：`DocumentSelector` 同时接受 `arazor`、`csharp`（hover、definition、文档同步）；
  `Session` 对 `.cs` 用项目的 C# compilation 回答问题。`SnapshotBuilder` 现在把编辑器打开的 C# 文本也放进
  编译（原本只把打开文本喂给 .arazor），因此未保存的 `.cs` 编辑也能被 hover / definition 看到。
  新增 `CSharpDocuments`：token 在 semantic model 里取符号，hover 用已有 `CSharpCompletion.Describe`，
  definition 复用已有的 `Definition.At` 映射（包括工程内变量、类型、元数据符号，以及 `.arazor` 源位置）。
- 回归测试：`DefinitionTests` 新增 2 个（`.cs` 的 local hover + definition、编辑器未保存的 C# 文本也会生效）；
  `ForgeCSharpLspTests` 真实 Forge headless 窗口 + 真实 LSP + Forge.DebugFixture：打开 `Program.cs`，
  hover 变量得到 `int result`，从 `result + 1` 转到 `var result` 的声明，再做未保存 `.cs` 编辑后验证新
  变量仍能 hover/definition。
- 全量验证：`tests/Arazor.Tests` **562/562**，`Forge.Tests` **34/34**（带 netcoredbg）。


## M5 follow-up — 悬停定位与 Cmd+单击跳转（2026-12-19）

**状态：完成。**

- 悬停弹层之前是编辑器区域右上角的固定 overlay（`HorizontalAlignment=Right, VerticalAlignment=Top`），与鼠标/变量无关。现在改为 Canvas 按锚点定位：鼠标悬停用指针位置，命令/键盘触发的悬停用 caret 的视觉矩形；先测量弹层尺寸，优先放在变量上方，顶部放不下时放到下方，并夹在编辑器边界内；弹层不拦截指针。悬停位置状态 `HoverLeft/HoverTop` 不再固定。
- 增加 **⌘+单击**（Windows/Linux 为 Ctrl+单击）转到定义：TextArea tunnel 的 PointerPressed 用 `Meta/Ctrl` + 左键，按指针所在 TextView 位置发 `textDocument/definition`；与 F12 走同一 `GoToDefinitionAtAsync`。按住 ⌘ 悬停时编辑器显示手形光标，悬停文本追加“⌘+单击 转到定义”提示。
- 回归测试扩展 `ForgeCSharpLspTests`：真实鼠标 Cmd+hover 出现提示，断言弹层位于编辑器左侧（不再固定在右上方）且 Canvas.Left 与状态一致；Cmd+单击 `Program.cs` 的 `result` 用法后选区落到 `var result` 声明；未保存 C# 编辑后的 delta 仍可 hover/definition。
- 验证：Forge.Tests **34/34**；`Arazor.slnx` 构建 0 警告；NativeAOT publish 0 警告。

### 跳到定义后的光标与滚动（2026-12-19 后续）

- `RevealLocationAsync` 在 `Editor.Select` 后显式 `CaretOffset = start`，把插入光标放到定义起点；再
  `ScrollTo` + `Caret.BringCaretToView()`。打开另一个文件/刚换 Document 的情况下，视觉行要等一次布局，
  因此在 `DispatcherPriority.Background` 再定位一次；点击后迟到的指针事件也不会把光标打回原处。
- 回归测试：`ForgeCSharpLspTests` 断言 F12 后 `CaretOffset == 定义起点`；新增
  `Revealing_a_location_moves_the_caret_and_scrolls_a_far_line_into_view`，从短文件跳到 400 行的 `Long.cs`
  第 350 行，断言光标、选区起点、`ScrollOffset.Y > 0` 且目标行在视口内。
- Forge.Tests 现为 **35/35**，构建与 NativeAOT 0 警告。
