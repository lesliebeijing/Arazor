# Snippet Vault

一个离线的本地代码片段管理器，使用 .NET 10、Arazor 0.7.0 和 Avalonia 12.2.1 编写。窗口、状态与组件全部在 C# 和 `.arazor` 中实现，工程中没有 XAML。

产品边界、数据格式和里程碑验收见 [SPEC.md](SPEC.md)，给后续编码代理的约定见 [AGENTS.md](AGENTS.md)。

## 功能

- 新建、编辑、删除、收藏、复制代码片段；
- 按标题、语言、标签、正文搜索，按标签和收藏过滤；
- 未保存修改在切换、新建和删除前用确认弹窗保护；
- 本地 JSON 自动加载与保存，临时文件写入后替换，损坏文件自动备份；
- JSON 导出和追加导入，导入条目使用新的 `Guid`；
- 深色三栏界面、空状态、状态栏、搜索无结果提示；
- `Ctrl/Cmd+S`、`Ctrl/Cmd+N`、`Ctrl/Cmd+F` 快捷键；
- 列表使用 `ListBox` + `@template` 虚拟化，只创建可视区的行控件。

## 运行

需要 .NET 10 SDK。

```bash
dotnet run
```

窗口标题为 `Snippet Vault`，默认大小约 1180×760。界面语言为简体中文。

数据默认保存在应用数据目录下的 `SnippetVault/snippets.json`，由 .NET 的 `Environment.SpecialFolder.ApplicationData` 解析。也可以设置环境变量覆盖数据文件路径：

```bash
SNIPPET_VAULT_DATA=/tmp/snippetvault-data.json dotnet run
```

## 快捷键

| 快捷键 | 行为 |
|---|---|
| `Ctrl/Cmd + S` | 保存当前编辑器内容 |
| `Ctrl/Cmd + N` | 新建片段；有未保存修改时先确认 |
| `Ctrl/Cmd + F` | 将焦点移到搜索框 |
| `Esc` | 关闭确认弹窗 |
| `↑ / ↓` | 焦点在片段列表时，切换到上一个/下一个片段；未保存修改同样会先确认 |

## 构建与测试

```bash
dotnet build
dotnet test tests/SnippetVault.Tests/SnippetVault.Tests.csproj
```

测试使用 Avalonia Headless 与真实 Skia 渲染，覆盖编辑流程、搜索/过滤、确认弹窗、复制、持久化、损坏文件恢复、保存失败、快捷键、导入导出和 2000 条数据的模板虚拟化。

可选的 NativeAOT 发布：

```bash
dotnet publish SnippetVault.csproj -c Release -r osx-arm64 --self-contained true -p:PublishAot=true
```

`Services/SnippetJsonContext.cs` 为 JSON 提供源生成序列化，不依赖运行时反射。当前工程在 macOS arm64 上已成功做 NativeAOT 发布，发布出的可执行文件能够启动。

## 工程结构

| 路径 | 作用 |
|---|---|
| `MainView.arazor` | 页面状态、搜索、虚拟化片段列表、编辑器、状态栏 |
| `Components/TagSidebar.arazor` | 数量、收藏过滤、标签过滤和文件入口 |
| `Components/ConfirmDialog.arazor` | 基于插槽和回调的模态确认框 |
| `Models/` | 响应式领域模型和标签统计项 |
| `Services/SnippetStore.cs` | JSON DTO、加载、原子保存、导入导出 |
| `Services/SnippetQuery.cs` | 搜索、标签统计和过滤规则 |
| `Services/SnippetJsonContext.cs` | `System.Text.Json` 源生成上下文 |
| `tests/SnippetVault.Tests/` | xUnit v3 + Avalonia.Headless 测试 |

## 实现备注

- 编辑器草稿使用独立的 `[State]` 字段，保存时才写回 `Snippet` 模型。
- `IsDirty` 直接从 `ReactiveList<Snippet>` 读取选中项，避免缓存对象引用导致属性变化不传播。
- 列表采用 `ListBox` 和 `@template`，行根节点是带 `snippet` 样式的 `Button`，点击仍由主页面统一处理，不依赖 `ListBox.SelectedItem`。
- 详情与已知 Arazor 限制记录在 `SPEC.md` 的“风险与对策”一节。
