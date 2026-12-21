# LogLens

本地实时日志查看器示例应用，使用 .NET 10、Arazor 仓库当前源码和 Avalonia 12.2.1 编写。

![LogLens 主界面](Screenshot.png)

LogLens 是 Arazor 的第三个真实试水项目。它不追求复杂日志格式，而是把重点放在**后台流式读取、批量 UI 追加、虚拟化列表、取消与长期运行**。产品边界见 [SPEC.md](SPEC.md)，逐阶段记录见 [RECORD.md](RECORD.md)，最终复盘见 [RETROSPECTIVE.md](RETROSPECTIVE.md)，编码代理约定见 [AGENTS.md](AGENTS.md)。

## 功能

- 输入本地路径打开日志文件，支持多个标签页；
- 打开时从文件头流式加载已有内容，之后持续轮询追加；
- 每个标签独立搜索、等级过滤、暂停状态和 20,000 行有界缓冲；
- 跟随模式、`ListBox` + `@template` 虚拟化列表；
- 识别等级并用左侧色条区分：Error/Fatal、Warn、Info、Debug/Trace、未知；
- 文件截断、删除、重新出现时清空并从头读取；
- 复制在列表中选中的一行；
- 最近打开路径和跟随偏好写入设置；
- `Ctrl/Cmd+F` 聚焦搜索框，`Ctrl/Cmd+C` 在非文本焦点下复制选中行（快捷键是组件里标了 `[Shortcut]` 的方法，一个方法上 `Ctrl` 和 `Cmd` 各一个手势）；
- 首次加载/重读期间只建立缓冲，追上文件末尾后一次滚到末尾；实时追加时按批跟随。

明确不做：网络日志、正则搜索、逐字符高亮、行号、编辑文件、导出、原生文件选择器、拖拽文件、`FileSystemWatcher`、从文件末尾初始化（首次打开从文件头扫描，缓冲只留最后 20,000 行）。

## 运行

需要 .NET 10 SDK。在仓库根目录运行：

```bash
dotnet run --project samples/LogLens/LogLens.csproj
```

窗口标题为 `LogLens`，默认大小 1280×800，最小 960×600。点击“打开文件”，输入日志文件路径。

设置默认保存在应用数据目录下的 `LogLens/settings.json`；可用环境变量覆盖：

```bash
LOGLENS_SETTINGS=/tmp/loglens-settings.json dotnet run --project samples/LogLens/LogLens.csproj
```

## 快捷键

| 快捷键 | 行为 |
|---|---|
| `Ctrl/Cmd + F` | 聚焦搜索框 |
| `Ctrl/Cmd + C` | 焦点不在文本框中时，复制列表里选中的日志行 |
| `Esc` | 关闭打开文件弹窗 |
| `Enter` | 在打开文件弹窗中提交路径 |

## 构建与测试

```bash
dotnet build samples/LogLens/LogLens.csproj
dotnet test samples/LogLens/tests/LogLens.Tests/LogLens.Tests.csproj
```

测试使用 xUnit v3、Avalonia.Headless 和真实 Skia 渲染，并用真实临时文件驱动后台 tail。共 **65 个测试**，覆盖：

- 等级词边界识别、LF/CRLF、UTF-8 跨块多字节字符、BOM、未完成行、超长行截断；
- 有界缓冲、丢弃计数、过滤重建和裁剪；
- 真实文件的初始加载、追加、半行等待、暂停/继续、截断、删除/重现、取消；
- 路径弹窗、错误提示、多标签、重复路径、后台标签继续 tail、标签级搜索/等级/暂停；
- 剪贴板复制、`Ctrl/Cmd+F`、`Ctrl/Cmd+C` 的文本焦点边界；
- 设置文件保存、重启恢复、脏数据兜底；
- 10,000 / 100,000 行性能探针和可视行数验证；
- 会话 store 不开窗口的测试：打开、跟随追加、过滤、释放后读取停止。

测试用 `LOGLENS_SETTINGS` 指向每个测试独立的临时设置文件，并关闭并行。

如果当前网络无法访问 nuget.org，构建/还原可能出现 `NU1900` 审计警告；它来自 NuGet 漏洞数据查询，不是代码错误。离线时可加 `-p:NuGetAudit=false` 运行。

截图测试按需写入文件：

```bash
LOGLENS_SCREENSHOT_PATH="$PWD/samples/LogLens/Screenshot.png" \
  dotnet test samples/LogLens/tests/LogLens.Tests/LogLens.Tests.csproj \
  --filter FullyQualifiedName~ScreenshotTests
```

## NativeAOT

```bash
dotnet publish samples/LogLens/LogLens.csproj -c Release -r osx-arm64 \
  --self-contained true -p:PublishAot=true
```

本机（macOS arm64）发布成功，生成约 17 MB 原生可执行文件，启动后存活 3 秒的冒烟检查通过。设置使用 `Services/SettingsJsonContext.cs` 的源生成 JSON 序列化，不依赖运行时反射。

## 性能探针

本机 Debug、Avalonia.Headless、macOS arm64，测试以 1ms 轮询；数字包含测试等待和弹窗操作，仅作参考：

| 场景 | 耗时 | 结果 |
|---|---:|---|
| 10,000 行初始加载 | 72 ms | 缓冲/显示 10,000，实例化日志行 17 |
| 追加 10,000 行 | 244 ms | 显示 10,001，实例化 17 |
| 扫描 100,000 行 | 491 ms | 缓冲/显示 20,000，丢弃 80,000，实例化 17 |

后台读取通过容量为 8 的有界 Channel 交付批次，UI 每次处理至多 256 行的批次；写满时读取端等待。虚拟化列表在 10,001–100,000 行时只创建约 17 个可视区日志行控件。

## 工程结构

| 路径 | 作用 |
|---|---|
| `Stores/LogSession.arazor` | 会话 store（没有视图）：打开了哪些文件、显示哪个标签、过滤、计数、状态和提示，以及读取文件的整套（任务启动/停止、UI 消费循环） |
| `MainView.arazor` | 布局、标签、列表、复制、滚动；只显示会话 |
| `AppStyles.arazor` | 应用的样式表：日志行、按钮、标签的几条规则 |
| `Models/LogLine.cs` | `LogLevel`、`LogLine` |
| `Services/LogLevelParser.cs` | 从行文本识别等级 |
| `Services/LineFramer.cs` | UTF-8 字节流 → 完整行，处理 BOM、CRLF、跨块字符和超长行 |
| `Services/LogTailSession.cs` | 文件轮询、增量读取、截断/缺失/重现、批次通道 |
| `Services/LogTailEvent.cs` | 读取事件和批次 |
| `Services/LogTab.cs` | 标签缓冲、过滤、可见列表、计数和暂停 |
| `Services/LogFilters.cs` | 搜索/等级匹配规则 |
| `Services/LogLevelPresentation.cs` | 等级色条画刷 |
| `Services/LogLensSettingsStore.cs`、`Services/SettingsJsonContext.cs` | 最近路径与跟随偏好 |
| `tests/LogLens.Tests/` | xUnit v3 + Avalonia.Headless 测试 |

本工程直接 `ProjectReference` 引用 `src/Arazor.Runtime` 和 `src/Arazor.Generator`，用于 Arazor 源码开发验证，不引用发布版 NuGet 包。

## 实现备注

- 状态和逻辑在会话 store（`Stores/LogSession.arazor`，只有 `@code`）里：开了哪些标签、显示哪个、过滤、计数、状态，以及读文件的整套。视图只显示它，控件归视图：列表和它滚到哪里、剪贴板。store 的 effect 在写入状态的线程上跑（应用里就是 UI 线程），不碰控件；所以不开窗口就能测它（`SessionTests`）。
- 后台读取器只负责文件读取、UTF-8 切行、等级识别、批次通道和暂停检查；它不接触 UI 对象。所有 `LogTab`、`ReactiveList` 和 `[State]` 的修改都发生在 UI 线程的消费循环中。
- 每个标签保留自己的缓冲、显示列表、搜索/等级和暂停状态；切换标签时用 `Rx.Batch` 一次性提交活动标签和会话里显示的镜像状态，过滤 effect 只在条件确实变化时重建。
- `LogTab.VisibleLines` 只包含当前过滤条件匹配的行；缓冲保留隐藏行。搜索/等级改变时从缓冲重建，追加时只增量加入新匹配行。
- 首次加载以及截断/重现后的重新加载期间不会每批滚动，追上 EOF 后滚动一次；之后每批按跟随开关滚动。
- 右侧色条来自 `LogLevelPresentation`；日志行本身是单个 `TextBlock`，没有使用内联 `Run` 或高亮。
- 打开前先验证文件并尝试读打开；成功后才加入最近路径并创建标签。文件已打开时切到已有标签。
- 路径弹窗是唯一入口，用的是弹窗服务（`await Dialog.Prompt(...)`，空路径由 `validate` 报“路径不能为空。”）；没有依赖原生文件选择器，测试可以完全确定地给出临时文件路径。
- 快捷键是标了 `[Shortcut]` 的方法，`MainWindow` 不接 `KeyDown`；输入框里平台的复制键留给输入框，这条由框架代劳。

## 已知限制

- 首次打开从文件头扫描；超大文件的首次加载会读取整个文件，虽然缓冲只保留最后 20,000 行、UI 保持虚拟化。没有做“从末尾初始化”。
- 轮询间隔约 100ms；不做 `FileSystemWatcher`。文件被替换为等长或更大的新文件时不能可靠识别轮转，只可靠处理截断、缺失和删除后重现。
- 只显示完整行；没有换行结尾的尾部会等到换行到达。单行超过 32,768 字符时截断并附加标记。
- 没有行内搜索高亮、行号、自动换行或原生文件选择器。
- 窗口关闭时里面的组件被释放（`OnUnmount`）：视图用它作用域的 `Scope.Own` 持有会话 store，释放时 store 跟着释放，各个标签的读取随之停止——读取拿到的取消令牌链在 store 作用域的令牌上。`MainWindow` 不接 `Closing`。
- 仅在 macOS arm64 的 JIT + NativeAOT 上验证；Windows/Linux 真实桌面未在当前环境运行。

## Arazor 试水结论

本轮没有发现需要修改 `src/` 的 Arazor 运行时或生成器缺陷。高吞吐 tail 场景下，`ReactiveList` + `@template`、有界 Channel、`Rx.Batch`/`Rx.Untracked`、控件 `@ref` 与剪贴板都按预期工作；10,000 行加载/追加和 100,000 行扫描的性能不需要新增集合批量 API。详细过程与数字见 [RECORD.md](RECORD.md) 和 [RETROSPECTIVE.md](RETROSPECTIVE.md)。
