# Forge — Arazor 专用 IDE

![Forge](Screenshot.png)

Forge 是用 Arazor + Avalonia 写的桌面 IDE：用 **AvaloniaEdit** 做文本编辑，用仓库自己的
[`Arazor.LanguageServer`](../../src/Arazor.LanguageServer) 做 `.arazor` 语义，用 `netcoredbg`（DAP）做本机 .NET 调试。
实现到 **M5**：工作台、LSP、构建/运行/搜索、断点调试和 dogfooding 测试都可用。

完整目标、边界和验收见 [SPEC.md](SPEC.md)；已经验证过的内容、命令、失败与决定见 [RECORD.md](RECORD.md)。

## 当前可用

- 工作区、可展开文件树、标签页、AvaloniaEdit、`.arazor` TextMate 高亮；
- dirty/保存、外部修改自动重载或冲突提示、工作区/标签/活动文件/展开目录/窗口尺寸/断点恢复；
- 命令面板、快速打开、工作区搜索（区分大小写 / 全词 / 正则）；
- Arazor LSP：`.arazor` 的 diagnostics（Problems + 波浪下划线）、hover、转到定义、查找引用、
  documentHighlight、completion、rename；`.cs` 文件的 hover 和转到定义（含本地变量、
  工程内类型和元数据符号），并同步编辑器里的未保存 C# 文本；状态、重启、语言服务器日志、文件变化通知；
- `forge.json` 启动配置、启动项目选择、Debug 构建、运行、输出 channel 和取消；
- netcoredbg 调试：gutter/F9 断点、断点列表与持久化、F5 启动/继续、F10/F11/Shift+F11 单步、Shift+F5 停止；
  线程、调用栈、变量、Debug Console 和求值/watch 输入；`.arazor` 断点映射到源码行；
- headless 测试、NativeAOT 发布、真实 Avalonia 窗口和真实 Arazor LSP/DAP 的集成测试。

## 运行

需要 .NET 10 SDK。开发时先构建语言服务（Forge 会把它作为子进程启动）：

```bash
dotnet build src/Arazor.LanguageServer/Arazor.LanguageServer.csproj
dotnet run --project samples/Forge/Forge.csproj
```

Forge 查找语言服务的顺序：

1. 环境变量 `FORGE_ARAZOR_LSP` 指向的 `Arazor.LanguageServer.dll`；
2. 应用目录的 `lsp/Arazor.LanguageServer.dll`（未来打包用）；
3. 从应用目录或当前目录向上找到 `Arazor.slnx` 后，`src/Arazor.LanguageServer/bin/{Debug,Release}/net10.0/Arazor.LanguageServer.dll`。

dotnet 从 `FORGE_DOTNET_PATH`、`DOTNET_ROOT` 或 `PATH` 找。状态文件默认在
`~/Library/Application Support/Forge/state.json`（macOS）；可用 `FORGE_STATE_FILE` 覆盖，日志目录用
`FORGE_LOG_DIRECTORY` 覆盖。

调试需要 MIT 许可的 **netcoredbg**（M0 验证版本：release 3.2.0-1092，macOS arm64 包）。
用 `FORGE_NETCOREDBG` 指向可执行文件，或者放到 `<应用目录>/tools/netcoredbg/netcoredbg` / PATH。
不要使用 `vsdbg`。

## 在 Forge 里操作

| 操作 | 快捷键 |
|---|---|
| 快速打开文件 | `Super/Ctrl+P` |
| 命令面板 | `Super/Ctrl+Shift+P` 或 `F1` |
| 保存 / 关闭标签 | `Super/Ctrl+S` / `Super/Ctrl+W` |
| 搜索工作区 | `Super/Ctrl+Shift+F` |
| 构建 / 开始运行 | `Super/Ctrl+Shift+B` / `Ctrl+F5` |
| 转到定义 / 查找引用 | `F12` / `Shift+F12`；或 `⌘/Ctrl+单击` 符号（光标和视图跟到目标） |
| 重命名符号 | `F2` |
| 触发补全 | `Ctrl+Space` |
| 开始/继续调试 | `F5` |
| 切换断点 | `F9` |
| 单步跳过 / 进入 / 跳出 | `F10` / `F11` / `Shift+F11` |
| 停止调试 | `Shift+F5` |
| 关闭浮层 | `Esc` |

hover 用鼠标停在标识符上（约 350 ms）或从命令面板执行“显示光标处的悬停信息”。顶部栏有搜索、构建、运行
按钮；命令面板可切换 Problems/Output/调试控制台、停止构建/运行、选择启动项目、重启语言服务器和打开日志。

## 测试

```bash
# 调试器测试需要 netcoredbg；未设置 FORGE_NETCOREDBG 时相关测试会跳过。
FORGE_NETCOREDBG=/path/to/netcoredbg \
  dotnet test samples/Forge/tests/Forge.Tests/Forge.Tests.csproj -p:NuGetAudit=false

FORGE_SCREENSHOT_PATH=/tmp/forge.png \
  dotnet test samples/Forge/tests/Forge.Tests/Forge.Tests.csproj \
  --filter FullyQualifiedName~ScreenshotTests -p:NuGetAudit=false
```

测试包含 M0 探针项目（`Probes/`）、真实 Arazor.Demo 和 Forge 自身上的 LSP 集成、临时工作区工作台/构建/搜索
测试、真实 netcoredbg 的 `.arazor` 断点/单步/变量测试，以及 headless 截图。

## 当前边界

- 正式的分发打包（把语言服务器 / netcoredbg 一起发布）仍是 M6 的工作；当前开发运行从仓库构建产物或
  环境变量定位。
- rename 不应用带文件重命名的 `WorkspaceEdit`；completion 需手动触发，不处理 `additionalTextEdits` 和
  完整 snippet。
- 调试还不支持 attach、条件断点、异常过滤器 UI、Watch 持久化、对象展开；更多限制见 RECORD。
- 没有扩展宿主、终端、Git UI、远程开发或多根 workspace。
