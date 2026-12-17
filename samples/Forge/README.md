# Forge — Arazor 专用 IDE

Forge 是用 Arazor + Avalonia 写的桌面 IDE。它用 **AvaloniaEdit** 做文本编辑，用仓库自己的
[`Arazor.LanguageServer`](../../src/Arazor.LanguageServer) 做 `.arazor` 语义，用
`netcoredbg`（DAP）做调试的路线已在 M0 探针中验证；当前已经实现到 **M2（工作台 + Arazor LSP）**。

## 当前可用

- 打开工作区，展开文件树，标签页，AvaloniaEdit 文本编辑，`.arazor` TextMate 高亮；
- 未保存状态、保存、外部文件变化时自动重载干净文件 / 保留脏文件并提示冲突；
- 工作区、标签、活动文件、展开目录和窗口尺寸恢复；
- 命令面板（`Super+Shift+P` / `Ctrl+Shift+P`）、快速打开（`Super+P` / `Ctrl+P`）、快捷键；
- Arazor LSP：diagnostics（Problems 面板 + 编辑器波浪下划线）、hover、转到定义、查找引用、
  documentHighlight、completion、rename；
- LSP 状态、重启语言服务器、查看语言服务器日志；文件变化会通知 LSP；
- headless 测试、NativeAOT 发布路径和 M0 探针。

完整目标、边界和待办见 [SPEC.md](SPEC.md)；已经验证过的内容、命令和失败/决定记录见
[RECORD.md](RECORD.md)。

## 运行

需要 .NET 10 SDK。开发时先构建语言服务（Forge 会把它作为子进程启动），再运行 Forge：

```bash
dotnet build src/Arazor.LanguageServer/Arazor.LanguageServer.csproj
dotnet run --project samples/Forge/Forge.csproj
```

Forge 查找语言服务的顺序：

1. 环境变量 `FORGE_ARAZOR_LSP` 指向的 `Arazor.LanguageServer.dll`；
2. 应用目录的 `lsp/Arazor.LanguageServer.dll`（未来打包用）；
3. 从应用目录或当前目录向上找到 `Arazor.slnx` 后，`src/Arazor.LanguageServer/bin/{Debug,Release}/net10.0/Arazor.LanguageServer.dll`。

dotnet 从 `FORGE_DOTNET_PATH`、`DOTNET_ROOT` 或 `PATH` 找。状态文件默认在
`~/Library/Application Support/Forge/state.json`（macOS）；可用 `FORGE_STATE_FILE` 覆盖，日志目录可用
`FORGE_LOG_DIRECTORY` 覆盖。

## 在 Forge 里操作

| 操作 | 快捷键 |
|---|---|
| 快速打开文件 | `Super/Ctrl+P` |
| 命令面板 | `Super/Ctrl+Shift+P` 或 `F1` |
| 保存 / 关闭标签 | `Super/Ctrl+S` / `Super/Ctrl+W` |
| 转到定义 / 查找引用 | `F12` / `Shift+F12` |
| 重命名符号 | `F2` |
| 触发补全 | `Ctrl+Space` |
| 关闭浮层 | `Esc` |

hover 用鼠标停在标识符上（约 350 ms）或从命令面板执行“显示光标处的悬停信息”。命令面板里可以切换
“问题”面板、重启语言服务器、打开日志。

## 测试

```bash
# M0 的调试探针需要 netcoredbg（MIT，release 3.2.0-1092）；未设置时相关测试会跳过。
FORGE_NETCOREDBG=/path/to/netcoredbg \
  dotnet test samples/Forge/tests/Forge.Tests/Forge.Tests.csproj -p:NuGetAudit=false

FORGE_SCREENSHOT_PATH=/tmp/forge.png \
  dotnet test samples/Forge/tests/Forge.Tests/Forge.Tests.csproj \
  --filter FullyQualifiedName~ScreenshotTests -p:NuGetAudit=false
```

测试包含 M0 的探针项目（`Probes/`）、真实 Arazor.Demo 上的 LSP 集成、临时工作区里的工作台测试，以及
真实 Avalonia 窗口的 `.arazor` 断点测试。

## 当前边界

- 还没做 M3：构建/运行、全工作区搜索、Output/问题列表中的构建错误；
- 还没做 M4 调试器 UI；netcoredbg DAP 探针已在 `Probes/` 和 M0 记录里验证；
- rename 当前不应用带文件重命名的 `WorkspaceEdit`；completion 需要手动触发，不处理
  `additionalTextEdits`；
- 语言服务器和 netcoredbg 的正式打包/分发还没做（见 SPEC 的 M6）。

更多待办与验收条件在 [SPEC.md](SPEC.md)，M0/M1/M2 记录在 [RECORD.md](RECORD.md)。
