# FlowDeck 实装记录

本文件按里程碑记录 FlowDeck 的实现结果、构建与测试、失败与修复、Arazor 问题和设计决定，供最终回溯与复盘使用。产品与技术规格见 [SPEC.md](SPEC.md)。

## M0 工程

- 状态：完成（2026-12-16 约 22:50–22:51）
- 内容：`samples/FlowDeck` 工程、`App`/`Program`/`MainWindow`、最小 `MainView.arazor`、xUnit v3 + Avalonia.Headless 测试工程、skill 副本、`AGENTS.md`、`SPEC.md`。
- 设计决定：示例直接 `ProjectReference` 引用 `src/Arazor.Runtime` 与 `src/Arazor.Generator`，不引用发布版 NuGet；目的是发现 Arazor 问题时同一 checkout 即可修复和验证。后续可用 `pack/nuget.sh` 单独验证发布包。
- 构建：`dotnet build samples/FlowDeck/FlowDeck.csproj`，0 警告、0 错误。
- 测试：`dotnet test samples/FlowDeck/tests/FlowDeck.Tests/FlowDeck.Tests.csproj`，1/1 通过（窗口打开与标题冒烟）。
- Arazor 问题：无。

## M1 数据与只读看板

- 状态：完成（2026-12-16 约 22:51–22:53）
- 内容：不可变 `Workspace`/`Board`/`BoardColumn`/`BoardCard` 记录、`BoardOps` 纯函数（看板/列/卡片增删改、列内/跨列移动、方向移动）、默认三列看板、只读看板视图、嵌套 `@foreach` + `@key`、卡片/列计数。
- 构建：1 次失败、2 条错误：`IReadOnlyList<T>` 没有 `CopyTo(Array, int)` 重载（`CS1501`），改为 `for` 复制后通过；最终 0 警告 0 错误。
- 测试：2 次运行、共 11 个用例通过（8 个模型纯函数用例、第 2 个 headless 视图用例、1 个既有冒烟）。首次运行 2 个失败：
  - 一个测试自己把“未知列 ID 的无操作”写成了“删除后检查卡片集合”，修正断言；
  - 另一个测试假设“同列卡片换序后 `@key` 复用卡片控件”，实际没有复用。
- Arazor 发现（不是确定 bug，但影响应用写法）：`ForEachSlot` 只有在 `@key` 相同 **且** 行数据 `Equals` 时才复用行。FlowDeck 用不可变 record 替换整个 `Workspace`，外层列 record 里的 `Cards` 列表引用一变，列 record 就不相等，于是列行重建，里面的卡片行也随之重建。测试改为观察“另一个未变化的列里的卡片行”仍在复用；其余列在 workspace 替换时按设计重建。后续键盘移动后的焦点恢复因此按卡片 Id 重新查找控件，而不能依赖原控件存活。
- 设计决定：视图不直接绑定嵌套对象属性；所有修改靠 `BoardOps` 返回新 `Workspace` 并整体替换一个 `[State]`，与 SnippetVault 的 `ReactiveList` 路线形成对照。

## M2 编辑与持久化

- 状态：完成（2026-12-16 约 22:53–22:56）
- 内容：`FlowDeckStore`（异步加载、原子异步写入、同步关闭刷盘、读写共用写闸门、损坏文件备份、源生成 JSON 上下文）、三个弹窗（卡片编辑/文本输入/删除确认）、卡片与列的增删改、加载/保存状态、窗口关闭刷盘、测试基础设施改为每个测试使用独立 `FLOWDECK_DATA` 并等待初始加载。
- 构建：应用工程 1 次失败、1 条错误：绑定 `Foreground` 时 `@(_saveFailed ? "#F87171" : "#94A3B8")` 是 `string` 不能隐式转成 `IBrush`，改为 `[Derived] IBrush SaveStatusBrush` 后通过；测试工程 1 次编译失败：缺少 `using Avalonia` 导致 `Point` 与 `TranslatePoint` 不可见。最终 0 警告 0 错误。
- 测试：21/21 通过。第一次运行 2 个失败：列删除确认文案的测试预期写错；未知版本被统一包装成“数据文件损坏”，错误里没有版本原因，随后把底层异常消息包含进备份提示。
- 测试覆盖：卡片新建（空标题校验、标题去空白、备注）、编辑、删除确认；列新建/重命名/删除；重新打开后数据恢复；窗口关闭同步刷盘；损坏文件备份后继续编辑；目标路径是目录时保存失败，内存数据保留，删除冲突目录后下一次修改重试成功；Esc 关闭卡片编辑和文本输入弹窗。
- Arazor 发现：无框架缺陷。`@autofocus`、`@onKeyDown` 弹窗键盘处理、`KeyboardNavigation.TabNavigation="Cycle"` 的手写事件委托、`@bind-Text` 到弹窗本地 `[State]` 都按预期工作；事件处理器零参数 Lambda（`@onPointerReleased` 打开编辑弹窗）也能编译和触发。
- 未自动化：初始加载太快，无法在测试里稳定停在加载态验证“加载期间禁止编辑”；实现上加载时整个主 Grid `IsEnabled=false` 并有遮罩。此项在最终复盘保留为验证空白。
- 设计决定：保存采用“单保存循环 + 每次提交取最新快照，保存失败就停下，下一次提交重试”；关闭时取消尚未落盘的保存并同步写最新快照，依靠 store 的写闸门避免旧快照反超。加载失败若得到默认工作区，保存状态显示“未保存”，避免在错误恢复后误报。

## M3 拖拽与键盘

- 状态：完成（2026-12-16 约 22:56–22:59）
- 内容：卡片根 `Border` 上接入 `PointerPressed/Moved/Released/CaptureLost`、指针捕获、4px 拖拽阈值、拖拽浮层、插入指示线、目标列高亮、列内/跨列移动、落点索引计算、Esc/列外/捕获丢失取消、按钮在拖拽中禁用；卡片键盘 `Enter` 编辑、`Delete` 删除确认、`Ctrl/⌘ + 方向键` 移动，移动后按卡片 Id 恢复焦点。
- 构建：2 次失败、各 1 条错误：Avalonia 的移动事件参数是 `PointerEventArgs`（没有 `PointerMovedEventArgs`）；`Point - Point` 没有 `.Length`，改为手动 `dx/dy` 阈值判断。最终 0 警告 0 错误。
- 测试：29/29 通过。首次运行 3 个失败：键盘跨列测试预期写错（从索引 1 移到相邻列的索引 1，应在目标列已有卡片之后，而不是最前）；拖拽结束后浮层检查的是子 `Border.IsVisible`，实际由外层 `Canvas.IsVisible` 隐藏，改为 `IsEffectivelyVisible`。新增拖拽向上重排测试后通过。
- 测试覆盖：同列拖到末尾、跨列插入、拖拽期间浮层/指示线/高亮/按钮禁用、Esc 取消、列外释放取消、`Ctrl+方向键` 列内和跨列移动及焦点恢复、`Enter` 打开编辑、`Delete` 打开确认。
- Arazor 发现：Avalonia 指针捕获在 headless 下可用，捕获后的 `PointerMoved/Released` 会送到卡片控件；用 `InputHitTest` + 视觉树祖先 + `Tag` 找目标列、用视觉树卡片坐标算落点索引没有遇到 Arazor 运行时问题。不可变工作区替换导致卡片控件重建，键盘移动后焦点必须用 `Dispatcher.UIThread.Post(..., Background)` 按卡片 Id 再找回控件；这一恢复方式在测试中稳定。
- 未自动化：指针捕获丢失（例如窗口失焦）路径没有模拟；同一位置落点的 UI no-op 依赖 `BoardOps` 单元测试。拖拽不做自动滚动，列内卡片过多时需先滚动到目标区域。
- 设计决定：拖拽过程中不替换工作区，松手才提交一次；拖拽状态（卡片 Id、浮层位置、目标列、落点）使用普通字段保存，只有浮层/指示线/目标列高亮依赖 `[State]`，避免每次指针移动都重跑卡片列表的绑定。`IsDragging` 由 `[Derived]` 计算，按钮使用它禁用。

## M4 撤销/搜索/自动保存

- 状态：完成（2026-12-16 约 22:59–23:02）
- 内容：`UndoHistory`（100 条容量、新操作清空重做栈）、提交时记录快照、撤销/重做按钮和 `Ctrl/⌘+Z`、`Ctrl/⌘+Shift+Z`、`Ctrl/⌘+Y` 快捷键、标题/备注搜索、过滤计数、无匹配提示、过滤时禁用拖拽和键盘移动但保留点击编辑、Ctrl/Cmd+F 聚焦搜索框；自动保存改为 300ms 防抖，保存循环继续串行化并与关闭刷盘配合。
- 构建：本轮实现首次构建即通过，0 警告 0 错误；新增测试第一次全量运行时 1 个失败：过滤测试把目标列原有卡片 Gamma 误断言为空集合，属于测试预期错误，已修正。
- 测试：37/37 通过，约 12 秒（防抖使带保存的用例变慢）。覆盖：撤销/重做按钮走查卡片与列的多步操作、新操作清空重做栈、撤销/重做快捷键、搜索标题/备注大小写不敏感、搜索计数、无匹配空状态、过滤时拖拽/键盘禁用但点击仍可编辑、搜索框聚焦时 Ctrl+Z 不撤销工作区、保存失败后重试仍通过、连续快速编辑后磁盘是最终快照、store 并发两次保存时后一次获胜。
- 发现并修复的应用层问题：过滤状态下拖拽卡片会进入“按下—移动—松开”，因为拖拽被禁用、松开被误当作点击而打开编辑弹窗。增加 `_pressMoved`，移动超过阈值后无论是否真的开始拖拽都不再触发点击编辑。
- Arazor 发现：无框架缺陷。`TextBox` 的 `@ref`、`@bind-Text` 到 `[State]`、程序化改 `Text` 后的重新过滤、`@if` 空状态叠加层、按钮 `IsEnabled` 绑定都由编译期绑定驱动；窗口级 `KeyDown` 能看到卡片/按钮上的组合键，焦点在 `TextBox` 时需要在应用层跳过来避免抢占文本撤销。
- 验证边界：没有断言“防抖期间不写盘”的精确调用次数，时间相关的严格测试未做；通过最终快照、关闭刷盘和 store 写闸门测试覆盖了防抖后正确性与串行性。撤销历史只覆盖工作区数据，不恢复当前看板、搜索词、焦点或弹窗。
- 设计决定：撤销/重做通过整体替换 `[State] Workspace` 实现，按钮可用性用两个 `[State]` 布尔值显式更新；搜索文本不进历史、不落盘；过滤状态下禁用新增卡片按钮，编辑与删除仍允许。

## M5 多板与收尾

- 状态：完成（2026-12-16 约 23:02–23:10）
- 内容：第二行看板页签和多看板 CRUD（新建、切换、重命名、删除；至少保留一个看板；切换清空搜索并保存当前看板；撤销删板后当前看板回退）；卡片右键菜单（C# 构造 `ContextMenu`，含编辑/删除）；看板/卡片/列空状态收尾；240 张卡片性能探针；截图测试；NativeAOT 发布；README、AGENTS、SPEC、根 README 和 skill 更新。
- 构建：最终 `dotnet build samples/FlowDeck/FlowDeck.csproj` 0 警告 0 错误。M5 没有编译失败；新增 BoardTests 时出现 3 条 xUnit2029 分析器警告（`Assert.Empty` 检查不存在元素），改成 `Assert.DoesNotContain` 后消除。
- 测试：新增多看板、性能、截图、右键菜单测试后，最终 FlowDeck 43/43 通过（Debug、Avalonia.Headless + Skia，约 16 秒）；Arazor 仓库测试 549/549 通过（约 19 秒）。M5 新增测试首轮均通过，没有再出现失败用例。
- 性能探针（本机 Debug/headless/macOS arm64，3 列 × 80 张卡片）：加载渲染 74 ms、创建 240 个卡片控件；过滤到 1 张 12 ms；在 80 张卡片的列中移动一张 29 ms（含 UI 重建与焦点恢复）。数字仅为参考。
- NativeAOT：`dotnet publish samples/FlowDeck/FlowDeck.csproj -c Release -r osx-arm64 --self-contained true -p:PublishAot=true` 成功，生成约 17 MB 原生可执行文件；用独立 `FLOWDECK_DATA` 启动后存活 3 秒。
- 截图：通过 `FLOWDECK_SCREENSHOT_PATH=.../samples/FlowDeck/Screenshot.png` 运行 `ScreenshotTests` 生成 1280×800 截图，人工检查了标题、看板页签、列、卡片、搜索框和状态栏布局。
- 文档：根 [README.md](../../README.md) 增加 FlowDeck 的 AOT/测试示例链接，并在 `@foreach` 一节写明“key 与行数据都相等才复用”的边界；根 [.agents/skills/arazor/SKILL.md](../../.agents/skills/arazor/SKILL.md) 同步，FlowDeck 的 skill 副本已同步。SnippetVault 自己的 skill 副本未改。
- Arazor 发现：本轮没有需要修改 `src/` 的框架 bug；多看板键控页签、卡片右键菜单的 C# 构造、`ContextMenu="@..."` 属性赋值、看板切换后的 `[State]` 派生更新都按预期工作。M1 记录的键控行复用条件仍然是本次最重要的框架交互发现，已写入根 README 与 skill。
- 未自动化/已知限制：右键菜单 popup 的真实弹出未在 headless 中模拟（测试直接触发菜单项回调）；拖拽自动滚动、触摸和外部文件拖入未实现；加载态禁止编辑、指针捕获丢失（失焦）路径没有自动化；卡片列表不虚拟化；Windows/Linux 未在当前环境验证。
