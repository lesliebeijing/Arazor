# Branch × Arazor 试水复盘

- 日期：2026-12-17（Asia/Shanghai）
- 范围：Branch M0–M5（第四个独立示例，不含 `src/` 改动）
- 代码位置：`samples/Branch`
- 技术栈：.NET 10、Arazor 仓库当前源码、Avalonia 12.2.1、Fluent 主题
- 依据：[SPEC.md](SPEC.md)、[RECORD.md](RECORD.md)、最终构建/测试/发布结果、性能探针

> 结论先行：Branch 补上了仓库样本里最后一块大的未覆盖面——**递归组件与 keyed 子树生命周期**。
> 本轮仍然没有发现需要修改 Arazor 运行时或生成器的 bug；48 个 Branch 测试和 549 个 Arazor 测试通过，NativeAOT 成功。

## 1. 结论

- **M0–M5 全部完成**。应用代码 13 个文件、1507 行，其中 `.arazor` 737 行、C# 770 行；测试 15 个文件、1448 行、48 个测试。
- **最终验证**：`dotnet build` 0 警告 0 错误；Branch 48/48；Arazor 549/549；NativeAOT 约 17 MB、启动存活 3 秒并写出示例文档。
- **核心发现**：自引用 `.arazor` 组件可编译可渲染；`@key` 在递归组件标签上可用；同级插入和 `ReactiveList.Move` 会保留未改动的组件实例；折叠/删除/切换文档会触发子树 `OnUnmount`。
- **深度/体积**：100 层深链、500/1000 节点测试均通过。1000 节点打开约 1.32 秒、7166 个控件；不虚拟化的成本已量化。
- **没有改 `src/`**，没有新增 `tests/Arazor.Tests` 回归；没有 ARZ 诊断，也没有运行时框架异常。
- **文档更新**：根 README 和 skill 增加了 Branch 链接、递归组件说明，以及 headless 测试驱动不推进 `DispatcherTimer` 的警告。
- **skill 评分 8.5/10**；AI 自评整体约 8.7/10。主要限制是真实桌面/平台覆盖和 Avalonia.Headless 时钟。
- 本轮没有提交或推送；改动为 `samples/Branch`、根 README 和根 skill。

## 2. 时间与规模

时间按工具时间戳粗计，包含模型分析、工具操作和失败修正。

| 阶段 | 时间（约） | 结果 |
|---|---|---|
| M0 工程与递归探针 | 13:05–13:06 | 脚手架、测试工程、SPEC、最小自引用组件 |
| M1 静态递归树 | 13:06–13:08 | 模型/session/store、递归 `OutlineNodeView`、展开/折叠、选中 |
| M2 编辑与键盘 | 13:08–13:10 | 工具栏、Indent/Outdent/Move/Delete、FocusRequested、键盘、确认框 |
| M3 文件 | 13:10–13:14 | 自动保存、手动保存、打开/新建、损坏文件备份、窗口快捷键 |
| M4 深度与生命周期 | 13:14–13:16 | keyed 复用、子树卸载、100 层/1000 节点、保存失败/空文档 |
| M5 收尾 | 13:16–约 13:23 | 截图、AOT、文档、根 README/skill、最终验证 |

- M0–M5 粗计约 **18 分钟**。
- 应用代码：`.arazor` 737 行、C# 770 行，共 **1507 行**。
- 测试：15 个文件、**1448 行**、**48 个测试**。
- 测试数变化：M0 2 → M1 12 → M2 28 → M3 38 → M4 47 → M5 48。

## 3. 构建、测试与失败

### 3.1 编译

应用工程没有编译失败；测试工程只有 M0 的 1 次构建失败：

| 阶段 | 工程 | 诊断 | 原因与修复 |
|---|---|---|---|
| M0 | Branch.Tests | 2 × `CS0246` | `RecursionProbeTests` 缺少 `using Branch.Components;`；补上即通过 |

离线还原可能显示 `NU1900` 审计警告；使用 `-p:NuGetAudit=false` 后 0 警告。没有 ARZ 诊断。

### 3.2 运行时测试失败

没有最终留下的失败用例；过程中有 6 个失败测试运行，全部是测试夹具或测试驱动问题，不是 Arazor：

| 阶段 | 失败数 | 原因与修复 |
|---|---:|---|
| M1 | 3 | 测试用保存前的节点对象与新加载的节点做 `Assert.Same`；且当时挂载计数器还没实现。改用加载后的 session 节点，并在节点组件加 `OnMount`/`OnUnmount` 计数 |
| M2 | 2 | 测试把 Chain 的所有节点都当成了 root；Alt+Down 的期望下标写成 3（实际最大 2）。只传根、改正下标 |
| M3 | 1 | 自动保存测试超时：`DispatcherTimer` 在 headless 的 `RunJobs` + `ForceRenderTimerTick` 驱动下没有 Tick。把去抖改为 `Task.Delay(600)` + `Dispatcher.UIThread.Post` 后通过 |

另外，在 M3 调试期间尝试用临时 `AutosaveDebugTests` 时出现过一次属性重命名导致的测试编译错误；该临时文件已删除，不属于最终工程。截图阶段的 TextBox 蓝色焦点边框是视觉调整（多次尝试后定位到模板 `PART_BorderElement`），不是测试失败。

### 3.3 最终验证

- `dotnet build samples/Branch/Branch.csproj -p:NuGetAudit=false`：0 警告、0 错误。
- `dotnet test samples/Branch/tests/Branch.Tests/Branch.Tests.csproj -p:NuGetAudit=false`：**48/48**，约 5 秒。
- `dotnet test tests/Arazor.Tests -p:NuGetAudit=false`：**549/549**，约 20 秒。
- NativeAOT：macOS arm64 发布成功，17 MB；用临时 `BRANCH_DOCUMENT` 启动存活 3 秒，写出 `outline.branch.json`。
- 截图测试生成 1100×760 [Screenshot.png](Screenshot.png)，并人工检查了层级、选中行、工具栏和状态栏。

### 3.4 性能

本机 Debug、Avalonia.Headless、macOS arm64；时间包含窗口显示/布局/渲染等待，控件数为逻辑可视树的 `Control` 数。

| 场景 | 打开 | 操作 | 规模 |
|---|---:|---|---|
| 100 层深链 | 129 ms | 折叠 28 ms；展开 184 ms | 100 个视图，1043 个控件 |
| 500 节点（20 顶层 × 24 子项） | 1042 ms | 全部折叠 194 ms | 500 个视图，3606 个控件 |
| 1000 节点（40 顶层 × 24 子项） | 1323 ms | 全部折叠 224 ms | 1000 个视图，7166 个控件 |
| 标题修改 → 自动保存落盘 | — | 613 ms | 包含 600 ms 去抖 |

数字只作趋势参考。递归树不虚拟化，展开的每个节点都是真实组件与多个控件；500–1000 节点的 1 秒级打开时间符合这个选择。典型个人大纲远小于 1000 个展开节点。

## 4. Arazor 发现

### 4.1 递归组件可以工作

这是本轮最重要的正结果，也是之前 README/skill/demo/测试都没有覆盖的路径：

- `.arazor` 组件在自己的标记里写自己的标签能编译、能渲染；100 层深链无栈溢出。
- 递归行 `@key="child.Id"` 有效：
  - 同级插入新节点时，原有 keyed 组件实例保持同一对象，`NodeViewsMounted` 只增加新节点数；
  - `ReactiveList.Move` 移动节点后实例不变；
  - 跨父列表移动（Indent/Outdent）会重建被移动组件，`FocusRequested` 能让新实例重新获得焦点；
  - 折叠/展开分别触发子树组件的 `OnUnmount` / `OnMount`；
  - 切换文档时旧 session 的所有视图都卸载，`LiveNodeViews` 归零。
- `@key` 在递归组件标签上直接使用就能工作，不需要额外包装。生成代码在 100 层和 1000 节点规模下没有 ARZ 诊断。

结论：没有需要修改 Arazor 运行时/生成器的 bug；这些场景已经加入 Branch 的回归测试。

### 4.2 其他验证到的 Arazor/环境行为

- `@bind-Text` 直接绑定 Signal-backed 模型属性正常；标题框每次输入能把模型标脏并触发 600ms 自动保存。
- TextBox 的 `@onKeyDown` 能截获 Enter、Tab、Shift+Tab、Alt+↑/↓；`@autofocus` 对话框、Esc/遮罩取消/确认流程正常。
- `FocusRequested` + `[Effect]` + `Dispatcher.UIThread.Post` 比在变更方法里立即 `Focus()` 更可靠，能等目标组件真正进入视觉树。
- Avalonia.Headless 的测试驱动不会推进 `DispatcherTimer`（即使调用 `ForceRenderTimerTick`）；自动保存改用 `Task.Delay` + `Dispatcher.UIThread.Post`。这不是 Arazor 或应用 bug，而是测试驱动限制；已写入根 README/skill。
- `System.Text.Json` 默认 MaxDepth=64，100 层大纲需要显式提高源生成 options 的 MaxDepth；这是 .NET 限制，不是 Arazor。
- 根组件 `OnUnmount` 在窗口关闭时不触发，Branch 仍通过 `Window.Closing` 刷新保存；这条旧提醒继续有效。
- Fluent TextBox 的焦点蓝边来自模板内的 `Border#PART_BorderElement`，不是 `FocusAdorner`；在 `.node-title` 的模板选择器里设透明即可。它是样式实现细节，不是框架问题。

### 4.3 没有新框架 bug 的意义

连续三个真实应用（FlowDeck、LogLens、Branch）都没有再触发运行时/生成器缺陷，而 Branch 这一次覆盖的是完全没测过的递归组件路径。它说明 Arazor 的“一个 `.arazor` 文件就是一个普通 Avalonia 组件类”模型在递归组合上成立，而不只是普通列表能跑。

这同时也说明下一轮要发现新 bug，需要把方向从“普通组件的布局/列表/异步”转向仍未被样本覆盖的部分：自绘/动画、多窗口、原生集成、富文本和内联元素、DataGrid/表格、不同平台。

## 5. skill 与 AI 自评

**skill 评分：8.5/10。**

有效覆盖：

- 组件、`[State]`、`[Derived]`、`[Effect]`、`@bind`、`@ref`、事件、`@template`、`@foreach`/`@key`、弹窗和测试；
- 从之前项目补过的 `Rx.Batch`/`Rx.Untracked`、窗口关闭边界、headless 测试和 NativeAOT。

本轮暴露并补上的差距：

- 没有讲递归组件：现在 skill 明确组件可以自引用，keyed 递归行的复用/卸载边界，以及展开状态应放模型；
- 没有讲 headless 测试驱动不推进 `DispatcherTimer`：现在已注明，建议用 `Task.Delay` + `Dispatcher.UIThread.Post`；
- 根 README 增加了递归组件段落和 Branch 的 AOT/测试示例链接。

仍然缺少：

- 真实桌面（窗口动画、系统 IME、屏幕阅读器、窗口缩放）的覆盖；
- Windows/Linux 的真实运行；
- 自绘控件、动画、多窗口、托盘/全局热键等系统层配方；
- 长时运行/内存增长和树虚拟化的可重复测量；
- TextBlock 内联富文本、动态图片、DataGrid 等已知限制的实际解决方案。

### AI 自评

| 维度 | 评分 | 说明 |
|---|---:|---|
| Arazor 语法与递归组合 | 9/10 | 递归、keyed、焦点、卸载都一次做对，无 ARZ 诊断 |
| 异步与生命周期 | 8.5/10 | 去抖、保存、窗口关闭、session 切换都稳定；headless 时钟限制需绕开 |
| 响应式与性能 | 8.5/10 | 100 层细长树与 1000 节点可跑；无虚拟化的真实成本已量化 |
| 测试与验证 | 8.5/10 | 48 个测试、真实文件和性能探针；真实桌面/平台仍空白 |
| 自主交付 | 8.8/10 | SPEC、五阶段、记录、AOT、截图和复盘完整 |
| **整体** | **约 8.7/10** | 递归组件这一核心目标完整达成，没有框架缺陷可修 |

一句话：**Arazor 已经能支撑递归组件构成的真正层级编辑器；Branch 证明了组合模型，不用再依赖压平和虚拟化样板。下一步该去原生/渲染/平台层找边界了。**

## 6. 下一步建议

1. **Lumen — 本地图片浏览器**：自绘缩放/平移、异步缩略图、动态 Image 源、多窗口。它覆盖真正的视觉渲染和多窗口，也能压测图片绑定。
2. **Inkstone — Markdown/富文本笔记**：会迫使处理 TextBlock 内联内容、链接、动态图片等已知限制。
3. **PulseBoard — 系统/指标仪表盘**：自绘图表、动画、可能托盘/多窗口；平台数据源要做抽象。
4. 任何下一步之前，最好先在 Windows/Linux 和一个真实桌面运行 Branch 的长时场景，补平台空白。

我倾向 **Lumen** 或 **富文本项目**：Branch 已经把组件递归证明完，继续在普通控件树里找 bug 的边际收益降低了。

## 7. 产物清单

- [SPEC.md](SPEC.md)：目标、数据、交互、性能与 M0–M5
- [RECORD.md](RECORD.md)：逐阶段构建、测试、失败、发现与决定
- [README.md](README.md)：运行、快捷键、文件格式、测试、性能与设计
- [AGENTS.md](AGENTS.md)：后续维护约定
- [Screenshot.png](Screenshot.png)：1100×760 主界面截图
- [tests/Branch.Tests](tests/Branch.Tests)：15 个文件、48 个测试
- 根 [README.md](../../README.md)、根 [skill](../../.agents/skills/arazor/SKILL.md)：Branch 链接、递归组件说明、headless timer 提醒
- `src/` 未修改；Branch 未提交
