# Lumen SPEC

Lumen 是 Arazor 的第五个真实试水项目：一个本地图片浏览器。
它位于 `samples/Lumen`，使用 .NET 10、Avalonia 12.2.1、本仓库当前的 `Arazor.Runtime` / `Arazor.Generator` 源码。

## 0. 文档定位

- 本文件是产品、数据、交互、工程边界和里程碑的唯一规范。
- 每个阶段完成后在 `RECORD.md` 追加构建、测试、失败、发现和设计决定。
- M5 复盘写在 `RETROSPECTIVE.md`。
- 当前阶段：M0–M5 已完成（2026-12-17）；过程见 `RECORD.md`，复盘见 `RETROSPECTIVE.md`。

## 1. 目标与非目标

### 1.1 目标

- 做一个真实可用的**本地图片浏览器**：打开文件夹，异步加载缩略图，选择图片，大图缩放/平移，键盘前后切换。
- 第一次在样例里使用**自绘 Avalonia 控件**做核心画布：缩放、平移、适应窗口和实际像素。
- 把**图片异步解码、取消、有界缓存**和 Arazor 的 `@template` 虚拟化行生命周期组合起来。
- 实现**独立窗口查看当前图片**和可选的**幻灯片/淡入过渡**，覆盖多窗口与计时器生命周期。
- 验证 Arazor 对自定义 Avalonia Control、`Bitmap` 绑定、模板组件行和窗口生命周期支持；发现问题就按仓库规则修 `src/` 并补 `tests/Arazor.Tests` 回归。

### 1.2 非目标（v1 不做）

- 图片编辑、裁剪、旋转保存、滤镜、标注和导出。
- 图库数据库、标签、评分、全文/EXIF 搜索、重复图片识别和收藏。
- 云同步、网络 URL、RAW/HEIC/视频/动画 GIF 帧、多目录递归扫描。
- 自定义缩略图布局（网格/瀑布流）、拖拽排序和拖放导入。
- 完整 EXIF、相机参数、GPS、色彩管理。
- 图片预加载相邻项、完整图片 LRU 缓存或并行多张大图。

### 1.3 为什么是 Lumen

前四个样例已经覆盖普通控件、列表、流式数据、递归组件。Lumen 是第一次把**自绘控件**放到 Arazor 页面中心并加**多窗口**：

- `ZoomableImage` 是普通 Avalonia `Control` 子类，在 `.arazor` 里直接当标签用，验证互操作；
- 缩略图网格使用 `@template` 和模板内组件；组件随可视行创建/释放，异步加载要取消；
- `Image.Source` 使用 `Bitmap` 状态绑定，并记录“路径字符串表达式直接绑 Source”这一已知路线图限制的实测结果；
- 多窗口子视图要独立加载、缩放和清理，验证窗口级生命周期；
- 幻灯片/淡入和指针手势用真实可测的时间与输入。

## 2. 数据与文件

### 2.1 `ImageEntry`

图片文件的一条记录：

- `Path`：完整路径；
- `FileName`：文件名（不区分大小写排序）；
- `SizeBytes`、`SizeText`（如 `2.3 MB`）；
- `Extension`：大写扩展名（如 `PNG`）。

只扫描当前文件夹（非递归）。支持的扩展名：`.png`、`.jpg`、`.jpeg`、`.webp`、`.bmp`。不支持的扩展名不进入列表。

### 2.2 `ImageScanner`

- `ImageScanner.Scan(folder, cancellationToken)` 返回按文件名排序（`OrdinalIgnoreCase`）的 `ImageEntry` 列表；
- 文件夹不存在或不可读时抛出可显示给用户的错误，由调用方保留当前图库并显示 notice；
- 扫描用 `Task.Run` 放进后台，不阻塞 UI；
- 扫描完成后才替换当前图库；旧的列表和缩略图服务在 UI 切换后释放；
- 空文件夹/没有支持图片是正常结果：进入“空图库”状态，不报错。

### 2.3 `ThumbnailService`

- 缩略图按 **160 px 宽**（保持宽高比）解码，`Bitmap.DecodeToWidth`；
- 解码在后台线程执行，最多 **3** 个并发解码；UI 永远不直接解码缩略图；
- `AcquireAsync(path, CancellationToken)` 返回一个带 `Bitmap` 的租约；调用方负责在行卸载时 `Release()`；
- 有界 LRU：默认最多缓存 **192** 个缩略图。正在使用的租约不可被回收；超出容量时按最近使用淘汰没有租约的项并 Dispose；
- 同一路径的并发请求共享/合并结果，避免重复解码；
- 取消后不返回租约，已经解码出的 Bitmap 立即 Dispose；
- `Dispose()` 后不再启动新的解码；没有租约的缓存立即释放，仍有租约的项在最后一次 Release 时释放；
- 测试暴露 `CachedCount`、`ActiveLeases`、`DecodedCount`（轮询/统计用，不是 UI 状态）。

### 2.4 完整图片

- 当前选中图片由 `MainView` 异步加载完整 `Bitmap`；不使用缩略图充当大图。
- 新选择会取消旧加载；异步结果用版本号/取消令牌挡住过期结果；
- 同一时刻每个窗口只保留一张完整图片；换图/切换文件夹/关闭窗口时释放旧 Bitmap；
- 解码失败时显示错误，保留缩略图列表；不崩溃。
- v1 不做完整图片的 LRU；子窗口会独立加载一张完整图片，不共享父窗口 Bitmap 所有权。

### 2.5 `PhotoLibrary`

一个打开文件夹的只读模型：

- `string FolderPath`；
- `ReactiveList<ImageEntry> Entries`；
- `ThumbnailService Thumbnails`；
- `IDisposable` 释放缩略图服务；entries 不可变。

## 3. 界面

### 3.1 主窗口

```text
┌ Lumen  本地图片浏览器     /Users/…/Pictures                 [打开文件夹…] ┐
├───────────────────┬───────────────────────────────────────────────────────┤
│ 图片 · 18 张       │ ‹ 上一张  下一张 ›      IMG_0412.JPG  [新窗口]          │
│ ┌──────┬────────┐ │ [−] [适应窗口] [100%] [+]         [幻灯片]            │
│ │ 缩略 │ 文件名  │ │                                                       │
│ │ 图   │ 2.3 MB  │ │              （自定义自绘 Canvas）                    │
│ └──────┴────────┘ │              图片以 zoom/pan 显示                       │
│ …                 │                                                       │
├───────────────────┴───────────────────────────────────────────────────────┤
│ /Users/…/Pictures          18 张图片 · 3 / 18 · 已缓存 24 张缩略图        │
└───────────────────────────────────────────────────────────────────────────┘
```

- 深色主题，品牌 `Lumen`，副标题“本地图片浏览器”，窗口标题 `Lumen`；
- 默认约 1280×800，最小约 1040×680；
- 顶栏：品牌/副标题、当前文件夹路径（省略号）、`打开文件夹…`；
- 主体：左侧图片列表（约 300 px），右侧大图区（星号宽度）；
- 左侧 `ListBox` + `@template` 虚拟化显示缩略图行：缩略图、文件名、大小；只有可视区行存在组件和 Bitmap；
- 右侧工具栏：上一张/下一张、文件名、缩放控制（−、适应窗口、100%、+）、新窗口打开、幻灯片；
- 大图区背景接近黑色，`ZoomableImage` 填满可用区域；显示尺寸/格式/文件大小叠加信息；
- 底部状态栏：文件夹、图片数、当前第几张、缩略图缓存数、加载/错误提示；
- 没有打开文件夹时：空状态“打开一个文件夹开始浏览图片”+ `打开文件夹…` 按钮；
- 空文件夹/没有支持图片：一个明确的空图库状态；
- 选中一个文件但正在加载/失败：大图区显示加载文字或错误文字。

### 3.2 缩略图行组件

- 独立组件（如 `ThumbnailTile.arazor`）作为 `@template` 的行内容（或包在一层根里，由实际编译结果决定）；
- 参数至少包括 `ImageEntry Entry` 和 `ThumbnailService Thumbnails`；
- `OnMount` 发起 `AcquireAsync`；`OnUnmount` 取消加载并释放已拿到的租约；
- 加载成功把租约 Bitmap 放进组件局部 `[State]` 并显示；失败显示标记；加载中显示占位；
- 组件不得在卸载后更新状态/添加控件；过期加载自己 Dispose/Release；
- 列表虚拟化时被滚走的行要取消/释放，滚回来时可由 LRU 缓存直接命中。

### 3.3 `ZoomableImage` 自绘控件

普通 Avalonia `Control`，放在 `Controls/` 并用 `@using` 在 `.arazor` 使用：

- `Source` 是 `Bitmap?` StyledProperty；换图时重置到适应窗口；
- 内部状态：`Zoom`（1.0 = 适应窗口）、`Offset`（像素平移）、当前图片像素尺寸；
- `Render(DrawingContext)` 在自身背景上按比例绘制 Bitmap，裁剪到控件；
- 滚轮：以鼠标位置为锚点缩放（1.2 倍/step，范围约 0.05–32×fit）；
- 左键拖动：平移；超出图片边界时限制 Offset，图片小于视口时居中；
- 方法：`FitToWindow()`、`ZoomIn()`、`ZoomOut()`、`ZoomToActual()`、`ZoomTo(double, anchor)`；
- 自动绘制一个小的缩放百分比/提示标签（或等价 UI），让按钮和滚轮都能被用户感知；
- `ZoomToActual()` 的实际含义是 1 图像像素 ≈ 1 DIP（显示 `100%`）；在适配窗口时百分比按 fit scale 计算；
- v1 不实现图片淡入；缩放标签即时更新，换图最终必须可见。

### 3.4 多窗口

- 大图工具栏的 `新窗口` 打开一个独立窗口，标题带文件名，内容是同一张图片的独立 `ImageView`；
- 子窗口使用同一个 `ZoomableImage` 控件，支持缩放/平移/适应/100%；不做父窗口的列表导航；
- 子窗口有独立加载与清理；关闭子窗口取消加载并释放 Bitmap；
- 关闭主窗口时关闭所有仍打开的子窗口；
- 主视图保留子窗口集合供 headless 测试观察。

### 3.5 弹窗

- `TextPromptDialog`：打开文件夹路径输入，占位符如 `/Users/you/Pictures`，空输入留在弹窗内报错，Enter 提交、Esc/取消/遮罩关闭；
- 路径无效/不存在/不可读时保留当前图库并显示 notice；
- 弹窗打开时全局快捷键不触发。

## 4. 交互

### 4.1 鼠标

- 点击缩略图行：选中并加载该图；列表原生选中高亮可用；
- 大图滚轮缩放；左键拖动平移；滚轮/拖动的锚点和边界见 3.3；
- 上一张/下一张按钮循环选择（最后 → 第一，第一 → 最后）；少于等于一张时可禁用或点后不动；
- 适应窗口 / 100% / + / − 按钮立即作用于自绘控件；
- 新窗口 / 幻灯片按钮在有选中图片时可用（幻灯片在可用时保持可见状态）；
- 打开文件夹只通过路径弹窗；不依赖原生文件夹选择器。

### 4.2 键盘

- 全局（弹窗未打开时）：
  - `←` / `→`：上一张 / 下一张；
  - `+` / `-`（主键盘或小键盘）：放大 / 缩小；
  - `0`：适应窗口；`1`：100%；
  - `Ctrl/Cmd + O`：打开文件夹弹窗；
  - `Esc`：如果幻灯片在运行，则停止幻灯片（如果不与弹窗冲突）；否则无操作。
- ListBox 自己处理上下方向键时，选中变化走同一 `.SelectedItem` 绑定路径；
- 文本输入框（只在弹窗中）获得焦点时，不拦截正常文本编辑快捷键；
- 幻灯片右箭头不是必需；重复倒计时见 4.4。

### 4.3 加载与取消

- 打开新文件夹：取消旧的选中图加载、取消旧扫描、旧图库的缩略图组件由 UI 卸载释放；
- 快速切换选中：旧完整图加载被取消，过期结果不能覆盖新选择；
- 选中的完整图加载成功后替换当前 Bitmap；旧 Bitmap 在视图不再引用后 Dispose；
- 关闭窗口：取消扫描/图片/幻灯片，关闭子窗口，释放当前 Bitmap 和缩略图服务。

### 4.4 幻灯片与淡入

- 工具栏 `幻灯片` 是开关；开启后每隔约 **2.5 秒**切换到下一张（循环），关闭文件夹/窗口时停止；
- 切换选择走与按钮/键盘相同的选中路径；
- 幻灯片计时用 `Task.Delay` + 可取消任务（不要依赖 headless 不推进的 `DispatcherTimer`）；
- 幻灯片已实现；v1 不做图片淡入（这是可选功能，未进入验收）。幻灯片和加载状态不影响最终可见性/测试确定性。

## 5. 生命周期和线程

- 扫描、缩略图解码、完整图解码都在后台线程；所有 `[State]`、`ReactiveList`、UI 控件只在 UI 线程修改。
- 扫描/加载任务持有 `CancellationToken`；窗口关闭后不能继续更新 UI。
- 缩略图组件在 `OnMount` 发起、在 `OnUnmount` 取消+释放；它们必须能随 ListBox 虚拟化行反复创建/销毁。
- `ThumbnailService` 的 Bitmap 所有权在缓存/租约；`MainView`/子窗口的完整图 Bitmap 由其本身拥有。
- `Window.Closing` 必须显式调用主视图 `StopForClose()`（根组件 `OnUnmount` 在窗口关闭时不可靠）；子窗口的 `Closed` 调用自己的清理。
- 打开文件夹/替换图库时，旧图库的 `ThumbnailService.Dispose()` 必须等旧缩略图行卸载后执行，不能让仍在显示的行引用已释放 Bitmap。
- 图标/图片在 NativeAOT 下可解码（Skia）；JSON 如果使用必须 source-generated（本产品不需要 JSON）。

## 6. 测试与验证

### 6.1 测试工程

- `tests/Lumen.Tests`：xUnit v3、Avalonia.Headless.XUnit、Skia、实际窗口 Show。
- 测试用 `LUMEN_FOLDER` 指定启动文件夹，用 `LUMEN_SCREENSHOT_PATH` 生成可选截图；若有其他测试环境变量同样隔离。
- 测试图片在临时目录用真实 Avalonia `RenderTargetBitmap` 生成，不使用真实用户图片。
- 关闭并行（如果共享进程级环境变量）；每个测试独立临时目录。

### 6.2 覆盖

- 扫描：支持扩展过滤、排序、空文件夹、缺失/不可读目录错误。
- 缩略图服务：后台解码、宽度/宽高比、缓存命中与容量、租约释放、取消、Dispose、并发/重复请求；测试不泄漏 Bitmap。
- 虚拟化：300 张图片的 ListBox 只实例化少量 `ThumbnailTile`；滚走/滚回会释放/重建；缓存能复用。
- 查看器：源图设置、换图重置适应、滚轮缩放、拖动平移、边界 clamp、Fit/ZoomIn/ZoomOut/Actual/缩放标签。
- UI：文件夹弹窗、选中缩略图、加载状态、空态、错误路径、上一张/下一张、键盘、缩放按钮、幻灯片切换。
- 多窗口：打开、独立加载、关闭清理、主窗口关闭时子窗口关闭。
- 取消/生命周期：快速换图、换文件夹、关闭窗口后无过期 UI 更新；缩略图组件与 Bitmap 释放。
- 性能：300 文件扫描/缩略图加载、首个可视批、ListBox 可视组件数、完整图加载、内存/缓存统计。
- 截图测试；动态图片 `Source="@string"` 的探针结果（该路线图限制仍在，写入 RECORD 而不是硬绕）。淡入未做。

### 6.3 性能探针（至少记录）

- 生成 300 张 320×240 PNG，扫描耗时、列表首次可视渲染耗时、可视 `ThumbnailTile` 数；
- 从列表选择一张并完成完整图加载的耗时；
- 滚轮缩放后控件状态、拖拽后 Offset；
- 缓存容量达到上限后的淘汰和解码计数；
- Mac arm64 / Debug / Avalonia.Headless；数字包含测试等待时明确写出。

### 6.4 M5 最终验证

- 构建 0 警告 0 错误；Lumen 全部测试通过；Arazor 仓库测试通过（若改 `src/`）。
- NativeAOT 发布成功且启动存活若干秒（可以用临时 `LUMEN_FOLDER`）。
- `LUMEN_SCREENSHOT_PATH` 的可选截图测试生成主界面截图。
- SPEC/RECORD/README/AGENTS/RETROSPECTIVE 完成；根 README 和 skill 更新 Lumen 链接与图像/自绘/多窗口发现。

## 7. 里程碑

### M0 工程与图像探针

- 写 SPEC；Branch 风格的工程骨架、MainWindow/App/Program、测试工程、HeadlessApp/TestUi/测试图片生成助手、skill 副本、AGENTS/README/RECORD 骨架。
- 用临时 `RenderTargetBitmap` 生成 PNG，验证 `Bitmap` 解码、`DecodeToWidth` 可在后台线程、`ZoomableImage` 一个最小自绘控件能显示并被 Arazor 当作标签使用。
- 尝试 `Image Source="@stringPath"` 动态路径绑定并记录编译结果（预期是已知路线图限制，不把临时探针留在最终工程里）。
- 冒烟测试通过，记录构建/测试/发现。

### M1 扫描、缩略图与虚拟化

- `ImageEntry`、`ImageScanner`、`ThumbnailService`、`PhotoLibrary`；后台扫描和缩略图服务测试。
- `ThumbnailTile.arazor` 组件行 + `ListBox @template` 虚拟化；空态/加载占位/错误标记。
- `MainView` 的文件夹打开/扫描/选中模型（可以先用普通 Bitmap 在本地预览）。
- 测试：扫描/排序/过滤、缩略图宽度/缓存/租约/取消、300 图虚拟化、缩略图组件卸载取消。

### M2 自绘查看器

- `ZoomableImage` 完整实现（Render、Source、fit/zoom/actual、wheel/drag、clamp、缩放标签；不做淡入）。
- 完整图异步加载 + 取消 + 过期结果守卫 + Bitmap 释放；上一张/下一张、键盘、工具栏缩放按钮、状态栏/信息叠加。
- 测试：滚轮/拖动/边界、加载竞态、换图重置、错误、键盘、按钮、性能探针。

### M3 多窗口与文件入口

- `TextPromptDialog`，`LUMEN_FOLDER` 启动，打开文件夹路径校验/错误/空态。
- `ImageView` 详情组件 + 独立 `Window`；`新窗口` 按钮；主窗口关闭时关闭子窗口；子窗口独立加载和清理。
- 测试：打开/错误/空文件夹、多窗口打开关闭、Bitmaps 释放、关闭窗口取消。

### M4 幻灯片、缓存与边界

- 幻灯片、缓存达到上限、快速切换、换文件夹释放旧服务；关闭窗口清理；性能统计。淡入不在 v1。
- 自绘控件/模板组件/窗口生命周期的 Arazor findings；如有缺陷，补 `tests/Arazor.Tests` 回归并修 `src/`。
- 测试：300 图性能、缓存淘汰、生命周期和幻灯片。

### M5 收尾

- 可选截图测试生成 `Screenshot.png`；NativeAOT 发布/启动检查；README/AGENTS/RECORD/RETROSPECTIVE；根 README/skill。
- 最终 build/test/Arazor-tests、文件统计、源码是否变化确认。

### 最终验证（2026-12-17）

- 构建：`dotnet build samples/Lumen/Lumen.csproj -p:NuGetAudit=false`，0 警告 0 错误。
- 测试：Lumen 33/33 通过（约 4 秒）；Arazor 仓库 549/549 通过（约 20 秒），`src/` 没有修改。
- NativeAOT：macOS arm64 发布成功，约 17 MB；用临时 `LUMEN_FOLDER` 启动存活 3 秒。
- 截图：`LUMEN_SCREENSHOT_PATH=.../samples/Lumen/Screenshot.png` 的 headless 测试生成 1280×800 截图；人工检查通过。
- 300 图性能（Debug/headless）：直接扫描 1 ms；打开窗口 + 扫描 + 首屏 290 ms；可视 `ThumbnailTile` 8 个、逻辑控件 124 个；选中 + 完整图解码 13 ms；缩略图缓存 16、活跃租约 8、已解码 16。
- 发现：没有需要修 `src/` 的 Arazor 运行时/生成器缺陷；`Image.Source="@string"` 的 `CS0029` 是已知路线图限制。窗口关闭时子组件不触发 `OnUnmount`，因此需要 `DisposeAll`；effect 同步调用链的状态依赖与 ListBox.SelectedItem 类型绑定问题都记录并规避在应用层。

## 8. 验收标准

- [x] 打开文件夹弹窗能扫描支持的图片、按名字排序并显示；空态/错误态明确。
- [x] 缩略图 `@template` 虚拟化：300+ 图时只存在可视行组件；滚走取消、滚回缓存命中。
- [x] 缩略图后台解码、并发限制、有界 LRU、租约、取消和 Dispose 有测试与数字。
- [x] 完整图异步加载、取消竞态和 Bitmap 释放有测试。
- [x] `ZoomableImage` 能在 `.arazor` 中使用；滚轮缩放、拖动平移、适应/100%/± 按钮、边界 clamp、标签可用。
- [x] 多窗口查看当前图片能工作；关闭子/主窗口清理干净。
- [x] 键盘（←/→、+/-、0/1、Ctrl/Cmd+O、Esc）和幻灯片不破坏文本输入/弹窗。
- [x] 300 图性能数字和缓存统计记录。
- [x] headless 截图、NativeAOT、README/AGENTS/RECORD/RETROSPECTIVE 完成。
- [x] Arazor 发现：修复的 bug 有 `tests/Arazor.Tests` 回归；未发现的负结果明确记录。

## 9. 实现决定与结果

- 自定义 Avalonia `Control` 可以在 `.arazor` 中用标签；`StyledProperty<Bitmap?>` 的表达式绑定可用。自绘控件处理滚轮/拖动和缩放标签，没有 Arazor 侧注册。
- `Image.Source="@stringExpression"` 仍报 `CS0029`（已知动态图片路线图限制）；实际实现用 Bitmap 状态属性 + 异步显式加载，没有为此加入同步 `LoadImage` 绑定。
- 缩略图列表是垂直虚拟化 ListBox（图标 + 文件名 + 大小），不是多列 WrapPanel。`ThumbnailTile` 直接作为 `@template` 行根，并随行获得/释放租约。
- `ListBox.SelectedItem` 是 `object`，`@bind-SelectedItem` 到 typed state 报 `CS0266`；最终用 `SelectedItem="@_selectedEntry"` + `@onSelectionChanged`。
- 完整图每个窗口一张，缩略图有共享 LRU；子窗口独立拥有自己的完整图，避免父窗口换图导致释放竞态。
- `[Effect]` 直接调用 async 方法会把 await 前的状态读取纳入依赖并重入；`SelectedEntryChanged` 改为 `Dispatcher.UIThread.Post` 后稳定。换图期间保留 ZoomableImage 控件实例也避免焦点丢失。
- 窗口关闭时子组件不触发 `OnUnmount`；主窗口的 `ThumbnailService.DisposeAll()`、子窗口的 `Closed`/`StopForClose` 是必需的生命周期收尾。
- 幻灯片用可取消 `Task.Delay`；切换文件夹、Esc、关窗都会停止。淡入未实现；v1 没有撤销/最近路径/完整图 LRU。
- 文件扫描、缩略图解码和完整图解码都在后台线程；UI 只做状态写入和显示。`Signal<int>` 跨线程写入缓存数量在测试中工作。
- 项目没有引入 XAML；`src/` 未修改，没有新的 `tests/Arazor.Tests` 回归。
