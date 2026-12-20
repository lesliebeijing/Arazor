# Zipster RECORD

实现与验证记录。规范见 [SPEC.md](SPEC.md)，用法见 [README.md](README.md)。

## 2026-12-20 — 从 SPEC 到完整样例

### M0 — 规格与骨架

- 先写 `SPEC.md`（格式矩阵、服务 API、UI 布局、交互、安全边界、测试与里程碑），再开始代码。
- 建 `samples/Zipster`：`Zipster.csproj`（net10.0、Arazor 仓库源码、Avalonia 12.2.1、SharpCompress 1.0.0）、
  `Program.cs`、`App.cs`（Fluent 浅色主题 + tool/ghost/colhead/primary 样式）、`MainWindow.cs`。

### M1 — 读与浏览

- `Models/ArchiveModels.cs`：`ArchiveKind`、`ArchiveListing`、`ArchiveEntryInfo`、进度/结果记录、`ArchiveException`。
- `Services/ArchiveService.cs`：内容嗅探（ZIP/7Z/RAR 魔数、GZ→TAR 头）、`OpenAsync`。
  - ZIP 用 `ZipArchive`；TAR/TAR.GZ 用 `TarReader`；GZ/7Z/RAR 用 SharpCompress。
  - 发现：SharpCompress 的 `ArchiveFactory.Open` 会把 `.tar.gz` 当成“一个 GZip 条目”（只有一个无名 entry），
    所以 TAR.GZ 必须走 `GZipStream + TarReader`，不能偷懒统一交给 SharpCompress。
  - TAR 用 `TarReader` 自动消化 PAX 扩展头；`TarWriter` 写的 PAX 目录条目带尾部 `/`，规范化时去掉。
- `Services/BrowseService.cs` + `Models/BrowseRow.cs`：listing → 行；由路径推导文件夹并聚合子孙大小；
  `..` 行、目录优先排序、大小/压缩后/时间/类型列、未知值为 `—`、图标颜色。
- `MainView.arazor` 骨架：欢迎页、工具栏、路径条、`ListBox @template` 虚拟化列表、预览面板、状态栏。

### M2 — 写与操作

- `CreateAsync`：ZIP/TAR/TAR.GZ，`CompressionPreset` 四档；先写 `.zipster-*.tmp` 再原子 `File.Move`；
  文件夹展开为目录+子孙条目、空目录保留、重解析点跳过、目标自身跳过、顶层重名报错、取消清理临时文件。
- `ExtractAsync`：全部/按名字集合；`overwrite`；冲突查询 `FindConflicts`；Zip Slip 安全校验；
  TAR 特殊条目跳过并计数；每项进度；失败变 `ArchiveException`。
- `DeleteFromZipAsync`：按条目或目录前缀重建 ZIP，原子替换；非 ZIP 抛错。
- `TestAsync`：逐条读完 + CRC32 比对（`Crc32` 用 0xEDB88320 小表）；失败返回 `Ok=false`，不抛。
- `PreviewAsync` / `PreviewFileAsync`：最多 48 KB，UTF-8/UTF-16 严格解码，二进制判定与截断标志。
- UI 接上：添加对话框（格式、级别、默认文件名）、确认框（删除/覆盖）、消息框（测试结果）、
  原生文件/文件夹选择器、可编辑路径框回车、排序、双击进入/打开。

### M3 — 测试与打磨

- `tests/Zipster.Tests`：20 个 `ArchiveServiceTests`、5 个 `BrowseServiceTests`、7 个 `ZipsterUiTests`、
  1 个可选的 `ScreenshotTests`（`ZIPSTER_SCREENSHOT_PATH`）。
- Fixtures：`Zipster.7z`（py7zr 生成）、`Rar4.rar` / `Rar5.rar`（SharpCompress 上游测试归档的未修改副本），
  来源与内容记在 `Fixtures/README.md`。
- 截图（`Screenshot.png`，1360×840）用临时 ZIP 的 9 个文件、选中 `README.md` 显示文本预览后 `CaptureRenderedFrame()`。
- 打磨：预览 `ScrollViewer` 起初 `HorizontalScrollBarVisibility="Auto"` 导致 TextBlock 不换行、文字被裁掉——
  改 `Disabled` 后正常折行；工具栏按钮在禁用时加了 `Opacity` 绑定，`..` 行图标从 `..` 改成 `↑`。

### 测试过程中修掉的 bug

- `DeleteFromZipAsync` 重建 ZIP 时在 `target.Open()` 写完之后才设 `LastWriteTime`，
  `ZipArchive` 抛 `IOException: Cannot modify entry in Create mode after entry has been opened for writing`。
  修复：进 create 模式后、打开写流之前设时间（读源条目的时间不受影响）。
- 测试第一次跑 `ArchiveServiceTests` 20 项里这 1 项失败，其余 19 项通过；修复后 20/20。

### 验证结果

| 检查 | 命令 | 结果 |
|---|---|---|
| 应用构建 | `dotnet build samples/Zipster/Zipster.csproj -p:NuGetAudit=false` | 成功，0 警告 0 错误 |
| 全量测试 | `dotnet test samples/Zipster/tests/Zipster.Tests/Zipster.Tests.csproj -p:NuGetAudit=false` | 33 通过，0 失败（20 服务 + 5 浏览 + 7 UI + 1 截图占位） |
| 截图 | `ZIPSTER_SCREENSHOT_PATH=... dotnet test ... --filter FullyQualifiedName~ScreenshotTests` | 生成 `Screenshot.png` |
| 全仓库测试 | `dotnet test tests/Arazor.Tests -p:NuGetAudit=false` | 562 通过，0 失败 |
| NativeAOT | `dotnet publish samples/Zipster/Zipster.csproj -c Release -r osx-arm64 --self-contained true -p:PublishAot=true -p:NuGetAudit=false -o /tmp/zipster-aot` | 成功，产出 arm64 可执行文件（约 21 MB；连同原生库约 100 MB）；启动冒烟 4 秒仍在运行，无 stderr |

### Arazor 使用观察

- 本次不需要改 `src/Arazor.*`，没有发现新的框架 bug。
- 弹窗组件用 `OnMount` 把 `[Param]` 的默认值写进 `[State]`（`TextPromptDialog` 的既有模式）；
  根 `<Panel>` 最后两个 `@if` 分支分别承载 Confirm / Message 弹窗。
- `@template` 行里绑定 `IBrush` 属性（`row.IconBackground`）、在模板外挂 `@onDoubleTapped` 走 `SelectedItem` 都正常；
  `SelectedItem="@_selectedRow"` + `@onSelectionChanged` 用抑制标志避免重建行时的重入。
- `[State] ArchiveListing? _listing` 等大对象以引用通知；派生字符串（状态栏、列头）用 `[Derived]` 惰性重算。
- `Progress<T>` 回调写状态字段在 headless 驱动下也正常；列表集合只在 UI 线程改动。
