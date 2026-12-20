# Zipster — Arazor 的 WinRAR 风格压缩管理器

![Zipster](Screenshot.png)

Zipster 是一个可以直接使用的桌面压缩文件管理器示例：像 WinRAR 一样浏览压缩包里的目录、预览文本、
解压所选或全部文件、把文件/文件夹压成 ZIP / TAR / TAR.GZ，对 ZIP 删除条目，并测试压缩文件完整性。
它位于 `samples/Zipster`，使用 .NET 10、Avalonia 12.2.1 和本仓库当前的 `Arazor.Runtime` / `Arazor.Generator` 源码。

## 运行

```bash
dotnet run --project samples/Zipster/Zipster.csproj
```

可以：

- 点“打开压缩文件…” / “打开文件夹…”（原生选择器），或在上方路径框输入路径后回车；
- 在文件列表里双击文件夹进入、双击压缩文件打开；`..` 行或“上一级”返回；
- 选中文件后在右侧查看大小、压缩后大小、比率、修改时间、CRC32 和**文本预览**；
- 工具栏 **添加 / 解压所选 / 全部解压 / 测试 / 删除 / 刷新**，列头点击排序（再点反向）。

“添加”只在文件夹视图、选中了一个文件或文件夹时可用：它打开“添加到压缩文件”对话框，
可选 ZIP / TAR / TAR.GZ 和 仅存储 / 最快 / 标准 / 最大。创建成功后会直接打开新压缩文件。

## 支持的格式

| 格式 | 读取 | 创建 | 解压 | 删除条目 | CRC 校验 |
|---|---:|---:|---:|---:|---:|
| ZIP | ✅ | ✅ | ✅ | ✅ | ✅ |
| TAR | ✅ | ✅ | ✅ | — | — |
| TAR.GZ / TGZ | ✅ | ✅ | ✅ | — | — |
| GZ（单文件） | ✅ | — | ✅ | — | ✅ |
| 7Z | ✅ | — | ✅ | — | ✅（能拿到 CRC 时） |
| RAR（RAR4 / RAR5） | ✅ | — | ✅ | — | ✅（能拿到 CRC 时） |

- 格式按**文件内容**识别（魔数、GZip 解压后的 TAR 头），扩展名只用于文件列表图标和选择器过滤。
  把 ZIP 改名成 `.bin` 仍能打开，文本文件改名成 `.zip` 会报“无法识别的压缩格式”。
- ZIP 读写用 `System.IO.Compression.ZipArchive`（`Crc32`、`IsEncrypted`、`CompressedLength` 是 .NET 10 的 API）；
  TAR / TAR.GZ 用 `System.Formats.Tar.TarReader` / `TarWriter`（PAX，读取自动跳过 PAX 扩展头，不会把它们当条目）；
  GZ、7Z、RAR 的读取用 SharpCompress 1.0.0。它是唯一新增的第三方依赖，只用于读取。
- 加密归档可以列出（条目标记 `IsEncrypted`），但预览/解压会给出“不支持加密的压缩文件”的中文错误。
- TAR 的符号链接、硬链接、设备节点不列出（`SkippedEntryCount` 计数）；解压时同样跳过。

## 界面与行为

- 窗口默认 1360×840（最小 1100×700），浅色主题；根 `<Panel>` 里是主 `Grid` 和 `@if` 弹窗层。
- 表头与行模板使用同一组列宽：`名称 * | 大小 110 | 压缩后 110 | 类型 120 | 修改时间 150 | 比率 64`。
  列表是 `ListBox` + `@template` 的虚拟化列表，行数据是不可变 `BrowseRow` record；导航、排序、刷新时整体重建 `Rows`。
- 文件夹行的大小/压缩后大小是**子孙之和**（由条目路径推导文件夹，没有显式目录条目也行）。
  `..` 永远第一行，目录排在文件前，未知大小（TAR 的压缩后大小）显示 `—`。
- 右侧预览在选中项变化时取消上一个读取任务（`CancellationTokenSource`）；文本预览最多 48 KB，超出会注明；
  含 NUL、控制字符过多或不是有效 UTF-8/UTF-16 的内容显示“二进制文件”占位。
- 状态栏右侧是汇总（文件数、原始大小 → 压缩后、压缩率；文件夹视图是文件/文件夹数），左侧是状态消息；
  处理中显示不确定进度条和“正在解压 3/10 · path”之类的进度文字。
- 支持的原生选择器只走 `StorageProvider`（`OpenFilePickerAsync` / `OpenFolderPickerAsync`），拿到的路径必须能
  `TryGetLocalPath()`；不假设所有 `IStorageFile` 都有本地路径。

### 关键文件

| 文件 | 作用 |
|---|---|
| `MainView.arazor` | 整个主界面：欢迎页、工具栏、路径条、列表模板、预览、状态栏、流程方法 |
| `Components/AddArchiveDialog.arazor` | “添加到压缩文件”对话框：文件名、格式、级别，格式变化时同步默认扩展名 |
| `Components/ConfirmDialog.arazor` | 删除确认 / 覆盖确认（Esc、点遮罩关闭，键盘焦点循环） |
| `Components/MessageDialog.arazor` | 测试结果消息框 |
| `Models/ArchiveModels.cs` | `ArchiveKind`、`ArchiveListing`、`ArchiveEntryInfo`、进度/结果记录、`ArchiveException` |
| `Models/BrowseRow.cs` | 列表行的显示文字（大小、类型、图标、颜色）；只用不可变数据 |
| `Models/FormatText.cs` | 大小 / 比率 / 日期格式化（一位小数的 KB/MB/GB） |
| `Services/ArchiveService.cs` | 格式嗅探、列出、解压、创建、删除、测试、预览；Zip Slip 防护在这里 |
| `Services/BrowseService.cs` | listing / 文件系统目录 → `BrowseRow` 列表、排序、目录展开、聚合大小 |
| `Services/Crc32.cs` | 标准 CRC-32（0xEDB88320），流式 `Update` / `Complete` |
| `tests/Zipster.Tests` | 33 个测试 + RAR/7Z fixture + 可选截图测试 |
| `SPEC.md` | 产品、格式、API、交互与验收的完整规范 |

### 服务层 API

```csharp
var listing = await ArchiveService.OpenAsync("/tmp/demo.zip");
var conflictNames = ArchiveService.FindConflicts(listing, "/tmp/out");
var extracted = await ArchiveService.ExtractAsync("/tmp/demo.zip", "/tmp/out", overwrite: false);

await ArchiveService.CreateAsync("/tmp/demo.tar.gz", ArchiveKind.TarGz, CompressionPreset.Normal, [folder]);
await ArchiveService.DeleteFromZipAsync("/tmp/demo.zip", ["docs/old.txt"]);
var test = await ArchiveService.TestAsync("/tmp/demo.zip");
var preview = await ArchiveService.PreviewAsync("/tmp/demo.zip", listing.Entries.First(e => !e.IsDirectory));
```

- `OpenAsync` 在后台线程解析；只认文件内容，空文件/随机字节变成 `ArchiveException` 的中文消息。
- `ExtractAsync(archive, destination, entryNames: null, overwrite: false, progress, ct)`：
  `entryNames == null` 表示全部；`BrowseService.ExpandEntryNames(listing, row)` 把选中的目录展开成条目集合；
  目标目录不存在会创建；覆盖默认关闭，UI 在解压前用 `FindConflicts` 决定是否显示“覆盖已有文件？”确认框。
- 列出、解压、测试、删除、预览都支持 `CancellationToken`；失败抛/返回可显示的中文错误，不把异常栈甩给用户。

## 安全边界

- **Zip Slip 防护**：任何要写盘的条目名先过 `ArchiveService.IsSafeEntryName`（拒绝前导 `/`、任何 `..`/`.` 段、盘符），
  再用 `Path.GetFullPath` 拼到目标目录并确认结果仍在目标根内（`full == root || full.StartsWith(root + separator)`）。
  不安全的条目不写盘，`SkippedUnsafe++` 并进入 `Warnings`。
- 符号链接/硬链接/设备节点等 TAR 特殊条目不写盘（`SkippedUnsupported`）。
- 创建/删除先写同目录的 `.zipster-*.tmp` 临时文件，成功后 `File.Move(..., overwrite: true)` 原子替换；
  取消/失败会清理临时文件。压缩到源文件夹内时，会跳过目标压缩文件自身（不会把自己打进去）。
- 删除 ZIP 条目只对 ZIP 启用；重建时不保留原压缩级别（用 Optimal）和外部属性。
- 取消解压可能留下已经写出的部分文件，不做回滚。

## 测试

```bash
dotnet test samples/Zipster/tests/Zipster.Tests/Zipster.Tests.csproj -p:NuGetAudit=false
```

33 个测试覆盖：

- ZIP / TAR / TAR.GZ 创建 → 列表 → 解压 round-trip；并用独立的 `ZipFile` / `TarReader` 再读一遍，确认产出是标准格式；
- ZIP 的 CRC32、压缩后大小、中文/空格文件名、空目录；单文件 GZ 的名字/大小/CRC；7Z、RAR4、RAR5 fixture 的列表与解压；
- `../`、`/abs`、`nested/../../evil` 路径穿越条目不会写出目标目录外；覆盖开关与冲突列表；按条目/目录子集解压；
- 删除 ZIP 的文件/目录子树、空操作、非 ZIP 抛错；CRC 损坏/截断归档的 `TestAsync` 返回失败而不抛；
- 预览文本/截断/二进制；创建时跳过目标自身、重复顶层名报错、取消后不留临时文件；内容嗅探；
- `BrowseService` 的文件夹聚合大小/压缩后大小、排序、目录展开；文件系统目录行与归档图标；
- headless UI：打开 ZIP、进入目录、选择预览、上一级、文件夹视图、解压、覆盖确认、添加对话框、删除、测试结果弹窗、损坏归档保持视图、点击列头排序；
- RAR/7Z fixture 来源见 [`tests/Zipster.Tests/Fixtures/README.md`](tests/Zipster.Tests/Fixtures/README.md)。

可选截图（只有设置了环境变量才写文件）：

```bash
ZIPSTER_SCREENSHOT_PATH=$PWD/samples/Zipster/Screenshot.png \
  dotnet test samples/Zipster/tests/Zipster.Tests/Zipster.Tests.csproj \
  --filter FullyQualifiedName~ScreenshotTests -p:NuGetAudit=false
```

## 这是示例，不是完整的 WinRAR

没有：写入 RAR/7Z、加密/密码、分卷、自解压、恢复记录、编辑压缩包内文件、符号链接打包、
拖放、右键菜单、系统文件关联、多选、递归嵌套压缩包、最近文件、全局快捷键。

另外：预览只读前 48 KB 文本；GZ 的大小来自 gzip 尾（ISIZE 的 4 GB 语义）；单个 GZ 的修改时间显示文件本身时间。
桌面 UI 的完整行为、非目标和里程碑见 [SPEC.md](SPEC.md)；实现与验证记录见 [RECORD.md](RECORD.md)。
