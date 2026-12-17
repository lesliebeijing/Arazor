# Forge M0 探针清单

- 配套文档：[SPEC.md](SPEC.md)
- 状态：**已完成（2026-12-17）**。结果、证据与决定见 [RECORD.md](RECORD.md) 的 M0 段；下面保留原始探针计划，不逐项改 checkbox。
- M0 只验证关键技术，不写完整 Forge UI。可以把探针放在临时控制台、测试或单独的小 `.arazor` 窗口里；不要求最终目录结构。
- 每个探针完成后在 [RECORD.md](RECORD.md) 记录：日期、环境、提交、命令、结果、原始数字、证据文件、决定。不能只勾“通过”。
- 基准环境：macOS arm64、.NET 10、Avalonia 12.2.1、Arazor 0.7.0（当前仓库源码）、AvaloniaEdit 12.0.0；netcoredbg 使用明确下载的版本（当前 release：3.2.0-1092，包含 `netcoredbg-osx-arm64.zip`）。

## 0. 预先确定的原则

1. 文本编辑内核用 **AvaloniaEdit**；调试器内核用 **netcoredbg**；Arazor 语义用仓库的 **`Arazor.LanguageServer`**。M0 不写自研编辑器或调试器。
2. 不采用 `vsdbg`（许可证限定微软 IDE）；不引入 WebView/Monaco。
3. 任何 Gate 失败都要明确“修、换库、缩小 v1 范围”三者之一，写进 RECORD 并回写 SPEC；不能静默假设成功。
4. 探针不提交临时源码/二进制；保留下来的应是最小 fixture 或自动化测试（放到 `samples/Forge/tests/` 的 M0 探针项目或专门的临时目录）。
5. 测试不读取用户真实项目；临时 Arazor 工程使用 `samples/Inkstone`（直接引用仓库源码）或专用最小 fixture。

## 1. Gate 总览

| Gate | 内容 | M0 结果 | 不过时的后果 |
|---|---|---|---|
| **G1** | AvaloniaEdit 在 Arazor 中可编辑，能面对 NativeAOT，TextMate 高亮可用或明确降级 | **通过** | 需固定版本、fork 或调整发布方式；不接受“回来自己写编辑器内核” |
| **G2** | 仓库 Arazor LSP 能从 Forge 的独立子进程启动并返回 diagnostics | **通过** | M2 不能继续；记录并处理服务器打包/启动问题 |
| **G3** | `dotnet build` 能由 Forge 调用并得到可用于启动的程序集 | **通过** | M3/M4 阻塞或收缩 |
| **G4** | netcoredbg DAP 能启动并调试一个 Debug .NET 程序 | **通过** | M4 阻塞或收缩到无调试 v1 |
| **G5** | **`.arazor` 源行断点能被 netcoredbg 命中并返回 `.arazor` 源位置** | **通过** | 这是 Arazor 专用 IDE 的核心承诺；失败时定位为生成器/PDB 问题，或明确把 debug 收缩到 C# |
| **G6** | 进程取消/退出/错误都能回收 LSP、构建、调试子进程 | **通过（部分）**：LSP/DAP 正常结束、`disconnect` 终止 debuggee 已验证；取消/崩溃场景留待 M3 | 不能发布；必须修生命周期设计 |

其他 P1 探针不直接一票否决；文件枚举/大文档基线见 RECORD，TextMate 大文件/大量输出等留待 M1/M5。

## 2. 编辑器与控件

### P0-E1 · AvaloniaEdit 在 Arazor 中正常编辑

- [ ] 在最小 Arazor 窗口里放一个 `AvaloniaEdit.TextEditor`；用 `@ref` 引用它，加载一段 UTF-8 文本。
- [ ] 通过 AvaloniaEdit 修改文本（插入、删除、选择、Undo/Redo），确认 `Document.Text` 与 `TextChanged` 能读写；Arazor 的 `@on...`/`@ref` 不被控件 API 卡住。
- [ ] 设置字体、行号、Tab 宽度；键盘输入与焦点正常；headless 测试能驱动文本/选区。
- [ ] 确认包 `Avalonia.AvaloniaEdit` 12.0.0 与 Avalonia 12.2.1 可以一起 restore/build。

**通过**：真实编辑、撤销、选区、文本变化都可用；0 警告构建。
**失败处理**：记录具体 API/异常；优先查版本/workaround 或 fork，不在 v1 自研文本引擎。

### P0-E2 · AvaloniaEdit 的 NativeAOT 发布

- [ ] 用同一 Arazor 探针工程执行 NativeAOT publish（macOS arm64），打开窗口/加载并编辑文件。
- [ ] 记录发布大小、警告、启动时间。

**通过**：NativeAOT 可执行文件启动并读写编辑器文本。
**失败处理**：先把 Forge v1 标记为 JIT/自包含发布，记录 AOT 修复项；不能因此放弃 AvaloniaEdit。

### P0-E3 · TextMate 语法高亮与 AOT 风险

- [ ] `AvaloniaEdit.TextMate` 12.0.0 接入 `TextEditor`；加载 C# 和仓库的 `ide/vscode/syntaxes/arazor.tmLanguage.json`。
- [ ] 用一个有 `.arazor` 标记、指令属性、内嵌 C# 的文件，确认 token 分类/颜色可观察；至少覆盖 `<Button Content="…" />`、`@onClick`、`@code`、`@if`、内嵌表达式。
- [ ] 同样做 NativeAOT publish，观察 TextMateSharp 是否因 reflection/trim 失败。
- [ ] 测量 100KB 文件的初次着色/编辑响应（记录数字）。

**通过**：`.arazor` 能着色；AOT 真能用。
**失败处理**：记录 TextMateSharp 的 trim/AOT 问题；v1 可以退到 AvaloniaEdit 自带的高亮器或纯色/简单规则（明确写在 RECORD/README），LSP 功能不受影响。不能为了高亮阻塞 editor/LSP。

### P0-E4 · 编辑器装饰 surface（断点 gutter、当前行、诊断）

- [ ] 在 AvaloniaEdit 中加自定义行边栏/geometry 或背景 renderer：可点击的断点标记、当前执行行高亮、诊断波浪线（可以先画假数据）。
- [ ] 点击 gutter 命中编辑器事件读行号；单击/双击性能；输入和滚动不被干扰。
- [ ] 确认这些装饰不把整个文档重建为 TextBox/自定义控件。

**通过**：可以绘制断点、当前行和诊断装饰；交互事件能拿到文件路径+行号。
**失败处理**：查 AvaloniaEdit 的 margin/background renderer 扩展点；如果不可用，v1 先简化视觉（Problems 列表定位、行号区小点）；不要自研编辑器。

### P0-E5 · 键盘与命令基础

- [ ] 窗口级键处理（F5/F9/F10/F11、Ctrl/Cmd+P、Ctrl/Cmd+Shift+P、Ctrl/Cmd+S 等）与 AvaloniaEdit 内部快捷键不冲突；文本框/命令面板/弹窗优先级明确。
- [ ] 文本输入、中文 IME 组合输入、Undo/Redo、Ctrl+C/V 不被窗口级 handler 抢。

**通过**：存在可复用的命令分派方案；IME 输入不丢字。
**失败处理**：调整窗口/控件的事件阶段，不采用全局键盘钩子。

## 3. Arazor LSP 子进程

### P0-L1 · 启动、握手、能力

- [ ] 构建 `src/Arazor.LanguageServer/Arazor.LanguageServer.csproj`（Debug/Release 均可），记录 server 版本（`--version` → `0.7.0-preview` 或其更新值）。
- [ ] 从 Forge 启独立子进程：`dotnet <Arazor.LanguageServer.dll> --stdio --dotnet <dotnet path> [--log <file>]`。
- [ ] 用 `Content-Length` framing 完成 `initialize` / `initialized`，记录服务器返回的 capabilities。
- [ ] 确认协议 stdout 不含日志/欢迎词；stderr 与 `--log` 可单独收集。
- [ ] 关闭进程（正常 terminate、kill、崩溃）不挂 UI；不存在额外子进程/msbuild 进程泄漏的观察记录。
- [ ] 记录 initialize 往返时间与从启动到首个诊断的总时间。

**通过**：initialize 成功，capabilities 与 SPEC 记录的 LSP 清单一致；进程清理干净。
**失败处理**：记录是路径、dotnet 路径、stdout 污染、MSBuild 发现还是超时问题。M2 不靠复制 LSP 逻辑绕过。

### P0-L2 · diagnostics 与文档同步

- [ ] 打开 `samples/Inkstone`（或一个临时 Arazor 工程）为 workspace root，发送包含正确 `rootUri` 的 initialize。
- [ ] `didOpen` 一个 `.arazor` 文件，收到 diagnostics；制造一个明确 Arazor 错误（例如 `ARZ0006` 的属性和一个普通 HTML/C# 错误），确认诊断有正确 file/line/col/severity。
- [ ] 增量 `didChange` 修复错误，确认 `publishDiagnostics` 能清除/更新；版本号与 UTF-16 位置正确。
- [ ] 中文/emoji 所在的列位置、CRLF 文件、文件末尾；至少各一个断言/记录。

**通过**：诊断在真实文件中出现、修复后消失，行列能映射回 Forge 编辑器，错误诊断带正确 Arazor/CS id。
**失败处理**：对比 `dotnet ... --check samples/Inkstone/Inkstone.csproj` 的结果，记录是服务器 vs Forge 的映射问题。

### P0-L3 · LSP 功能往返

用可控 fixture 逐个验证（每个都记录请求、响应是否有内容、是否可定位）：

- [ ] hover：类型/签名/文档字符串至少一个可用。
- [ ] definition：从标记/属性或 C# 标识符跳到定义（跨 `.arazor`/`.cs` 均可）。
- [ ] references：引用列表出现并包含当前文件位置。
- [ ] document highlight：返回同一文档内相关 range。
- [ ] completion：标记名、属性名或 `@code` 内的 C# 名字能出现候选项；至少记录哪些是“只有名字”。
- [ ] prepareRename + rename：返回正确 `WorkspaceEdit`，Forge 能应用到单文件（多文件 rename 作为加分/记录）。
- [ ] watched files：在磁盘新增/修改/删除 `.arazor` 后，向服务器发送/由其处理文件事件；如果服务器不要求主动通知，记录实际协议需要。

**通过**：每个功能至少有一个正确答案；不支持的字段明确列出，不用假 UI  pretending。
**失败处理**：查看 LSP 能力声明；若是服务器/协议限制，把该 feature 推迟到后续，不影响继续编辑器试验。

### P0-L4 · LSP 打包、路径和重启

- [ ] 把 LanguageServer 的 `bin/...` 输出复制到仓库外/带空格中文的目录，不依赖当前工作目录，再次 initialize。
- [ ] 记录发布产物需要哪些文件（dll、deps.json、runtimeconfig.json、资源/语言文件）；是否必须安装 .NET 10 Runtime。
- [ ] 配置 `--dotnet` 为绝对路径；无 dotnet 时错误文本可读（不崩溃）。
- [ ] 杀掉 LSP 进程/让它以非零退出：Forge 记录“LSP 已停止”，可以重启出一个新会话。
- [ ] 记录清空/切换 workspace 时旧请求的取消和旧进程结束行为。

**通过**：不依赖源码树 cwd，可以重定位运行；崩溃后能重启。
**失败处理**：考虑给 LanguageServer 增加一个可分发输出/包；记录体积与启动时间。

## 4. 构建、运行与项目发现

### P0-B1 · 项目发现与 dotnet build

- [ ] 扫描 workspace：`.slnx`/`.sln`/`*.csproj`；验证单项目/多项目/带测试项目/多目标框架时选哪个启动工程（并记录给用户选择或报错的方案）。
- [ ] 用 `ProcessStartInfo.ArgumentList`（不拼 shell 字符串）启动 `dotnet build <csproj> -c Debug --nologo`；捕获 stdout/stderr、退出码；可以取消并杀掉构建树。
- [ ] 记录 `dotnet build` 的失败返回（如 C# 语法错误）不会启动调试。
- [ ] 取得可用于 DAP `program` 的程序集路径（例如 `dotnet build -getProperty:TargetPath` 或项目目录搜索），对多种 csproj 验证。

**通过**：能发现项目、构建、得到实际 `TargetPath`、取消和失败语义明确。
**失败处理**：v1 先限制为单启动工程由用户在命令面板选择；记录。

### P0-B2 · Run 与停止

- [ ] 对一个小控制台/Arazor 工程运行（不调试）：启动、cwd、args/env、捕获输出、停止。
- [ ] 记录进程树终止方式（macOS）；正常退出/异常退出/一直运行被停止都不留 orphan。

**通过**：可以 Run、看到输出、干净 Stop。
**失败处理**：先只支持“调试启动 F5”，Run 不作为 v1 硬门。

## 5. 调试器（最关键的 Gate）

先读许可证并确认不用 vsdbg。下载 netcoredbg 官方 macOS arm64 包，记录版本/哈希；若官方包在 .NET 10 上不能用，记录版本与错误，再考虑源码构建或缩小范围。

### P0-D1 · netcoredbg DAP 启动与基本断点

- [ ] 启动 `netcoredbg` 的 DAP 模式，完成 DAP initialize/launch/configurationDone。
- [ ] 目标先用一个最小 .NET 10 控制台程序：Debug 构建，断点在 `Program.cs`。
- [ ] 设置断点 → 命中（stopped）→ stackTrace 含正确文件/行 → continue → 退出。
- [ ] 记录 DAP 传输方式、launch 必填参数、adapter 版本、首次启动耗时。

**通过**：DAP 握手/launch/断点/继续/终止完整通过。
**失败处理**：核对 DAP 参数/版本；可试 netcoredbg 源码版；若 .NET 10+macOS arm64 仍失败，记录并降级“Forge v1 不带调试”或换一个许可证允许的 DAP 适配器。

### P0-D2 · root/变量/求值/单步

- [ ] 在断点处拿到 threads、stackTrace、scopes、variables；读取几个基本局部变量（int/string/对象）。
- [ ] `evaluate` 一个简单表达式；记录不支持/需要上下文的情形。
- [ ] Step Over/Into/Out 到下一行；输出事件进入 Debug Console。
- [ ] 目标崩溃/正常退出/Adapter 被杀时，DAP 事件与清理正确。

**通过**：基本调试 UI 所需数据都可获得，无卡死。
**失败处理**：v1 可以先做 breakpoints + step + call stack + locals；evaluate/watch 不满足就写进限制。

### P0-D3 · `.arazor` 源行断点（**Arazor 专用硬 Gate**）

- [ ] 建一个最小 Arazor 工程（`.arazor` 的 `OnMount` / 事件处理或其它会执行到的 C# 代码块），Debug 构建生成 PDB。
- [ ] 在 netcoredbg 中按 **`.arazor` 文件的绝对路径 + 源行**设置断点；确认 `setBreakpoints` 返回 verified。
- [ ] 启动并触发该代码；确认 stopped 的 stackTrace/source 指向 `.arazor`，行号是源行；局部变量可读。
- [ ] 若失败：记录 DAP 返回的 `unverified`/实际映射文件；检查生成代码的 `#line`、PDB 的 sequence points 和路径格式（不靠猜）；判断是生成器/构建问题还是调试器限制。
- [ ] 同时验证 `.cs` 文件断点对照；记录一个 `dotnet build` 路径（绝对路径、大小写、symlink）。

**通过**：**Arazor 源文件内的断点真的能命中**，并且 Forge 能定位到 `.arazor` 源行和变量。
**失败处理**：这是核心卖点；需要修复 Arazor 的 PDB/生成源映射（属于 Arazor 框架发现）。如果只修不了，明确记录，并把 v1 debug 范围收缩为 C# 源；不能宣称“Arazor 调试可用”。

### P0-D4 · 调试一个真实 Arazor/Avalonia 窗口应用

- [ ] 使用最小 Arazor 窗口（或 `samples/Inkstone` 的 Debug 构建）启动 netcoredbg，调试运行。
- [ ] 在 UI 线程的事件处理器设断点，触发后检查主线程调用栈、局部变量；继续后 UI 仍可恢复。
- [ ] macOS 弹出权限/签名问题要记录解决方式（如允许开发者工具/签名/权限）；不把“本机权限”误报成 Forge 失败。

**通过**：真实 Arazor 桌面应用可被 DAP 启动并停在世界里的断点。
**失败处理**：若只是权限问题给出可重复的配置步骤；如果架构/平台限制，记录为 v1 macOS 限制。

### P0-D5 · 调试生命周期与子进程隔离

- [ ] 连续两次 debug：第一次正常结束、第一次被停止、目标崩溃、adapter 崩溃；下一次都能正常开始。
- [ ] 关闭 workspace/Forge 时目标进程、netcoredbg、其子进程都结束。
- [ ] DAP 的 stdout 不被日志污染；adapter stderr 有独立去处。

**通过**：无残留、无死锁、错误有 UI 反馈。
**失败处理**：无法稳定回收就阻止 M4 发布；先离线测试进程管理。

## 6. 性能与稳定性探针（P1）

这些数字先记录，M5 再设定硬门槛。

### P1-P1 · workspace 文件枚举

- [ ] 在临时/仓库目录中生成或选择 1,000 个文件（含若干 `.arazor`）的 workspace，记录递归枚举 + 初始 tree 建立耗时。
- [ ] 文件变化风暴（批量创建/删除 100 文件）是否让 UI 卡顿；是否需要防抖/批量；验证忽略 `bin/obj/.git`。

### P1-P2 · 大文件与大文档

- [ ] 打开一个 5MB/约 20 万行文本文件到 AvaloniaEdit，记录首次显示、滚动、输入延迟；确认编辑器虚拟化生效。
- [ ] 打开一个大 `.arazor`/C# 文件并发送 didChange；记录 LSP 首次诊断时间和内存；若不可接受，记录是否需要文档节流或范围限制。
- [ ] 在 `@code` 中快速连续修改 100 次，观察 LSP 请求取消/防抖和 UI 响应。

### P1-P3 · 大输出

- [ ] `dotnet build` 故意产生大量输出（如 10 万行/几 MB），验证 Output 面板不会卡死；记录是否需要截断/环形缓冲/批量追加。

## 7. 可选项与加分项（不阻挡 M0 结论）

- [ ] Windows x64 上的 AvaloniaEdit/netcoredbg 版本可用性（正式支持不在 v1）。
- [ ] TextMate 高亮对 `.arazor` 内嵌 C# 的颜色是否和 VS Code 扩展相近。
- [ ] 能否直接在 Forge 内使用仓库 Arazor builder 生成一个临时 worker 工程进行“自举”（不是 v1 必需）。
- [ ] DAP attach 到已有 PID、条件断点、logpoint（v1 不要求，只记录可行性）。
- [ ] AvaloniaEdit 的 search/replace、多光标/大文档等有无兼容问题。

## 8. M0 退出条件

- 所有 **Gate G1–G6** 都有结果；“通过”必须有命令/测试/输出证据，“失败/部分”必须写明影响和决定。
- `RECORD.md` 有 M0 环境、版本、数字、失败与 Arazor 发现；必要的 SPEC 更新已完成。
- 若 Gate G5（`.arazor` 断点）失败，必须额外记录生成器/PDB 诊断，不得只在 Forge 应用层绕开。
- M0 结束时的决定：进入 M1、收缩某块范围、或退回补 Arazor 框架问题；不是默认“全部通过”。
- 不把临时探针提交成产品代码；探针若留下测试，放在 `samples/Forge/tests/` 并有清晰名称/清理。
