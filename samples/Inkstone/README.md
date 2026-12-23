# Inkstone

本地 Markdown 富文本笔记，Arazor 的第六个、也是最后一个真实试水项目。它把 **`TextBlock` 内联元素** 和 **动态图片路径绑定** 带进 Arazor，并用一个真正能写字的笔记应用验证它们。

![Inkstone 主界面](Screenshot.png)

范围、里程碑与验收见 [SPEC.md](SPEC.md)，逐阶段记录见 [RECORD.md](RECORD.md)，复盘见 [RETROSPECTIVE.md](RETROSPECTIVE.md)，维护约定见 [AGENTS.md](AGENTS.md)。

## 这个项目要验证什么

前五个样例覆盖了表单、拖拽、流式日志、递归大纲和自绘图片查看器，但文字控件仍只有 `Text`。Inkstone 的主目标是补上路线图里的两块：

1. **`TextBlock` 内联元素**：`.arazor` 里直接写 `Run`、`Bold`、`Italic`、`Underline`、`Span`、`LineBreak`；
2. **动态图片路径绑定**：`<Image Source="@path" />`，其中 `path` 是 `string` 状态，而不是图片字面量。

这两项都是 Arazor 的编译期功能改动，不是只在应用里造一个控件绕过：

- [Inline 语法](https://lesliebeijing.github.io/Arazor/reference/syntax#textblock-内联元素)：`ArzKind.Inlines`、inline 类型识别、`Inlines.Add` 生成、嵌套容器、诊断和框架测试；
- [动态图片](https://lesliebeijing.github.io/Arazor/reference/syntax#属性)：仅对 `IImage` 目标上的 `string` 绑定生成 `ArazorRuntime.ToImageSource(...)`，`IImage`/`Bitmap` 表达式保持原样；动态路径支持磁盘文件和 avares；`ToImageSource` 是同步解码 + 进程内缓存，所以 Markdown 图片块仍使用自己的异步 Bitmap 加载。

## 功能

- 左侧编辑 Markdown，右侧实时富文本预览；
- 文件：新建、打开、保存、另存为；dirty 标记、未保存确认、路径预填；
- 快捷键：`Ctrl/Cmd+O` 打开、`Ctrl/Cmd+N` 新建、`Ctrl/Cmd+S` 保存、`Ctrl/Cmd+Shift+S` 另存为；
- 格式按钮：标题、粗体、斜体、代码、引用、列表、链接、图片；有选区就包裹，无选区就插入可编辑占位；
- 纸张/墨色界面：顶部品牌栏、文件标题、编辑器/预览两栏、状态栏（字数/字符/行数/保存状态）、错误提示；
- Markdown v1 子集：
  - 块：ATX 标题 1–6、段落、软/硬换行、无序/有序列表、引用、围栏代码块（未闭合读到文末）、水平线、块级图片；
  - 内联：`**strong**` / `__strong__`、`*em*` / `_em_`、`` `code` ``、`[label](url)`、`![alt](path)`、反斜杠转义、嵌套强调、行内 code 不解析强调；
  - 图片：相对路径按当前文件目录解析、绝对文件路径、错误卡、加载占位、切换路径重载、删除块/关窗时释放；
  - 不支持的内容优雅降级为文本，不丢源文本。
- `INKSTONE_FILE` 启动时打开一个文件；`INKSTONE_SCREENSHOT_PATH` 让截图测试输出图片；
- 30 个测试、headless 截图、NativeAOT。

明确不在 v1：WYSIWYG 富文本编辑、表格/脚注/任务列表/嵌套列表/引用内多块/HTML、文件树、多标签、自动保存、导出、最近文件、网格拖拽、点击打开链接、淡入动画、Windows/Linux 真实桌面验证。

## 运行

```bash
dotnet run --project samples/Inkstone/Inkstone.csproj
```

启动是空白笔记；点击“打开…”输入本地 Markdown 文件路径。也可以：

```bash
INKSTONE_FILE="$HOME/Documents/today.md" dotnet run --project samples/Inkstone/Inkstone.csproj
```

没有最近文件；不传 `INKSTONE_FILE` 重启会回到空文档。

## 键盘和编辑

| 操作 | 行为 |
|---|---|
| `Ctrl/Cmd+O` | 打开文件路径弹窗 |
| `Ctrl/Cmd+N` | 新建（有未保存修改先确认） |
| `Ctrl/Cmd+S` | 保存；没有路径时走另存为 |
| `Ctrl/Cmd+Shift+S` | 另存为 |
| `Esc` | 关闭路径弹窗或未保存确认 |
| `Enter` | 在路径弹窗中提交 |

工具栏的格式按钮只修改左侧源文本，并重新选择插入的占位或原选区。弹窗打开时，窗口级快捷键被阻断。编辑器保留 TextBox 原生的输入、撤销、复制粘贴和 Tab 行为。

## 文件与状态

- 打开：路径必须指向现有普通文件；最大 4 MiB；UTF-8 严格解码（支持带 BOM）；读入时 CRLF → LF。
- 保存：UTF-8 无 BOM、LF；写到当前路径，失败时保留 dirty；另存为的父目录必须存在；没有扩展名限制。
- dirty 是“当前文本 ≠ 最近一次成功加载/保存的文本”，回退到保存内容也会清除标记。
- 新建/打开当前有 dirty 时先弹“放弃未保存修改？”；取消会保留全文。
- 关闭窗口**不**做未保存拦截（v1 已知限制）；会取消读取/写入、停止图片块并清理资源。
- 文件读写是异步的；多次保存用信号量串行，保存调用时取文本快照；保存期间继续输入不会丢，保存完成后仍为 dirty，需要再保存一次。

## 预览与图片

- 预览是只读的可选文字（`SelectableTextBlock`），不抢编辑器焦点；
- 运行时 Markdown inline 由 `InlineRenderer` 用 Avalonia 原生 `InlineCollection` / `Run` / `Span` 构造；Arazor 的静态 inline 语法用于空状态文案；
- 块级图片 `![alt](path)` 只在整段只有一张图片时作为图片块；段落内混排图片显示为 `[图片：alt]` 文本占位；
- 图片使用独立 `MarkdownImageBlock` 组件异步加载：先显示占位，失败显示原因；相对路径基于当前文件目录，未保存的笔记没有目录，显示“需要先保存”；
- `http://` / `https://` 远程图片不请求网络，直接显示不支持；
- 切换图片路径会取消旧加载并重载；删掉块/换文档/关窗会释放 Bitmap。窗口关闭时 `MainView.StopForClose` 显式遍历逻辑后代的图片块（不依赖子组件 `OnUnmount`）。

## 构建与测试

```bash
dotnet build samples/Inkstone/Inkstone.csproj
dotnet test samples/Inkstone/tests/Inkstone.Tests/Inkstone.Tests.csproj
dotnet test tests/Arazor.Tests
```

离线 NuGet 还原可能给 `NU1900` 审计警告，加 `-p:NuGetAudit=false` 可得到干净的验证。

Inkstone 测试 11 个 `.cs` 文件、**30 个测试**（约 3 秒）：解析器、App UI、文件操作、图片、截图、性能、Inline 探针和 smoke。Arazor 全量 **554/554**。测试用临时文件，不读取真实笔记；`INKSTONE_FILE` / `INKSTONE_SCREENSHOT_PATH` 在测试后清掉。

覆盖点：

- 块/内联解析、图片路径解析、BOM/CRLF、未闭合代码围栏、未配对定界符、软/硬换行；
- 环境文件加载、实时编辑（输入 → 预览更新 → dirty）、空态 inline、8 个格式按钮与选区保持；
- 路径弹窗打开、保存、另存为、Ctrl+S / Ctrl+Shift+S / Ctrl+O，dirty 确认，路径预填和空路径；
- 缺失文件、保存目录不存在、超过 4 MiB、非 UTF-8 的拒绝与当前文档保留；
- 120KB 保存快照语义；CRLF+BOM 读入、UTF-8 无 BOM 写回；
- 相对图片成功加载、缺失/远程/未保存路径错误、移除块释放、切路径重载、关窗释放；
- 60KB 文档解析/预览更新；快速连续编辑 60 次；
- 1360×860 截图（`INKSTONE_SCREENSHOT_PATH`）；
- NativeAOT 发布后的启动存活。

## 性能

本机 Debug、Avalonia.Headless、macOS arm64。文档由 379 个 `## Section N` 标题和 379 个带强调/代码/链接的段落组成（60,041 字符、758 个 block）：

| 场景 | 结果 |
|---|---:|
| `MarkdownParser.Parse` | 4 ms |
| 设置 TextBox 文本 → 758 个预览块构建完成 | 590 ms |
| 快速连续编辑 60 次（每次 2 个 block） | 无异常、无增长 |

解析是 UI 线程上的同步手写解析器；60KB 的这个探针在可接受范围内，也没有做后台解析/节流/虚拟化。预览把 758 个块全部实例化成控件，这不是流式或虚拟列表；如要编辑很大的文档需要再做优化。

## Arazor 变更摘要

| 文件 | 变更 |
|---|---|
| `src/Arazor.Generator/Binder.cs` | 认识 `Avalonia.Controls.Documents.Inline`；`Span/Bold/Italic/Underline` 的 Inlines 内容得到 `ArzKind.Inlines`；`IsInlineType`、`IsImageType`、`IsStringExpression` |
| `src/Arazor.Generator/Emitter.cs` | TextBlock inline 子内容生成 `Inlines.Add` / `Run`；`Inlines` 容器递归；非法的内容诊断；对 `IImage`+string 绑定生成 `ToImageSource` |
| `src/Arazor.Runtime/Helpers.cs` | `ToImageSource(IImage?)` 透传、`ToImageSource(string?)` 动态路径（绝对磁盘路径优先，avares 回退）；同步 `LoadImage` 缓存 |
| `tests/Arazor.Tests` | `InlineText.arazor` / `ImageStringSource.arazor` fixture、3 个 generator 测试、1 个 inline 运行时测试、1 个 dynamic image 运行时测试；全量 554 测试 |

### 新语法

```razor
@using Avalonia.Controls.Documents

<TextBlock>
    <Run Text="普通 " /><Bold><Run Text="@Name" /></Bold><LineBreak />
    <Italic><Span><Run Text="斜体里的 span" /></Span></Italic>
</TextBlock>
```

- `Bold` / `Italic` / `Span` 没有 `Text` 属性，文字用 `Run Text="…"` 或普通文本子内容；
- 直接 inline 子内容支持文本、`@表达式`、嵌套 inline 元素；`@if` / `@foreach` 和 Control 子内容会被 `ARZ0002` 拒绝；`Text` 和子内容同时写也有诊断。
- 原有 `Text` 赋值代码不变。

```razor
<Image Source="@ImagePath" />
@code { [State] private string ImagePath = "..."; }
```

- 仅当目标属性是 `IImage` 且表达式是 `string` 时包装 `ArazorRuntime.ToImageSource(expr, typeof(组件).Assembly)`；`IImage`/`Bitmap` 表达式照旧；
- 字符串支持文件路径与 avares；空值清空 Source；
- **同步解码、进程内永久缓存**：大图、频繁变化或用完要释放的图片请用 Bitmap 状态异步加载（Markdown 图片块的做法）。

## 工程结构

| 路径 | 作用 |
|---|---|
| `MainView.arazor` | 两栏编辑器/预览、文件操作、弹窗、快捷键、状态栏、预览 `@foreach` + `@key` |
| `Models/MarkdownModels.cs` | MdBlock/MdInline records 和 `Key` |
| `Services/MarkdownParser.cs` | Markdown v1 子集解析、inline 递归、图片路径解析 |
| `Services/InlineRenderer.cs` | C# `InlineCollection` 构造（强/斜/代码/链接/换行） |
| `Components/InlineText.arazor` | 可选文字 + Effect 重建内联的 SelectableTextBlock |
| `Components/MarkdownBlockView.arazor` | 块类型分发与排版 |
| `Components/MarkdownImageBlock.arazor` | 异步图片、错误卡、取消与释放 |
| `Components/PathPromptDialog.arazor`、`ConfirmDialog.arazor` | 路径输入与未保存确认 |
| `Components/InlineProbe.arazor`、`DynamicImageProbe.arazor` | M0 探针（保留作回归样例） |
| `App.cs`、`MainWindow.cs` | 纸张主题、Fluent light、边框/按钮样式、窗口生命周期与快捷键转发 |
| `tests/Inkstone.Tests` | 11 个 `.cs` 文件、30 个测试 |

## NativeAOT

```bash
dotnet publish samples/Inkstone/Inkstone.csproj -c Release -r osx-arm64 \
  --self-contained true -p:PublishAot=true
```

本机发布成功（大小与启动验证见 [RECORD.md](RECORD.md)）。

## 已知限制

- 没有自动保存、关闭 dirty 拦截、最近文件、文件树、多标签、导出、链接点击/Tooltip；不实现表格、HTML、脚注、任务列表、嵌套列表、引用内多块。
- 60KB 文档的预览是一次性构建 758 个控件；更大文档需要虚拟化/后台解析，v1 没有。
- 图片块只支持本地路径；同步图片路径语法只适合小图或稳定资源；远程 URL 不请求。
- 只验证 macOS arm64（JIT + NativeAOT/headless）；没有 Windows/Linux 真实桌面、系统 IME/辅助技术。
- 文件读写物理错误没有注入慢速 IO 的确定性时序测试；实现用取消 token、版本判断、`SemaphoreSlim` 和调用时快照。
- 文本编码严格为 UTF-8；原文件 BOM 不保留，CRLF 规范化为 LF。
- 动态图片的 `ToImageSource` 不管理 Bitmap 生命周期；它和旧的 `LoadImage` 共享进程内缓存。
