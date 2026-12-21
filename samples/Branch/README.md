# Branch

本地层级大纲笔记，Arazor 的第四个真实试水项目。它用真实的递归组件树来写一个能用的 outliner。

![Branch 主界面](Screenshot.png)

产品边界见 [SPEC.md](SPEC.md)，逐阶段构建/测试记录见 [RECORD.md](RECORD.md)，最终复盘见 [RETROSPECTIVE.md](RETROSPECTIVE.md)，编码代理约定见 [AGENTS.md](AGENTS.md)。

## 这个项目要验证什么

FlowDeck 覆盖了拖拽、多列表和撤销；LogLens 覆盖了后台流式读取、批量更新和虚拟化。到 Branch 之前，仓库没有**递归组件、递归 keyed 子组件行和深层子树生命周期**的样例。

Branch 的 `Components/OutlineNodeView.arazor` 在自己的标记里再次写：

```razor
@foreach (var child in Node.Children) {
    <OutlineNodeView @key="child.Id" Node="@child" Session="@Session" />
}
```

每个节点都是同一个递归组件的新实例，展开状态和标题放在模型的 `Signal` 里，而不是藏在组件局部状态中。

本轮验证到：

- 自引用 `.arazor` 能在当前源生成器下编译；
- keyed 递归组件在同级插入和 `ReactiveList.Move` 时复用既有实例；
- 折叠/删除节点及切换文档会调用子树组件的 `OnUnmount`；
- 100 层深链和 1,000 个节点能渲染；
- 没有发现需要修改 `src/` 的 Arazor 运行时或生成器缺陷。

## 功能

- 层级大纲：任意嵌套、展开/折叠、行内直接编辑标题；
- 工具栏：添加子项/同级/顶层、缩进/反缩进、上移/下移、删除、全部展开/全部折叠；
- 键盘优先的编辑（焦点在标题框时）：`Enter` 添加同级，`Ctrl/Cmd+Enter` 添加子项，`Tab` 缩进，`Shift+Tab` 反缩进，`Alt+↑/↓` 移动；
- 删除确认、选中高亮、空状态；
- 本地 `.branch.json` 文件：启动载入、600ms 自动保存、手动保存、打开/新建、损坏文件先备份再恢复；
- 窗口级 `Ctrl/Cmd+S/O/N`；
- 可选截图测试、NativeAOT。

明确不做：撤销/重做、拖拽排序、富文本/Markdown、搜索过滤、附件/图片、同步协作、多文档标签、树形虚拟化。

## 运行

需要 .NET 10 SDK。基本运行方式：

```bash
dotnet run --project samples/Branch/Branch.csproj
```

默认文档路径是应用数据目录下的 `Branch/outline.json`。测试和临时演示可以用环境变量覆盖：

```bash
BRANCH_DOCUMENT=/tmp/my-outline.branch.json dotnet run --project samples/Branch/Branch.csproj
```

第一次启动若文件不存在，会创建带多层示例的大纲并立即保存。已有的损坏文件在启动时会先移动备份为 `<原名>.broken-<yyyyMMdd-HHmmss>`，再创建示例；坏 JSON 不会被静默覆盖。

## 快捷键

| 快捷键 | 行为 |
|---|---|
| `Enter` | 在当前节点后添加同级，聚焦并全选新标题 |
| `Ctrl/Cmd + Enter` | 在当前节点下添加子项 |
| `Tab` / `Shift+Tab` | 缩进 / 反缩进当前节点 |
| `Alt + ↑ / ↓` | 同一级里上移 / 下移 |
| `Ctrl/Cmd + S` | 立即保存 |
| `Ctrl/Cmd + O` | 打开大纲文件弹窗 |
| `Ctrl/Cmd + N` | 新建大纲文件弹窗 |
| `Esc` | 关闭弹窗/确认框 |

标题框下的 `Tab` 始终被消费，不能缩进时是无操作；它不是浏览器式的焦点切换键。

## 文档格式

```json
{
  "version": 1,
  "roots": [
    {
      "id": "1b0f...",
      "title": "欢迎使用 Branch",
      "expanded": true,
      "children": [
        { "id": "...", "title": "子项", "children": [] }
      ]
    }
  ]
}
```

- `version` 必须是 1，缺失也会报错；
- 缺少 `title` 用“未命名”，缺少 `expanded` 用 `true`，`children` 缺失或 null 当空数组；
- 缺少、为空或重复的 `id` 加载时自动重新生成，保证 key 唯一；
- 保存用临时文件 + 原子替换；写入失败保留 `Dirty` 并显示错误；
- 展开状态和顺序属于文档，会保存；选中、焦点、保存状态不保存；
- 自动保存只写当前路径；切换文件/新建/关闭窗口前会同步 flush。

第一版没有最近路径设置；重启回到 `BRANCH_DOCUMENT` 或默认路径。

## 构建与测试

```bash
dotnet build samples/Branch/Branch.csproj
dotnet test samples/Branch/tests/Branch.Tests/Branch.Tests.csproj
```

测试是 xUnit v3 + Avalonia.Headless.XUnit + Skia，48 个测试，约 6 秒。设置 `BRANCH_DOCUMENT` 指向每个测试独立的临时路径，关闭并行。

覆盖：

- 自引用组件递归渲染、4 层树、100 层深链；
- 折叠/展开的组件挂载与 `OnUnmount`、keyed 同级插入/移动复用、切换文档卸载旧树；
- 模型操作：添加、缩进/反缩进、上下移动、删除邻居选择、折叠选中、全部展开/折叠、路径与计数；
- 行内标题双向更新、Enter/Ctrl+Enter/Tab/Shift+Tab/Alt+↑↓、焦点延迟请求、删除确认；
- 自动保存、手动保存、窗口关闭 flush、打开/新建、无效 JSON/路径、启动损坏文件备份、保存失败恢复；
- 500/1,000 节点性能与可视控件数、自动保存延迟、空文档；
- 可选截图测试。

离线 NuGet 还原可能有 `NU1900` 审计警告；离线验证可加 `-p:NuGetAudit=false`。

截图按需生成：

```bash
BRANCH_SCREENSHOT_PATH="$PWD/samples/Branch/Screenshot.png" \
  dotnet test samples/Branch/tests/Branch.Tests/Branch.Tests.csproj \
  --filter FullyQualifiedName~ScreenshotTests
```

## 性能

本机 Debug、Avalonia.Headless、macOS arm64；时间包含 `BranchUi.OpenApp` 的显示/布局/渲染等待，控件数为可视树里的 `Control` 总数：

| 场景 | 打开耗时 | 其它 | 细节 |
|---|---:|---|---|
| 100 层深链 | 129 ms | 折叠 28 ms，展开 184 ms | 100 个 `OutlineNodeView`，1,043 个控件 |
| 500 节点（20 顶层 × 24 子项） | 1,042 ms | 全部折叠 194 ms | 500 个视图，3,606 个控件 |
| 1,000 节点（40 顶层 × 24 子项） | 1,323 ms | 全部折叠 224 ms | 1,000 个视图，7,166 个控件 |
| 标题修改 → 自动保存落盘 | — | 613 ms | 含 600 ms 去抖 |

数字只作趋势参考。树没有虚拟化：展开的每个节点都是真实组件和控件。500–1,000 节点已经能感受到打开成本，典型的手写大纲规模远低于此。

## 工程结构

| 路径 | 作用 |
|---|---|
| `MainView.arazor` | 页面状态、文件弹窗/自动保存、工具栏、递归根列表、状态栏 |
| `Components/OutlineNodeView.arazor` | 递归节点组件：展开按钮、标题 TextBox、子节点递归 |
| `Components/TextPromptDialog.arazor`、`ConfirmDialog.arazor` | 路径输入/新建/打开与删除确认 |
| `Components/RecursionProbe.arazor` | M0 的最小自引用探针；保留为递归回归样例 |
| `Models/OutlineNode.cs` | 节点模型：Title/Expanded/IsSelected 信号 + 子列表 + Parent |
| `Services/OutlineSession.cs` | 选择、聚焦请求、结构编辑、展开折叠、计数与子组件诊断 |
| `Services/OutlineDocumentStore.cs`、`OutlineDocumentModels.cs` | JSON DTO、源生成 context、路径解析、原子保存、坏文件恢复 |
| `tests/Branch.Tests/` | 15 个测试文件、48 个测试 |

工程直接引用 `src/Arazor.Runtime` 和 `src/Arazor.Generator`，不引用发布版 Arazor 包。

## 设计备注

- `OutlineSession` 是纯 C# 模型；UI 线程执行全部结构修改。节点 Title/Expanded 用 `Signal<T>`，Children 用 `ReactiveList<OutlineNode>`，递归组件通过读取这些信号跟踪变化。
- `OutlineNodeView` 始终读取模型的展开状态；折叠时整个子树分支消失，组件 `OnUnmount` 被调用；展开时新建。组件中 `[State]` 不承载文档数据。
- `FocusRequested` 是 `Signal<NodeFocusRequest?>`；节点组件的 `[Effect]` 等目标进入树后 `Dispatcher.UIThread.Post` 聚焦。新建/缩进/移动后由它恢复输入焦点。
- 编辑器每一行都是标题 `TextBox`，没有显示/编辑双模式；焦点驱动 `Selected` 和选中背景。
- 删除无 undo，因此必须确认；`ConfirmDialog` 显示节点标题和子树数量。
- 自动保存用 `Task.Delay(600)` + `Dispatcher.UIThread.Post`，而不是 `DispatcherTimer`：后者的 Tick 在没有窗口时钟的 headless 测试驱动下不工作（只是测试驱动限制，不是 Arazor 缺陷）。
- 保存状态：`Dirty` 时显示“等待保存…”；失败显示“保存失败”且保留 Dirty；成功显示“已保存 HH:mm:ss”。
- JSON source-gen context 设置 `MaxDepth=256` 来支持 100 层大纲（.NET 默认 64 层）；这是序列化器设置，不是 Arazor 问题。
- 根 `OnUnmount` 不可靠（窗口关闭不触发）；`MainWindow.Closing` 显式调用 `MainView.StopForClose`，取消去抖任务并在 Dirty 时同步保存；`OnUnmount` 里也调用一次以覆盖被替换的场景。

## 已知限制

- 没有 undo/redo；删除前有确认，但误删后不能撤销；
- 没有树虚拟化；1000 个展开节点打开约 1.3 秒；典型的个人大纲规模足够；
- 无搜索、过滤、拖拽、折叠快捷键（可用工具栏）、富文本和移动端布局；
- 第一版没有最近路径/设置；启动路径由 `BRANCH_DOCUMENT` 或应用数据目录决定；
- 打开一个无效文件时保留当前会话并显示提示；启动时的损坏默认文件会被备份后替换为新示例；
- 如果启动损坏文件连备份都失败，会暂停自动保存而不是覆盖原文件；只有这种极端路径下需要用户手动保存；
- 只在 macOS arm64 的 JIT + NativeAOT 上验证；Windows/Linux 真实桌面未验证；
- 没有测真实窗口的窗口移动/缩放、系统 IME、输入法和辅助技术。

## NativeAOT

```bash
dotnet publish samples/Branch/Branch.csproj -c Release -r osx-arm64 \
  --self-contained true -p:PublishAot=true
```

本机发布成功，约 17 MB；用 `BRANCH_DOCUMENT` 指向临时路径启动后存活 3 秒，并写出示例 `outline.branch.json`。JSON 序列化使用 `BranchJsonContext` 源生成。

## Arazor 反馈

本轮没有发现需要修改运行时或生成器的 bug，也没有新增 `tests/Arazor.Tests` 回归。实际得到的是关于递归组件的明确证据：

- `.arazor` 组件可以自引用；
- 递归组件行可以带 `@key`，并且同级插入/`ReactiveList.Move` 能复用实例；
- 折叠、删除和切换文档会让递归子树收到 `OnUnmount`；
- 100 层自引用生成代码没有栈溢出或缺诊断。

根 README 和 Arazor skill 已增加 Branch 链接与递归组件说明。另有两条实践记录写进了 skill：`Rx.Batch` 切换关联状态、窗口关闭时根 `OnUnmount` 不会触发。详细失败/边界/性能数字见 [RECORD.md](RECORD.md) 与 [RETROSPECTIVE.md](RETROSPECTIVE.md)。
