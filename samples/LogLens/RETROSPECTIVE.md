# LogLens × Arazor 试水复盘

- 日期：2026-12-17（Asia/Shanghai）
- 范围：LogLens M0–M5（独立示例，不含 Arazor 仓库 `src/` 改动）
- 代码位置：`samples/LogLens`
- 技术栈：.NET 10、Arazor 仓库当前源码、Avalonia 12.2.1、Fluent 主题
- 依据：[SPEC.md](SPEC.md)、[RECORD.md](RECORD.md)、最终构建/测试/发布结果、headless 性能探针

> 结论先行：本轮没有发现需要修改 Arazor 运行时或生成器的 bug。63 个 LogLens 测试、Arazor 仓库 549 个测试、NativeAOT 发布和启动都通过。
> 更重要的结果是：连续第二个真实应用（FlowDeck、LogLens）都没有再触发框架级故障；本轮反而验证了“现有 API 在 10 万行流式场景下够用”，并补上了两条文档/API 使用说明。

## 1. 结论先行

- **M0–M5 全部完成**。应用代码 15 个源文件、1407 行，其中 `.arazor` 文件 587 行、C# 820 行；测试 18 个文件、1356 行、63 个测试用例。
- **最终验证**：`dotnet build` 0 警告 0 错误；LogLens 测试 63/63；Arazor 仓库测试 549/549。
- **NativeAOT**：发布成功，原生可执行文件约 17 MB；用独立设置文件启动后存活 3 秒，并写出了默认设置文件。
- **性能探针**（本机 Debug、headless、macOS arm64、1ms 轮询；数字含测试等待和弹窗操作）：10,000 行初始加载 72 ms；追加 10,000 行 244 ms；扫描 100,000 行 491 ms。三种情况都只实例化约 17 个可视日志行；100,000 行时缓冲保留 20,000、丢弃 80,000。
- **Arazor 源码没有改动**。没有 ARZ 诊断，测试过程没有出现运行时 Arazor 槽位异常或 UI 异常。
- **关键正向结果**：原本预期 `ReactiveList` 缺少批量 API 会成为瓶颈，但实测当前逐项 `Add`、`RemoveAt(0)` 裁剪和 `@template` 在这个场景下足够快，因此**没有为了性能给 Arazor 增加 `AddRange`/`RemoveRange`**。
- **已补文档**：根 README/skill 增加 LogLens 链接；skill 增加 `Rx.Batch`/`Rx.Untracked` 说明，以及“窗口关闭不会调用根组件 `OnUnmount`，后台工作应在 `Window.Closing` 停止”的提醒。
- **skill 评分 8.5/10**，AI 自评整体 8.5/10。主要不足是异步生命周期、真实桌面验收和订阅/取消配方仍不够系统。

## 2. 时间与规模

时间按工具时间戳粗计，包含模型分析与所有工具操作；不统计逐次调用耗时。

| 阶段 | 时间（约） | 结果 |
|---|---|---|
| M0 工程 | 11:41–11:49 | 读规范、脚手架、测试冒烟 |
| M1 核心服务与静态虚拟化 | 11:49–11:50 | 等级、切行、缓冲、过滤、10,000 行虚拟化 |
| M2 实时跟随 | 11:50–11:54 | 文件轮询、批次通道、UI 消费、暂停、截断/重现、资源取消 |
| M3 多标签与过滤 | 11:54–11:57 | 多标签、标签级筛选和暂停、剪贴板复制 |
| M4 性能与收尾细节 | 11:57–11:59 | 设置、快捷键、性能探针、滚动/裁剪优化 |
| M5 收尾 | 11:59–12:03 | 截图、AOT、文档、补充测试、复盘 |

- M0–M5 粗计约 **22 分钟**。
- 应用代码：`.arazor` 587 行、C# 820 行，共 **1407 行**。
- 测试：18 个文件、**1356 行**、**63 个测试用例**。
- 测试数量随阶段变化：M0 1 → M1 32 → M2 43 → M3 49 → M4 59 → M5 63。

## 3. 构建、测试与修复

### 3.1 编译

应用工程没有编译失败，也没有 ARZ 诊断。测试工程有 **2 次构建失败、3 条 `CS1061` 诊断**：

| 阶段 | 工程 | 诊断 | 原因与修复 |
|---|---|---:|---|
| M2 | LogLens.Tests | 2 × `CS1061` | M2 重写 MainView 后删除了 M1 的静态注入口，`VirtualizationTests` 仍调用 `ShowLinesForTests`/`LinesForTests`；改为打开真实 10,000 行文件再断言虚拟化和跟随 |
| M3 | LogLens.Tests | 1 × `CS1061` | 测试使用 `IClipboard.GetTextAsync()`，Avalonia 12 的 API 是 `TryGetTextAsync()` |

离线环境下 NuGet 还原产生了 `NU1900` 审计警告（无法访问 nuget.org 漏洞数据）；使用 `-p:NuGetAudit=false` 时 0 警告。它不是代码警告。

### 3.2 测试

没有失败的测试用例。所有新增测试都在编写完成后一次通过；仅在测试编译阶段出现上表两处 API/重构遗漏。

测试覆盖：

- 模型/服务：等级词边界、LF/CRLF、UTF-8 跨块多字节、BOM、未完成行、超长行截断、搜索与等级组合、有界缓冲、丢弃、可见列表裁剪；
- tail session：真实临时文件的初始加载、追加、未完成行、暂停/恢复、截断、删除/重现、取消后任务和通道完成；
- headless UI：路径弹窗与校验、打开失败、追加显示、暂停、截断/重现、标签多开/切换/关闭、标签级筛选与暂停、后台标签继续 tail、剪贴板复制、快捷键、设置恢复；
- 性能：10,000 行初始加载、10,000 行追加、100,000 行扫描和可视控件数量。

### 3.3 最终验证

- `dotnet build samples/LogLens/LogLens.csproj -p:NuGetAudit=false`：0 警告、0 错误。
- `dotnet test samples/LogLens/tests/LogLens.Tests/LogLens.Tests.csproj -p:NuGetAudit=false`：**63/63** 通过，约 5 秒。
- `dotnet test tests/Arazor.Tests -p:NuGetAudit=false`：**549/549** 通过，约 23 秒。
- NativeAOT：macOS arm64 发布成功，17 MB，启动存活 3 秒；设置文件写入正常。
- 截图测试生成 1280×800 [Screenshot.png](Screenshot.png)，人工检查了多标签、级别色条、搜索框、等级筛选和状态栏。

### 3.4 性能探针

本机 Debug、Avalonia.Headless、macOS arm64，测试以 1ms 轮询；结果包含测试等待和 UI 交互，仅作趋势参考。

| 场景 | 耗时 | 缓冲/显示 | 丢弃 | 实例化日志行 |
|---|---:|---:|---:|---:|
| 10,000 行初始加载 | 72 ms | 10,000 / 10,000 | 0 | 17 |
| 追加 10,000 行 | 244 ms | 10,001 / 10,001 | 0 | 17 |
| 扫描 100,000 行 | 491 ms | 20,000 / 20,000 | 80,000 | 17 |

在 100,000 行场景中，逐批到达的 256 行批次、缓冲裁剪后从 `VisibleLines` 前端移除 80,000 个对象、以及 `ListBox` 虚拟化都在半秒量级完成。没有观测到需要更换集合类型或新增 Arazor 批量 API 的瓶颈。

## 4. Arazor 发现与反馈

### 4.1 没有新的运行时/生成器 bug

这是连续第二个没有在真实应用中触发 Arazor 框架 bug 的项目（FlowDeck 之后）。本轮验证到的 Arazor 能力：

- `ReactiveList<LogLine>` + `ListBox` + `@template` 在持续追加、裁剪和滚动时正确工作，只创建可视区行；
- `Rx.Batch` 可以在切换标签时把 `_activeTab`、搜索、等级、暂停、计数等 `[State]` 写入合并成一次 effect 执行；
- `Rx.Untracked` 可以在 effect 中读取列表数量/调用滚动而不让这些读取成为依赖；
- `@bind-SelectedIndex` 的 ComboBox、`@ref`+`@bind-Text` 的搜索框、keyed 动态标签条、弹窗 `@autofocus` 都正常；
- `Task.Run` 后台读取 + `Channel` + UI 线程消费循环的模型没有触发 Arazor 副作用调度问题；
- `ListBox.ScrollIntoView` 与 `@template` 组合能把末行滚入可视区；
- headless 剪贴板可以通过 `TryGetTextAsync` 回读；
- 窗口关闭后从 `Window.Closing` 取消后台任务，可以让读取/消费任务在 headless 中确认结束。

### 4.2 性能负结果本身也是反馈

预期中的“缺少批量集合 API”没有成为现实：在 20,000 行缓冲、100,000 行扫描、256 行批次的测试里，现有逐项 API 已经足够快。因此没有新增 `ReactiveList.AddRange`/`RemoveRange`，避免为未证实的瓶颈增加公共 API 和维护面。

后续真正值得压测的是内存占用、持续运行数小时、大量小批次（而非单次大文件）、真实滚动和原生桌面；这些本轮没有覆盖。

### 4.3 文档/API 使用补充

- 根 skill 增加 `Rx.Batch`/`Rx.Untracked` 说明：多次 `[State]` 写入需要同一 effect 看到同一组值时使用；
- 根 skill 增加窗口关闭提醒：根组件 `OnUnmount` 不保证在窗口关闭时调用，后台任务/定时器应在 `Window.Closing` 停止；
- 根 README 和 skill 增加 LogLens 示例与测试链接。

根 README 原本已经说明了 `OnUnmount` 不在窗口关闭时触发，但 skill 没有强调；这次通过真实应用需要显式 `Window.Closing` 清理，才把它补进 AI 面向的说明。

## 5. skill 的作用与差距

**评分：8.5/10。**

有效覆盖：

- 组件、`[State]`、`[Derived]`、`[Effect]`、`@bind`、`@ref`、弹窗、`@template`、`@foreach` + `@key`；
- 测试工程、Avalonia.Headless、Skia、NativeAOT、源生成 JSON；
- 从 FlowDeck 补上的键控行相等条件、条件画刷绑定、ContextMenu 构造和 headless 指针测试。

本轮暴露并补上的差距：

- 没有提到 `Rx.Batch`/`Rx.Untracked` 的使用时机；
- 没有强调根组件 `OnUnmount` 在窗口关闭时的边界；
- 没有“后台生产者 + 有界 Channel + UI 线程消费”的现成配方；
- 没有把 `@template` 的高频追加/裁剪/跟随模式作为示例。

仍然缺少：

- 取消后仍有已排队批次、窗口关闭时仍有 `await` 未完成的系统化测试配方；
- 真实桌面输入、系统休眠/唤醒、网络挂载文件、文件权限变化和 IME；
- 长时间内存/句柄增长的可重复测量方法；
- Windows/Linux 的真实运行验证。

## 6. AI 写 Arazor 的自评

| 维度 | 评价 | 说明 |
|---|---|---|
| Arazor 语法与组件化 | 9/10 | 没有 ARZ 诊断；弹窗、标签、绑定和 `@template` 基本一次写对 |
| 异步与生命周期 | 8.5/10 | 后台读取、批次通道、取消、窗口关闭都稳定；真实长时运行和挂起恢复未测 |
| 响应式与性能 | 8.5/10 | `Rx.Batch` 标签切换、虚拟化和裁剪表现良好；未测内存与持续小批次 |
| 测试与验证 | 8.5/10 | 63 个测试、真实文件和性能探针；原生弹窗、IME、Windows/Linux 仍是空白 |
| 自主交付 | 8.5/10 | SPEC、五阶段实现、记录、AOT、截图和复盘完整；未做提交 |
| **整体** | **8.5/10** | 对连续第二个真实应用仍能稳定交付 |

一句话：**Arazor 已经能支撑一个带后台流式读取、虚拟化、筛选、取消和多标签的真实桌面工具；下一步需要压测的不再是基本语法，而是平台、长期运行和原生交互。**

## 7. 尚未覆盖、下一步建议

- 本轮没有提交或推送改动；工作区改动为 `samples/LogLens`、根 README 和根 skill。
- 已知限制：首次加载从文件头读；文件被替换成等长/更大文件时不能可靠判断轮转；`FileSystemWatcher` 未实现；行号/高亮/原生文件选择器未做；Windows/Linux 未验证。
- 下一项目建议转向：
  1. **自定义绘制 + 多窗口 + 动画**（例如实时指标仪表盘/画板）：验证 Skia/Avalonia 自绘控件、动画、窗口生命周期；
  2. **系统集成**（例如剪贴板历史/托盘/全局快捷键）：验证托盘、系统菜单、多窗口和平台差异；
  3. 或者给 LogLens 增加真实 Windows/Linux 长时运行验证，补齐本轮最大的平台空白。

## 8. 产物清单

- [SPEC.md](SPEC.md)：产品、数据、界面、架构、M0–M5 验收
- [RECORD.md](RECORD.md)：逐阶段构建/测试、失败、发现、设计决定
- [README.md](README.md)：功能、运行、快捷键、测试、性能、结构、限制
- [AGENTS.md](AGENTS.md)：后续编码代理约定
- [Screenshot.png](Screenshot.png)：1280×800 主界面截图
- [tests/LogLens.Tests](tests/LogLens.Tests)：63 个测例
- 根 [README.md](../../README.md) 与 [skill](../../.agents/skills/arazor/SKILL.md) 的示例链接和异步/生命周期说明
- `src/` 未修改；LogLens 本身未提交
