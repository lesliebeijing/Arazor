# Lumen × Arazor 试水复盘

- 日期：2026-12-17（Asia/Shanghai）
- 范围：Lumen M0–M5（第五个独立示例，不含 `src/` 改动）
- 代码位置：`samples/Lumen`
- 技术栈：.NET 10、Arazor 仓库当前源码、Avalonia 12.2.1、Skia/Headless、Fluent dark theme
- 依据：[SPEC.md](SPEC.md)、[RECORD.md](RECORD.md)、最终构建/测试/发布结果、性能探针

> 结论先行：Lumen 是第一次把**自绘控件**和**多窗口**放进 Arazor 样例。
> 自绘、位图绑定、异步缩略图缓存、模板组件行和多窗口都成立；仍没有发现必须修改 Arazor `src/` 的运行时/生成器 bug。

## 1. 结论

- **M0–M5 全部完成**。应用代码 15 个文件、1591 行（`.arazor` 913 行、C# 678 行）；测试 17 个文件、1089 行、**33 个测试**。
- **最终验证**：`dotnet build` 0 警告 0 错误；Lumen **33/33**；Arazor **549/549**；NativeAOT 约 17 MB、启动存活 3 秒。
- **新增覆盖**：自定义 Avalonia `Control` 在 `.arazor` 中作为标签和自绘画布；Bitmap 状态绑定；160px 缩略图的异步解码/LRU/租约；`@template` 组件行；滚轮/拖动缩放；多窗口；幻灯片；损坏图片错误。
- **性能**：300 文件扫描 1 ms；打开窗口+扫描+首屏 290 ms；8 个 `ThumbnailTile`、124 个逻辑控件；完整图解码 13 ms；缩略图缓存 16、活跃租约 8、已解码 16。
- **无 `src/` 修改，无 Arazor 回归**。发现的是已存在的路线图限制和生命周期/响应式语义边界，不是新框架 bug。
- **未实现项**：淡入过渡（可选；幻灯片已做）、完整图 LRU（v1 明确不做）、Windows/Linux 真实桌面验证。
- 本轮没有提交或推送；改动为 `samples/Lumen`、根 README 和根 skill。

## 2. 时间与规模

时间按工具时间戳粗计，包含分析、实现、测试和失败修复。

| 阶段 | 时间（约） | 结果 |
|---|---|---|
| M0 工程与图像探针 | 17:18–17:19 | 脚手架、测试工程、自绘 `ZoomableImage` 最小探针、动态图片绑定诊断 |
| M1 扫描、缩略图与虚拟化 | 17:19–17:24 | 扫描、ThumbnailService、日志、ThumbnailTile、虚拟列表、选中/完整图加载 |
| M2 自绘查看器 | 17:24–17:26 | 滚轮/拖动/边界/缩放标签、工具栏、键盘、完整图取消与替换 |
| M3 多窗口与文件入口 | 17:26–17:29 | 文件夹弹窗、多窗口详情、主/子窗口关闭清理、缓存强制释放 |
| M4 幻灯片、缓存与边界 | 17:29–17:31 | 幻灯片、缓存计数、损坏图/快速切换、文件夹切换释放、300 图探针 |
| M5 收尾 | 17:31–约 17:35 | 截图、AOT、README/AGENTS/SPEC/复盘、根 README/skill |

- 粗计约 **17 分钟**。
- 应用：`.arazor` 913 行、C# 678 行，共 1591 行。
- 测试：17 个文件、1089 行、33 个测试。
- 测试数：M0 3 → M1 15 → M2 20 → M3 25 → M4 32 → M5 33。

## 3. 构建、测试与失败

### 3.1 编译

- 应用工程有 1 次语言/绑定错误：M1 把 `ListBox.SelectedItem`（`object`）直接 `@bind-SelectedItem` 到 `[State] ImageEntry?`，产生 1 条 `CS0266`；改为单向 `SelectedItem="@_selectedEntry"` + `@onSelectionChanged` 后通过。
- M0 有一个临时 `DynamicImageProbe.arazor` 试验 `<Image Source="@Path" />`，产生 1 条 `CS0029`（`string` 不能隐式转 `IImage`）。这是已知路线图第 1 条的限制，探针已删除；最终用 `Bitmap` 状态属性。
- 测试工程有 1 次构建失败：M0 的 `ImageProbeTests` 缺少 `using Avalonia;`，1 条 `CS0246`（`PixelSize`）；补 using 后通过。
- M1 有 3 条 `xUnit1051` 警告（可选 `CancellationToken` 未使用 `TestContext.Current.CancellationToken`）；补 token 后 0 警告。
- 没有 ARZ 诊断；后续阶段构建均为 0 警告 0 错误。

### 3.2 运行时测试失败（共 7 个失败执行，均已修复）

| 阶段 | 失败数 | 原因与修复 |
|---|---:|---|
| M1 | 2 | 扫描测试用 `[Fact]` 调 `RenderTargetBitmap`，没有 Avalonia 平台；改用 `[AvaloniaFact]` |
| M1 | 3 | 完整图始终为空：`[Effect]` 同步调用 async 加载器，await 前读取的 state 被登记为依赖，写状态触发重入并取消加载；改为 `Dispatcher.UIThread.Post` 在 effect 外启动 |
| M1 | 1 | 断言写错：把默认空错误 `""` 当成 `null` |
| M2 | 1 | 换图时 `@if (_fullImage != null)` 移除并重建 `ZoomableImage`，窗口焦点丢失，下一次方向键到不了 window handler；保持控件常驻、只改 `Source` |

M3 没有测试失败，但清理探针测得窗口关闭后缩略图缓存 5/5 租约仍在（子组件 `OnUnmount` 未运行）；新增 `ThumbnailService.DisposeAll()` 后为 0/0。M4、M5 无失败用例。

### 3.3 最终验证

- **构建**：`dotnet build samples/Lumen/Lumen.csproj -p:NuGetAudit=false`，0 警告 0 错误。
- **Lumen 测试**：33/33，约 4 秒。
- **Arazor 测试**：549/549，约 20 秒。
- **AOT**：macOS arm64，17 MB；临时 `LUMEN_FOLDER` 启动存活 3 秒。
- **截图**：1280×800 [Screenshot.png](Screenshot.png)；8 张渐变测试图、选中 `ember.png`、可见缩略图列表和缓存状态。
- **性能**：见下。

### 3.4 性能

本机 Debug、Avalonia.Headless、macOS arm64；临时目录由一张 320×240 PNG 复制出 300 个文件（生成时间不计）。数字是测试观测值，含测试轮询/首屏等待。

| 场景 | 耗时 | 结果 |
|---|---:|---|
| 直接 `ImageScanner.Scan` 300 文件 | 1 ms | 300 条 |
| 打开窗口 + 扫描 + 首屏列表 | 290 ms | 8 个可视 `ThumbnailTile`、124 个逻辑控件 |
| 选中第 151 张 → 完整图解码 | 13 ms | 320×240 测试图 |
| 缩略图统计 | — | 缓存 16、活跃租约 8、已解码 16 |

缩略图服务有 192 张容量上限和 3 个解码并发槽；ListBox 虚拟化后 300 张只实例化约 8 行。完整图每次只保留当前窗口一张，不作 LRU。

## 4. Arazor 发现

### 4.1 正常工作

- **自定义控制**：`ZoomableImage : Control` 加 `@using Lumen.Controls` 就能当 Arazor 标签；`StyledProperty<Bitmap?>` 表达式绑定、`@ref` 调用方法、`Render(DrawingContext)`、`FormattedText`、滚轮/指针捕获都正常。
- **模板组件行**：`@template` 的单行根直接写 `<ThumbnailTile ... />` 可行；随 ListBox 可视行创建/销毁拿到 OnMount/OnUnmount，租约按行释放。
- **异步与线程**：`Task.Run` 解码缩略图/完整图；`Signal<int>` 跨线程写缓存计数可在 UI 更新；`Bitmap` 在同一窗口更换时按取消令牌丢弃过期结果。
- **多窗口**：普通 `Window { Content = new ImageDetailView { ... } }` 的 Arazor 组件能独立加载、缩放；`Closed` 显式清理正常。
- **图片绑定**：`Image.Source="@_bitmap"` / 自定义 `Source` 用 Bitmap 状态绑定正常。
- **动态字符串路径**：`<Image Source="@stringPath" />` 仍报 `CS0029`（`string` 不能转 `IImage`），和 README 路线图第 1 条一致；不是新 bug，Lumen 没有用同步 `LoadImage` 绕过。

### 4.2 语义/生命周期边界

- **`[Effect]` 依赖跟踪是同步调用链级的**：effect 里调用 async 方法时，第一次 `await` 之前读的所有 state 也会成为依赖；如果方法随后写它们，会重入并可能取消自己。`Dispatcher.UIThread.Post` 或 `Rx.Untracked` 可隔离。已写入 README/skill。
- **窗口关闭不调用子组件 `OnUnmount`**：不仅根组件，窗口内的 `ThumbnailTile` 也不释放租约。`MainView.StopForClose` 必须显式取消任务、Dispose 完整图、`DisposeAll` 缩略图服务并关闭子窗口。skill 已加强该说明。
- **绑定使用边界**：`ListBox.SelectedItem` 是 `object`，直接 `@bind-SelectedItem` 到 typed state 会 CS0266；改用单向 `SelectedItem` + SelectionChanged。也已写入 README/skill。
- **焦点**：条件分支移除/重建控件会丢焦点；换图时保留同一个 `ZoomableImage` 只改 Source。这不是框架 bug，但属于重要组件用法。
- **headless 定时**：`DispatcherTimer` 仍不会被 headless 的 `RunJobs`/`ForceRenderTimerTick` 推进；幻灯片/自动保存用 `Task.Delay` + Dispatcher Post。skill 之前已记录。

### 4.3 结论

这仍是一轮**没有框架缺陷需修**的试水。Lumen 把样本语料从普通控件/流式/递归扩到了自绘、媒体解码、缓存与多窗口；发现的主要是路线图限制和必须显式管理的边界。Arazor 在这条路径上表现稳定，没有需要新增 `tests/Arazor.Tests` 的回归。

## 5. skill 与 AI 自评

**skill 评分：8.5/10**（已在 M5 后更新）：

- 新增：自定义 Avalonia `Control` 作为标签、`[Effect]` 同步调用链的 state 依赖、ListBox.SelectedItem 类型问题、图片动态路径 CS0029 限制、窗口关闭时**子组件**也不触发 OnUnmount。
- 既有有效条目：headless 测试、`Rx.Batch`/`Rx.Untracked`、DispatcherTimer 限制、分支/模板/插槽/事件。

仍需补充的领域：多窗口的正式清理模式（目前靠样例与 skill 提醒）、动画/Transition 配方、Windows/Linux 真实桌面与辅助技术、视频/GIF/RAW 这类媒体边界。

### AI 自评

| 维度 | 评分 | 说明 |
|---|---:|---|
| Arazor 语法与自定义控件 | 9/10 | 自绘 Control 与标记互操作一次打通，无 ARZ 诊断 |
| 响应式/Effect 语义 | 8/10 | 发现并避开 effect 同步调用 async 的重入，需刻意使用 Post/Untracked |
| 异步/生命周期 | 8/10 | 取消、租约、缓存、多窗口清理能成立；需要较多显式所有权管理 |
| 测试与验证 | 8.5/10 | 33 个测试、真实图片解码、缩放交互和 300 图；headless timer/平台有边界 |
| 自主交付 | 8.5/10 | M0–M5、AOT、截图、文档完整；淡入等可选功能未做 |
| **整体** | **约 8.5/10** | 目标达成，发现多为语义/边界，没有新框架 bug |

一句话：**Arazor 现在能承载自绘控件、异步媒体缓存和多窗口；下一步最有潜力的框架议题是富文本内联元素与动态图片绑定，而不是再一次普通控件列表。**

## 6. 下一步建议

1. **Inkstone — Markdown/富文本笔记**：强制处理 `TextBlock` 内联元素（roadmap #2）和动态图片（#1）；这是现在最明显、最可能推动生成器/运行时改动的方向。
2. Windows/Linux 与真实桌面验证：多窗口、输入法、屏幕阅读器、窗口缩放、长时跑图库内存。
3. DataGrid/CSV 表查看器：网格列模板、排序/编辑与虚拟化边界。
4. 视频/动画图片或自绘图表：继续补媒体与动画。

## 7. 产物清单

- [SPEC.md](SPEC.md)：目标、数据、UI、交互、缓存、性能与 M0–M5
- [RECORD.md](RECORD.md)：逐阶段构建、测试失败、发现与决定
- [README.md](README.md)：功能、运行、快捷键、缓存、结构、性能与限制
- [AGENTS.md](AGENTS.md)：后续维护约定
- [Screenshot.png](Screenshot.png)：1280×800 主界面截图
- [tests/Lumen.Tests](tests/Lumen.Tests)：17 个文件、33 个测试
- 根 [README.md](../../README.md)、根 [skill](../../.agents/skills/arazor/SKILL.md)：Lumen 链接及自绘/Effect/窗口清理补充
- `src/` 未修改；Lumen 未提交
