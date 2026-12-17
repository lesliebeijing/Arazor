# Lumen

本地图片浏览器，Arazor 的第五个真实试水项目。它把**自绘控件、异步图片加载/缓存、虚拟化缩略图和多窗口**放在一个真实的桌面应用里。

![Lumen 主界面](Screenshot.png)

产品边界见 [SPEC.md](SPEC.md)，逐阶段记录见 [RECORD.md](RECORD.md)，最终复盘见 [RETROSPECTIVE.md](RETROSPECTIVE.md)，编码代理约定见 [AGENTS.md](AGENTS.md)。

## 这个项目要验证什么

前四个样例覆盖了普通控件、指针交互、流式数据、递归组件，但还没有**自绘 Avalonia 控件**和**多窗口**。Lumen 的 `Controls/ZoomableImage.cs` 是一个普通的 Avalonia `Control` 子类：

```razor
@using Lumen.Controls

<ZoomableImage Source="@_fullImage" />
```

它用 `Render(DrawingContext)` 绘制 Bitmap，自己处理滚轮缩放、拖动平移、边界和缩放标签。像素从 `Bitmap` 状态绑定，而图片解码/缩略图在后台完成。

缩略图行的模板根直接是一个自定义 Arazor 组件：

```razor
<ListBox ItemsSource="@_library.Entries" @template="entry">
    <ThumbnailTile Entry="@entry" Thumbnails="@_library.Thumbnails" />
</ListBox>
```

`ThumbnailTile` 随可视行的创建/销毁拿到 `OnMount`/`OnUnmount`，从而在 ListBox 里按需获取、取消和释放缩略图租约。

## 功能

- 打开本地文件夹，扫描 PNG / JPEG / WebP / BMP（非递归），按文件名排序；
- 左侧虚拟化缩略图列表；后台 `DecodeToWidth(160)`，3 个解码槽，192 张缩略图的有界 LRU + 活跃租约；
- 右侧大图查看器：滚轮以指针为锚点缩放（0.05–32× fit）、左键拖动平移、边界限制、适应窗口、100%、+ / −；
- 上一张/下一张（循环）、文件名/尺寸/格式/大小信息、自绘缩放百分比；
- 全局键盘：←/→、+/-、0/1、Ctrl/Cmd+O；Esc 停止幻灯片/关弹窗；
- 在独立窗口打开当前图片，独立缩放、独立加载、关闭清理；
- 幻灯片开关（2.5 秒自动下一张，换文件夹/Esc/关窗停止）；
- 异步完整图加载，取消旧请求，过期结果丢弃，换图/关窗释放 Bitmap；
- 文件名排序、空文件夹/缺失文件夹状态、损坏图片错误、路径弹窗预填当前路径；
- 可选 headless 截图、NativeAOT。

明确不做：图片编辑、裁剪/旋转保存、EXIF/GPS、标签/图库数据库、递归目录扫描、网络 URL、RAW/HEIC/视频/GIF 多帧、拖拽导入、完整图 LRU、淡入过渡（幻灯片已做）。

## 运行

需要 .NET 10 SDK：

```bash
dotnet run --project samples/Lumen/Lumen.csproj
```

默认启动是空的，点击“打开文件夹…”输入路径。也可用环境变量指定启动文件夹：

```bash
LUMEN_FOLDER="$HOME/Pictures" dotnet run --project samples/Lumen/Lumen.csproj
```

没有最近路径设置：不带 `LUMEN_FOLDER` 重启会回到空状态，需要再次打开文件夹。

## 快捷键

| 快捷键 | 行为 |
|---|---|
| `←` / `→` | 上一张 / 下一张（循环） |
| `+` / `-` | 放大 / 缩小（主键盘或小键盘） |
| `0` | 适应窗口 |
| `1` | 100% |
| `Ctrl/Cmd + O` | 打开文件夹弹窗 |
| `Esc` | 停止幻灯片；弹窗中关闭弹窗 |

`ListBox` 自己处理上下方向键时也会走同一选中路径；弹窗打开时全局快捷键被阻断。

## 缓存和加载

- **缩略图**：`ThumbnailService` 负责缓存，默认 192 张容量、160 px 宽解码、3 个并发槽；`ThumbnailTile` 的 `OnMount` 拿租约，`OnUnmount` 取消并释放；LRU 只在非活跃租约中淘汰。容量可通过构造函数参数调小用于测试。
- **完整图**：每个窗口当前只保留一张；选中变化时取消旧加载，旧 Bitmap 在视图不再引用后 Dispose；加载失败不会破坏列表。
- **窗口关闭**：`OnUnmount` 不保证在窗口关闭时运行（根组件和窗口内子组件都不行），所以 `MainView.StopForClose` 显式调用 `ThumbnailService.DisposeAll()`、取消加载、释放完整图并关闭子窗口；`ImageDetailWindow.Closed` 清理自己的视图。
- **切换文件夹**：新扫描成功后才替换 `PhotoLibrary`；旧 `ThumbnailService` 在旧行卸载后温和 Dispose。

## 构建与测试

```bash
dotnet build samples/Lumen/Lumen.csproj
dotnet test samples/Lumen/tests/Lumen.Tests/Lumen.Tests.csproj
```

测试用 xUnit v3 + Avalonia.Headless.XUnit + Skia，33 个测试，约 4 秒。测试图片由 `RenderTargetBitmap` 在临时目录生成（不读取用户照片），`LUMEN_FOLDER` 指向临时文件夹，关闭并行。

覆盖：

- 扫描扩展过滤/排序/空/缺失/取消；
- 缩略图后台解码、160px 宽、缓存共享、容量淘汰、活跃租约、预取消、Dispose/DisposeAll；
- `ListBox @template` 虚拟化：30 图只实例化少量行、滚走后释放租约；300 图性能探针；
- `@template` 根是 `ThumbnailTile` 组件时的 OnMount/OnUnmount；
- `ZoomableImage` 滚轮锚点缩放、拖动平移/clamp、Fit/ZoomIn/ZoomOut/实际尺寸、Source 重置；
- 工具栏按钮、方向键、+/-/0/1；
- 文件夹弹窗/预填/错误/空输入/Ctrl+O 阻断；空/缺失文件夹；
- 损坏图片错误与恢复、快速选择；
- 多窗口独立加载/关闭清理、主窗口关闭子窗口/缩略图缓存清空；
- 幻灯片自动前进 + 停止 + Esc；
- 300 图扫描/打开/首屏/完整图加载耗时与缓存统计。

离线 NuGet 还原可能有 `NU1900` 审计警告；离线验证可加 `-p:NuGetAudit=false`。

截图按需生成：

```bash
LUMEN_SCREENSHOT_PATH="$PWD/samples/Lumen/Screenshot.png" \
  dotnet test samples/Lumen/tests/Lumen.Tests/Lumen.Tests.csproj \
  --filter FullyQualifiedName~ScreenshotTests
```

## 性能

本机 Debug、Avalonia.Headless、macOS arm64；300 张 320×240 PNG 复制到临时目录（生成时间不计）。数字含测试操作/轮询；

| 场景 | 耗时 | 结果 |
|---|---:|---|
| `ImageScanner.Scan` 300 文件 | 1 ms | 300 条 |
| 打开窗口 + 扫描 + 首屏列表 | 290 ms | 可视 `ThumbnailTile` 8 个，逻辑控件 124 个 |
| 选中第 151 张 → 完整图解码 | 13 ms | 320×240（测试图） |
| 缩略图缓存统计（当时） | — | 缓存 16，活跃租约 8，已解码 16 |

缩略图只对可视行加载；列表虚拟化时 300 张只有约 8 行组件存在；完整图按需加载，每窗口最多一张。

## 工程结构

| 路径 | 作用 |
|---|---|
| `MainView.arazor` | 文件夹弹窗、缩略图列表、查看器工具栏、完整图加载/取消、键盘、幻灯片、子窗口集合 |
| `Controls/ZoomableImage.cs` | 自绘 Avalonia Control：DrawImage、wheel/drag、缩放/平移/标签 |
| `Components/ThumbnailTile.arazor` | `@template` 行组件：获取/释放缩略图租约 |
| `Components/ImageDetailView.arazor` + `ImageDetailWindow.cs` | 独立窗口图片视图与窗口生命周期 |
| `Components/TextPromptDialog.arazor` | 深色文件夹路径输入弹窗 |
| `Components/ImageProbe.arazor` | M0 的最小 Arazor → 自绘控件探针（保留作回归样例） |
| `Models/ImageEntry.cs` | 图片文件记录 |
| `Services/ImageScanner.cs` | 目录扫描、扩展过滤、排序 |
| `Services/ThumbnailService.cs` | 后台缩略图解码、有界 LRU、租约/取消/Dispose |
| `Services/ImageLoader.cs`、`PhotoLibrary.cs` | 完整图加载、图库模型 |
| `tests/Lumen.Tests/` | 17 个文件、33 个测试 |

Arazor 工程直接引用 `src/Arazor.Runtime` 和 `src/Arazor.Generator`，不引用发布版 Arazor 包。

## 设计备注与 Arazor 发现

- **自定义控件**：`Control` 子类加 `@using` 就能当 Arazor 标签；`StyledProperty<Bitmap?>` 的表达式绑定可用；`@ref` 可取到控件实例并调用 `ZoomIn()` 等方法。`Render(DrawingContext)`、`FormattedText` 和指针捕获在 headless 下可测。
- **动态图片绑定**：`Source="@stringExpression"` 仍报 `CS0029`（已知路线图第 1 条限制）；实际使用 `Bitmap` 状态属性并显式后台解码，没有新增同步 `LoadImage` 绑定。
- **模板组件行**：`@template` 行根直接是 `ThumbnailTile` 时，随滚动 OnMount/OnUnmount 正常；这是租约按可视行分配的关键。
- **ListBox 选中项绑定**：`SelectedItem` 是 `object`，直接 `@bind-SelectedItem` 到 `ImageEntry?` 会报 `CS0266`；最终用单向 `SelectedItem="@_selectedEntry"` + `@onSelectionChanged`。
- **Effect 依赖跟踪的范围**：`[Effect]` 同步调用的 async 方法在第一次 `await` 之前读的 `[State]` 也会成为依赖；直接调用会在写状态时重入并取消自己的加载。现在用 `Dispatcher.UIThread.Post` 在 effect 外启动加载。
- **窗口关闭生命周期**：窗口关闭时不调用子组件 `OnUnmount`；`ThumbnailTile` 的租约不会自动释放。主窗口显式 `DisposeAll()` 后缓存从 5/5 归零；这是 Avalonia/Arazor 生命周期边界，不是 Arazor bug。
- **焦点**：换图时若条件性地移除/重建 `ZoomableImage`，窗口焦点会丢失；现在始终保留同一控件，只改 `Source`。
- **对话框**：弹窗打开时阻断全局快捷键；Esc/Enter/背景点击由 `TextPromptDialog` 自己处理。
- **Arazor 源码**：本轮没有发现需要修 `src/` 的运行时/生成器缺陷，没有新增 `tests/Arazor.Tests` 回归。根 README 与 skill 已补上自绘控件、模板组件行、Effect 异步依赖和窗口关闭清理的说明，以及 Lumen 链接。

## NativeAOT

```bash
dotnet publish samples/Lumen/Lumen.csproj -c Release -r osx-arm64 \
  --self-contained true -p:PublishAot=true
```

本机发布成功，约 17 MB；用临时 `LUMEN_FOLDER` 路径启动后存活 3 秒。

## 已知限制

- 无图片编辑、EXIF、标签、递归目录、RAW/HEIC/视频/多帧 GIF、拖拽、完整图 LRU 和淡入；
- 每个文件夹独立缩略图缓存，切换文件夹释放旧缓存；没有最近路径设置；
- 完整图解码是原分辨率；一张很大的图片会占用相应内存；
- 图片解码失败只显示错误，不会尝试修复或转换格式；
- 只在 macOS arm64 的 JIT + NativeAOT 上验证；Windows/Linux 真实桌面、系统 IME/辅助技术和真实窗口长时运行没有验证。
