# Inkstone × Arazor 试水复盘

- 日期：2026-12-17（Asia/Shanghai）
- 范围：Inkstone M0–M5（第六个也是最后一个样例）
- 位置：`samples/Inkstone`；同时改动了 `src/Arazor.Generator`、`src/Arazor.Runtime` 和 `tests/Arazor.Tests`
- 技术栈：.NET 10、Arazor 仓库源码、Avalonia 12.2.1、headless/Skia、NativeAOT
- 依据：[SPEC.md](SPEC.md)、[RECORD.md](RECORD.md)、最终构建/测试/发布结果

> 结论先行：这轮终于不再只是“用现有能力写应用”。**路线图 #1 动态图片绑定和 #2 TextBlock 内联元素都被做成了实际的 Arazor 功能**，
> 然后由一个能打开、编辑、保存、预览本地 Markdown 的笔记应用来使用和验证。没有发现其它必须修框架的问题。

## 1. 结论

- **M0–M5 完成**。应用 14 个 `.arazor/.cs` 文件、1685 行（`.arazor` 928 行、C# 757 行）；测试 11 个 `.cs` 文件、977 行、**30 个测试**。
- **框架改动**：3 个 `src/` 文件（`Binder.cs`、`Emitter.cs`、`Helpers.cs`）新增 inline 内容与动态图片绑定；新增 5 个 Arazor 测试，全量 **554/554**。
- **回归**：Lumen **33/33**；`Arazor.slnx` 构建 0 警告 0 错误。
- **最终验证**：Inkstone build 0 警告；Inkstone **30/30**；NativeAOT 约 **18 MB**，用临时 `INKSTONE_FILE` 启动存活 3 秒；截图 1360×860。
- **性能**：60,041 字符 / 758 blocks 解析 4 ms；把文本放进 TextBox 到 758 个预览块构建完成 590 ms；连续 60 次编辑无异常。
- **两项路线图限制已解决**：`TextBlock` 内联元素可用；`Image.Source="@string"` 动态路径绑定可用。动态图片走同步解码 + 永久缓存，所以 Markdown 图片块仍专门用异步 Bitmap 加载。
- **未做**：内联内容里的 `@if/@foreach` / InlineUIContainer、自动保存、关闭脏确认、链接点击、表格、Windows/Linux 真实桌面；这是 v1 明确范围。
- 本轮未提交、未推送；改动为 Inkstone、3 个 `src/` 文件、5 个 Arazor 测试、根 README/skill。

## 2. 时间与规模

| 阶段 | 时间（约） | 结果 |
|---|---|---|
| M0 工程、内联与图片探针 | 17:43–17:54 | SPEC 先行；Inline 和动态图片探针；两项 Arazor 功能实现+框架测试 |
| M1 模型、解析器、编辑界面 | 17:54–17:59 | MdBlock/MdInline、手写 Markdown 子集解析、两栏界面、纸张主题 |
| M2 富文本预览与图片 | 17:59–18:01 | InlineRenderer、块视图、MarkdownImageBlock、空态静态 inline |
| M3 文件与编辑操作 | 18:01–18:03 | 打开/保存/另存为/新建、弹窗、dirty 确认、快捷键、格式按钮 |
| M4 边界、生命周期与性能 | 18:03–18:05 | 保存快照、CRLF/BOM、大文件/非 UTF-8、图片释放、60KB 性能 |
| M5 截图、AOT 与收尾 | 18:05–约 18:12 | 截图、NativeAOT、文档、根 README/skill、全量验证 |

粗计约 29 分钟；应用代码 14 个文件 1685 行，测试 11 个 `.cs` 文件 977 行。

测试数：M0 2 → M1 7 → M2 11（含 AppUiTests 3、图片 4）→ M3 约 24 → M4 30；最终 30。

## 3. 构建、测试与失败

### 3.1 编译/诊断

- 初始探针：
  - TextBlock 内联 `<Run>/<Bold>/<LineBreak>` 产生 **4 条 ARZ0002**（只允许文本/@表达式）；
  - 错误地写 `<Bold Text="粗体" />` / `<Span Text="…" />` 产生 2 条 ARZ0006——inline 容器没有 `Text`；改为 `<Bold><Run Text="…" /></Bold>`；
  - `<Image Source="@_path" />` 产生 1 条 **CS0029**（string → IImage）。
- Arazor/Inkstone 构建过程发现：
  - `@if (Block is MdHeading heading)` 的模式变量在嵌套标记绑定中报 **CS0103**（需要 cast/helper）；
  - `[Param]` 使用 `Content`/`FontSize`/`FontWeight`/`FontStyle`/`Foreground`/`FontFamily` 隐藏 ContentControl/TemplatedControl 成员，产生 6 条 **CS0108** 警告；重命名后 0 警告；
  - `MarkdownImageBlock` 多个顶层 `@if` 报 **ARZ0003**（根必须一个元素），用 StackPanel 包住；
  - MainView 缺 `Avalonia.Threading`、`System.Text` 的 using；补上；
  - 初始探针引用写错成 `Components.InlineProbe`，需要 `@using Inkstone.Components`；这是脚手架错误，不是框架 bug。
- 最终：Inkstone 与 `Arazor.slnx` 构建 0 警告 0 错误。

### 3.2 测试失败（约 11 次失败执行，均已修复）

| 阶段 | 失败 | 原因与修复 |
|---|---:|---|
| M0 | 1 | InlineProbe 测试期望 `Run.Text` 末尾带空格；Arazor 对字面量属性做 trim，改为不带空格的断言 |
| M0 | 4 | Inline 运行时测试：把组件的 Content 当 StackPanel / 未 Show 时 Content 为 null / 字面量空白被 trim（两次）；改为显示组件、读取 `view.Content` 并匹配 trim 后文本 |
| M1 | 1 | parser 测试按固定 index 找 inline，实际多出文本节点；改为按类型取节点 |
| M2 | 2 | 格式按钮两次：失焦导致选区塌陷（`ClearSelectionOnLostFocus`），修后 `CaretIndex` 写在 Selection 之后又把选区塌掉；改为先 Focus 再 Caret，最后 Selection |
| M2 | 1 | MainView 改为真正的编辑器后，`InlineProbeTests` 仍在主窗口找探针文本，找到的是空状态 inline（10 vs 4）；测试改成挂载 `InlineProbe` 本身 |
| M0 | 1 | 动态图片绝对路径测试被 `LoadImage` 当成 avares 资源（`/Users/...`）；`ToImageSource(string)` 先 `File.Exists` 再读文件 |
| M0 | 1 | 先把所有 `IImage` 表达式包进 `ToImageSource`，既有的 `Implicit_expressions_may_start_with_a_global_qualifier` 代码断言失败；改为 speculative `IsStringExpression` 仅包 string 表达式 |

M3–M4 新加的 14 个文件 UI 测试、4 个图片测试、1 个性能测试首轮就通过。M4 没有失败用例。

### 3.3 最终验证

- `dotnet build samples/Inkstone/Inkstone.csproj -p:NuGetAudit=false`：0 警告 0 错误。
- `dotnet build Arazor.slnx`：0 警告 0 错误。
- Inkstone **30/30**（约 3 秒），Arazor **554/554**（约 20 秒），Lumen **33/33**。
- NativeAOT：macOS arm64，约 18 MB，临时 `INKSTONE_FILE` 启动存活 3 秒。
- 截图：1360×860，见 [Screenshot.png](Screenshot.png)。
- 性能见下。

### 3.4 性能

Debug、Avalonia.Headless、macOS arm64。文档来自 `BuildLargeDocument`：379 个 `## Section N`＋379 个带粗体、斜体、行内代码、链接的段落，共 60,041 字符、758 blocks。

| 场景 | 结果 |
|---|---:|
| `MarkdownParser.Parse` | 4 ms |
| TextBox 设文本 → 预览块全部构建 | 590 ms |
| 之后连续编辑 60 次（每次 2 块） | 无异常，无增长 |

解析器是 UI 线程上的同步手写实现；759 个控件一次性实例化，不是虚拟列表。60KB 的探针在可接受范围。

## 4. Arazor 发现

### 4.1 已实现的框架能力

- **`TextBlock` 内联元素**：`ArzKind.Inlines` + inline 类型识别；TextBlock 直接子内容生成 `Inlines.Add` / `Run`；`Span`/`Bold`/`Italic`/`Underline` 可递归；`Run` 用 `Text`/表达式；静态文本和嵌套容器有生成器+运行时测试；旧的 `Text=`/文本-only 代码生成不变。
- **诊断**：inline 里放 `Button` 等 Control 或 `@if`/`@foreach` 会给 `ARZ0002`；`Bold Text=` 本身是普通的 ARZ0006；同时设置 `TextBlock.Text` 和内联内容也有诊断。
- **动态图片绑定**：`IImage` 目标 + `string` 表达式 → `ArazorRuntime.ToImageSource(expr, typeof(component).Assembly)`；`IImage`/`Bitmap` 表达式不包，旧的 `LoadImage` 写法不变；绝对文件路径优先、avares 回退、`null` 清空 Source。
- **AOT 友好**：没有反射、运行时编译或 XAML；NativeAOT 18 MB 通过。

### 4.2 语义/语法边界

- **inline 类型不是 Control**：`Avalonia.Controls.Documents.Inline` 不是 Control，不能走 ChildList；Arazor 的 inline 内容是静态构建期内容。运行时 Markdown inline 要用 C# `InlineCollection`（Inkstone 的 `InlineRenderer`）。
- **`@if` 模式变量不进子标记作用域**：`@if (Block is MdHeading heading)` 后，嵌套属性的 effect 生成里没有 `heading`（CS0103）。用 cast 或 helper 属性。
- **`[Param]` 命名冲突**：避开 ContentControl/TemplatedControl 的成员名（`Content`、`FontSize`、`FontWeight`、`FontStyle`、`Foreground`、`FontFamily` 等）。
- **TextBox 选区**：按钮处理 TextBox 选区时，失焦默认会清选区；要设置 `ClearSelectionOnLostFocus="False"`，并在更新文本后按 `Focus → CaretIndex → SelectionStart/End` 的顺序恢复，后设 Caret 会塌掉选区。`TextBox.Text` 的双向绑定是属性变更驱动，需要 UI 用 `Dispatcher.UIThread.Post` 做后续选择。
- **窗口关闭仍不跑后代 OnUnmount**：Inkstone 的 `MainView.StopForClose` 用 `GetLogicalDescendants()` 找到并停止图片块（也用于 dirty 不拦截的已知限制）。与 Lumen 的租约清理结论一致。
- **`ToImageSource` 是同步的**：它复用 `LoadImage` 的长期缓存，不做异步/取消/释放；大图或频繁变化的图用 Bitmap 状态异步加载。这是有意取舍，不是新 bug。
- **Binder 类型判断**：`GetSpeculativeTypeInfo` 足够区分 `string` 和 `IImage`；这样旧 `LoadImage(...)` 生成代码不被包，既有测试保持。

### 4.3 新框架 bug？

没有发现其它必须修 `src/` 的运行时/生成器 bug。本轮的两项 `src/` 改动都是**明确的设计缺口/路线图功能**，并各自有 Arazor 回归测试。

## 5. skill 与 AI 自评

**skill 评分：约 9/10**（已更新）。新增内容：

- `TextBlock` inline 语法、可用元素、嵌套、`@if/@foreach` 不在 v1、`Text` 与子内容互斥；
- `Image.Source="@string"` 的支持、同步缓存属性、绝对路径与 avares；
- `@if` 模式变量作用域、`[Param]` 名称冲突、TextBox 选区/Caret 顺序；
- Inkstone 链接和 2 项路线图已完成的事实。

仍可补：inline 与运行时列表的正式模式、异步图片绑定（如果以后实现）、更大文档的解析/虚拟化方案。

### AI 自评

| 维度 | 评分 | 说明 |
|---|---:|---|
| 框架功能实现 | 8.5/10 | 两项路线图功能做成编译期生成/AOT 友好，有正/负诊断与回归；inline 控制流还留口 |
| 应用完整性 | 8.5/10 | 编辑、预览、文件、dirty、图片、快捷键、主题、截图都能用；部分交互/平台未做 |
| 测试与验证 | 8.5/10 | 30 个应用测试 + 5 个框架测试、性能/截图/AOT；缺慢 IO 时序测试 |
| 自主交付 | 8.5/10 | SPEC 先行、M0–M5、根文档、skill、复盘、全量回归 |
| **整体** | **约 8.5/10** | 最终样例完成，最大的两个已知缺口被补上；没有发现新框架缺陷 |

一句话：**Arazor 的文字能力从“只有 Text”走到了“静态内联元素＋动态图片绑定”，并且有一个真正写字、存文件的 Markdown 应用作为回归样例。**

## 6. 下一步建议

1. 内联内容的 `@if/@foreach` 动态 inline、`InlineUIContainer`（控件/图片嵌入文本）和更细的 inline 属性继承；
2. 异步、可释放的图片绑定/资源管线；当前 `ToImageSource` 的同步永久缓存不适合大图；
3. 大型 Markdown 的后台解析、节流和块级虚拟化（60KB 已 758 个控件）；
4. 真实 Windows/Linux 桌面、IME、辅助技术和长时运行；
5. 六个样例之后不建议再继续加普通示例；优先做平台验证、CI 和端到端回归。

## 7. 产物清单

- [SPEC.md](SPEC.md)：目标、支持子集、inline 设计、验收与最终验证
- [RECORD.md](RECORD.md)：M0–M5、失败/修复、性能与框架发现
- [README.md](README.md)：功能、快捷键、Markdown 范围、工程结构、限制
- [AGENTS.md](AGENTS.md)：维护规则
- [Screenshot.png](Screenshot.png)：1360×860 主界面
- `tests/Inkstone.Tests`：11 个 `.cs` 文件、30 个测试
- `src/Arazor.Generator/Binder.cs`、`Emitter.cs`、`src/Arazor.Runtime/Helpers.cs`：inline + 动态图片
- `tests/Arazor.Tests`：5 个新测试（fixtures `InlineText.arazor`、`ImageStringSource.arazor`）
- 根 [README.md](../../README.md)、根 [skill](../../.agents/skills/arazor/SKILL.md)：语法、限制、发现和 Inkstone 链接
- 未提交、未推送
