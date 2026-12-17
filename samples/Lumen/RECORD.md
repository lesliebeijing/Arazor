# Lumen 实现记录

按 `SPEC.md` 的 M0–M5 阶段追加。时间使用 Asia/Shanghai；构建/测试命令均在本机 macOS arm64、.NET 10、Avalonia 12.2.1 下执行。

## M0 工程与图像探针

- 状态：完成（2026-12-17 约 17:18–17:19）
- 内容：Lumen 工程/窗口/占位 MainView；`Controls/ZoomableImage.cs` 最小自绘控件（Source StyledProperty + 后台绘制 Bitmap 的 fit 渲染）；`Components/ImageProbe.arazor` 在 Arazor 标记里直接使用 `<ZoomableImage Source="@Picture" />`；测试工程和 Avalonia.Headless/Skia 入口；`TestImages` 用真实 `RenderTargetBitmap` 生成临时 PNG；`TestUi`/TestData（`LUMEN_FOLDER`、`LUMEN_SCREENSHOT_PATH`）；SPEC、AGENTS、README/RECORD 骨架、skill 副本。
- 构建：0 警告 0 错误。自定义 Avalonia `Control` 能被 Arazor 的未知标签解析当作控件使用；`Source="@Picture"`（Bitmap?）编译通过。
- 测试：3/3 通过。冒烟；PNG 可在 `Task.Run` 后台线程 `new Bitmap(stream)`；`ImageProbe` 在真实 headless Window 中渲染 `ZoomableImage`，Source 引用和 Bounds 有效。
- 首次测试构建失败 1 次：测试用了 `PixelSize` 未导入 `Avalonia`，1 条 `CS0246`；补 using 后通过。
- 动态图片探针（临时 `DynamicImageProbe.arazor`，已删）：`<Image Source="@Path" />`（`string?`）构建失败，1 条 `CS0029`：`string` 不能隐式转换为 `Avalonia.Media.IImage`。这是 README 路线图第 1 条的已知限制，不是新 bug；Lumen 最终改用 Bitmap 属性绑定 + 显式异步解码。没有为了绕这个限制而新增同步 `LoadImage` 绑定。
- Arazor 发现：自定义 Avalonia `Control` 与 `[Param] Bitmap?` 的绑定可用；`AvaloniaProperty` 的自绘控件不需要 Arazor 侧注册。暂未发现需要修 `src/` 的缺陷。

## M1 扫描、缩略图与虚拟化

- 状态：完成（2026-12-17 约 17:19–17:24）
- 内容：`ImageEntry`、`ImageScanner`（支持 PNG/JPEG/WebP/BMP，文件名排序、取消、错误）、`ThumbnailService`（后台 `DecodeToWidth(160)`、3 个解码槽、默认 192 张 LRU、租约、取消、Dispose、缓存命中/解码统计）、`ImageLoader`（完整图）、`PhotoLibrary`；`ThumbnailTile.arazor`（组件行：OnMount 取租约，OnUnmount 取消+释放）；`MainView` 的 `LUMEN_FOLDER` 启动扫描、`ListBox @template` 虚拟化缩略图、`ThumbnailService` 缓存、选中第一张、完整图异步加载/取消/错误、空文件夹/缺失文件夹/加载状态/状态栏。
- 构建：0 警告 0 错误。
- 测试：15/15 通过。M0 的 3 个探针/冒烟；扫描 3（过滤/排序/空/缺失/取消）；缩略图 5（160px 宽、缓存命中共享 Bitmap、超容量淘汰、活跃租约不淘汰、预取消、Dispose）；UI 4（打开文件夹排序/选中/缩略图、30 图虚拟化且滚到最后、换选完整图替换、空/缺失文件夹状态）。
- 失败与修复：
  - 首次 `MainView` 构建时把 `@bind-SelectedItem` 直接绑到 `[State] ImageEntry?`，产生 1 条 `CS0266`（`SelectedItem` 是 `object`）；改成 `SelectedItem="@_selectedEntry"` 单向绑定 + `@onSelectionChanged`，同时记录为从 Arazor 侧看到的一个绑定体验边界。
  - 扫描测试最初用 `[Fact]` 调 `RenderTargetBitmap`，报 `Unable to locate Avalonia.Platform.IPlatformRenderInterface`；改用 `[AvaloniaFact]`。
  - 3 条 xUnit1051（未使用 `TestContext.Current.CancellationToken`）；补上 token 后 0 警告。
  - UI 3 个测试超时：`SelectedEntryChanged` `[Effect]` 直接调用 `async` 加载方法，`LoadSelectedImageAsync` 在第一次 await 之前读取了 `_fullImage`、`_imageError` 等 `[State]`，这些读取也被 effect 记为依赖；state 写入触发 effect 重入并取消自己，导致完整图永远为空。用 `Dispatcher.UIThread.Post` 在 effect 外启动加载后通过。**Arazor 语义记录：effect 的依赖跟踪覆盖被调用的同步调用链，包括 async 方法 await 之前的 state 读取；异步副作用应 Post 或用 `Rx.Untracked`。** 这是语义，不是 bug。
  - 一处测试把默认空错误 `""` 当成 `null`；修正断言。
- Arazor 发现：`@template` 的行根直接写 `<ThumbnailTile ... />`（自定义 Arazor 组件）可以工作；`ListBox.SelectedItem` 类型是 `object`，把 `[State] ImageEntry?` 直接 `@bind-SelectedItem` 产生 CS0266，改为 `SelectedItem="@_selectedEntry"` 单向绑定 + `@onSelectionChanged` 回调即可。滚动/滚出模板行会创建/释放组件并触发 OnMount/OnUnmount（缩略图租约按此释放）。
- 设计决定：缩略图缓存是跨文件夹独立的有界 LRU，组件拥有短期租约；视图独占的完整图不走这个缓存。`ThumbnailTile` 只负责取租约与显示，取不到时保持占位；不会被 effect 直接驱动。

## M2 自绘查看器

- 状态：完成（2026-12-17 约 17:24–17:26）
- 内容：`ZoomableImage` 完整化：fit/zoom/actual、以指针为 anchor 的滚轮缩放、左键拖动平移、Offset clamp、`FitToWindow`/`ZoomIn`/`ZoomOut`/`ZoomToActual`/`ZoomTo`、自绘缩放百分比；`Source` 变化重置。MainView 增加查看器工具栏（上一张/下一张、文件名、−/适应/100%/+）、文件信息叠加（像素、格式、大小）、加载/错误 overlay、按钮/窗口级键盘（←/→、+/-、0/1），并保持 `ZoomableImage` 在换图加载时仍挂载以保留焦点。
- 构建：0 警告 0 错误。
- 测试：20/20 通过。新增 `ZoomableImage` 2 个（滚轮锚点/适应/100%/边界、拖动 clamp + 换图重置）和 viewer UI 3 个（缩放按钮、上一张/下一张循环、方向键、+/−/0/1 快捷键）。
- 首次运行有 1 个测试失败：右方向键切换选中后完整图替换时 `ZoomableImage` 曾被 `@if (_fullImage != null)` 移除，窗口焦点丢失，下一次左方向键到不了 window handler。改成换图期间也保留同一个 `ZoomableImage`（Source 可为 null），焦点和控件实例保持后通过；这是真实的输入体验问题，不是 Arazor bug。
- Arazor 发现：自绘控件的 `StyledProperty<Bitmap?>`、`@ref`、`@onClick` 调用其方法、`RenderTransform` 无关的 `Render(DrawingContext)` 都正常；`FormattedText` 在控件内绘制缩放标签可用。保留控件实例能保持 Avalonia 焦点，`@if` 分支销毁会丢焦点。
- 设计决定：`Zoom` 是相对 fit 的倍率（1.0=适应窗口），标签显示当前 `屏幕 DIP / 图像像素` 的百分比；`Offset` 被限制在图像覆盖视口的范围内。完整图加载期间清空 Source，但保留控件。

## M3 多窗口与文件入口

- 状态：完成（2026-12-17 约 17:26–17:29）
- 内容：深色 `TextPromptDialog`；顶栏/空态 `打开文件夹…` 按钮；`Ctrl/Cmd+O`；路径校验（空、不存在、当前图库保留）；`OpenFolderAsync` 提示；`ImageDetailView.arazor` + `ImageDetailWindow`（独立 Bitmap 加载、缩放/适应/100%、−/+/键盘、关闭清理）；`新窗口` 按钮、`ChildWindowsForTests`；主窗口关闭时关闭子窗口；主关闭时 Dispose 完整图并用 `ThumbnailService.DisposeAll()` 清剩余缩略图租约/缓存。
- 构建：0 警告 0 错误。
- 测试：25/25 通过。新增文件夹弹窗 3 个（打开/预填当前路径、空/无效路径不丢当前图库、Ctrl+O 且弹窗时阻断方向键）和多窗口 2 个（独立加载/关闭释放、主窗口关闭子窗口）。
- 生命周期发现（重要）：headless 调试测量显示，窗口关闭时 `ThumbnailTile` 的 `OnUnmount` 没有被调用，5 个缩略图的租约/缓存仍为 5/5；根 `OnUnmount` 不触发之外，窗口内子组件的卸载也不能依赖。新增 `ThumbnailService.DisposeAll()`，`MainView.StopForClose` 在关闭时强制 Dispose 全部缩略图并清空缓存/租约，复测缓存 5 → 0。这是窗口生命周期边界，不是 Arazor bug；**skill/README 应提醒：窗口关闭时整棵 Arazor 组件树的资源清理必须由窗口层显式完成，不能只等子组件 OnUnmount。**
- Arazor 发现：新建 `Window { Content = new ImageDetailView { ... } }` 可以直接承载带 `[Param]` 的 Arazor 组件并独立加载；子窗口关闭 `Closed` 回调能清理自己的 Bitmap。TextPromptDialog 的 `@autofocus`、Esc/Enter/遮罩和 `@onPointerReleased` 正常。
- 设计决定：新窗口是“当前图片”的独立详情窗口，不做父窗口的上一张/下一张；主窗口保存子窗口集合并负责关闭。主窗口关闭的缩略图服务用强制 DisposeAll（窗口不会等子组件释放租约）；文件夹切换仍用温和 Dispose。

## M4 幻灯片、缓存与边界

- 状态：完成（2026-12-17 约 17:29–17:31）
- 内容：`幻灯片` 开关（2.5 秒 `Task.Delay` + Dispatcher Post；停止按钮、Esc/换文件夹/关窗口停止）；实时缓存数量（`ThumbnailService.CacheCount` Signal，状态栏显示 `缓存 N/192`）；`DisposeAll` 关窗路径；旧图库切换释放测试；损坏图片错误/恢复；快速切换；300 图性能探针。
- 构建：0 警告 0 错误。测试：32/32 通过（约 4 秒）。新增：ThumbnailService `DisposeAll`；生命周期 UI 4（关窗清缓存+完整图、换文件夹清旧服务、损坏图错误/恢复、快速选图）；幻灯片 1；300 图性能 1。
- 重要边界验证：关窗时子组件 `OnUnmount` 不会跑，温和 `Dispose` 之前仍留下 5 个缩略图租约/缓存；`DisposeAll` 后缓存 5 → 0、ActiveLeases 0。换文件夹时旧服务在旧行卸载后收缩为 0；测试确认。
- 性能探针（Debug、Avalonia.Headless、macOS arm64、临时 PNG 复制 300 份 320×240；扫描耗时独立、打开耗时含测试轮询）：
  - 300 文件扫描 1 ms；
  - 打开窗口 + 扫描 + 首屏列表 286 ms；
  - 可视 `ThumbnailTile` 8 个，逻辑控件 124 个（屏幕列表只有 8 行，远少于 300）；
  - 选中第 151 张 → 完整图解码完成 13 ms；
  - 当时缩略图缓存 16 个、活跃租约 8 个、已解码 16 个。
- 失败/发现：没有 M4 首次运行测试失败；但临时清理探针发现窗口关闭后的缩略图缓存泄漏（见上）并已修复。`Signal<T>` 允许跨线程写入（线程池完成的缓存计数写入也工作），缩略图缓存数能作为状态栏的响应式数据源。
- 未做/边界：淡入过渡未实现（幻灯片是本次的动画/定时能力）；完整图不做 LRU；没有真实 Windows/Linux 验证。幻灯片运行时 Esc 仅在弹窗关闭时有效。

## M5 收尾

- 状态：完成（2026-12-17 约 17:31–17:35）
- 内容：可选 `LUMEN_SCREENSHOT_PATH` 截图测试和 [Screenshot.png](Screenshot.png)（1280×800，8 张测试图、选中 ember.png、完整缩略图列表、查看器工具栏、元数据、缓存状态、54% 缩放标签）；`TestImages.Png` 提升为渐变 + 圆形/条带的可视测试图；README/AGENTS/SPEC/RETROSPECTIVE；根 README 与 skill 的 Lumen 链接、自绘控件、模板组件行、Effect 异步依赖、ListBox.SelectedItem 类型问题、图片动态绑定限制和窗口关闭子组件清理提醒；skill 副本同步。
- 构建：`dotnet build samples/Lumen/Lumen.csproj -p:NuGetAudit=false`，0 警告 0 错误。
- 测试：最终 Lumen **33/33** 通过（约 4 秒）；Arazor 仓库 **549/549** 通过（约 20 秒）。M5 没有失败用例，没有修改 `src/`。
- NativeAOT：macOS arm64 发布成功，约 17 MB；临时 `LUMEN_FOLDER` 启动后存活 3 秒。
- 最终性能复测：300 文件扫描 1 ms；打开窗口+扫描+首屏 290 ms；可视 `ThumbnailTile` 8 个、逻辑控件 124 个；选中+完整图解码 13 ms；缩略图缓存 16、活跃租约 8、已解码 16。
- 文档：`SPEC.md` 更新为 33 个测试、性能数字和验收勾选；`README` 记录架构/快捷键/缓存/限制；`AGENTS` 记录 effect、ListBox.SelectedItem、DisposeAll、自定义控件等长期规则；根 README/skill 增加 Lumen 链接与相关限制/语义。
- 未覆盖/已知：淡入过渡、完整图 LRU、Windows/Linux 真实桌面和长时运行；没有 Arazor 源码 bug 可修。
