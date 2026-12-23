# 已知限制与路线图

## 已知限制

这些是当前 MVP 的真实边界，不是没写进文档的功能：

- **不是 Blazor**：没有 `RenderTree`、`ComponentBase`、路由、依赖注入（级联值的对应是[上下文](/reference/reactivity#上下文)）。`.arazor` 生成的是 Avalonia 控件类。
- **根元素必须是单个元素**；`@for (…; …; …)` 不支持（用 `Enumerable.Range`）；`@style` 规则选不了泛型组件，
  `dotnet watch` 下改泛型组件的文件要重启应用（见[泛型组件](/reference/components#泛型组件)）。
- **`TextBlock` 内联只支持构建期的直接内容**：`<Run>` / `<Bold>` / `<Italic>` / `<Underline>` / `<Span>` / `<LineBreak>` 可用，
  但 inline 里不能写 `@if` / `@foreach`，也不能放 `Button` 这类 Control；运行时生成的 inline 列表用 C# `InlineCollection` API 构造。
- **`@foreach` 没有虚拟化**：每一行都是真实的控件，一个 CheckBox 行展开后是 12 个控件、常驻约 100 KB，一千行约 100 MB、首帧约 0.2 秒，
  一万行约 1 GB、约 2.5 秒。行数上几百就用 `@template`（见[虚拟列表](/reference/lists#虚拟列表)）。
- **`@template` 只有这一种形式**：没有行号变量；`ItemsSource` 的集合要在 UI 线程上改；
  `TabControl` 这类不虚拟化的控件上，写了也照样每一项一行。带 `@key` 的行留着有代价：行对应的条目还在列表里就一直有控件，
  滚过很多行以后内存跟着长（不写 `@key` 就只有可视区里那几行）；用 `ArazorRuntime.MaxKeptRows` 给列表设上限，超过时最久没回到
  视图的那一行被释放、再回来按数据重建。模板参数（`Template<T>`）在热重载下换了模板的那一步没有单独测过，
  走的是运行时换参数的同一条路。
- **没有标记扩展**：`.arazor` 里不能写 `{Binding}`、`{StaticResource}`、`{DynamicResource}`、`{OnPlatform}`。
  样式写在 `@style` 块里（见[样式](/reference/styles#样式)），或照旧用 C#（`Styles.Add`，在窗口显示前加好），标记里用 `Classes="…"` 加入；资源、转换器、
  `Effect`、`Transitions`、`Flyout` 用 `@(...)` 表达式构造。
- **样式规则能选的有限**：按类型、类名、伪类、名字，嵌套（里面的任意一层 / 直接子级 / 模板里）。`Or` / `Not` 和按属性值选择写在规则上的 `@when`。
  设计变量（`@theme`）按属性的字面量形式读，所以有字面量形式的类型（文本、画刷、数值、枚举…）才能用 `var(...)`；没有字面量形式的
  属性读不了，`Classes` 也不行（见[设计变量与主题](/reference/styles#设计变量与亮-暗主题-theme)）。
  `Classes` 里写错的类名编译期查得出一部分（ARZ0016、ARZ0017：和规则要的只差一两个字母，或者类名的规则选的都是别的
  类型）；给代码找控件用的标记类名、规则在 XAML 或别的工程里的，查不出；规则里的 `@(...)` 变化时整块规则重建，不是只改那一个值。
- **动态图片字符串绑定是同步实现**：`Source="@path"` 现在可以直接写，但走 `ArazorRuntime.ToImageSource` 的同步解码与进程内长期缓存；
  大图、频繁变化的图片或需要取消/释放的场景，请改用 `Bitmap` 状态和异步加载，不要把它当图片管线。
- **只回收，不重挂**：组件从树上移除即被释放（作用域、effect、槽位一起），不支持把同一个实例重新插回。
  （[热重载](/reference/hot-reload#热重载)里的“接管”是另一回事：视图重建的那一刻，把还没释放的实例原样放进新视图。）
- **事件处理器不单独退订**：控件树是整体丢弃的，处理器随控件一起被回收；只有脱离控件树长期存活的订阅才需要手工管理。
- **调度队列整个进程只有一个**：不带组件的普通作用域，effect 在写入它的线程上、写入返回之前运行；别的线程同时写信号时，那边的 flush 也会把队列里
  这样的 effect 拿去跑。一个 effect 正在别的线程上运行时又被写，两次写入合并成一次运行（值不丢，只是少跑一次）；一个线程还在 `Rx.Batch` 里时，
  别的线程的 flush 可能在这个批次中间跑到它的 effect。组件的 effect 只在 UI 线程上运行，`Rx.Batch` 也写在 UI 线程上时，批次中间不会被插入。
- **IDE 增量性**：生成器的解析阶段是逐文件缓存的，但语义绑定只要编译产物变化就会对全部 `.arazor` 重跑（绑定结果本身有缓存）。
  语言服务里量过（见[IDE 支持](/reference/ide#ide-支持)）：10 个组件的工程每次改动重新绑定约 20 ms，再加上向 C# 编译器要诊断约 40 ms
  （只算打开的文件）；100 个组件重新绑定约 100 ms。生成器的合成链路基准（`ARAZOR_BENCH=1 dotnet test ... GeneratorScaleTests`）
  可以量 100 / 500 / 1000 个组件的解析、绑定和生成耗时；它还不是增量绑定。
- **`@code` 里的 `#if`**：被 Arazor 特性标记的成员在预处理阶段不做条件编译判断。
- **热重载只到 `dotnet watch` 下的 Debug 构建**：NativeAOT 没有；视图换新的那一部分里焦点、滚动位置会重置；手写的 C# 里
  再 `new` 出来的还是当初编译时的版本，要重启才全换过来（见[热重载](/reference/hot-reload#热重载)）。
- **IDE 里的 C# 有诊断、跳转定义、查找引用、重命名、悬停和签名帮助，补全只到名字**：表达式和 `@code` 里能补全的是名字——`.` 之后的成员、
  写类型的地方的类型、周围能写的变量和成员；`@code` 里的名字上只有 CS0246 / CS0103 的添加 @using，`override` 之后也还没有可覆盖方法的列表
  （见[IDE 支持](/reference/ide#ide-支持)）。
- **平台**：GitHub Actions 在 macOS arm64、Windows x64、Linux x64 三个 runner 上各开一次真窗口（`--check-window`，Linux 用虚拟显示器），
  NativeAOT 包在 macOS 和 Windows 上构建并验证。人工在真桌面上验证过的只有 macOS arm64（JIT + NativeAOT）和一次 Windows x64 的
  NativeAOT 包；Linux 的真实桌面（X11 / Wayland）、输入法、多显示器和高 DPI 没有人工验证过，runner 上也没有输入法可用。

## 路线图

1. 泛型组件里从 `@template` / `@slot` 的模板推类型实参（泛型组件、`@inherits` / `@implements` 有了，见[泛型组件](/reference/components#泛型组件)、[基类和接口](/reference/components#基类和接口)）。
2. `TextBlock` 内联内容里的 `@if` / `@foreach`、`InlineUIContainer` 子控件和更多 inline 属性覆盖。
3. 把 `Parse` 类字面量的校验前移到编译期（`RenderTransform` 已经这样做）；`Effect` / `Transitions` 的字符串形式。
4. IDE：VS Code 里已有语法着色、诊断（标记这一层的，和文件里的 C#）、悬停、跳转定义（包括跳进引用的程序集）、查找所有引用、
   重命名和补全（标记这一层的、`@using`，和文件里的 C#）、代码操作和格式化（见[IDE 支持](/reference/ide#ide-支持)），扩展在扩展市场里；[热重载](/reference/hot-reload#热重载)有了
   （`dotnet watch`，扩展里有一条命令）。Visual Studio 2022/2026 的扩展也接了同一个语言服务（着色、诊断、悬停、补全、
   跳转定义、查找引用、重命名），另外有热重载、设置、重启语言服务命令、资源管理器里改 `.arazor` 文件名时同步，以及属性值
   列表（见 [`ide/vs/README.md`](https://github.com/lesliebeijing/Arazor/blob/main/ide/vs/README.md)）。`@code` 和表达式里的悬停、签名帮助、大纲、跨工程的引用与定义有了，
   文件写到一半也读；`Arazor.LanguageClient` 让别的编辑器接得上。接下来是 Rider，以及 Visual Studio 里还没单独验证的 C# 补全说明、
   文档高亮、语言配置和断点；再往后是 `@code` 里更多的代码操作，反编译文档里的跳转。
5. 增量绑定（把语义绑定拆成逐文件可缓存的步骤），大项目性能基准。
6. `--check-window` 已在 GitHub Actions 的三个系统上跑通（Windows 和 Linux 是第一次）。剩下的是用系统级的输入自动化（真实鼠标、
   键盘、输入法）补上它不覆盖的那一段，Linux 的 NativeAOT 包，以及 Skia 直绘后端的可行性评估。
