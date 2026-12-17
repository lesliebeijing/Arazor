# Inkstone — 本地 Markdown 富文本笔记 · SPEC

## 0. 状态与定位

- 项目：`samples/Inkstone`，Arazor 的第六个真实试水项目，也是最后一个样例。
- 当前阶段：M0–M5 完成（2026-12-17）；过程见 `RECORD.md`，复盘见 `RETROSPECTIVE.md`。
- 技术栈：.NET 10、仓库当前 Arazor 源码、Avalonia 12.2.1、Fluent 主题 + 自建纸张色样式。
- 项目类型：单文档、本地文件、实时的 Markdown 笔记编辑器。
- 前一个样例是 Lumen（本地图片浏览器）。Inkstone 不再重复虚拟列表和自绘查看器，目标是补上 Arazor 的两块文字能力：**`TextBlock` 内联元素（路线图 #2）** 和 **动态图片路径绑定（路线图 #1，若成本允许）**。

## 1. 目标

### 1.1 研究目标（优先级从高到低）

1. **让 `TextBlock` / `SelectableTextBlock` 等文本控件的标记内联起来**：在 `.arazor` 中直接写 `<Run>`、`<Span>`、`<Bold>`、`<Italic>`、`<Underline>`、`<LineBreak>` 作为文本控件的子内容；同时保持原有 `Text="..."` 写法的代码生成不变。
2. **动态图片路径绑定**：研究 `<Image Source="@stringPath" />` 这种绑定表达式（非 `string` property）能否用编译期生成的辅助调用支持。已实现并由 Arazor 测试覆盖；Markdown 图片块因为需要异步、取消和释放，仍使用 Bitmap 状态属性加载，不硬绕（见 4.3）。
3. 用实际的 Markdown 笔记应用验证语法、即时预览和文件编辑的配合，而不是只写单元探针。

### 1.2 产品目标

- 一个能用的本地 Markdown 笔记编辑器：打开 `.md` / `.markdown` / `.txt` 文件，在左侧编辑 Markdown，右侧即时看到富文本预览；
- 支持标题、段落、强调、行内代码、代码块、列表、引用、水平线、链接和本地图片；
- 打开、保存、另存为、新建、未保存标记；
- 一个干净的“纸张/墨”界面，包含编辑器与预览两栏、状态栏、格式快捷键和少量可点击的格式按钮；
- 可测、可 NativeAOT、可截图。

### 1.3 非目标

- 不做 WYSIWYG 富文本编辑，右侧预览只读（允许选择、复制文字）；
- 不做完整 CommonMark：表格、脚注、任务列表、嵌套列表、引用内嵌套块、HTML、LaTeX、自动链接、引用式链接、智能标点不进入 v1；
- 不做文件树、多标签页、最近文件、云同步、图床、导出 PDF/HTML、自动保存、版本历史；
- 不编辑图片、不缩放/拖动图案、不放视频；
- 不在本轮处理 Windows/Linux 真实桌面、系统 IME、辅助技术、内置文件选择器（路径输入即可）。

## 2. 体验与布局

### 2.1 主窗口

- 标题：`Inkstone`；初始大小约 1360×860，最小 1040×680。
- 暖纸色背景（`#F5F0E6` 类），墨色正文（`#29241E` 类），赤陶/铜色强调；深色窗口都读到这一组自定义样式。
- 顶部栏：
  - 左侧品牌 `Inkstone`（衬线、较大）和小字“本地 Markdown 笔记”；
  - 右侧操作：`新建`、`打开…`、`保存`、`另存为…`；
  - 中间显示当前文件名或“未命名笔记”，旁边有不显眼的未保存圆点。
- 主体两栏：
  - 左侧源编辑区，约占 44%，有 `MARKDOWN` 小标题、行数、编辑框；
  - 右侧预览区，约占 56%，独立纵向滚动，背景略亮，内容有阅读宽度留白；
  - 中间一条 1px 的墨线/间隔，不做拖拽改变宽度（固定比例）；
  - 左栏顶部有一行“插入：”格式按钮：`标题`、`粗体`、`斜体`、`代码`、`引用`、`列表`、`链接`、`图片`。点击对当前选区做可预测的 Markdown 包装或插入。
- 底部状态栏：文件名/路径（截断）、`字数`、`字符数`、`行数`、未保存/已保存、当前异常提示。
- 焦点在编辑器时窗口级快捷键仍工作；弹窗打开时全局快捷键暂停。

### 2.2 空状态

- 没打开文件时，左编辑区为空，右预览显示说明（这是 Arazor 静态内联文本的真实使用处）：
  - 一句带 `Bold` / `Italic` / `Run` / `LineBreak` 的提示；
  - 一句“写下 # 标题、**粗体**、*斜体*、`code` 或 ![图片](path)”。
- 打开空文件或输入清空后，预览显示一个更简洁的空状态，而不是错误。

## 3. Markdown 支持范围

### 3.1 块级

- 空行分隔段落；行尾两个空格或反斜杠视为硬换行；
- ATX 标题 `#` 到 `######`，必须 `#` 后有空格；缺空格按普通段落；
- 无序列表：`-`、`*`、`+` + 空格；有序列表：数字 + `.` + 空格；
- 一行 `>`（后可有空格）开始的引用；连续引用行合成同一个引用块；
- 三反引号开始的围栏代码块：支持可选语言名、原样保留内部换行和空格、未闭合时到文档结尾；显示语言小标签；
- 三条以上连字符/星号/下划线（允许中间空格）为水平线；
- 一个段落只包含一个图片 `![alt](path)` 时，渲染成块级图片：等比约束在阅读列中，显示 alt 标题；路径相对当前文件目录解析，允许绝对路径和 URI 以外的本地路径；
- 其余块级语法（表格、标题 setext、嵌套列表、引用内多块）视为普通段落/列表文字，不报错。

### 3.2 内联

- `**strong**` 与 `__strong__`；
- `*emphasis*` 与 `_emphasis_`；
- `` `inline code` ``；
- `[label](url)`：文字带下划线/强调色；Tooltip 和点击打开外部 URL 不作为 v1 验收（未实现）；
- 段落里的 `![alt](path)` 若不是整段唯一图片，作为 inline image/alt 占位处理，不要求加载图片；
- 反斜杠转义 `\*`、`` \` ``、`\[` 等显示字面字符；
- 不配对的定界符当普通文字；
- 强调可嵌套（`***both***` 或 `**a *b* c**` 至少渲染出粗体和斜体效果）；
- 代码 span 内不解析强调；
- 段落内单个换行按一个空格处理；硬换行生成 line break。

### 3.3 图片

- 图片加载异步；加载中显示浅色占位与“图片加载中…”；
- 显示失败（路径不存在、不是有效图片、相对路径但文档未保存）显示窄错误卡，不让整个预览崩掉；
- 切换文档或改动图片路径时不读取过期结果；块视图卸载时释放自己的 Bitmap；
- 这是本地文件应用，不经过网络；不请求远程 URL（`http://` 或 `https://` 的图片显示“不支持远程图片”，避免真实网络请求）。

### 3.4 未支持内容的降级

- 不认识的 Markdown 字符一律以普通文本显示；
- 图片失败、解析溢出/过长行等不会让编辑内容丢失；
- 不实现 Markdown 文件树。

## 4. Arazor 内联元素设计

### 4.1 目标语法

```razor
@using Avalonia.Controls.Documents

<TextBlock>
    <Run Text="普通 " /><Bold><Run Text="粗体" /></Bold><LineBreak />
    <Italic><Span><Run Text="斜体里的 span" /></Span></Italic>
    <LineBreak />
    <Run Text="@_dynamicText" />
</TextBlock>
```

- 支持控件：`TextBlock`（至少），以及其 `Inlines` 内容；内部 inline 容器 `Span` / `Bold` / `Italic` / `Underline` 可递归包含 inline 子节点；
- 叶子 inline：`Run`（`Text` 或其文本内容）、`LineBreak`；
- inline 元素上的普通属性、`@表达式`、字面量（例如 `Foreground`、`FontWeight`）沿用现有属性的绑定/事件路径；
- inline 子内容至少支持直接的文本、`@表达式`、inline 元素及它们混合；`@if` / `@foreach` 生成 inline 内容不在 v1 范围内（给清楚的诊断）；
- 文本控件同一时间只用 `Text` 或 only inline 内容，不在一个 `TextBlock` 里同时写 `Text` 属性和内联子元素（可给出警告/文档说明）；
- 不带 inline 子元素时，原有 `<TextBlock Text="...">` / 文本内容生成的 `Text` 赋值代码不变，保持已有测试与 AOT 友好性；
- 非法嵌套（例如 `<TextBlock><Button /></TextBlock>`）要给出可读诊断，而不是生成不能编译的代码。

### 4.2 实现边界

- 解析器继续使用现有的嵌套元素解析；需要在 binder 中认识 `Avalonia.Controls.Documents.Inline` 及其子类；
- 只有 `TextBlock`/带 inline 集合的控件能作为 inline 宿主；`Span`/`Bold` 等内联容器的 `Inlines` 也走同一套 emitter 路径；
- inline 内容不进入 `ChildList`（`ChildList` 只装 `Control`）；它不使用 `Control` 的 hot reload 复用/子节点机制，属于构建期静态内容；
- 运行时动态的 Markdown inline（来自用户输入，数量不定）不使用 Arazor 的静态 inline 标签，而是用 Avalonia 的 `InlineCollection` / `Run` / `Span` API 在 C# 里构造；两边共享“能构造 Run 和带样式的 Span”的能力，但路径不同；
- 不添加反射、运行时编译或 XAML；
- 可能修改：`src/Arazor.Generator/Binder.cs`、`Emitter.cs`、`tests/Arazor.Tests` 新 fixture/test、`README.md`、`.agents/skills/arazor/SKILL.md`。若 `src/` 无 bug 则不修改。

### 4.3 动态图片绑定：探针与实现结果

```razor
<Image Source="@_imagePath" Width="280" />

@code { [State] private string _imagePath = "..."; }
```

- 初始探针仍是 `CS0029`（`string` 不能隐式转 `IImage`）。
- 已实现：`BoundStatement` 在目标属性类型是 `IImage`、且绑定表达式经 speculative 类型分析为 `string` 时生成
  `ArazorRuntime.ToImageSource(expr, typeof(组件).Assembly)`；`IImage`/`Bitmap` 表达式原样保留。本轮不把所有类型包成
  `object`，失败的类型仍由 C# 编译器拒绝。
- `ToImageSource(IImage?, Assembly)` 透传；`ToImageSource(string?, Assembly)` 将 `null`/空白映射为 null，
  `avares://` 走资源加载，磁盘绝对路径（Unix 的 `/Users/...` 也以 `/` 开头）先 `File.Exists` 再按文件读取；结果使用原有
  `LoadImage` 的静态缓存。字面量路径的转换和缓存语义不变。
- 测试：`DynamicImageSourceTests` 用临时路径切换 string Source、清空 Source；generator 测试断言生成代码；
  `Implicit_expressions_may_start_with_a_global_qualifier` 保持原来的 `IImage` 表达式路径不变。
- 代价是同步解码 + 永久缓存；Inkstone 的 Markdown 图片块仍用 `Bitmap` 状态和异步加载，以便取消、释放和路径切换。
  这是有意的取舍，而不是限制未实现。

## 5. 文件与状态

### 5.1 文件模型

- 每篇笔记是一个本地文本文件；无文件树、无数据库、无多标签。
- 启动：`INKSTONE_FILE` 环境变量指向一个存在的文件时打开；不存在或读失败时显示普通错误并可继续新建/打开。没有该变量时启动为空文档。
- 打开：路径弹窗 -> 接受现有普通文件（存在、是文件、路径有效）；读取 UTF-8（带 BOM 可读）；文件超过 4 MiB 拒绝并保留当前文档。
- 保存：写到当前路径；保存失败（只读、目录消失、IO）显示错误并保留 dirty 状态和文档；
- 另存为：路径弹窗；文件不存在时允许创建（父目录必须存在）；成功后更新当前路径；空路径/父目录不存在显示错误；
- 新建：空文本，无路径，dirty=false；
- 未保存标记：当前文本与最近一次成功打开/保存的内容不同即为 dirty；保存成功前不清 dirty；
- 新建/打开现有文档前如果有 dirty，先显示确认对话框“放弃未保存修改？”；取消保留全部内容并回到编辑；
- 文件路径显示：文件名 + 完整路径（或至少目录）；状态栏显示行数/计数；
- 读/写用异步 IO，操作期间状态显示“正在保存…/正在打开…”，不在 UI 线程阻塞；
- 关闭窗口时不做未保存拦截（v1 已知限制）；只清理资源和取消进行中的读写/解码。

### 5.2 保存内容

- 只保存左侧源文本；预览的状态（滚动位置、展开、选择）不进入文件；
- 统一使用 `\n` 作为内存表示；从 CRLF 文件读入时转换为 `\n` 以便编辑；保存写 UTF-8 无 BOM、`\n`；文件原来是否有 BOM 不保留。这是可接受的本地笔记简化，写进 README 限制。
- 读写编码异常/替换字符策略必须明确：UTF-8（可含 BOM）读取；解码失败用替换字符还是拒绝？**决定：UTF-8 严格解码失败时报错，不让文档显示乱码**。

### 5.3 未保存与并发

- 打开/读取期间允许继续编辑当前文档；完成的读取只有在请求令牌仍有效时才应用（没有取消按钮也要丢弃过期结果）；
- 写入失败不得把 dirty 设为 false；
- 多次快速保存按顺序串行；保存第 N 次的内容必须来自保存发起时的文本快照，而不是完成时的最新文本；
- 切换文档时取消之前正在进行的读取（如果读写是异步的）；
- 关闭窗口时取消读取/写任务；已完成但未使用的结果要丢弃/释放。

## 6. 键盘与交互

- `Ctrl/Cmd+O` 打开路径弹窗；
- `Ctrl/Cmd+S` 保存；没有路径则走另存为；
- `Ctrl/Cmd+Shift+S` 另存为；
- `Ctrl/Cmd+N` 新建（如有未保存先确认）；
- `Esc` 关闭当前弹窗（路径/确认）；
- 弹窗打开时全局快捷键不改变背后文档；
- 编辑器 `TextBox` 保持输入、选择、撤销、复制、粘贴等原生行为；`Tab` 在编辑器里输入（AcceptsTab）或按 Avalonia 默认焦点导航，不接管；
- 格式按钮/快捷键只改源文本，不插入非法 HTML；选区为空时插入可编辑的占位（例如 `**粗体**` 的“粗体”选中），有选区时包裹选区；
- 预览文本可选中复制；外层预览滚动不应该让编辑器光标跳动。

## 7. 生命周期与性能

- 预览解析在 UI 线程由输入触发（<100ms for 50KB）；先做简单实现，若有明显卡顿再节流/后台解析；
- 预览 blocks 生成时不能泄漏旧控件的事件或 Bitmap；图片行的异步加载有取消令牌/路径版本；
- 文档切换时重置未保存状态、旧图片和预览；关闭窗口时取消所有任务；
- 计划性能探针：~60KB Markdown（约 1,500 段/行）解析和首屏渲染耗时；快速连续编辑 100 次不产生无限增长/异常；
- 图片最大显示高度约 320 DIP，保持比例；过长图片不撑爆网格；
- 预览块使用 `@foreach` + `@key`（如果块 id 稳定）或等价稳定策略，保证滚动/换文档时清理旧行。

## 8. 测试与验收

### 8.1 Arazor 框架测试

- `tests/Arazor.Tests` 新测试（新 `.arazor` fixture 或 generator 单元）：
  - `<TextBlock>` 含 `Run`/`Bold`/`Italic`/`Underline`/`Span`/`LineBreak`，含属性字面量和 `@` 表达式；
  - 嵌套 inline 容器；
  - 老式 `TextBlock Text=` 和纯文本/`@` 文本子内容生成的代码/运行时文字不变；
  - 不支持的 inline 控制流诊断；
  - 非 inline 子控件误用诊断不会静默通过；
  - 动态图片表达式若实现，有生成/运行时绑定测试；未实现则记录探针诊断。
- 全量 Arazor 测试通过；需要时语言服务器诊断不被新 kind 弄坏。

### 8.2 Inkstone 测试

- 解析：块类型、标题、列表、引用、代码围栏（未闭合）、水平线、段落软/硬换行；inline 强调嵌套、代码 span、链接、转义、未配对定界符、图片块与相对路径解析；
- UI：打开文件 → 文本和预览正确；实时编辑 → 预览更新（文本/粗体/标题）；格式按钮；空状态；保存/另存为/新建；未保存确认；失败路径/超限文件/写入失败（可注入较窄的失败条件）；Ctrl 快捷键；弹窗阻断；
- 图片：相对路径加载/失败卡/切文档取消/Unmount 释放；
- 生命周期：窗口关闭、文档切换、重复解析无泄漏/取消有效；
- 性能：60KB 文档的解析+首屏耗时记录（目标不硬编码过紧；只断言合理上限并输出数字）；
- 截图：`INKSTONE_SCREENSHOT_PATH` 生成 1360×860 的截图；`INKSTONE_FILE` 用于加载示例笔记；
- NativeAOT 发布/启动。

### 8.3 验收清单（完成时打勾）

- [x] `SPEC.md` 存在并按阶段更新状态。
- [x] TextBlock 内联元素（Run/Span/Bold/Italic/Underline/LineBreak）在 `.arazor` 中可用，有生成器和运行时测试，原有文本生成不变。
- [x] inline 非法子控件/控制流有可读诊断，不静默生成坏代码。
- [x] `Image.Source="@string"` 动态绑定支持；Markdown 图片块为异步/释放需求改用 Bitmap 状态。
- [x] Markdown 解析覆盖第 3 节 v1 子集，测试全部通过。
- [x] 左右两栏编辑/预览、格式按钮、空状态、状态栏和纸张主题完整。
- [x] 打开/保存/另存为/新建、dirty、未保存确认、路径错误、快捷键工作。
- [x] 图片异步加载、错误卡、取消/释放正确。
- [x] 60KB 文档性能数字记录；构建 0 警告。
- [x] 截图、NativeAOT、README/AGENTS/RECORD/RETROSPECTIVE 完成。
- [x] 根 README/skill 更新：inline 语法、动态图片语义、Inkstone 链接与项目发现。

## 9. 里程碑

### M0 工程、内联与图片探针

- 建立 `samples/Inkstone` 应用/测试工程、SPEC/AGENTS/README 骨架；
- 探针：`TextBlock` inline 写法、`Image.Source="@string"`；
- 如 inline 不支持：实现 generator/binder/emitter 的最小完整路径 + 框架测试；若不完成则记录并改用自定义 C# inline 渲染（不应作为目标）。
- 先保留一个最小 `InlineProbe.arazor`。

### M1 Markdown 模型与编辑界面

- `Models/` block/inline 数据结构、`Services/MarkdownParser.cs`；
- MainView 两栏框架、TextBox 绑定、预览块的基础 `@foreach` 渲染；
- 空状态、状态栏、主题样式。

### M2 富文本预览

- 所有块类型的 Arazor 视图；程序化 inline 构建器；
- 静态内联空状态/帮助文本（验证新 Arazor inline 语法）；
- 图片异步加载、错误/取消、相对路径；
- 预览滚动、代码块、列表/引用/水平线；
- Markdown 解析/预览测试。

### M3 文件与编辑操作

- 路径/确认弹窗；打开/保存/另存为/新建；dirty、未保存确认；
- 快捷键、格式按钮、选区处理；
- 异步读取/写入、错误状态；文件操作 UI 测试。

### M4 边界、生命周期与性能

- CRLF/BOM/严格 UTF-8；大文件拒绝；保存竞态/快照；
- 图片/文档切换/关闭释放；解析性能探针；快速编辑；
- 错误恢复、未保存保留、弹窗阻断。

### M5 截图、AOT 与收尾

- 截图测试/生成 Screenshot.png；
- NativeAOT；README/AGENTS/SPEC 最终验证、RECORD/RETROSPECTIVE；
- 根 README/skill；全量测试（Inkstone + Arazor）与最终数字。

## 10. 实现决定与结果

- 走“可 AOT 的编译期生成 + Avalonia 原生 InlineCollection”的路线，不引入 Markdig、不引入 XAML。
- Markdown 解析先写一个明确子集的手写解析器；不用外部包。
- 视觉色彩：纸张色背景、墨色正文、铜/赤陶强调；预览标题用衬线字体，正文用默认界面字体，代码用等宽字体。
- 应用入口是 `samples/Inkstone/Inkstone.csproj`；测试入口 `samples/Inkstone/tests/Inkstone.Tests/Inkstone.Tests.csproj`；两个工程直接引用仓库 `src/Arazor.*`。
- 与 Lumen 一样：不提交不推送；每阶段更新 RECORD；不读真实用户文件，测试用临时文件。

## 11. 最终验证（2026-12-17）

- 构建：`dotnet build samples/Inkstone/Inkstone.csproj -p:NuGetAudit=false`，0 警告 0 错误；`dotnet build Arazor.slnx` 也 0 警告 0 错误。
- 测试：Inkstone **30/30**（约 3 秒）；Arazor **554/554**（约 20 秒）；Lumen 回归 **33/33**。新增 Arazor 测试 5 个：generator inline 2、inline 运行时 1、dynamic image generator 1、dynamic image 运行时 1。
- 性能（Debug、headless、macOS arm64）：60,041 字符 / 758 blocks 的解析 4 ms；设置 TextBox 文本到 758 个预览块构建完成 590 ms；连续 60 次编辑无异常。
- 截图：`INKSTONE_SCREENSHOT_PATH=.../samples/Inkstone/Screenshot.png` 的测试生成 1360×860 图片；源文档包含标题、引用、强调、图片、列表、代码块、链接和水平线；人工检查通过。
- NativeAOT：macOS arm64 发布成功，约 18 MB；临时 `INKSTONE_FILE` 启动存活 3 秒。
- 代码量：应用 14 个 `.arazor/.cs` 文件、1685 行；测试 11 个 `.cs` 文件、977 行、30 个测试（最终数字以文件统计为准）。
- 发现：Arazor 两个路线图限制都已被本轮实现；没有其它必须修 `src/` 的新 bug。新发现/边界：`@if` 模式变量在子标记绑定中不可见；`[Param]` 名称隐藏继承成员产生 CS0108；窗口关闭不触发后代 OnUnmount；`TextBox` 失焦清选区；动态图片的 `ToImageSource` 是同步 + 永久缓存。
