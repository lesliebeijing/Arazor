# FlowDeck

本地离线看板示例应用，使用 .NET 10、Arazor 仓库当前源码和 Avalonia 12.2.1 编写。窗口、组件、弹窗和交互全部在 C# 与 `.arazor` 中实现，工程中没有 XAML。

![FlowDeck 主界面](Screenshot.png)

FlowDeck 是继 SnippetVault 之后 Arazor 的第二个真实试水项目。产品边界、技术决定和里程碑见 [SPEC.md](SPEC.md)，每阶段的过程记录见 [RECORD.md](RECORD.md)，最终复盘见 [RETROSPECTIVE.md](RETROSPECTIVE.md)，给后续编码代理的约定见 [AGENTS.md](AGENTS.md)。

## 功能

- 多个看板页签：新建、切换、重命名、删除（删除前确认，至少保留一个）；
- 看板内列：新建、重命名、删除；卡片：新建、编辑、删除；
- 左键拖拽卡片：列内排序、跨列移动、浮层、插入指示线、目标列高亮、按 Esc 或放到列外取消；
- 卡片键盘操作：`Enter` 编辑、`Delete` 删除、`Ctrl/⌘ + 方向键` 移动；
- 按标题和备注搜索过滤，大小写不敏感；过滤时禁用拖拽与键盘移动；
- 撤销/重做，新操作清空重做栈；
- 卡片右键菜单（编辑/删除）；
- 本地 JSON 自动加载和保存，300ms 防抖、串行写入、关闭时同步刷盘；
- 损坏文件自动备份并在界面提示；加载、保存失败有可读状态；
- 固定 Fluent 深色主题，空列/空搜索/无匹配等空状态。

明确不做：卡片标签、截止日期、附件、富文本、列拖拽排序、卡片虚拟化、拖拽自动滚动、外部文件拖入。

## 运行

需要 .NET 10 SDK。在仓库根目录运行：

```bash
dotnet run --project samples/FlowDeck/FlowDeck.csproj
```

窗口标题为 `FlowDeck`，默认大小 1280×800，最小 960×620。界面语言为简体中文。

数据默认保存在应用数据目录下的 `FlowDeck/workspace.json`（由 `Environment.SpecialFolder.ApplicationData` 解析）。也可以用环境变量覆盖：

```bash
FLOWDECK_DATA=/tmp/flowdeck-workspace.json dotnet run --project samples/FlowDeck/FlowDeck.csproj
```

## 快捷键

| 快捷键 | 行为 |
|---|---|
| `Ctrl/Cmd + Z` | 撤销 |
| `Ctrl/Cmd + Shift + Z` 或 `Ctrl/Cmd + Y` | 重做 |
| `Ctrl/Cmd + F` | 聚焦搜索框 |
| `Esc` | 关闭弹窗、取消拖拽 |
| 卡片获得焦点后按 `Enter` | 编辑卡片 |
| 卡片获得焦点后按 `Delete`/`Backspace` | 删除卡片（先确认） |
| 卡片获得焦点后按 `Ctrl/Cmd + ↑/↓` | 在当前列内上移/下移 |
| 卡片获得焦点后按 `Ctrl/Cmd + ←/→` | 移到相邻列的同一位置 |

快捷键是组件里标了 `[Shortcut]` 的方法，一个方法上 `Ctrl` 和 `Cmd` 各写一个手势。焦点在文本框中时，平台的撤销、重做键留给输入框，弹窗打开时快捷键等着——这两条是框架代劳的。

## 构建与测试

```bash
dotnet build samples/FlowDeck/FlowDeck.csproj
dotnet test samples/FlowDeck/tests/FlowDeck.Tests/FlowDeck.Tests.csproj
```

测试使用 xUnit v3、Avalonia.Headless 和真实 Skia 渲染，覆盖模型移动语义、嵌套键控列表、卡片/列/看板 CRUD、持久化与损坏恢复、保存失败、拖拽和键盘交互、搜索、撤销/重做、快捷键、卡片右键菜单、性能探针等。共 43 个测试。

可选的 NativeAOT 发布（macOS arm64）：

```bash
dotnet publish samples/FlowDeck/FlowDeck.csproj -c Release -r osx-arm64 --self-contained true -p:PublishAot=true
```

实际发布成功，生成约 17 MB 的原生可执行文件，启动后存活 3 秒的冒烟检查通过。JSON 使用 `Services/FlowDeckJsonContext.cs` 的源生成序列化，不依赖运行时反射。

截图由测试显式生成，普通测试不写文件：

```bash
FLOWDECK_SCREENSHOT_PATH="$PWD/samples/FlowDeck/Screenshot.png" \
  dotnet test samples/FlowDeck/tests/FlowDeck.Tests/FlowDeck.Tests.csproj \
  --filter FullyQualifiedName~ScreenshotTests
```

## 性能探针

本机 Debug、Avalonia.Headless、macOS arm64，3 列 × 80 张卡片，数据对象在计时前建好：

| 操作 | 耗时 | 结果 |
|---|---:|---|
| 加载并渲染 240 张卡片 | 74 ms | 创建 240 个卡片控件 |
| 过滤到 1 张卡片 | 12 ms | 剩余 1 个卡片控件 |
| 在 80 张卡片的列中移动一张卡片 | 29 ms | 顺序更新，焦点恢复 |

数字只作本机参考，不是严格 benchmark。卡片列表故意使用嵌套的 `@foreach` + `@key`，不做虚拟化：卡片行要接收指针拖拽、键盘焦点和右键菜单；列内卡片数量按个人看板规模控制。

## 工程结构

| 路径 | 作用 |
|---|---|
| `MainView.arazor` | 页面状态、看板布局、拖拽、搜索、弹窗、快捷键、卡片的右键菜单 |
| `Components/CardEditorDialog.arazor` | 新建/编辑卡片弹窗：自己的组件，用 `Dialog.Show` 显示 |
| `Components/CardEdit.cs` | 卡片编辑器关掉时带回的结果 |
| `AppStyles.arazor` | 应用的样式表：按钮和列的几条规则 |
| `Models/Workspace.cs` | 不可变领域模型 |
| `Services/BoardOps.cs` | 看板/列/卡片纯函数操作和移动规则 |
| `Services/UndoHistory.cs` | 快照撤销/重做栈（容量 100） |
| `Services/FlowDeckStore.cs` | 路径解析、DTO、原子读写、损坏备份 |
| `Services/FlowDeckJsonContext.cs` | `System.Text.Json` 源生成上下文 |
| `tests/FlowDeck.Tests/` | xUnit v3 + Avalonia.Headless 测试 |

本工程直接 `ProjectReference` 引用 `src/Arazor.Runtime` 和 `src/Arazor.Generator`，用于发现问题时在同一 checkout 中修复和验证；它是仓库内开发示例，不依赖发布版 Arazor NuGet 包。

## 实现备注

- 视图不直接绑定嵌套对象属性：所有修改经 `BoardOps` 返回新 `Workspace`，整体替换一个 `[State]`。Arazor 的键控行要求 key 和行数据都相等才复用，因此改一张卡片会重建所在列的行；键盘移动后的焦点按卡片 Id 重新找回。
- 拖拽使用指针事件 + `Pointer.Capture`，不用 Avalonia 原生 `DragDrop`，这样 headless 测试能模拟。落点通过 `InputHitTest` 找目标列，再用视觉树中卡片的坐标算插入索引。
- 拖拽期间使用普通字段保存中间状态，只有浮层、指示线和目标列高亮进入 `[State]`；列表绑定不在每次指针移动时重跑。
- 撤销/重做保存完整 `Workspace` 快照，不包含当前看板、搜索词、焦点和弹窗。切换看板不是历史操作，但会保存 `activeBoardId` 并清空搜索。
- 自动保存有 300ms 防抖，但同一时刻只有一个写入任务；取消防抖后保存循环取最新快照，关闭时取消未完成写入并同步刷最新快照。`FlowDeckStore` 的写闸门保证窗口关闭时的同步写入不会被更早的异步写入反超。
- 过滤状态下鼠标拖动不会变成一次编辑点击：`_pressMoved` 记录是否移动超过阈值。
- 右键菜单写在卡片的标记里：`<ContextMenu>` 作为子元素，就是这张卡片的菜单，每一张各有一份；菜单项的编辑/删除和点击、键盘走同一组方法。
- 弹窗分两种。看板/列的名称输入和删除确认用弹窗服务：`await Dialog.Prompt(...)`、`await Dialog.Confirm(...)`，答案回来再做事，页面里没有“哪个弹窗开着”的状态。卡片编辑器是自己的组件：`await Dialog.Show(this, new CardEditorDialog { ... }).Result`，组件里用 `CloseDialog(结果)` 关掉自己；`Escape` 和点遮罩也是它关。
- 快捷键是标了 `[Shortcut]` 的方法，`MainWindow` 不接 `KeyDown`；关窗时没写完的保存在 `OnUnmount` 里同步刷盘（窗口关闭时组件会被释放），`MainWindow` 不接 `Closing`。

## 已知限制

- 卡片列表不虚拟化；240 张卡片的探针结果见上，更多卡片会增加控件数量。
- 拖拽不做自动滚动，列内卡片很多时需要先滚动到目标区域。
- 不解码/显示图片，不支持列拖拽排序、触摸拖拽和外部文件拖入。
- 加载态的“禁止编辑”和指针捕获丢失（如窗口失焦）路径没有自动化测试；加载遮罩、禁用逻辑和捕获丢失处理已在代码中。
- 卡片右键菜单的 popup 打开没有在 headless 中自动化，测试直接调用菜单项回调；实际右键弹窗需要人工验收。
- 主题固定为深色。
