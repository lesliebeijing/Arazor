# Branch 实现记录

按 `SPEC.md` 的 M0–M5 阶段追加。时间使用 Asia/Shanghai；构建/测试命令均在本机 macOS arm64、.NET 10、Avalonia 12.2.1 下执行。

## M0 工程与递归探针

- 状态：完成（2026-12-17 约 13:05–13:06）
- 内容：`Branch.csproj`、窗口/主题、测试工程、Avalonia.Headless/Skia 入口、`BRANCH_DOCUMENT` 临时路径助手、`TestUi` 基础操作；最小的 `Components/RecursionProbe.arazor` 在自己里面再次写 `<RecursionProbe Depth="@(Depth - 1)" />`；SPEC、AGENTS、README/RECORD 骨架、skill 副本。
- 构建：`dotnet build samples/Branch/Branch.csproj -p:NuGetAudit=false`，0 警告 0 错误；递归自引用组件没有 ARZ 诊断，生成器正常编译。
- 测试：2/2 通过。`Main_window_shows_the_branch_heading` 冒烟；`A_component_can_reference_itself_recursively` 证明 Depth=4 的探针渲染出 `depth 4` 到 `depth 0` 五层和五个 `RecursionProbe` 组件实例。
- 首次测试构建失败 1 次：测试文件缺少 `using Branch.Components;`，2 条 `CS0246`；补 using 后通过。
- Arazor 发现：自引用 `.arazor` 组件在源生成器下**可以编译并递归渲染**；这是本仓库之前没有样例覆盖的路径。暂未发现框架缺陷。

## M1 静态递归树

- 状态：完成（2026-12-17 约 13:06–13:08）
- 内容：`OutlineNode`（Signal 支撑 Title/Expanded/IsSelected、ReactiveList 子节点、Parent 链接）、`OutlineSession`（选择、焦点请求、脏/修订、全部结构操作）、JSON DTO/source-generated context/store、示例大纲；`OutlineNodeView.arazor` 的真正递归组件（在自身内写 `<OutlineNodeView @key="child.Id" ... />`）、展开/折叠按钮、标题 TextBox、选中高亮和子树竖线；`MainView` 的启动加载、递归根列表、空状态、节点/顶层计数、选中路径和加载提示。
- 构建：0 警告 0 错误。`@key` 直接写在自引用组件标签上也编译通过。
- 测试：12/12 通过。新增：模型父子链接/脏与修订；store 往返、缺 id/重复 id 的修复、版本和坏 JSON；四层递归组件与四个 TextBox；折叠后 `OutlineNodeView` 数从 3 → 1、展开回 3；焦点选中与折叠祖先时改选；默认示例大纲有多级和折叠项。
- 首次运行有 3 个 UI 测试失败（不是框架问题）：测试保存后再加载得到的是新节点对象，却拿保存前的对象做 `Assert.Same`；同时测试先断言了还没实现的挂载计数。改用加载后的 session 节点，并在 `OutlineNodeView` 的 `OnMount`/`OnUnmount` 加诊断计数后通过。
- Arazor 发现（重要）：递归组件不只是能编译；折叠节点时其子树组件被释放，`OnUnmount` 确实被调用；展开后重新挂载。`@key` 在递归组件标签上可用。暂未发现需要修 `src/` 的问题。
- 设计决定：节点展开状态放在模型 Signal，不放在组件 `[State]`；折叠再展开不会丢子节点。`LiveNodeViews`、`NodeViewsMounted/Unmounted` 是内置测试诊断，不是产品状态。

## M2 编辑与键盘

- 状态：完成（2026-12-17 约 13:08–13:10）
- 内容：全部节点操作接到工具栏：添加子项/同级/顶层、缩进/反缩进、上移/下移、删除；`FocusRequested` Signal + 组件 `[Effect]` + `Dispatcher.UIThread.Post` 聚焦，避免节点重建时过早 `Focus()`；标题 TextBox 的 Enter/Ctrl+Enter/Tab/Shift+Tab/Alt+↑↓；标题框两向绑定；删除确认 `ConfirmDialog`（标题、子树数量、Esc/取消/确认）；选中驱动的按钮可用性。
- 构建：0 警告 0 错误。
- 测试：28/28 通过。新增模型测试覆盖添加、缩进/反缩进、上下移动、删除选邻居、删除子树、折叠改选、全部展开/折叠、计数/路径/谓词和焦点请求；UI 测试覆盖 Enter/Ctrl+Enter、Tab/Shift+Tab、Alt+↑/↓、标题双向更新、工具栏 enabled 状态与操作、删除确认的 Esc 取消和确认清空。
- 首次运行有 2 个 UI 测试失败（fixture 问题）：一个把 Chain 返回的根和所有子节点都当成了顶层 root；另一个把三个顶层节点的 Alt+Down 目标下标写成 3（最大是 2）。只传根节点、改回下标 2 后通过。
- Arazor 发现：TextBox 的 `@onKeyDown` 可以截获 Enter/Tab/Shift+Tab/Alt+方向键并阻止默认焦点导航；`@bind-Text` 直接绑定到 Signal-backed 模型属性正常；`ConfirmDialog` 的 `@autofocus`、Esc 与遮罩点击正常；node 组件在缩进（跨父列表移动）后被重建时，基于 `FocusRequested` 的延迟聚焦能命中新 TextBox。暂未发现框架缺陷。
- 设计决定：焦点在标题框时 Tab 永远被消费（不缩进就无操作，不做焦点跳转）；新节点/移动/缩进后聚焦并全选新节点标题，标题编辑用 `@bind-Text` 直接写模型；删除前必须确认，当前 v1 不做 undo。

## M3 文件

- 状态：完成（2026-12-17 约 13:10–13:14）
- 内容：浅色 `TextPromptDialog`；顶栏“新建… / 打开… / 保存”；启动时缺失文件创建并保存示例、损坏文件先备份再新建示例；`OutlineDocumentStore.Load/Save` 的版本/坏 JSON/缺失字段规则；打开、新建、保存、自动保存、切换会话时的 flush；保存状态和错误提示；窗口级 `Ctrl/Cmd+S/O/N`；`OutlineDocumentDto.Version` 改为可空以区分“缺失版本”和 1；`MainWindow` 转发键盘事件。
- 构建：0 警告 0 错误。
- 测试：38/38 通过（约 2 秒）。新增 10 个：启动示例保存；600ms 自动保存；保存按钮立即写盘；关闭窗口 flush；打开弹窗切换会先保存旧文件；坏 JSON/不存在路径保留当前会话；新建创建缺失父目录并只有一个根；Ctrl+S 保存 / Ctrl+O 打开弹窗 / Ctrl+N 新建弹窗与重复路径拒绝；启动损坏文件被备份后恢复；缺失 version 被拒绝、缺字段默认值。
- 首次运行 1 个测试失败：自动保存测试在 3 秒内没等到写盘。调查发现 `DispatcherTimer` 在这个 headless 测试所用的 `RunJobs` + `ForceRenderTimerTick` 驱动下没有 Tick（真实桌面的窗口时钟不同）；改用 `Task.Delay(600)` + `Dispatcher.UIThread.Post` 的去抖任务后通过。这不是 Arazor 缺陷，是 Avalonia.Headless 测试驱动的限制；测试助手另加了 `ForceRenderTimerTick(1)` 但真正解决的是去掉 DispatcherTimer。
- Arazor 发现：TextPromptDialog 的 `@autofocus`、Enter/Esc、遮罩取消和窗口级快捷键正常；`@onClick` 打开弹窗、替换 session 后递归树重建正常。暂未发现需要修 `src/` 的问题。
- 设计决定：自动保存是 600ms 的 `Task.Delay` 去抖（不是 DispatcherTimer），用 `_autoSaveDelay` 取消旧任务，在 UI 线程 Post 后同步写 JSON；手动保存/打开/新建/关闭会取消待触发任务并同步 flush。损坏的启动文件用唯一名字 `*.broken-yyyyMMdd-HHmmss` 移动备份；如果连备份都失败，自动保存暂停且不覆盖原文件。

## M4 递归深度与生命周期

- 状态：完成（2026-12-17 约 13:14–13:16）
- 内容：递归专项测试（同级插入、`ReactiveList.Move`、跨父列表移动、会话替换后的旧树卸载）、100 层深链、500/1000 节点、自动保存写盘延迟、空文档、不可写目标、保存失败恢复、删除中间节点后的邻居聚焦。
- 构建：0 警告 0 错误。测试：47/47 通过（约 5–6 秒）。M4 没有失败用例。
- 性能探针（Debug、Avalonia.Headless、macOS arm64；时间含 `TestUi.OpenApp` 的显示/布局/渲染等待；控件数为逻辑可视树里的 `Control` 总数）：
  - 100 层深链：打开 108 ms；折叠根 30 ms（Live views 100 → 1）；展开 171 ms（回 100）；控件数 1043。
  - 500 节点（20 顶层 × 24 子项）：打开 1029 ms；控件 3606；全部折叠 200 ms（Live views 500 → 20）。
  - 1000 节点（40 顶层 × 24 子项）：打开 1344 ms；控件 7166；全部折叠 199 ms（Live views 1000 → 40）。
  - 标题修改到自动保存落盘 637 ms，包含 600 ms 去抖。
- Arazor 发现（重要且为负结果）：
  - 在递归 `OutlineNodeView` 里，keyed 子组件行在**同级插入**新节点时保留原实例；`ReactiveList.Move` 移动节点也保留既有实例，`OutlineNodeView` 的挂载数不增加。
  - 切换文档后旧 session 的全部 3 个节点视图都收到 `OnUnmount`，`LiveNodeViews` 归零；新 session 正常挂载。
  - 100 层递归组件展开路径可渲染，自引用生成代码没有栈溢出或 ARZ 诊断；1000 个组件/约 7166 个控件也能跑。
  - 没有发现需要修改 `src/` 的 Arazor 运行时或生成器缺陷；不需要框架补丁或 `tests/Arazor.Tests` 回归。
- 设计决定：树的递归视图不做虚拟化，500/1000 节点约 1.0/1.3 秒的打开成本记录在案；JSON source generation 设置 `MaxDepth=256`，否则 .NET 默认 64 层深度限制读不了 100 层大纲（这是 System.Text.Json 限制，不是 Arazor）。
- 边界验证：空文档能显示空状态并添加顶层；目标路径是目录时保存返回错误并清理临时文件；自动保存失败后保留 Dirty，移除障碍后点击保存可恢复；删除中间节点确认后选中并聚焦下一个兄弟。

## M5 收尾

- 状态：完成（2026-12-17 约 13:16–13:22）
- 内容：可选 `BRANCH_SCREENSHOT_PATH` 截图测试和 [Screenshot.png](Screenshot.png)（1100×760，选中“键盘操作，不改思路”所在子树）；浅色主题的选中背景；去除 Fluent TextBox 内层蓝边的模板样式；NativeAOT 发布/启动检查；README、AGENTS、SPEC、RETROSPECTIVE；根 README 和 skill 的 Branch 链接、递归组件说明、headless timer 提醒；skill 副本同步。
- 构建：`dotnet build samples/Branch/Branch.csproj -p:NuGetAudit=false`，0 警告 0 错误。
- 测试：最终 Branch **48/48** 通过（约 5 秒）；Arazor 仓库 **549/549** 通过（约 20 秒）。M5 没有失败用例，没有修改 `src/`。
- NativeAOT：macOS arm64 发布成功，约 17 MB；`BRANCH_DOCUMENT` 指向临时路径启动后存活 3 秒，并写出带示例大纲的 `outline.branch.json`（3425 字节）。
- 截图样式：发现 Fluent TextBox 的蓝色焦点边框来自模板内的 `Border#PART_BorderElement`，不是 `FocusAdorner`；新增针对 `.node-title` 的模板选择器把它设为透明/0 厚度。选中状态现在由行背景显示。此调整没有改变键盘/焦点测试结果。
- 最终性能复测：100 层 129 ms（折叠 28/展开 184）；500 节点 1042 ms（全部折叠 194）；1000 节点 1323 ms（全部折叠 224）；自动保存 613 ms（含 600 ms 去抖）。
- 文档补充：根 README 的组件段说明递归组件与 keyed 复用；根 README 测试段和 skill 说明 headless 下 `DispatcherTimer` 不随 `RunJobs`/`ForceRenderTimerTick` Tick，测试去抖要用 `Task.Delay` + `Dispatcher.UIThread.Post`（或被显式驱动的时钟）。
- 未覆盖：真实窗口长时间运行/移动缩放、Windows/Linux 真实桌面、IME、辅助技术、树虚拟化、撤销/重做和富文本。未提交或推送。
