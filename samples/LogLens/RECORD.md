# LogLens 实装记录

本文件按里程碑记录 LogLens 的实现结果、构建与测试、失败与修复、Arazor 问题和设计决定，供最终复盘使用。产品与技术规格见 [SPEC.md](SPEC.md)。

## M0 工程

- 状态：完成（2026-12-17 约 11:41–11:49）
- 内容：`samples/LogLens` 工程、`App`/`Program`/`MainWindow`、最小 `MainView.arazor`、xUnit v3 + Avalonia.Headless 测试工程、skill 副本、`AGENTS.md`、`SPEC.md`。
- 设计决定：与 FlowDeck 一样直接 `ProjectReference` 引用 `src/Arazor.Runtime` 与 `src/Arazor.Generator`，便于在同一个 checkout 里修复和验证 Arazor 发现。
- 构建：构建成功；因当前环境无法访问 nuget.org 获取漏洞数据，出现 `NU1900` 审计警告（4 条，来自 Runtime/Generator 的还原），不是代码警告。使用 `-p:NuGetAudit=false` 运行测试时无该警告。
- 测试：`dotnet test samples/LogLens/tests/LogLens.Tests/LogLens.Tests.csproj -p:NuGetAudit=false`，1/1 通过（窗口打开与标题冒烟）。
- Arazor 问题：无。

## M1 核心服务与静态虚拟化

- 状态：完成（2026-12-17 约 11:49–11:50）
- 内容：`LogLevel`/`LogLine`、`LogLevelParser`、`LogFilters`、`LineFramer`、`LogTab`（有界缓冲、过滤、可见列表）、`LogLevelPresentation`；最小虚拟化 ListBox 视图（`@template`）与测试注入口。
- 构建：`dotnet build samples/LogLens/LogLens.csproj -p:NuGetAudit=false`，0 警告 0 错误。
- 测试：32/32 通过。覆盖等级词边界/大小写/前 160 字符限制、LF/CRLF、UTF-8 多字节跨块切分、BOM、未完成行、重置、超长行截断；搜索 + 等级组合；`LogTab` 容量、丢弃、过滤重建、裁剪与同步移除；headless 中 10,000 行仅实例化可视区内的 `logline` TextBlock。
- Arazor 发现：无框架缺陷。`ListBox` + `@template` 对 10,000 行 `ReactiveList` 保持了可视区虚拟化；`TextBlock` 的 `Classes` 可在模板行内用于等宽字体样式。
- 设计决定：后台切行会处理 BOM、跨块多字节字符和未完成行；默认单行上限 32,768 字符，超出部分追加 ` … [truncated]`。`LogTab` 的裁剪先把可见列表最旧的匹配行移除，再追加新行，避免先加入后立即丢弃的可见行。`ResetContent()` 会同时清零丢弃/总读取计数（后续截断、重现场景按此语义处理）。

## M2 实时跟随

- 状态：完成（2026-12-17 约 11:50–11:54）
- 内容：`LogTailSession`（从文件头轮询读取、UTF-8 切行、等级识别、256 行批次、有界 Channel、首次加载/截断/缺失/重现/恢复事件、暂停检查、取消后完成通道）、`LogTab` 后台任务句柄、`TextPromptDialog` 路径弹窗、MainView 的单标签实时视图、状态栏和错误提示、窗口关闭时取消任务。
- 构建：`dotnet build samples/LogLens/LogLens.csproj -p:NuGetAudit=false`，0 警告 0 错误。测试工程第一次构建失败，`VirtualizationTests` 仍引用 M1 的静态注入口，出现 2 条 `CS1061`；把测试改为真实 10,000 行文件后通过。最终测试工程 0 警告 0 错误。
- 测试：43/43 通过，约 2 秒。M1 原有的静态注入虚拟化测试改为真实 10,000 行文件：打开后末行已滚动可见，实际 `logline` 控件数仍小于 200，`VisibleCountForTests == 10_000`。新增 6 个 tail session 测试覆盖初始行、追加、半行、多批追加前的未完成行、暂停/恢复、截断、删除/重现、取消；5 个 headless UI 测试覆盖提示弹窗、路径校验、找不到文件、打开后行渲染、暂停、截断/重现、窗口关闭后读取/消费任务完成。
- 没有运行时测试失败。实现中把“首次加载完成”事件扩展为每次打开/截断/重读后读到 EOF 都发 `CaughtUp`，首次使 UI 设置 `InitialLoadComplete`；SPEC 已同步这一实现细节。
- Arazor 发现：无框架缺陷。10,000 行文件通过 `ReactiveList` + `@template` + `ListBox.ScrollIntoView` 正常显示并跟随，自定义行的界面只创建可视区条数；`async` 通道消费循环在 Avalonia 同步上下文上恢复，`Task.Run` 后台读取与 UI 写入分离；窗口关闭后任务可在 headless 中确认完成。
- 设计决定：M2 暂时只有一个当前标签；打开新文件会先验证文件，再停止旧标签并替换（多标签在 M3 扩展）。暂停通过 `LogTab` 的 volatile `Paused` 字段传给后台循环，暂停期间不打开文件、不读取新字节，但保留位置和未完成行状态。路径弹窗只接受本地文件，缺失/不可读时不创建标签。`LogTab.ResetContent()` 重置丢弃/读取计数。

## M3 多标签与过滤

- 状态：完成（2026-12-17 约 11:54–11:57）
- 内容：多标签（打开、切换、关闭、重复路径激活已有标签）；每个标签独立缓冲/搜索/等级/暂停；标签条 keyed `@foreach`；搜索框与等级 ComboBox；`复制选中` 使用 Avalonia 剪贴板；三行工具区（主工具栏、标签条、筛选条）；筛选 effect 用 `Rx.Batch` 切换标签，避免旧过滤条件作用到新标签。
- 构建：`dotnet build samples/LogLens/LogLens.csproj -p:NuGetAudit=false`，0 警告 0 错误；测试工程构建 0 警告 0 错误。
- 测试：49/49 通过，约 3 秒。新增 6 个测试：多标签切换与后台标签继续 tail；重复路径切回已有标签；标签搜索/暂停各自保留；关闭标签选邻居、取消任务、关闭最后一个标签回空状态；搜索 + 等级重建显示列表且缓冲不丢；复制选中行到 headless 剪贴板。
- 无失败测试。第一次测试构建只有一处 API 名称问题：Avalonia 12 的剪贴板读取是 `TryGetTextAsync`，不是 `GetTextAsync`。
- Arazor 发现：无框架缺陷。`Rx.Batch` 能把标签切换时的页面镜像写入批量提交；`@bind-SelectedIndex` 的 ComboBox、`@ref`+`@bind-Text` 的搜索框、动态标签条 keyed 行都正常；headless 剪贴板可从测试回读文本。
- 设计决定：关闭非活动标签不改变活动标签；关闭活动标签时选择原位置或最后一个相邻标签；关闭最后一个标签清空页面状态回到空状态。每个标签保留自己的搜索、等级和暂停；跟随是全局切换。没有活动标签时筛选/暂停/复制/关闭按钮禁用，跟随保持启用。

## M4 性能与收尾细节

- 状态：完成（2026-12-17 约 11:57–11:59）
- 内容：设置文件 `LogLens/settings.json`（环境变量 `LOGLENS_SETTINGS`）、最近 10 个路径、跟随偏好；打开弹窗预填最近路径；跟随打开时在首次加载完成前不逐批滚动、到 EOF 后一次性滚到末行；窗口级 `Ctrl/Cmd+F` 聚焦搜索框、`Ctrl/Cmd+C` 在非文本焦点下复制选中行；headless 快捷键测试、设置测试和性能探针。
- 构建：`dotnet build samples/LogLens/LogLens.csproj -p:NuGetAudit=false`，0 警告 0 错误。测试工程同样 0 警告 0 错误。
- 测试：59/59 通过，约 4 秒。新增设置文件 4 个测试（缺失默认、保存/归一化/读回、损坏/未知版本忽略、重启后恢复最近路径与跟随）；快捷键 3 个测试（Ctrl+F 聚焦、Ctrl+C 复制、文本框焦点下不接管）；性能 3 个测试。
- 性能探针（Debug、Avalonia.Headless、macOS arm64，测试以 1ms 轮询；数字含测试等待/弹窗操作）：10,000 行初始加载 72 ms，缓冲/显示 10,000，实例化日志行 17；追加 10,000 行 244 ms，显示 10,001，实例化 17；扫描 100,000 行 491 ms，缓冲/显示 20,000、丢弃 80,000、实例化 17。结果整体令人放心，未观察到因逐行 `ReactiveList` 操作或 `RemoveAt(0)` 裁剪造成的不可接受卡顿。
- Arazor 发现：无框架缺陷。性能结果说明当前 `ReactiveList` + `@template` 在这个日志应用中不需要新增批量 API；`Rx.Batch`、`Rx.Untracked` 的行为也符合预期。只发现 Avalonia 12 的剪贴板读取 API 名称是 `TryGetTextAsync`（测试代码问题）。
- 设计决定：首次加载/截断后重新加载期间暂不逐批自动滚到末尾，等 `CaughtUp` 再滚一次；实时追加时每批跟随仍会滚动。复制选中通过 `SetTextAsync`，失败只显示提示。快捷键在打开文件弹窗期间不触发；焦点在 `TextBox` 时 Ctrl/Cmd+C 留给文本输入框。

## M5 收尾

- 状态：完成（2026-12-17 约 11:59–12:03）
- 内容：可选截图测试与 [Screenshot.png](Screenshot.png)、NativeAOT 发布与启动检查、LogLens README/AGENTS/SPEC、根 README 与 skill 的 LogLens 链接和 `Rx.Batch`/`Rx.Untracked` 说明；补充活动标签关闭选邻居和窗口关闭停止全部标签的测试，以及标签级暂停互不影响测试。
- 构建：`dotnet build samples/LogLens/LogLens.csproj -p:NuGetAudit=false`，0 警告 0 错误。离线环境未关闭 NuGet 审计时会出现 `NU1900` 还原警告；关闭审计后 0 警告。
- 测试：最终 LogLens 63/63 通过（约 5 秒）；Arazor 仓库测试 549/549 通过（约 23 秒）。M5 没有失败用例。
- NativeAOT：macOS arm64 发布成功，约 17 MB；设置环境指向临时目录后启动，原生进程存活 3 秒，并写出了默认 `settings.json`。
- 截图：`LOGLENS_SCREENSHOT_PATH=.../samples/LogLens/Screenshot.png` 运行 `ScreenshotTests` 生成 1280×800 截图，包含两个标签页、等级色条、搜索与等级筛选、状态栏；已人工检查。
- 文档：根 [README.md](../../README.md) 增加 LogLens 示例与测试链接，根 [.agents/skills/arazor/SKILL.md](../../.agents/skills/arazor/SKILL.md) 增加 LogLens 链接和 `Rx.Batch`/`Rx.Untracked` 说明；LogLens 的 skill 副本同步。没有提交或推送。
- Arazor 发现：没有需要修改 `src/` 的缺陷；`Arazor.Tests` 549 个测试保持通过。10,000/100,000 行场景说明现有 `ReactiveList` + `@template` 足够，暂不需要范围更新 API。
- 未覆盖：真实窗口中的长时间 tail/机器休眠恢复、Windows/Linux 真实桌面、带权限错误的 I/O 路径、右键菜单/原生文件选择器（本产品不做）、网络挂载文件。后台负载下的指针交互与 IME 未测。
