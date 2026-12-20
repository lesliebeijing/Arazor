# Zipster SPEC

Zipster 是一个 WinRAR 风格的压缩文件管理器示例：打开、浏览、预览、解压、创建和测试压缩文件。
它位于 `samples/Zipster`，使用 .NET 10、Avalonia 12.2.1 和本仓库当前的 `Arazor.Runtime` / `Arazor.Generator` 源码。
界面语言是简体中文。

## 0. 文档定位

- 本文件是 Zipster 的产品、格式、交互、工程边界与里程碑的唯一规范。
- 实现过程中的构建、测试结果与发现记录在 `RECORD.md`。
- 当前阶段：M0–M4。

## 1. 目标与非目标

### 1.1 目标

- 做一个**真的能用**的图形压缩管理器：双击目录进入、双击压缩文件查看内容、双击文件夹浏览压缩包内部路径。
- **读取**常见格式：ZIP、TAR、TAR.GZ / TGZ、GZ（单文件）、7Z、RAR。
- **创建**常见格式：ZIP、TAR、TAR.GZ，可选压缩级别（仅存储 / 最快 / 标准 / 最大）。
- **解压**所选或全部条目到指定目录，保留目录结构与修改时间；有同名文件时先确认覆盖。
- **删除** ZIP 内的所选条目（原子重建），**测试**压缩文件完整性（逐条读完后校验 CRC，能校验的格式才校验）。
- 在压缩包内**文本预览**被选中的文件（上限 48 KB），并显示大小、压缩后大小、压缩率、修改时间等元数据。
- 像 WinRAR 一样显示地址/路径、列头（名称、大小、压缩后、类型、修改时间、比率）、排序、状态栏汇总。
- 用 headless 测试、真实压缩文件、截图和 NativeAOT 验证它成立；测试不依赖网络。

### 1.2 非目标（v1 明确不做）

- 写入 RAR 或 7Z；修改 RAR / 7Z / TAR / GZ 的内容（它们只读，ZIP 可以删除条目）。
- 加密/密码保护的压缩文件、分卷压缩、自解压文件、恢复记录、固实压缩的逐条编辑。
- 解压符号链接、硬链接、设备节点等特殊 TAR 条目（跳过并计数，不写到磁盘）。
- 新建文件夹、重命名、拖放、在压缩包内编辑文件、批量重命名。
- 递归打开压缩包里的压缩包（把它当普通文件预览/解压即可）。
- 多选。列表是单选：一次选择一个文件或一个文件夹。
  - 选中文件夹时，“解压所选/删除所选”作用于该文件夹下全部条目。
- 存档格式的完整性之外没有杀毒、签名验证、内容嗅探等安全扫描。
- 不做文件的 OS 关联、右键菜单、全局快捷键、最近文件。

### 1.3 为什么是 Zipster

截止 Zipster，samples 里还没有“二进制归档格式 + 后台文件 I/O + 树形压缩包内导航”的示例。
Zipster 检验：带真实文件的异步操作、进度/忙碌态、虚拟化列表的列模板、可选排序、模态弹窗、
原生文件/文件夹选择器、以及解压路径穿越（Zip Slip）这种真实项目的安全边界。

## 2. 格式矩阵

| `ArchiveKind` | 扩展名（识别用） | 列出 | 解压 | 创建 | 删除条目 | CRC 校验 |
|---|---|---:|---:|---:|---:|---:|
| `Zip` | `.zip` | ✅ | ✅ | ✅ | ✅ | ✅ |
| `Tar` | `.tar` | ✅ | ✅ | ✅ | — | — |
| `TarGz` | `.tar.gz`, `.tgz` | ✅ | ✅ | ✅ | — | — |
| `GZip` | `.gz`（单文件） | ✅ | ✅ | — | — | ✅（gzip 的 CRC32） |
| `SevenZip` | `.7z` | ✅ | ✅ | — | — | ✅（能拿到 CRC 时） |
| `Rar` | `.rar`（RAR4 与 RAR5） | ✅ | ✅ | — | — | ✅（能拿到 CRC 时） |

- 实际识别以**文件内容**为准（魔数、GZip 解压后的 TAR 头），扩展名只用来给文件列表的图标/类型和文件对话框过滤。
  把 ZIP 改名为 `.bin` 仍能打开；`.zip` 扩展的普通文本文件应报错而不是按扩展名强行解析。
- ZIP 读取用 `System.IO.Compression.ZipArchive`（`Crc32`、`IsEncrypted`、`CompressedLength` 等由框架提供）。
  TAR/TAR.GZ 用 `System.Formats.Tar.TarReader`（会自动吃掉 PAX 扩展头，不会把 `PaxHeaders` 当成条目）。
  GZip、7Z、RAR 的读取用 SharpCompress 1.0.0；ZIP/TAR/TAR.GZ 的写入用 .NET 自带 API。
- `.tar.gz` 必须先识别为 TAR.GZ：直接拿 `ArchiveFactory.Open` 会把它当成“一个 gzip 文件”而不是 tar 目录。
- GZ 只有 1 个条目：名字 = 文件名去掉 `.gz`（如 `notes.txt.gz` → `notes.txt`）；大小和 CRC 来自 gzip 尾。
- 加密的 ZIP/7Z/RAR 能列出（`IsEncrypted` 会标记），但读取条目时给出“不支持加密的压缩文件”的错误。
- TAR 的符号链接/硬链接/设备节点在列出时计入 `SkippedEntryCount` 并跳过；解压同样跳过。
- 7Z/RAR 的 `CompressedSize` 可能拿不到：用 `-1` 表示未知（界面显示 `—`，不参与比率）。
- 写入用 `CompressionPreset`：`Store`→`NoCompression`、`Fast`→`Fastest`、`Normal`→`Optimal`、`Smallest`→`SmallestSize`。
  TAR.GZ 的 gzip 外层也用同一个级别。

## 3. 数据模型

命名空间均为 `Zipster`（`.arazor` 组件按文件夹进入 `Zipster.Components`）。

```csharp
enum ArchiveKind { Zip, Tar, TarGz, GZip, SevenZip, Rar }
enum CompressionPreset { Store, Fast, Normal, Smallest }
enum ViewKind { None, Directory, Archive }
enum SortColumn { Name, Size, Compressed, Modified, Type }

sealed record ArchiveEntryInfo(
    string Name, bool IsDirectory, long Size, long CompressedSize,
    DateTimeOffset Modified, uint Crc32, bool HasCrc, bool IsEncrypted);

sealed record ArchiveListing(
    string Path, ArchiveKind Kind, long ArchiveSize, DateTimeOffset Modified,
    IReadOnlyList<ArchiveEntryInfo> Entries, int SkippedEntryCount)
{
    bool CanDelete => Kind == ArchiveKind.Zip;
    ...
}
```

- `Name` 是规范化后的相对路径：`/` 分隔、无前导 `./`、目录不带尾部 `/`、**不**吞掉前导 `/` 或 `..`（留给安全校验判定）。
- `CompressedSize = -1` 表示未知。`HasCrc = false` 时 `Crc32` 无意义（TAR）。
- `ArchiveListing` 带汇总的只读派生：文件数、目录数、原始大小、压缩后大小、压缩率、是否可写。

其它记录：

```csharp
sealed record ArchiveProgress(int Completed, int Total, string Current);
sealed record ArchiveExtractResult(int FilesExtracted, int DirectoriesCreated,
    int SkippedExisting, int SkippedUnsafe, int SkippedUnsupported,
    long BytesExtracted, IReadOnlyList<string> Warnings);
sealed record ArchiveCreateResult(int FilesAdded, int DirectoriesAdded,
    long SourceBytes, long ArchiveBytes);
sealed record ArchiveTestResult(bool Ok, int FilesTested, long BytesTested,
    string? Failure, TimeSpan Elapsed);
sealed record ArchivePreview(bool IsText, string Text, bool Truncated, long Size);

sealed class ArchiveException : Exception { ... }
```

- 面向 UI 的错误信息都是可显示的中文（`ArchiveException.Message`），不把英文异常栈直接甩给用户。
- `ArchivePreview`：最多读取前 48 KB；`Truncated` 表示文件还有更多字节。
  文本判定：不含 NUL 字节、控制字符占比很低、UTF-8（带/BOM 不带均可）能严格解码；
  不满足就是二进制，`IsText=false`，`Text=""`。

## 4. 服务层

### 4.1 `ArchiveService`（静态类，`Services/ArchiveService.cs`）

```csharp
bool IsSupportedArchivePath(string path);           // 按扩展名猜（文件列表图标用）
ArchiveKind? GuessKindFromExtension(string path);
ArchiveKind DetectKind(string path);                 // 按内容嗅探
Task<ArchiveListing> OpenAsync(string path, CancellationToken ct = default);

Task<ArchiveExtractResult> ExtractAsync(
    string archivePath, string destinationDirectory,
    IReadOnlyCollection<string>? entryNames = null,   // null = 全部
    bool overwrite = false,
    IProgress<ArchiveProgress>? progress = null, CancellationToken ct = default);

IReadOnlyList<string> FindConflicts(ArchiveListing listing, string destinationDirectory,
    IReadOnlyCollection<string>? entryNames = null);

Task<ArchiveCreateResult> CreateAsync(string archivePath, ArchiveKind kind,
    CompressionPreset preset, IReadOnlyList<string> sources,
    IProgress<ArchiveProgress>? progress = null, CancellationToken ct = default);

Task<int> DeleteFromZipAsync(string archivePath, IReadOnlyCollection<string> names,
    CancellationToken ct = default);

Task<ArchiveTestResult> TestAsync(string archivePath,
    IProgress<ArchiveProgress>? progress = null, CancellationToken ct = default);

Task<ArchivePreview> PreviewAsync(string archivePath, ArchiveEntryInfo entry,
    int maxBytes = 48 * 1024, CancellationToken ct = default);

Task<ArchivePreview> PreviewFileAsync(string path,
    int maxBytes = 48 * 1024, CancellationToken ct = default);
```

要点：

- `OpenAsync` 在后台线程解析；空文件、随机字节、截断的头部都要变成 `ArchiveException`。
- 解压：
  - 目标目录不存在就创建；保留相对目录结构；文件写完后尝试 `File.SetLastWriteTimeUtc` 还原修改时间（失败忽略）。
  - `entryNames == null` 表示全部条目；否则精确匹配名字（大小写敏感）。
  - **Zip Slip 防护**：名字以 `/` 开头、含 `..` 或 `.` 路径段、含盘符（`:`）或拼出的绝对路径不在目标目录里的条目一律不写盘，
    计入 `SkippedUnsafe`（并写入 `Warnings`）。目录项同样校验。绝不写目标目录以外的文件。
  - `overwrite=false` 且目标已存在时跳过，`SkippedExisting++`；`overwrite=true` 覆盖。
  - 不认识的/特殊条目（符号链接等）`SkippedUnsupported++`。
  - 每处理一个条目报告一次 `ArchiveProgress`；尊重 `CancellationToken`。
  - 读取异常（CRC 损坏、加密、截断）变成 `ArchiveException`，不产生半截成功。
- `FindConflicts`：返回会被覆盖的已存在目标（相对名字）。UI 在解压前调用它来决定是否弹“覆盖?”确认。
- 创建：
  - `sources` 是文件/文件夹的绝对或相对路径。单个文件以其文件名作为压缩包内路径；文件夹以文件夹名作顶层目录，
    递归加入其所有文件和空目录（文件夹本身也写一条目录条目）。
  - 递归跳过符号链接/重解析点；跳过正好是目标压缩文件的文件（目标写在 sources 文件夹里面时不会把自己打进去）。
  - 跳过隐藏文件？**不**，创建时按用户所见全部包含（`.` 开头的也包括）。
  - 两个 source 产生同一个顶层名字时抛 `ArchiveException`（不做隐式覆盖）。
  - 先写同目录的临时文件（`.zipster-*.tmp`），成功后 `File.Move(temp, archivePath, overwrite: true)`；
    取消/失败删除临时文件。目标存在时由调用方（UI 对话框）确认覆盖。
  - ZIP 的目录条目以 `/` 结尾；TAR 用 PAX 格式、目录名以 `/` 结尾。
  - 创建后重新用 `OpenAsync` 读一遍要在测试里成立（round-trip）。
- `DeleteFromZipAsync`：
  - 只支持 ZIP；其它格式抛 `ArchiveException`。
  - 选中名字本身 + 以该名字加 `/` 开头的所有条目一起删（目录选择）。什么都没删到时返回 0，不写盘。
  - 其余条目原样复制（保留路径、时间；目录条目保留），写临时文件再原子替换；返回删除的条目数。
  - 重新压时使用 Optimal 级别；复制完关闭所有流后才替换原文件。
- `TestAsync`：
  - 逐个文件读到末尾，累计字节并计算 CRC32（`Crc32.Compute` 的流式版本）；`HasCrc` 的条目比较 CRC，不等即 `Ok=false`。
  - 打开失败、读流时的异常都返回 `Ok=false` + `Failure` 文本，**不**抛出（`OperationCanceledException` 仍传播）。
  - 只在完成后返回；`Elapsed` 用 `Stopwatch` 量。
- `PreviewAsync` / `PreviewFileAsync`：按上面的文本规则；`entry.IsDirectory` 或加密/不支持 → 空预览。

### 4.2 CRC32（`Services/Crc32.cs`）

- 标准多项式 `0xEDB88320`（与 zip / gzip 一致），有小表；提供 `Compute(ReadOnlySpan<byte>)` 和流式 `Update`。
- 测试用它来验证解压出的内容与 `ArchiveEntryInfo.Crc32` 一致。

### 4.3 `BrowseService`（把 listing 与文件系统变成 UI 行）

```csharp
sealed record FileSystemItem(string Name, string FullPath, bool IsDirectory,
    long Size, DateTimeOffset Modified, ArchiveKind? ArchiveKind);

IReadOnlyList<FileSystemItem> ListDirectory(string directory);   // 隐藏文件不进列表

sealed record BrowseRow(
    BrowseItemKind Kind,          // Parent | Directory | File | Archive
    string Name, string FullName, long Size, long CompressedSize, DateTimeOffset Modified)
{
    ArchiveKind? ArchiveKind;     // 文件列表里识别出的压缩文件
    bool IsParent; bool IsDirectory;
    string SizeText;              // "—" 当未知
    string CompressedText;
    string RatioText;             // 0%..100%，未知为 "—"
    string ModifiedText;
    string TypeText;              // 文件夹 / ZIP 压缩文件 / Markdown 文档 / PNG 图片 / 文件 ...
    string IconText;              // DIR / ZIP / TXT / PN（≤4 字符）
    IBrush IconBackground; IBrush IconForeground;
}
```

`BuildArchiveRows(listing, folder, sort, descending)`：

- `folder` 是压缩包内当前目录（`""` 是根）。只显示直接子项。
- 由条目的路径推导文件夹（即使没有显式目录条目）；文件夹的 `Size` 是**直接与间接**子孙的大小之和，
  `CompressedSize` 同理（全未知时 `-1`）；修改时间优先取显式目录条目的时间，否则取子孙中最晚的。
- 始终在最前面插入一行 `..`（`Kind = Parent`），即使已经在根（在根时“上一级”会回到压缩包所在的文件夹）。
- 排序：`..` 永远第一；目录在文件之前；同一类内按所选列排，`descending` 控制方向。
  `Name` 用 `OrdinalIgnoreCase`；未知大小排在已知之后。默认 `Name` / 升序。
- `ArchiveKind` 行的类型/图标从扩展名决定；7Z/RAR/ZIP 等用格式名当类型。

`BuildDirectoryRows(directory, sort, descending)`：读文件系统目录（用上面 `ListDirectory`），同样的排序与 `..` 行。
能按扩展名认出的压缩文件 `Kind = Archive` 并带 `ArchiveKind`；其它是 `File`。目录 `Size = -1`（显示 `—`）。

`ExpandEntryNames(listing, row)`：选择行对应的条目名集合 —— 文件就是自己；目录 = 目录条目 + 该前缀下所有条目
（若文件夹由路径推导而来、没有显式条目，就只返回前缀下的条目）。UI 的解压/删除都经过它。

## 5. UI 规格

单窗口，默认 1360×840，最小 1100×700，标题 `Zipster · Arazor`。浅色主题（`ThemeVariant.Light`），
中性灰白底 + WinRAR 紫（`#5B21B6`）强调色。界面根是 `<Panel>`，主内容 `Grid`，弹窗 `@if` 在最后。

### 5.1 布局

```
┌ 抬头（56）：[三本叠放的书标] ZIPSTER · 压缩文件管理器     [路径框]   [打开压缩文件…] [打开文件夹…] ┐
├ 工具栏（58）：[＋ 添加] [⇩ 解压所选] [⇩ 全部解压] [✓ 测试] [✕ 删除] [↻ 刷新]                     ┤
├ 位置行（38）：当前路径 / 面包屑（archive.zip › folder › sub）         [ZIP·可写] [上一级]       ┤
├ 内容区：左侧列表（虚拟化 @template）+ 右侧 320px 详情/预览                                      ┤
├ 状态栏（30）：状态消息                                     3 个文件 · 12 KB → 4 KB · 压缩率 67% ┤
└──────────────────────────────────────────────────────────────────────────────────────────────┘
```

- 没有打开任何东西时，内容区是欢迎页：大标题、说明、路径 `TextBox`（回车打开）、
  “打开压缩文件… / 打开文件夹… / 打开当前目录”三个按钮。
- 列表列：`名称 * | 大小 110 | 压缩后 110 | 类型 120 | 修改时间 150 | 比率 64`（像素）。
  列头是扁平按钮，点击按该列排序，再点反向；列头文字带 ↑ / ↓。
- 行根是单个 `Grid`（`@template`），名单元格 = 4 字以内的小色块图标 + 名字（`TextTrimming`）。
  `ListBox` 单选：`SelectedItem="@SelectedRow"` + `@onSelectionChanged`（重建行时用抑制标志防止重入）。
- 双击行：目录 → 进入；压缩文件（文件夹视图里）→ 打开；普通文件 → 只更新预览。
  根目录的 `..` → 无操作；压缩包内根目录的 `..` → 回到包含压缩文件的文件夹。
- 位置行在压缩包视图显示 `archive.zip › 内部/目录`（面包屑的 `›` 是显示用的，不要求可点）。
- 右侧预览：选中项的标题、元数据（大小/压缩后/比率/修改时间/CRC32/所在路径）、
  文本预览（`SelectableTextBlock`，可滚动）；二进制/目录/未选中都有说明文字。
  选中改变会取消上一个预览任务（CTS），避免旧结果覆盖新结果。
- 状态栏右侧汇总：压缩包视图 = 文件数、原始大小 → 压缩后大小、压缩率；文件夹视图 = 文件/文件夹数、总大小。
- 忙碌（`Busy`）时所有会改状态/打开文件的按钮禁用，状态栏显示进度文字（`正在解压 3/10 · file`）。

### 5.2 工具栏

| 按钮 | 可用条件 | 行为 |
|---|---|---|
| 添加 | 文件夹视图且选中了非 `..` 项 | 打开 `AddArchiveDialog`（默认路径见下） |
| 解压所选 | 压缩包视图且选中了非 `..` 项 | 选目标文件夹 → 冲突确认 → 解压所选条目 |
| 全部解压 | 压缩包视图 | 选目标文件夹 → 冲突确认 → 解压全部 |
| 测试 | 压缩包视图 | 逐条读，完成后弹“测试结果”消息框（通过/失败 + 数量/大小/耗时） |
| 删除 | 压缩包视图、选中非 `..`、`listing.CanDelete` | 确认框 → `DeleteFromZipAsync` → 重新打开压缩包 |
| 刷新 | 有位置 | 文件夹重新列目录 / 压缩包重新读取（保留当前内部目录，目录不存在则回到根） |
| 上一级 | 有位置 | 文件夹 → 父目录；压缩包内 → 上一级内部目录；压缩包根 → 回到所在文件夹 |
| 打开压缩文件… | 任何 | 原生 `OpenFilePickerAsync`（过滤常见压缩文件），`TryGetLocalPath` |
| 打开文件夹… | 任何 | 原生 `OpenFolderPickerAsync` |

- 添加到压缩文件对话框（`Components/AddArchiveDialog.arazor`）：
  - 标题“添加到压缩文件”；显示来源摘要（`将压缩 N 个文件、M 个文件夹 · X MB`）。
  - 压缩文件名 `TextBox`（默认 = 当前文件夹里按选中项推导：单文件→`文件名.zip`，单目录→`目录名.zip`，
    多项→`当前目录名.zip`；格式改变时默认扩展名跟着替换）。
  - 格式 `ComboBox`：ZIP / TAR / TAR.GZ；压缩级别 `ComboBox`：仅存储 / 最快 / 标准 / 最大。
  - 取消 / 开始压缩按钮；Esc 取消，Enter 提交；`@autofocus` 在文件框。
  - 提交后：弹窗关闭 → `CreateAsync` → 失败在状态栏显示中文错误 → 成功刷新并**打开新压缩文件**。
- 确认框（`Components/ConfirmDialog.arazor`）：标题、正文、确认文字、取消；Esc/点遮罩取消，
  点框内不关闭；遮罩 `KeyboardNavigation.TabNavigation="Cycle"`、`@autofocus`。
  用于删除确认、覆盖确认（“目标中已有 N 个同名文件，覆盖？”）。
- 消息框（`Components/MessageDialog.arazor`）：标题、正文、一个“好”按钮；用于测试结果。
- 上述弹窗都是根 `<Panel>` 的最后一个子元素，显示时挡住整个窗口的指针输入；打开时快捷键不穿透。

### 5.3 默认路径与导航

- 欢迎页“打开当前目录”打开 `Environment.CurrentDirectory`。
- 打开一个路径（文本框回车/路径按钮）时：目录 → 文件夹视图；文件 → 压缩文件视图；
  不存在的路径或不确定的文件 → 状态栏错误，不改变当前视图（欢迎页则保持）。
- 压缩包视图一直记住 `_archivePath` 与内部 `_archiveFolder`；`Listing` 是最近一次 `OpenAsync` 的结果。
  进入文件夹只改 `_archiveFolder` 并重建行（不再读盘）；刷新/删除/创建后才重新读。
- 行数据是不可变 `BrowseRow` record：每次导航/排序/刷新都重新生成 `ReactiveList<BrowseRow>`（`Clear`/`Add`）。
  列表行数可能很大，必须用 `@template`（虚拟化），不能用 `@foreach`。
- 选中一行会：更新 `SelectedRow`、取消上一个预览 CTS、`SelectRowAsync` 取预览；
  重建列表时 `_suppressSelection = true`，重置 `SelectedRow = null` 与预览（“选择列表中的文件…”）。

### 5.4 状态字段（MainView）

至少：`ViewKind _view`、`string _directoryPath`、`string _archivePath`、`string _archiveFolder`、
`ArchiveListing? _listing`、`ArchiveKind _archiveKind`、`SortColumn _sort`、`bool _sortDescending`、
`bool _busy`、`string _status`、`string _pathInput`、`BrowseRow? _selectedRow`、
`string _previewName/_previewMeta/_previewText`、`bool _previewHasText`、
`bool _addDialogOpen` + 对话框默认字段、`ModalKind _modal` + 标题/正文/确认文字，
`int _progressDone/_progressTotal`、`string _progressText`。

提供 public 方法给测试和 UI 共用（名字以实际实现为准）：
`OpenPathAsync`、`OpenArchiveAsync`、`OpenDirectoryAsync`、`EnterRowAsync`、`GoUpAsync`、`RefreshAsync`、
`SelectRowAsync`、`ExtractAsync(destination, selectedOnly, overwrite)`、`TestAsync`、`DeleteSelectedAsync`、
`CreateArchiveFromSelectionAsync(...)`（由对话框回调触发）。测试不点原生 picker，直接调用这些方法。

## 6. 安全与边界

- **Zip Slip**：解压任何格式前都校验规范化名字，路径拼接用 `Path.GetFullPath` 后确认仍在目标目录内
  （`full == root` 或 `full.StartsWith(root + separator)`）。绝不因为 `ZipArchive`/`TarReader` 给了奇怪名字就写到外面。
  测试会构造含 `../evil.txt`、`/abs.txt`、`a/../../evil.txt` 的 ZIP，确认解压后目标目录外没有文件。
- 压缩包内路径大小写敏感（zip 可以同时有 `A.txt` 与 `a.txt`）。
- 同名条目（重复路径）：列出全部；解压时后者覆盖前者（取决于顺序）；不因此崩溃。
- 打开/刷新/解压/创建/测试/删除可能抛出的可恢复错误都由 UI 捕获并写进状态栏/消息框，不崩溃。
- 取消要能删除临时文件；解压取消可能留下已写的部分文件（文档说明，不做回滚）。
- 不向磁盘写任何符号链接。

## 7. 测试与验收

`tests/Zipster.Tests`（xunit.v3 + Avalonia.Headless.XUnit，`HeadlessApp` 同其它 samples）。
所有测试用临时目录，`CollectionBehavior(DisableTestParallelization = true)`。

服务层测试（`ArchiveServiceTests`）：

1. ZIP / TAR / TAR.GZ 创建 → 列表 → 解压 round-trip；解压内容相等；随后用 .NET `ZipFile` / `TarReader`
   独立再读一遍（证明产出的确实是标准格式）；包含空目录、中文/带空格文件名、嵌套目录。
2. ZIP 的列数据：大小、CompressedLength、`Crc32 == Crc32.Compute(content)`、修改时间存在。
3. 单文件 GZ 的列表名字/大小、解压内容。
4. RAR（RAR4、RAR5）和 7Z fixture：列出的条目、按名字解压、内容字节数/CRC。
5. 路径穿越条目不会写到目标目录外，`SkippedUnsafe` > 0。
6. `overwrite=false` 跳过已有文件且不改内容；`overwrite=true` 覆盖；`FindConflicts` 命中。
7. `DeleteFromZipAsync`：删除文件/目录子树的条目和重新打开后的列表；其余内容不变；空操作不改文件；
   非 ZIP 抛 `ArchiveException`。
8. `TestAsync` 对合法 ZIP/TAR 返回 Ok；对损坏/截断 ZIP 返回 Ok=false + Failure；不抛异常。
9. `PreviewAsync`：文本内容预览、截断标志、二进制文件 `IsText=false`；缺省 48KB 上限。
10. 创建时源目录含目标压缩文件自身 → 不会把自身打进去；重复顶层名字 → `ArchiveException`；
    取消 `CreateAsync` 后不留临时文件。
11. 格式嗅探：ZIP 改名 `.bin` 仍打开；文本文件改名 `.zip` 抛 `ArchiveException`。
12. `BrowseService`：文件夹聚合大小/压缩后大小、`..` 行在最前、目录优先、排序（名称/大小/时间升降）、
    `ExpandEntryNames` 对目录展开；文件系统目录行。

UI 测试（`ZipsterUiTests`，`[AvaloniaFact]`）：

1. 打开 ZIP → `_view == Archive`、行包含目录/文件、状态栏汇总；选择文件 → 预览出现文本；进入目录 → 行变化；`GoUpAsync` 回来。
2. 打开文件夹视图 → 看到目录与压缩文件行；进入、返回；选择文本文件有预览。
3. 解压所选到临时目标 → 只有所选文件出现；全部解压 → 全部出现；冲突时走确认流程（不点 picker 直接调用）。
4. 添加对话框的默认目标名与格式，提交后压缩文件出现并自动打开（直接调用创建入口）。
5. 删除所选后列表移除、测试结果显示通过、忙碌时不重复进入操作。
6. 损坏的压缩文件 → 状态消息带错误且不崩溃、当前视图保持。

截图（`ScreenshotTests`，opt-in）：只有设置了 `ZIPSTER_SCREENSHOT_PATH` 才写图；
用临时目录造一个漂亮的 ZIP，打开它、选中 `README.md` 显示文本预览，再 `CaptureRenderedFrame()` 存 PNG。

手工验收：

```bash
dotnet build samples/Zipster/Zipster.csproj -p:NuGetAudit=false
dotnet test samples/Zipster/tests/Zipster.Tests/Zipster.Tests.csproj -p:NuGetAudit=false
ZIPSTER_SCREENSHOT_PATH=$PWD/samples/Zipster/Screenshot.png \
  dotnet test samples/Zipster/tests/Zipster.Tests/Zipster.Tests.csproj \
  --filter FullyQualifiedName~ScreenshotTests -p:NuGetAudit=false
dotnet run --project samples/Zipster/Zipster.csproj
```

NativeAOT 发布检查（至少配置成功一次，若环境允许）：

```bash
dotnet publish samples/Zipster/Zipster.csproj -c Release -r osx-arm64 \
  --self-contained true -p:PublishAot=true -p:NuGetAudit=false
```

## 8. 里程碑

- **M0 — 规格**：写本 SPEC；建工程骨架，`dotnet build` 通过（空壳视图）。
- **M1 — 读与浏览**：ArchiveKind 嗅探、OpenAsync 列出 ZIP/TAR/TAR.GZ/GZ/7Z/RAR；`BrowseService` 聚合/排序；
  UI 欢迎页、文件列表、地址、预览、排序、导航。
- **M2 — 写与操作**：CreateAsync（ZIP/TAR/TAR.GZ + 级别）、ExtractAsync（选择、覆盖、安全）、
  DeleteFromZipAsync、TestAsync、PreviewAsync；UI 接上添加对话框、解压、测试、删除、冲突确认。
- **M3 — 测试与打磨**：服务/UI/截图测试，fixture（需随仓库提交的小 RAR/7Z 文件），错误路径与忙碌态；
  `README.md`、`RECORD.md`、截图、根 README 和 skill 的样例索引。
- **M4 — 验证**：全量 build + test，生成 Screenshot.png；记录结果与遗留问题。

## 9. 已知限制（写进 README）

- 不支持加密归档、分卷、RAR/7Z 写入、TAR 内部删除、把归档当文件夹“粘贴”等高级 WinRAR 功能。
- 解压选的“所选文件夹”会展开前缀下所有条目；不支持在压缩包内新建/改名。
- 压缩文件内部的目录条目若缺失，UI 仍由路径推导出来；删除这些目录时按路径前缀删除，不会留下“空壳目录”条目。
- 单个 GZ 的修改时间显示文件本身时间，长度/CRC 来自 gzip 尾；超 4GB 的 GZip 长度按 ISIZE 语义可能不准。
- 预览只读前 48 KB 且只支持文本；二进制文件显示占位文字。
- 图标是 4 字符色块文字（不是系统图标），没有文件关联、拖放、右键菜单。
