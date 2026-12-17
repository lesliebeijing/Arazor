# Inkstone RECORD

## M0 工程、内联与图片探针

- 状态：完成（2026-12-17 约 17:43–17:54）
- SPEC 先行：先写完整 [SPEC.md](SPEC.md)，再建立工程和做探针。
- 工程：`Inkstone.csproj`（net10.0，直接引用 `Arazor.Runtime` / `Arazor.Generator`）、`Program`/`App`/`MainWindow`/`MainView` 脚手架，`tests/Inkstone.Tests`（Avalonia.Headless.XUnit）和 `InlineProbe.arazor`。
- **内联探针**：`<TextBlock><Run .../><Bold .../><LineBreak/><Italic><Span .../></Italic></TextBlock>` 初始是 4 条 `ARZ0002: 该控件只能包含文本和 @表达式`（TextBlock 只能走旧 Text 路径；Bold/Span 的内容集合是 Inline，不是 Control）。确认这是路线图 #2 的缺口。
- **实现的 Arazor 变更**：
  - `ArzKind.Inlines`；`ArzBinder` 认识 `Avalonia.Controls.Documents.Inline` 及其子类，`Span/Bold/Italic/Underline` 的 Inlines 内容进入新 kind；`TextBlock` 有 Text 属性时仍保持旧 Text 路径。
  - `Emitter` 在 TextBlock 有 inline 子元素时生成 `InlineCollection.Add`；对 `Inlines` 容器递归生成；文本段包成 `Run`（静态 Text 或表达式 effect）；不支持 inline 控制流/子控件时给出 `ARZ0002` 诊断；`Text` 属性和 inline 子内容同时使用也诊断。
  - 修正探针语法：`Bold`/`Span` 没有 `Text` 属性，必须写 `<Bold><Run Text="粗体" /></Bold>` 或文本内容；用 `Bold Text=` 会产生 `ARZ0006`。
- **动态图片探针**：`<Image Source="@_path" />` 初始是 `CS0029`（string → IImage）。已实现：
  - `ArazorRuntime.ToImageSource(IImage?, Assembly)`（透传）和 `ToImageSource(string?, Assembly)`（动态路径 / null→null）；
  - emitter 只在目标属性类型是 `IImage` **且**绑定表达式经 speculative 类型分析为 `string` 时包 `ToImageSource(...)`；`IImage`/Bitmap 表达式（如现有 `LoadImage(...)`）保持原代码不包；
  - `LoadImage` 的 `/...` 原来是资源；动态绝对文件路径（macOS `/Users/...`）需要先 `File.Exists` 再按磁盘文件读取，否则会被当成 avares 资源。已在 `ToImageSource(string)` 处理，并保留 `/Assets/...` 资源的回退。
- **框架测试**：新增 5 个（generator inline 2、inline 运行时 1、dynamic image generator 1、dynamic image 运行时 1）；新 fixtures `InlineText.arazor`、`ImageStringSource.arazor`。全量 Arazor **554/554**，Lumen **33/33**。
- 构建：Inkstone 0 警告 0 错误；首轮测试期望值修正：Arazor 解析器会 trim 字面量属性（`Text=" "` → 空）和去掉结构节点间的纯空白；测试改为不依赖这些空白。`InlineText` 初版 `Name` 属性触发 `CS0108`（隐藏 `StyledElement.Name`），改名 `Word`。
- 动态图片的初次实现把**所有** `IImage` 绑定表达式都包进 `ToImageSource`，导致既有 generator 测试 `Implicit_expressions_may_start_with_a_global_qualifier` 失败（它期望原样的 `LoadImage(Path, typeof(Host).Assembly)` 代码）。改用 `ArzBinder.IsStringExpression` 做 speculative 类型判断：仅当目标属性是 `IImage` 且表达式确为 `string` 时包装；`IImage`/`Bitmap` 表达式保持原代码，之后全量通过。
- Arazor 发现：`Bold`/`Span` 等 inline 容器是 `Inline` 而非 `Control`，不能用 Controls 的 ChildList；inline 文本是构建期静态内容，运行时 Markdown 的任意 inline 列表仍需 C# `InlineCollection` 构造。动态图片绑定可用，但 `LoadImage` 是同步解码并永久缓存；长文档预览的图片应走应用自己的异步 Bitmap 加载。
- 报告文件：[SPEC.md](SPEC.md) 已写；下一步 M1 写 Markdown 模型/解析器和编辑界面。

## M1 Markdown 模型、解析器和编辑界面

- 状态：完成（2026-12-17 约 17:54–17:59）
- 内容：`Models/MarkdownModels.cs`（Heading/Paragraph/Code/Quote/List/Rule/Image block 与 Text/Strong/Emphasis/CodeSpan/Link/ImageInline/HardBreak inline）；`Services/MarkdownParser.cs` 手写子集解析器：标题、段落、软/硬换行、列表、引用、围栏代码（未闭合到文末）、水平线、块/内联图片、粗体/斜体/行内代码/链接/转义、错误降级、CRLF/BOM 归一化、相对图片路径解析；`MainView` 两栏编辑/预览、纸张主题、状态栏、格式工具条、空状态静态 inline 文案。
- 测试：新增解析器 5 个（块、inline、换行、图片路径、BOM/CRLF/未闭合围栏）；Inkstone 测试 2 → 7（parser 5 + smoke + probe）。
- 失败/修正：解析器测试最初对 inlines 的索引预期差一个空格文本节点（用类型查找代替）；未配对定界符测试的输入太复杂，换成明确的 `**open `unfinished`。构建时发现 MainView 缺 `@using System.Text`（`UTF8Encoding`）。
- Arazor 发现：`@if (Block is MdHeading heading)` 的模式变量不会进入内联属性表达式的生成作用域（`CS0103: heading`）；在 Arazor 里需要改用 `((MdHeading)Block).X` 或把选择放进方法/派生属性。组件子类上的 `[Param] FontSize/FontWeight/Foreground/FontFamily/Content` 会隐藏继承成员并产生 CS0108；参数名应避开这些常见 Control 属性。`ArazorComponent` 是 ContentControl，`Content` 是根子控件。

## M2 富文本预览与图片

- 状态：完成（2026-12-17 约 17:59–18:01）
- 内容：`Services/InlineRenderer.cs` 把运行时 Markdown inline 树用 C# `InlineCollection` / `Run` / `Span` 构造（加粗 Span、斜体 Span、行内代码等宽/背景、链接强调色下划线、inline 图片占位）；`Components/InlineText.arazor`（SelectableTextBlock + Effect 重建）；`Components/MarkdownBlockView.arazor`（标题字号/衬线、段落、代码卡、引用、列表、图片/水平线分支）；`Components/MarkdownImageBlock.arazor`（异步 Bitmap、加载占位、错误卡、远程/未保存相对路径错误、路径切换重载、卸载/关窗释放）。
- 测试：AppUiTests 3（环境文件加载+实时编辑预览、空态 native inline、格式按钮选区）；图片 4（相对成功/移除释放、缺失/远程/未保存错误、关窗清理、路径切换重载）；截图测试 1（在 M5 正式生成）。
- 失败/修正：`InlineText` 以中文语义命名参数导致 6 条 CS0108；改为 `Size/Weight/Italic/Ink/Family/Line/Markdown`。`MarkdownImageBlock` 的多个顶层 `@if` 分支触发 ARZ0003「模板根节点必须是单个元素」；用 `<StackPanel>` 包住。截图初版编辑框有 Fluent 蓝色焦点边框（`FocusAdorner=null` 不够）；通过 `TextBox.editor` 模板里 `PART_BorderElement` 的 Style 去边框解决；另将图片最大高度收到 320 让截图展示更多正文。
- 设计决定：动态 Markdown inline 是运行时数据，因此使用 C# `InlineCollection`，Arazor 静态 inline 语法用于空状态提示；两者渲染结果一致。预览不使用动态 `Image.Source="@string"` 绑定（它同步解码且永久缓存），图片块继续用异步 Bitmap 状态，能取消/释放/切换路径。

## M3 文件与编辑操作

- 状态：完成（2026-12-17 约 18:01–18:03）
- 内容：`PathPromptDialog.arazor`、`ConfirmDialog.arazor`；打开/保存/另存为/新建；dirty（`_markdown != _savedText`）、未保存确认、路径预填；4 MiB 限制、严格 UTF-8、BOM 读/去 BOM 写、CRLF→LF；异步读写 token＋版本、保存串行 SemaphoreSlim、快照写入、失败保留 dirty；Ctrl/Cmd+O/N/S/Shift+S；Esc/Enter 弹窗处理；格式按钮（标题、粗体、斜体、代码、引用、列表、链接、图片）。
- 测试：文件操作 UI 13（提示打开、保存、Ctrl+S/Shift+S、另存为、dirty/new/open 确认、缺路径保留、保存目录错误、超大/非 UTF-8 拒绝、CRLF/BOM 往返、Ctrl+O 弹窗阻断、预填当前路径、Ctrl+S 无路径、启动缺文件）；最终 Inkstone 共 29 个测试。
- 失败/修正：格式按钮首次点击丢选区产生 `# 标题hello`；设置 `ClearSelectionOnLostFocus="False"` 后能拿到原选区。随后 `CaretIndex` 写在 Selection 之后会把选区折叠为光标；调整为先 `Focus()`、再 `CaretIndex`、最后 `SelectionStart/End`，`SelectedText` 恢复为 `hello`。两次 AppUiTests 运行失败，都是这个选区问题。
- Arazor 发现：`TextBox.Text` 的双向绑定是属性变更驱动；点击工具按钮会让 TextBox 失焦，要保留选区需要设置 `ClearSelectionOnLostFocus="False"`；设置 `Editor.Text` 后立刻设置 Selection 会被之后的 UI 更新覆盖，选择操作要 Post 到 UI。`@if` 模式变量在子标记里的作用域问题（见 M1）也影响分支视图的写法。

## M4 边界、生命周期与性能

- 状态：完成（2026-12-17 约 18:03–18:05）
- 内容：补上 `NewDocument` 取消正在进行的打开（避免旧读取覆盖新文档）；缺失启动文件错误；无路径 Ctrl+S 走另存为；空路径验证；当前路径预填；保存快照语义测试；60KB 文档解析/首屏/快速编辑性能；检查并验证图片关闭/切路径/卸载释放；`StopForClose` 遍历逻辑后代强制停止异步图片块（窗口关闭时不依赖子组件 OnUnmount）。
- 测试：最终 Inkstone **30 个**测试通过（约 3 秒）：解析 5、App UI 3、文件操作 14、图片 4、截图 1、性能 1、探针 1、smoke 1。新增保存快照测试（120KB 首次保存期间继续编辑，落盘的是调用时的快照，之后第二次保存才写新文本）。
- 性能（Debug、Avalonia.Headless、macOS arm64）：`MarkdownParser.Parse` 60,041 字符 / 758 个 block 4 ms；从设置 TextBox 文本到预览 758 个 block 完成 590 ms；之后连续 60 次编辑为 2 个 block，无异常/无限增长。60KB 文档里包含标题、粗体、斜体、行内代码和链接，主要是普通文本。
- 失败/修正：没有 M4 首次运行失败。构建 0 警告 0 错误。`PerformanceTests` 在 headless 下新建窗口后计时；首次运行 596 ms，复测 590 ms。
- 未直接覆盖：文件 IO 的物理错误（只测了目录不存在的 preflight 与路径无效）、读取被新打开打断的时序、并发保存的精确顺序；代码用 token + 版本、SemaphoreSlim 和调用时快照处理这些情况，但没有注入慢速 IO 的确定性测试。关闭窗口不做 dirty 拦截（已在 SPEC 限制）。
- Arazor 发现：用 C# `InlineCollection` 构建运行时 Markdown 文本工作正常；`SelectableTextBlock` 加原生 `Span` 样式（粗体/斜体/代码/链接）正常；Image block 的 `Bitmap` Source 绑定与异步加载/释放正常；`GetLogicalDescendants` 能在窗口关闭时找到 Arazor 组件子块强制清理。

## M5 截图、AOT 与收尾

- 状态：完成（2026-12-17 约 18:05–18:12）
- 内容：`ScreenshotTests` 生成 1360×860 [Screenshot.png](Screenshot.png)（`INKSTONE_SCREENSHOT_PATH` 才保存，否则空操作返回）；示例笔记包含标题、引用、粗斜体、图片、列表、代码块、链接、水平线。补齐 [README.md](README.md)、[AGENTS.md](AGENTS.md)、本 RECORD、[RETROSPECTIVE.md](RETROSPECTIVE.md) 和 SPEC 最终验证/验收勾选；根 README 的样例与测试列表、内联元素章节、动态图片语义、已知限制和路线图；根 skill 的内联/图片/模式变量/选区等发现；把根 skill 复制到 `samples/Inkstone/.agents/skills/arazor/SKILL.md`。
- 截图过程中发现并修：Fluent TextBox 的蓝色焦点框（模板 `PART_BorderElement` 去边框）、图片块最大高度 480→320（截图展示更多正文）。`TextBox.editor` 样式单独处理，避免影响路径弹窗。
- 最终验证：
  - `dotnet build samples/Inkstone/Inkstone.csproj -p:NuGetAudit=false`：0 警告 0 错误；
  - `dotnet build Arazor.slnx`：0 警告 0 错误；
  - Inkstone **30/30**（约 3 秒）；Arazor **554/554**（约 20 秒）；Lumen 回归 **33/33**；
  - NativeAOT macOS arm64 约 **18 MB**；临时 `INKSTONE_FILE` 启动存活 3 秒；
  - 代码量：应用 14 个 `.arazor/.cs` 文件、1685 行；测试 11 个 `.cs` 文件、977 行、30 个测试。
- M5 无测试失败；SPEC 8.3 的 11 条验收项全部勾选，SPEC 11 记录了最终验证数字。
- 说明：README 的“30 个测试 / 11 个 cs 文件 / 554 Arazor”在 M5 核对过；早期草稿中的测试数量已修正。
