# Forge — Arazor 专用 IDE · SPEC

## 0. 状态与定位

- 项目：**Forge**，Arazor 专用 IDE。
- 工作位置：`samples/Forge`（暂定，沿用仓库现有项目组织；未来独立分发时可以迁移，不影响设计）。
- 当前阶段：**M5 完成（2026-12-17）**。M0–M5 的实现与测试见 [RECORD.md](RECORD.md)；正式分发打包仍待后续。
- 技术基线：.NET 10、Avalonia 12.2.1、Arazor 0.7.0（仓库当前源码）、macOS arm64 优先。
- M0 已验证的外部组件：`Avalonia.AvaloniaEdit` 12.0.0、`AvaloniaEdit.TextMate` 12.0.0、仓库自己的 `src/Arazor.LanguageServer`、`netcoredbg` 3.2.0-1092（DAP 调试器）。
- 姊妹文档：[M0-PROBES.md](M0-PROBES.md) 是探针清单；**实际结果、证据和决定见 [RECORD.md](RECORD.md) 的 M0 段**。

### 目标一句话

**Forge 是一个本地、键盘优先、Arazor 专精的桌面 IDE：能用现有的 Arazor LSP 编辑 Arazor，也能启动并调试 Arazor/.NET 应用，并且最终能用 Forge 开发 Forge 和 Arazor 自身。**

### 不是什么

- 不是一个通用 VS Code 替代品，不做扩展市场/插件宿主。
- 不重新实现文本编辑器内核；文本编辑用 AvaloniaEdit。
- 不重新实现语言服务；`.arazor` 的语义来自仓库的 `Arazor.LanguageServer`。
- 不重新实现 .NET 调试器内核；调试通过 DAP 接 `netcoredbg`。
- v1 不是 N 个语言的全能 IDE：重点是 `.arazor`、其内 C# 和周边工程文件。

## 1. 成功标准

v1 完成后，下面这些必须同时成立：

1. 打开 Arazor 仓库（或其他 Arazor 工程）后，文件树、标签页、AvaloniaEdit 编辑器可用；`.arazor` 有语法高亮。
2. `.arazor` 的诊断会出现在编辑器（下划线）和 Problems 面板；保存/修改后重新计算。
3. LSP 的 hover、跳转定义、查找引用、document highlight、completion、rename 都能从 Forge 触发并应用结果；语言服务器失败有可见状态且可重启。
4. 可以从 Forge 构建、运行当前启动项目；构建输出在 Output 面板里，失败不启动调试。
5. F5/F9/F10/F11 可作为调试常用操作：断点、开始、继续、单步、停止；Debug 面板显示调用栈、作用域/变量，Debug Console 有目标程序输出。
6. **在 `.arazor` 的普通事件处理器里下断点，能由 netcoredbg 命中并在 Forge 里显示 `.arazor` 文件、正确行和局部变量。**这是 Forge 的“Arazor 专用”硬验收。
7. 关闭共享窗口/退出时 LSP、构建任务、调试器子进程和临时文件都会清理；没有僵尸进程。
8. 用 Forge 打开本仓库时，能编辑 `.arazor` 并得到与 VS Code 扩展同类的诊断/导航反馈（dogfooding）。
9. 应用构建 0 警告；Forge 自身可 NativeAOT 发布；有自动化测试、headless 截图和文档。
10. 能运行 M1–M5 的最小日常流程，不要求 VS Code 功能完整对等。

### 刻意不做（v1 非目标）

- 不做扩展宿主、插件 API、`.vsix` 兼容、远程/SSH、容器开发、云端同步。
- 不做终端、内置 REPL、完整 Git UI、AI 补全、协作编辑。
- 不做 XAML 可视化设计器、NuGet 包管理器 UI、项目模板创建器、解决方案重构工具。
- 不做多根 workspace、多窗口、独立搜索进程语言服务。
- 不承诺完整 Roslyn 智能提示（Arazor LSP 当前没有 code action、格式化、signature help、document symbols、semantic tokens、inlay hints）；v1 以现有 LSP 能力为准。
- 不把调试器目标扩到原生代码、NativeAOT、GPU、远程进程；v1 主要支持本机 CoreCLR Debug 构建的 launch。
- 不支持 VS Code 式任意语言扩展；非 Arazor 语言只有基础编辑和语法高亮。
- 不把“自己写文本编辑器/调试器”当研究目标；这两项用成熟组件。

## 2. 用户路径

### 2.1 Dogfooding 主路径

1. 打开包含 Arazor 工程的本仓库（或 Forge 自身）。
2. 左侧 File Explorer 找到 `.arazor`，或 `Ctrl/Cmd+P` 快速打开。
3. 编辑、保存；LSP 给 hover、补全、定义、引用、重命名和诊断。
4. 选择启动工程，构建；Problems/Output 显示结果。
5. 在 `.arazor` 的事件处理器或 C# 语句行设断点，F5 开始调试；在调用栈、变量和 Debug Console 中观察目标。
6. 在同一个 Forge 里改 Arazor 源码或应用代码，重启后继续这一循环。

### 2.2 其他日常路径

- **打开并改一篇 `.arazor`**：无项目/单文件也能编辑和保存；没有项目上下文时明确提示 LSP 不可用。
- **工作区外文件**：可以打开，但不保证 Arazor LSP 语义；状态栏提示。
- **构建失败**：停在 Output/Problems 并保留旧调试会话不存在；修复后重新构建。
- **LSP 崩溃/卡死**：不冻结 Forge；可查看日志并重启 LSP。
- **目标程序崩溃或调试器退出**：对话框/状态提示，清理调用栈并可再次启动。
- **关闭有未保存改动的标签页/窗口**：先确认，不静默丢改动。

## 3. 功能范围

### 3.1 工作区与 Shell

- 单窗口、单个 workspace 根目录；最近 workspace 列表；欢迎页可以打开目录。
- 文件树：目录展开/折叠、懒加载；过滤 `.git`、`bin`、`obj` 和常见临时目录；文件图标/颜色只做轻量区分。
- 文件操作：新建文件/文件夹、重命名、删除（确认）；刷新；在系统文件管理器中显示（可选）。
- 外部文件变化：文件监视器（防抖）通知，重载干净的文档；有 dirty 的文档提示冲突，不自动覆盖用户输入。
- 标签页：多文件、打开/关闭、dirty 点、最近使用顺序、保存全部；关闭最后一个标签保留编辑器空态。
- 两个编辑器组（左右分栏）为 v1 可选项，但对标 VS Code 的关键体验；至少能“在右侧打开”。如果 M1 超时，可先单组，不改变数据模型。
- 底部面板：Problems、Output、Debug Console、Debug 相关 panels。面板可切换/调整高度；内容不抢编辑器键盘焦点。
- 状态栏：当前文件、行列、语言、LSP 状态、dirty、构建/调试状态、后台任务。
- 命令面板（`Ctrl/Cmd+Shift+P`）+ 快速打开（`Ctrl/Cmd+P`）；命令带快捷键和可用条件。
- 启动/获得焦点时的键盘焦点恢复；弹窗打开时阻断全局快捷键。
- 软件 UI 中文；代码内容与文件路径原样显示。

### 3.2 编辑器

- **文本控件用 AvaloniaEdit**，不自己写文本编辑器内核。
- **AvaloniaEdit 主题必须经编译时 XAML 的 `App.axaml` 引入**：`<StyleInclude Source="avares://AvaloniaEdit/Themes/Fluent/AvaloniaEdit.xaml" />`。不要在 C# 中 `new StyleInclude`；M0 实测该写法 NativeAOT 报 IL2026 并抛 `XamlLoadException`。
- 打开文件并显示文本、行号、当前行、选区、撤销/重做、复制/粘贴、查找替换；编辑区可滚动、虚拟化大文件。
- 语言高亮：`.arazor` 使用仓库 `ide/vscode/syntaxes/arazor.tmLanguage.json`（TextMate；C# 嵌入规则）；C#、JSON、XML/项目文件使用 TextMate 或 AvaloniaEdit 高亮。M0 已验证通过临时 package.json 加载该语法，且 NativeAOT 能运行。
- 缩进/自动缩进、括号匹配、行注释/取消注释、补全 Enter/Tab 行为；不使用整文件重建式编辑。
- 编辑器导航：`Ctrl+G` 行跳转；编辑器内的 find/replace；文件内搜索高亮；当前位置状态栏。
- 可视设置：字体大小、字体、Tab 宽度、自动换行；深色主题为 v1 主界面（Arazor IDE 的 dark/ember 风格），light 可以后置。
- LSP 装饰：诊断波浪线、code highlight/current occurrence、hover/inlay 弹层、补全列表；不要把 LSP 结果直接合并到源文本。
- 调试装饰：可点击断点行、当前执行行高亮、调用栈导航；断点与文件/行绑定。
- M0 已用 `TextArea.LeftMargins` 的自定义 `AbstractMargin` 与 `TextArea.TextView.BackgroundRenderers`/`HighlightedLine` 验证这些扩展点；自定义 margin 的 `Render` 需要铺一层透明绘制，否则点击不会命中它。

### 3.3 Arazor LSP

- 启动和生命周期：
  - workspace 打开后启动一个 LSP 子进程；
  - 传输：stdin/stdout JSON-RPC，Content-Length framing；
  - 启动参数包含 `--stdio`，可通过 `--dotnet <path>` 指定 dotnet，`--log <file>` 记录；
  - 服务器是 `src/Arazor.LanguageServer` 的独立 .NET 10 进程，不是 Forge 的进程内 DLL；
  - 服务器状态显示在状态栏；崩溃/退出后可重启；关闭 workspace/Forge 时结束子进程。
- 已确认的服务器能力（以仓库当前 `Program.cs` 的 handler 为准）：
  - 增量文档同步、diagnostics 发布会；
  - hover、definition、references、document highlight；
  - prepareRename / rename；
  - completion（Arazor 标记及文件中 C# 的补全；不能承诺完整 Roslyn 能力）；
  - watched files、configuration、execute command。
- M0 的 initialize 能力键为 `textDocumentSync`, `hoverProvider`, `completionProvider`, `definitionProvider`, `referencesProvider`, `documentHighlightProvider`, `renameProvider`, `executeCommandProvider`, `experimental`, `workspace`；探针初始化 384 ms、首个 diagnostics 42 ms、六个导航请求合计 434 ms（单次机器测量，不是 SLA）。
- 服务器根据当前文件的绝对路径推导项目；VS Code 扩展传 `rootUri:null`，M0 的 Forge 探针也这样工作。Forge 需给服务器 `workspaceFolders` 上下文，但 **不要依赖 rootUri 来决定项目**；无项目的单独文件要接受 null 结果。
- 通过 `initializationOptions: { arazor: { diagnostics: true } }` 启用诊断；服务器可执行文件 `IsPackable=false`，Debug bin 为 32 MB/116 文件，复制到带空格/中文路径后仍可 initialize。
- 未支持/不在 v1：code actions、文档格式化、signature help、document symbols、semantic tokens、inlay hints。Forge UI 不显示假按钮。
- `diagnostics` 显示到 Problems；点击定位；支持 Error/Warning/Info 级别。
- 对当前 workspace 的所有 `.arazor` 文件发送 didOpen；对打开的 `.cs` 是否发送以服务器支持为准（M0 验证），不要把 `.cs` LSP 视为完整 C# IDE。
- URI、路径、位置单位：统一 `file://` URI；LSP 用 **UTF-16 code units** 的行/列，AvaloniaEdit 用其文档偏移；转换需单独测试，包含中文/emoji/BOM 文件。
- 如果 LSP 的清理/编译结果和 restore 出的 Arazor 版本不一致，Forge 状态栏提示；v1 服务器随 Forge 一起分发，记录其 Arazor 语言服务器版本。
- LSP 日志默认只在用户开启“查看 LSP 日志”或诊断失败时读取；不把 stderr 混入协议 stdout。

### 3.4 构建与运行

- 工作区项目发现：`.slnx`/`.sln`/`*.csproj`；默认启动工程：
  - `forge.json` 的 `startupProject`；
  - 否则只有一个可执行/应用 `.csproj` 时选它；
  - 否则命令面板选择并记住。
- Build：调用本机 `dotnet build <project> -c Debug --nologo`（先不预先把 restore 独立化；M0 决定是否加 `--no-restore` 选项）；cwd 是 workspace 或项目目录，可配置。
- M0 已确认可以在同一条 `dotnet build` 命令加 `-getProperty:TargetPath` 拿到 Debug DLL 的绝对路径，供 `launch.program` 使用；不需要扫描 glob。
- 输出到 Output；取消构建；构建失败不启动调试；项目有多个目标框架时 v1 用第一个可用目标，需记录。
- Run（不调试）：同样构建后启动 app 子进程并收集 stdout/stderr；F5 走调试 DAP（可自动构建）。停止按钮结束进程树。
- 不提供终端；不解析 MSBuild 多语言日志为结构化问题（构建错误以 Output 原文为准；Arazor 诊断走 LSP）。
- 允许用户配置 `dotnet` 路径（默认 PATH 上的 dotnet）；Forge 最好检测 SDK 并给明确错误。
- 自动保存不做（v1 显式保存），但会话恢复保留 dirty 文本的说明必须明确，不偷偷丢。

### 3.5 调试

- **DAP 适配器用 `netcoredbg`**，不用受许可证限制的 vsdbg。
- M0 已实证 `netcoredbg` 3.2.0-1092 可调试 .NET 10 / macOS arm64；`ProbeComponent.arazor:6` 与真实 Avalonia 窗口 `ProbeView.OnMount` line 27 都能命中，stackTrace 指向 `.arazor` 原行。
- **停止调试必须显式结束 debuggee**：仅终止 adapter 会留下运行中的目标进程。先发 DAP `disconnect { terminateDebuggee: true }`（已验证会发出 exited/terminated 且 adapter 退出），超时后再清理进程树。
- `setBreakpoints` 在配置期可能先回 `verified:false`（pending），之后 `breakpoint` event 变为 true；UI 不能把初始 false 当失败。`initialize` 前后还可能有 `capabilities` event；按事件驱动实现，不假设严格串行响应。
- 一次一个调试会话；v1 先做 launch 当前项目（不先做 attach PID），最终只要求本机 Debug 构建。
- netcoredbg 作为 Forge 的子进程，用 DAP 握手；Forge 实现独立 `DebugClient`/`DebugSession`，不阻塞 UI。
- 断点：
  - F9 切换当前行断点；gutter 点击切换；断点列表面板显示/删除/禁用；
  - 文件未打开也可以有断点（按文件+行保存）；用 DAP `setBreakpoints` 同步；
  - 未绑定断点显示在 Problems/Breakpoints，并说明原因；
  - 断点与 `.arazor`/C# 源文件路径绑定；支持生成代码的源映射（见 M0 probe D2）。
- 调试命令：F5 继续/开始、Shift+F5 停止、F10 next、F11 step in、Shift+F11 step out；继续/暂停。
- 调试 UI：Debug 侧栏/面板含 Threads、Call Stack、Variables、Watch、Breakpoints；Debug Console 接收输出与 evaluate。
- 变量：局部变量/参数（scopes/variables）；简单求值/监视表达式；能看展开的复杂对象的基本字段；不承诺任意 LINQ 或代码执行。
- 目标输出（stdout/stderr）进入 Debug Console；构建输出进入 Output，不混在一起。
- 异常/崩溃：终止事件弹出明确状态；调试子进程退出要清理；目标程序正常退出也要收尾。
- 目标运行类型：CoreCLR **JIT Debug 构建**；NativeAOT 目标不支持；调试 Forge 自己不是 v1 验收（以后可用第二个 Forge 实例调试）。
- 仅调试本机 .NET，不提供热重载；dotnet watch 可另行研究，不阻塞 v1。

### 3.6 搜索、Problems 与 Output

- 当前文件 Find/Replace 用 AvaloniaEdit 自带的搜索能力；必要时封装成 Forge 命令。
- 全工作区文本搜索（M3 交付）：根据最小输入触发、显示按文件分组的结果、支持大小写/整词/正则的其中基础三种、结果点击跳转；不能阻塞 UI。是否用后台线程/取消是强制要求。
- Problems 面板：LSP 诊断（Arazor）；可筛级别、点击定位。构建错误不强制结构化。
- Output 面板：Build、Run、LSP 三个 channel（可切换/清空，LSP 默认仅摘要）。
- 大输出要用环形上限或批量追加，避免每次追加导致 UI 抖动。

### 3.7 状态、设置与持久化

- 启动时恢复：上次 workspace、最近 workspace、打开的标签（可能多个）、活动标签、分栏、滚动/光标（可选）、断点、面板高度、窗口尺寸。
- 状态存于用户应用数据目录的 JSON（如 `forge-state.json`）；不放源代码仓库。
- 文件保存与用户配置：workspace 根 `forge.json` 可选，至少：

```json
{
  "startupProject": "samples/Inkstone/Inkstone.csproj",
  "debug": {
    "args": [],
    "env": {},
    "stopAtEntry": false
  }
}
```

- 环境/启动路径字段可以用值或 null；环境变量继承当前进程再覆盖；配置文件中的路径相对于 workspace。
- 未知字段不丢弃（保留并可提示），解析错误不崩溃。
- 重命名/删除文件同步标签、断点、LSP 文件事件；关闭项目时取消后台任务。

## 4. 交互与快捷键

| 操作 | 快捷键（macOS 用 Cmd，其他用 Ctrl） |
|---|---|
| 快速打开文件 | `Ctrl/Cmd+P` |
| 命令面板 | `Ctrl/Cmd+Shift+P` |
| 保存 / 保存全部 | `Ctrl/Cmd+S` / `Ctrl/Cmd+Alt+S`（待 M1 定） |
| 关闭标签 | `Ctrl/Cmd+W` |
| 行跳转 | `Ctrl+G` |
| 当前文件查找 / 替换 | `Ctrl+F` / `Ctrl+H` |
| 全工作区搜索 | `Ctrl/Cmd+Shift+F` |
| 切换侧栏 | `Ctrl/Cmd+B` |
| 切换底部面板 | `Ctrl/Cmd+J` |
| 关调试开始/继续 | `F5` |
| 停止调试 | `Shift+F5` |
| 切换断点 | `F9` |
| Step Over / Into / Out | `F10` / `F11` / `Shift+F11` |
| 字体放大/缩小/重置 | `Ctrl/Cmd +` / `Ctrl/Cmd -` / `Ctrl/Cmd 0` |

- 编辑器保留 AvaloniaEdit 的文本快捷键。窗口级/命令快捷键只在编辑器没有消费该键时生效；不要抢 `Tab`、输入法候选键和系统快捷键。
- 弹窗/命令面板打开时阻断后台快捷键。
- 任何 LSP/调试请求都异步；UI 线程只处理状态转换和控件更新。**不在 `[Effect]` 里同步启动会读写状态且含 await 前状态读取的方法**（Inkstone/Lumen 的教训）。

## 5. 界面布局（v1）

```text
┌────────────────────────────────────────────────────────────┐
│ Forge / 工作区名      命令栏 / 项目选择 / 构建 / 运行        │
├───┬──────────────┬─────────────────────────────────────────┤
│ a │ Explorer     │ 标签: App.arazor ×  App.cs ×             │
│ c │ 文件树        │ 工具栏/面包屑                           │
│ t │              │ ┌ AvaloniaEdit 编辑组，1~2 列 ─────────┐ │
│ i │              │ │ 行号/折叠/诊断/断点 gutter            │ │
│ v │              │ │ 文本                                   │ │
│ i │              │ └────────────────────────────────────────┘ │
│ t │              │ 底部面板: Problems \| Output \| Debug Console │
│ y │              │              \| Call Stack / Variables      │
├───┴──────────────┴─────────────────────────────────────────┤
│ 状态栏: 文件/行列/语言/LSP 状态/dirty/调试状态/后台任务      │
└────────────────────────────────────────────────────────────┘
```

- 左侧 Activity 栏可只有 Explorer、Search、Run & Debug；不要做空壳的扩展图标。
- 标题/工具栏/面板用暗色 ember 主题；详情在 M1 设计，不影响功能验收。
- 欢迎页（无 workspace）显示“打开工作区…”和最近 workspace；可执行文件路径。
- 错误不只写日志：可见状态、Problems 或命令面板操作。

## 6. 架构

### 6.1 程序边界

```text
Forge（Arazor + Avalonia 应用，可 NativeAOT）
├─ WorkspaceService / FileTree / FileWatcher
├─ EditorHost（AvaloniaEdit 控件 + tab/document state）
├─ LspClient + LspSession
│    └─ child: dotnet Arazor.LanguageServer.dll --stdio ...
├─ BuildService（dotnet build）
└─ DebugClient + DebugSession
     └─ child: netcoredbg（DAP）
```

- Forge 进程内没有 Roslyn、没有调试器实现、没有 Arazor 编译器。它只编排这些外部进程和 AvaloniaEdit。
- `Arazor.LanguageServer` 是已存在的仓库服务器，不能为了 Forge 复制解析器/诊断到客户端里；Forge 只是 LSP 客户端。
- Forge 是 Arazor 仓库工程：直接引用当前 `src/Arazor.Runtime` + `src/Arazor.Generator`（`ProjectReference`），这样狗粮开发能马上吃到本分支的 Arazor 改动。
- Forge 自身 NativeAOT 发布；LSP/netcoredbg 是子进程，可以依赖 .NET 10/Debug 运行环境。Forge 要明确检查并在错误提示里告诉用户缺 SDK/调试器。
- 外部组件版本必须固定在 Forge 文档里；AvaloniaEdit 12.0.0、netcoredbg 版本/下载 SHA、服务器版本。不要用系统 PATH 上的随机版本（除非用户配置）。
- M0 已确认 Forge 的 Avalonia 应用需要 `App.axaml` 才能让 AvaloniaEdit 的 Fluent 主题在 NativeAOT 下编译进去；仅用 C# `Styles.Add` 在 JIT/headless 可用，AOT 不可用。

### 6.2 关键服务

| 服务 | 责任 |
|---|---|
| `WorkspaceService` | 打开/关闭根目录、文件枚举、项目发现、`forge.json` 解析、路径规范化 |
| `FileWatcher` | 防抖文件系统事件、忽略 bin/obj/.git、处理删除/重命名与外部修改 |
| `DocumentStore` | 打开文档、dirty 基线、保存/另存为、未保存列表、外部冲突状态 |
| `LspSession` | LSP 子进程生命周期、消息 framing、initialize、文档同步、请求/通知、诊断映射、重启 |
| `BuildService` | 发现/构建启动项目、取消、捕获输出、返回退出码 |
| `DebugSession` | DAP client、launch/configure、断点、stack/scopes/variables/evaluate、事件、清理 |
| `CommandRegistry` | 命令 id、标题、可用条件、快捷键、命令面板来源 |
| `StateStore` | 用户状态/最近 workspace/标签/面板/断点的 JSON 持久化与容错 |
| `Settings` | `forge.json` 的运行配置与默认值 |

- UI 状态通过 Arazor 的 `[State]`/signal 或服务事件驱动；跨线程结果用 Dispatcher Post 回 UI。
- 所有异步操作带 CancellationToken/版本令牌；关闭 workspace/窗口时取消并等待有限时间，再停止进程树。
- 服务间依赖通过普通 C# 接口/文档事件，不引入反射、DI 容器或可动态加载插件。

### 6.3 LSP 协议细节

- JSON-RPC：`Content-Length` 头、`\r\n\r\n`、UTF-8；读取器独立循环，写请求要有 id；不要用 stdout 做日志。
- 客户端能力只声明 v1 真会处理的：diagnostics（含版本）、hover、definition、references、document highlight、completion、rename、watched files、configuration；不要乱声明 code actions 等以避免服务器发不支持的东西。
- 位置转换独立 `LspPositions` 单元：UTF-16 列 ↔ AvaloniaEdit 文档 offset；中文、emoji、CRLF 都测。
- 处理 `publishDiagnostics` 版本过期、文档未 open、rename 多文件 `WorkspaceEdit`、服务器请求（如 configuration）时的最小响应。
- 防抖 didChange（如 50–100ms）可在 M2 调；但 diagnostics/dirty 最终必须一致，不能吞最后一次修改。
- 服务器启动失败/异常退出：状态栏显示、可看 LSP 日志/最后错误、重启命令；不崩溃 Forge。

### 6.4 DAP 协议细节

- 一个 `DebugClient` 负责 framing 与 DAP 请求/响应/事件；连接读写后台线程；UI 只收归一化的 session 事件。
- DAP 初始化顺序：initialize → launch（项目、program、cwd、args、env、stopOnEntry）→ configure（断点）→ configurationDone → stopped/continued/terminated/exited/output 事件。
- 断点和文件路径同步用 `setBreakpoints`/`setExceptionBreakpoints`（v1 至少异常未处理/全部之一）；调用栈/变量/作用域用 `stackTrace`、`scopes`、`variables`；evaluate 用 `evaluate`。
- 调试器进程被用户杀死/崩溃/目标正常退出时清理状态；停止按钮要能结束目标树；新会话前释放旧会话。
- 不把 netcoredbg 的日志输出到 DAP 协议通道；Forge 可单独保存 debug adapter stderr 到 Output/日志通道。
- 不会把 vsdbg 或其它许可证受限的适配器作为默认/必选。

### 6.5 编辑器边界

- AvaloniaEdit 的 `TextEditor`/`TextDocument` 是 `DocumentStore` 的控件层；不要用整段 TextBox 替代。
- LSP 的文本修改（rename）通过 `TextDocument` 操作，并进入编辑器自己的 undo/redo 栈；外部重载要清楚是否可撤销。
- 大文件不完全解析（AvaloniaEdit 虚拟化；TextMate 的 tokenization 对大文件需要 M0 性能）。
- 点击 Problems/调用栈/引用结果：打开文件并 reveal 指定 range；复用文档实例，不重复打开。

## 7. 目录草案

```text
samples/Forge/
  SPEC.md
  M0-PROBES.md
  README.md                 (M1 起)
  RECORD.md                 (M0 起)
  RETROSPECTIVE.md          (收尾)
  AGENTS.md                 (M1 起)
  Forge.csproj
  App.cs / MainWindow.cs / MainView.arazor
  Shell/                    (文件树、标签页、状态栏、面板)
  Editor/                   (AvaloniaEdit 宿主、tab state、LSP 装饰)
  Lsp/                      (framing、client、session、文档映射)
  Debug/                    (DAP client、session、断点/变量模型)
  Services/                 (workspace、build、watcher、state、settings)
  Models/                   (workspace/document/diagnostic/debug 状态)
  Assets/                   (主题、图标、文本语法)
  tests/Forge.Tests/
```

- M0 只放探针/测试夹具，不要求整个目录树现在就有实现。
- 不修改 `Arazor.LanguageServer` 的协议行为来迁就 Forge；如果探针暴露服务器限制，记录并在 Arazor `src/`/tests 中独立处理。

## 8. 测试与验证

### 8.1 自动化

- 服务/session 单元测试：LSP framing 解析、UTF-16 位置转换、路径 URI、`forge.json` 解析、状态持久化、命令启用条件。
- Fake LSP server：用测试内的小型 stdio JSON-RPC 端点确定性测试 diagnostics、hover、definition、completion、rename、版本过期、崩溃。
- Fake DAP adapter：测试 initialize/launch/configure、断点、stopped、stack/scopes/variables、evaluate、terminated 和清理。
- 真实 Arazor LSP 集成测试（可选/需构建服务器）：打开 `samples/Inkstone` 或一个临时 Arazor 项目，断言 diagnostics/hover/definition/completion 基本可用。
- 真实 netcoredbg 集成测试（macOS arm64，环境允许时）：启动小型 .NET 控制台/Arazor app、断点、继续、获取变量、终止；若 CI 权限不允许，至少应有本地分步脚本和手动记录。
- Headless UI：打开 workspace、文件树、标签、编辑器、Problems、命令面板、保存/关闭确认；屏幕快照（`FORGE_SCREENSHOT_PATH`）。
- 进程生命周期：LSP/debug/build child 在取消、异常、关闭时退出；没有竞态/僵尸。
- 性能探针：1000 文件 workspace 打开；5MB 文件；LSP didChange 延迟；首次诊断/构建/调试启动。数字记录而非仅断言。
- NativeAOT 发布与 smoke test；Forge 自身必须 build 0 警告。

### 8.2 验收

- [x] M0 门禁（见 M0-PROBES）全部有“通过/失败/部分+决定”记录。
- [x] 打开 workspace 和文件树、标签页、AvaloniaEdit、`.arazor` 高亮工作。
- [x] LSP diagnostics/hover/definition/references/completion/rename/document highlight 可从 Forge 使用，位置准确。
- [ ] 外部文件修改、dirty 冲突、保存/另存为、关闭未保存确认正确。
- [x] 构建当前项目，有取消和输出；失败停止在 Output，不启动调试。
- [x] F9/F5/F10/F11/Shift+F11 和 Debug 面板正常；**`.arazor` 断点命中并显示正确源位置/局部变量**。
- [ ] 关闭窗口清理 LSP/调试/构建子进程，重启后恢复状态。
- [x] 命令面板、快速打开、工作区搜索、`forge.json` 启动配置可用。
- [x] 用 Forge 打开 Arazor 本仓库，能编辑 `.arazor` 并得到诊断/导航（dogfooding）。
- [x] 测试、截图、NativeAOT、README/AGENTS/RECORD/RETROSPECTIVE 完成。
- [x] 根 README 和 Arazor skill 的 Forge 入口/发现更新（收尾时）。

## 9. 里程碑

| 阶段 | 内容 | 退出标准 |
|---|---|---|
| **M0 探针** | 按 [M0-PROBES.md](M0-PROBES.md) 验证 AvaloniaEdit、TextMate、LSP、build、netcoredbg、`.arazor` 断点、性能脚点 | 所有 Gate 有结论，`RECORD.md` M0 记录，Go/收缩决策 |
| **M1 Shell/编辑器** | Forge 工程、暗色主题、workspace 文件树、标签、AvaloniaEdit、保存/外部变更/状态持久化、命令框架、命令面板/快速打开 | 能用 Forge 编辑 Arazor 仓库一个文件并保存；headless UI 测试 |
| **M2 LSP** | LSP client/session、diagnostics、hover、definition、references、highlight、completion、rename、watched files、重启/日志 | 在真实 Arazor 工程上诊断/导航/重命名工作；LSP 崩溃恢复 |
| **M3 构建/搜索/面板** | 项目发现、`forge.json`、dotnet build、Output/Problems、运行当前项目、全工作区搜索 | 构建/停止无僵尸；搜索异步可取消 |
| **M4 调试器** | DAP client/session、断点 gutter/list、启动、continue/step、call stack、variables/watch、Debug Console、异常/终止清理 | 在 `.arazor` 断点命中；变量和单步基本可用 |
| **M5 Dogfooding/性能** | 用 Forge 开发 Forge/Arazor；修复真实使用问题；IME/大文件/大 workspace 性能、崩溃和恢复测试 | 日常编辑 Arazor 仓库可行，性能数字记录 |
| **M6 收尾** | 发布/打包（服务器 + netcoredbg 随应用）、README/AGENTS/RECORD/RETROSPECTIVE、根 README/skill、NativeAOT、截图 | 完整验证和可复现的安装/运行说明 |

每个阶段的构建/测试、失败和 Arazor 发现写 `RECORD.md`；每个“失败也可继续”的探针必须明确记录收缩范围。

## 10. 风险与缩 scope 规则

1. **AvaloniaEdit × Arazor/NativeAOT**：M0 通过；主题必须由编译时 XAML 的 App.axaml 引入（C# StyleInclude 在 AOT 下失败）。不退回自研文本内核。
2. **TextMateSharp × NativeAOT**：M0 通过（含仓库 `.arazor` 语法）；仍保留基础高亮作为异常降级，不应再默认降级。
3. **Arazor LSP 启动/打包**：它是 `IsPackable=false` 的服务器 exe；需要随 Forge 复制产物、指定 `--dotnet`，`--stdio` 不能用 stdout 打日志。不能解决则 M2 保持仅编辑器，记录。
4. **`.arazor` 断点映射**：取决于生成代码 `#line` 与 PDB；如果 netcoredbg 不把断点绑回 `.arazor`，先定位为 Arazor 生成器/调试信息问题；M4 调试验收不能绕过这个硬目标。若无法修，明确把“只调试 C# 文件”作为有记录的收缩，不假称完成。
5. **netcoredbg × .NET 10 × macOS arm64**：M0 用官方 3.2.0-1092 已验证通过，未遇到 macOS 权限/签名阻塞；停止时须按上文的 disconnect 流程避免孤儿进程；不采用 vsdbg。
6. **范围膨胀**：LSP client + DAP client + workspace UI 同时做会拖死。严格按 M0→M1→M2→M3→M4 顺序，先把编辑和 LSP 做扎实，再接调试器。
7. **自举**：Forge 用现有编辑器开发；不要等 Forge 完整才允许改 Forge。M5 才要求用 Forge “日常”编辑 Arazor。
8. **版本对齐**：Forge 携带的 LSP 版本、Arazor 生成器版本、项目所引用包版本可能不同；探针/状态栏要把这种情况显示出来，别静默假装。
9. **许可证**：目前决定用 MIT 的 netcoredbg，回避许可证受限的 vsdbg。锁版本/下载来源记录在 README。
10. **平台**：macOS arm64 优先；其它平台不作为 v1 验收，代码避免硬编码路径，但可以留 TODO。

## 11. 初步实现决定（M0 后修订）

- 项目名 **Forge**；定位 Arazor 专用 IDE；UI 中文；深色主题先做。
- 文本表面：**AvaloniaEdit 12.0.0**；语法：`AvaloniaEdit.TextMate` 12.0.0；主题经 App.axaml 编译时引入。M0 的高亮、AOT 均通过。
- LSP：仓库 `src/Arazor.LanguageServer` 子进程 + 自家 LSP client；不复制解析逻辑；按文件路径推导项目，rootUri 不作依赖，发送 `initializationOptions.arazor.diagnostics`。
- Debug：netcoredbg DAP（MIT），不用 vsdbg；只做 Debug/JIT launch；M0 已证实 `.arazor` 断点映射成立，Stop 用 DAP disconnect（terminateDebuggee=true）而不是只杀 adapter。
- 架构：Forge 的 UI 和编排在 Arazor 内；编辑器控件、语言服务器、调试适配器三个外部边界清楚。
- Forge 自身 NativeAOT 在 M0 探针中已通过（含 AvaloniaEdit + TextMate + 仓库 `.arazor` 语法，约 29.9 MB）；LSP/调试器依赖 .NET 10 SDK/运行时的错误要提前在 UI 说明。
- 文件位置：`samples/Forge`；Forge 是仓库当前 Arazor 源码的 dogfooding 工程，不先把实现倒回 package。
- 任何扩展于原假设的实现决定都先写 RECORD，再更新本 SPEC。

## 12. 暂未决定 / 留待 M1 以后

- UTF-16 行列转换的中文/emoji/BOM/CRLF 边界（M2 前补专门单元测试）；M0 只验证了基本 ASCII 诊断/导航位置。
- LSP file-watcher 通知、崩溃重启/请求取消、构建中途取消与大型 build 输出 UI；M2/M3 补端到端。
- 是否给 LSP 服务器增加 code action/格式化等能力（不是 Forge v1 的要求）。
- 是否需要拆分 `Arazor.LanguageServer` 发布包，还是 Forge 自己复制 `bin/...` 产物。
- Forge 是否作为正式工具长期留在 `samples/Forge`，还是以后搬到更中性的目录。
- 是否支持 Windows x64（目前只有 macOS arm64 开发环境；不纳入 v1 验收）。

## 13. M0 结果摘要

- 2026-12-17 完成，Gate G1–G5 通过，G6 的 LSP/DAP 正常结束与 debuggee 终止通过（部分取消场景留待 M3）；决定进入 M1。
- 12/12 探针测试通过；NativeAOT publish 0 警告；`.arazor` 断点命中已验证。
- 详细证据、命令、版本/哈希和未覆盖项：[RECORD.md](RECORD.md)。


## 14. M2 结果摘要

- 2026-12-17 完成；23/23 测试通过；NativeAOT publish 0 警告。
- 真实 Arazor.Demo 上 diagnostics、hover、definition、references、documentHighlight、prepareRename、completion 已走通；Forge 真实悬停/Problems/引用 quick-pick/重命名/重启/日志 UI 均有 headless 测试。
- 已知收缩：rename 的文件操作不应用、completion 手动触发、无 additionalTextEdits；详见 RECORD.md M2 段。


## 15. M3 结果摘要

- 2026-12-17 完成；28/28 测试通过；NativeAOT publish 0 警告。
- 构建/运行当前项目（含 TargetPath、输出 channel、取消）、forge.json 启动配置、工作区文本搜索与选项过滤均可用。
- 已知边界：单启动项目 Debug 构建、搜索上限 500、Output 不将 MSBuild 错误结构化；详见 RECORD.md M3 段。


## 16. M4 结果摘要

- 2026-12-17 完成；31/31 测试通过；NativeAOT publish 0 警告。
- F9 断点、F5 启动/继续、F10/F11/Shift+F11 单步、Shift+F5 停止、调用栈/变量/线程/断点/Debug Console、简单求值（watch 输入）均通过真实 netcoredbg + Arazor.DebugFixture 验证。
- 已知边界：无 attach、条件断点、对象展开、watch 持久化；见 RECORD.md M4 段。


## 17. M5 结果摘要

- 2026-12-17 完成；33/33 测试通过；Forge 打开自身 `MainView.arazor` 得到真实 LSP 诊断，30 次连续整文档编辑后 LSP 仍可用。
- 已新增 `Screenshot.png`、`RETROSPECTIVE.md`；M0→M5 的实现、证据、失败和收缩见 RECORD。
- 正式分发打包（服务器 + netcoredbg）与 IME/TextMate 大文件压测仍留给后续；不阻塞 M5。
