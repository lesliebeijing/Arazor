# 语法与标记

## 文件结构

```razor
@* 可选：只影响本文件的 C# *@
@using Arazor.Demo.Models

@* 可选：默认是 RootNamespace + 文件夹 *@
@namespace Arazor.Demo.Features

@* 可选：生成类的可见性，默认 public *@
@accessibility internal

@* 可选：基类和接口，见「基类和接口」 *@
@inherits PageBase
@implements IReloadable

@* 可选：类型参数，见「泛型组件」 *@
@typeparam TItem

@* 组件必须是单个根元素 *@
<StackPanel> …模板… </StackPanel>

@* 可选：样式规则，见「样式」 *@
@style {
    <Button Classes="primary" Background="#2563EB" />
}

@code {
    // 普通的 C# 类成员
}
```

- `@@` 转义字面量 `@`；`@* … *@` 是 Razor 注释；HTML 实体（`&quot;` `&amp;` …）会被解码。
- **标记里只有标记和表达式**，C# 的注释和语句都不在这里：`//` 注释会原样显示成文字（警告 ARZ0014）；`@{ … }` 代码块和 `@while` `@do` `@try` `@lock` `@await` `@return` `@throw` 报 ARZ0001，
  消息里说该写在哪。语句写进 `@code` 的方法；可能出错的调用在那里 `try` / `catch`；异步加载写成 `[Effect] async Task` 方法，结果写进状态，标记用 `@if` 显示。
- 指令（`@using` `@namespace` `@accessibility` `@inherits` `@implements` `@typeparam`）的内容读到行尾为止：同一行后面再写 `@* … *@`，注释会被当成指令内容的一部分。
  注释写在上一行。
- 模板里的 C# 出错时，编译器错误会通过 `#line` 指回 `.arazor` 的原始行列。
- Blazor 专有的指令（`@page` `@inject` `@layout` `@rendermode` …）会明确报错：这里没有 RenderTree，也没有依赖注入容器。
- `@style`、`@theme` 和 `@code` 一样只能写在文件顶层，一个文件最多一个。没有根元素、只有 `@style` / `@theme` 的文件不是组件，是
  **样式表**（见[样式](/reference/styles#样式)）；没有标记、只有 `@code` 的文件是 **store**（见[store](/reference/reactivity#store-没有视图的响应式类)）。

## 属性

| 写法 | 行为 |
|---|---|
| `FontWeight="Bold"`、`Margin="16,6"`、`Width="Auto"` | **字面量**，按属性的真实类型在编译期转换（见下表）。 |
| `Text="@Title"`、`IsEnabled="@(Items.Count > 0)"`、`Text="剩余 @Remaining 项"` | **绑定**，编译成一个 effect；`string` 类型的属性会自动做文本转换（数字、枚举直接可写）。 |
| `@onClick="Add"`<br>`@onClick="(sender, e) => …"`<br>`@onClick="Count++"` | **事件**。方法组、Lambda 或语句都行；Lambda 支持 `async`。`@on` 后面照类型上声明的写（`@onClick`、`@onKeyDown`；首字母小写的 `@onclick` 是同一个事件）。`@onXxx` 只认类型上声明的 CLR 事件：`Click` 只有 `Button` 这类控件有，`Border` / `Panel` 上用 `@onPointerPressed` / `@onPointerReleased`。 |
| `@bind-Text="_draft"`、`@bind-IsChecked="item.Done"`、`@bind:event="TextChanged"` | **双向绑定**。优先用 CLR 事件 `XxxChanged`，没有的话监听对应的 Avalonia 属性变更。`@bind="x"` 用控件类型的默认属性（`TextBox.Text`、`CheckBox.IsChecked`、`ListBox` / `TabControl` 的 `SelectedIndex` …）。例外是 `TextBox.Text`：Avalonia 12 的 `TextChanged` 要到界面线程的下一轮才触发，绑定它状态会慢一步（输入后立刻回车，读到的是少一个字的文本），所以它监听属性变更；显式写了 `@bind:event="TextChanged"` 则按写的事件来。写在**组件**上时（`<NameBox @bind-Value="_name" />`）：值交给参数 `Value`，并通过组件的回调 `ValueChanged`（或 `OnValueChanged`，最后一个参数是新值）写回来；`@bind="x"` 绑定组件里唯一带这种回调的参数。`@bind:after="Recount()"` 说的是值写回目标之后运行什么（方法名，或几条语句），控件和组件上都行。`@bind:format` 说文本的格式，`@bind:converter` 说怎么转换（见[绑定的格式与转换](/reference/components#绑定的格式与转换)）。见[组件上的双向绑定](/reference/components#组件上的双向绑定)。 |
| `Grid.Row="1"` | **附加属性** → `Grid.SetRow(c, 1)`。 |
| `Classes="card primary"`<br>`Classes="card @(Active ? "active" : "")"` | **样式类名**。`Classes` 没有 setter：字面量逐个 `Classes.Add`；带表达式的写法在每次变化时整体替换。样式规则写在 `@style` 块里（见[样式](/reference/styles#样式)），也照旧可以用 C# 写（`Styles.Add(...)`）。 |
| `@ref="field"` | 把控件实例赋给 `@code` 里的字段。 |
| `@template="item"` | **行模板**：写在带 `ItemsSource="@…"` 的 `ItemsControl` 类控件上，子元素是一行的样子，只为可视区里的行创建控件（见[虚拟列表](/reference/lists#虚拟列表)）。行模板根元素上的 `@key` 是行的键：带键的行滚出去还留着，同一个 key 再滚回来还是原来那一行。也写在组件的子元素上，是组件**模板参数**的内容：`@slot` 指明参数，值是行数据的名字（见[模板参数](/reference/components#模板参数-带上下文的插槽)）。 |
| `@autofocus` | 控件**第一次进入窗口时**获得焦点，不带值。Avalonia 只给有尺寸的控件焦点，而控件要布局后才有尺寸，所以聚焦发生在下一轮 UI 线程。`@if` 显示的控件每次都是新建的，弹窗因此每次打开都能拿到焦点；只用 `IsVisible` 切换显示的不会。 |

字面量按属性类型转换：

| 属性类型 | 可写的字面量 | 生成的代码 |
|---|---|---|
| 枚举 | `Horizontal`、`center`（不区分大小写）、`Left, Top`（标志组合） | `global::Avalonia.Layout.Orientation.Horizontal` |
| `bool` | `true` / `True` / `false` | `true` |
| 数值 | `15`、`0.5`；浮点还接受 `Auto`、`NaN`、`Infinity` | `15`、`double.NaN` |
| `string` / `object` | 任何文本（永远按文本处理：`Content="-1"` 就是字符串） | `"-1"` |
| `Thickness` `CornerRadius` `Point` `Size` `Rect` | `16`、`16,6`、`0,0,0,1` | `new global::Avalonia.Thickness(16, 6)` |
| 画刷 | `Red`、`DodgerBlue`、`#RRGGBB`、`#AARRGGBB` | `global::Avalonia.Media.Brushes.Red` / `new SolidColorBrush(Color.FromArgb(…))` |
| `GridLength` | `Auto`、`*`、`2*`、`100` | `global::Avalonia.Controls.GridLength.Auto` |
| `Cursor` | `Hand` | `new Cursor(StandardCursorType.Hand)` |
| `RenderTransform` | `rotate(90deg)`、`translate(8px, 0px)`、`scale(1.5)`、`skew(5deg)`、`matrix(1,0,0,1,8,0)`，空格分隔可组合 | `global::Avalonia.Media.Transformation.TransformOperations.Parse(…)` |
| `Source`（`Image`） | `/Assets/logo.png`（程序集里的 `AvaloniaResource`）、`avares://程序集/路径`、图片文件路径 | `ArazorRuntime.LoadImage(…)`，解码结果在进程内共享 |
| Avalonia 自带 `Parse(string)` 的类型 | `M 0 0 L 10 10`（`Geometry`）、`0 2 4 0 #40000000`（`BoxShadows`）、`Ctrl+S`（`KeyGesture`）、`50%,50%`（`RelativePoint`）、`underline`（`TextDecorations`） | `T.Parse("…")` |
| 有 `string` 构造函数的类型 | `*,Auto` | `new global::Avalonia.Controls.ColumnDefinitions("*,Auto")` |
| 其它 | C# 表达式：`Brushes.Red`、`FontFamily.Default` | 原样 |

带 `@` 的表达式按 C# 的实际类型编译；表达式是 `string`、属性却是有字面量形式的类型（上表的枚举、数值、画刷、`Thickness`、`GridLength`、
有 `string` 构造函数的类型、`Parse` 类）时，这个字符串按字面量的写法在运行时读（数值用不变文化，枚举按名字）。所以
`Foreground="@(Active ? "#38BDF8" : "#94A3B8")"` 可以直接写（生成 `Literals.Brush(…)`），`Padding="@(Pad)"`（`Pad` 是字符串
状态）生成 `Literals.Thickness(Pad)`，组件参数和 `@style` 规则里的属性一样。表达式里写死的颜色现在就查：
`Foreground="@(Active ? "#38BD" : "#94A3B8")"` 报 `ARZ0007`，不用等到运行时。整个表达式就是一个字符串字面量时
（`Foreground="@("#F00")"`），和字面量一样在编译期转换。画刷按颜色缓存，状态来回变不会每次新建一个。
其它类型不对的表达式（`Foreground="@(Count)"`）照旧由 C# 编译器报 `CS0029`。

图片是绑定表达式的一个特例：目标属性类型是 `IImage` 且表达式类型是 `string` 时，生成器生成
`ArazorRuntime.ToImageSource(expr, typeof(组件).Assembly)`。它接受动态文件路径、`avares://` 资源路径（在 Unix 上绝对文件路径
也能用），`null`/空字符串清空 Source；`IImage`/`Bitmap` 表达式仍原样传递，不改变旧的
`Source="@ArazorRuntime.LoadImage(...)"` 写法。它走的是同步解码和进程内长期缓存：大图或频繁变化的图片请用 Bitmap 状态
加自己的异步加载（Inkstone 的 Markdown 图片块就是这种写法）。

`RenderTransform` 的语法在编译期按 Avalonia 的解析规则校验（`translate(8, 0)` 这种漏写单位的会直接报 `ARZ0007`）；
其余 `Parse` 类字面量要到组件构建时才解析，写错会在运行时抛异常，组件显示占位文本并把异常交给 `Rx.OnError`。

## 直接用 Avalonia 的控件

标签名就是类型名，属性、附加属性、事件按真实类型一一对应，只有绑定的写法换成了 Arazor 的：

```razor
@using Avalonia.Controls.Shapes          @* 默认范围之外的命名空间自己导入 *@

<Grid RowDefinitions="Auto,*">
    <ListBox ItemsSource="@Names" ScrollViewer.VerticalScrollBarVisibility="Auto" @onDoubleTapped="Open" />
    <Ellipse Grid.Row="1" Width="12" Height="12" Fill="HotPink" RenderTransform="rotate(45deg)" />
</Grid>
```

- **常用扩展不在默认命名空间里**：剪贴板的 `SetTextAsync` / `GetTextAsync` 需要 `@using Avalonia.Input.Platform`；
  文件选择器的 `StorageProvider`、`FilePickerOpenOptions`、`FilePickerSaveOptions` 需要 `@using Avalonia.Platform.Storage`。
  文件内容通过 `OpenReadAsync` / `OpenWriteAsync` 返回的流读写，不要假设 `IStorageFile` 一定有本地路径。
- **控件**：`Avalonia.Controls` 程序集里的 136 个具体控件，131 个可无参构造的都能直接写成标签——有一个测试把它们逐个写成标签，
  再把生成代码整个编译一遍；其余 5 个是 `AdornerLayer`、`OverlayLayer`、`PopupRoot` 这类框架内部的图层 / 弹层宿主。
  自己写的控件类（继承 `Control`）和第三方控件按同样的规则解析。
- **第三方控件**：`@using` 导入命名空间后直接写类型名；与默认命名空间同名时用 `@using 别名 = 完整类型名`，标签写别名
  （例如 `@using ArcButton = TKCode.Arc.Button`）。非控件的选项对象不能作为标签，通过 `ItemsSource` 传入。
  Semi.Avalonia 和 TKCode.Arc 的接入验证见 [三方 UI 库支持验证](https://github.com/lesliebeijing/Arazor/blob/main/samples/ThirdPartyUiSupport.md)。
- **命名空间**：默认可见 `Avalonia.Controls`、`Avalonia.Controls.Primitives`、`Avalonia.Layout`、`Avalonia.Media`、`Avalonia.Input`、
  `Avalonia.Interactivity`；`Shapes`、`Documents`、`Notifications`、`Presenters` 等在文件顶部 `@using`。
- **内置套件**在 `Arazor.Controls` 里，同样先 `@using Arazor.Controls`：`RowList` 是一个控件，直接写标签（见[虚拟列表](/reference/lists#rowlist-点了就报一行-不留选中)）；
  `Dialog` 是静态类，在 `@code` 里调用（见[弹窗服务](/reference/builtin#弹窗服务)）；`AsyncCommand` 是一个 `ICommand`，给按钮做异步活儿并防止重复点击；`ValidationField<T>` 是表单字段（见[异步命令](/reference/builtin#异步命令-asynccommand)）；`Toast.Show(...)` 是底部非模态提示（见[异步命令](/reference/builtin#异步命令-asynccommand)）。
- **子内容放在哪，由 Avalonia 自己的 `[Content]` 元数据决定**：`Panel.Children`、`ContentControl.Content`、`Decorator.Child`、
  `ItemsControl.Items`（`ListBox` / `TabControl` / `Menu` 的子项可以直接写）、`TextBlock.Inlines`（见上面的“TextBlock 内联元素”）。
- **带选中项的 `ListBox` 放进可滚动的页面时**，给它写上 `AutoScrollToSelectedItem="False"`：`ListBox` 默认会把选中项滚进可视区，
  这个请求会一路传到页面的 `ScrollViewer`，窗口一打开就停在列表那里，而不是页面顶部（示例的第 6 张卡片就踩过这个坑）。

### TextBlock 内联元素

`@using Avalonia.Controls.Documents` 后，可以在 `TextBlock` 里直接写 Avalonia 的内联对象：`Run`、`Bold`、`Italic`、
`Underline`、`Span` 和 `LineBreak`。`Span`/`Bold` 等内联容器可以互相嵌套；只含文本或 `@表达式` 的 TextBlock 仍生成原来的
`Text` 赋值代码，不影响既有文本。

```razor
@using Avalonia.Controls.Documents

<TextBlock>
    <Run Text="普通 " /><Bold><Run Text="@Name" /></Bold><LineBreak />
    <Italic><Span><Run Text="斜体" /></Span></Italic>
</TextBlock>
```

- `Bold`/`Italic`/`Span` 没有 `Text` 属性；文字写在 `Run Text="…"` 或直接作为这些容器的文本内容。
- 内联子内容支持文本、`@表达式` 和 inline 元素；`@if` / `@foreach` 生成 inline 内容、以及把 `Button` 这类 Control 放进文本内容，都会得到 `ARZ0002` 诊断。
- 同一个 `TextBlock` 不要同时写 `Text` 属性和内联子内容（会警告）；两者选一。
- 这些 inline 是构建期静态内容，不参与 `ChildList`/虚拟化；运行时的任意 inline 列表（如 Markdown 预览）仍用 C# 的 `InlineCollection` API 构造。

XAML 里靠标记扩展、属性元素、类型转换器才能写的东西，换成 Arazor 的写法：

| XAML | Arazor |
|---|---|
| `Attribute="字面量"` | 同名属性、同样的字面量，编译期按真实类型转换 |
| `Attribute="{Binding Path}"` | `Attribute="@表达式"`，编译成一个 effect（没有绑定路径和 `DataContext`） |
| `Attribute="{StaticResource X}"`、`{DynamicResource X}` | `Attribute="@字段或属性"`；资源字典用 C# 取 |
| `<Button.Content><StackPanel /></Button.Content>` | 直接写子元素，内容属性不用写出来（属性元素语法不支持） |
| `<Grid.ColumnDefinitions><ColumnDefinition …/></Grid.ColumnDefinitions>` | `ColumnDefinitions="*,Auto"`；其它非内容的复杂属性用 `@(...)` 表达式构造 |
| `<Style Selector="Button.primary"><Setter …/></Style>` | `@style { <Button Classes="primary" Background="…" /> }`，见[样式](/reference/styles#样式)；也可以照旧用 C# `Styles.Add(new Style(...))` |
| `ItemsSource` + `ItemTemplate`（`DataTemplate`） | `ItemsSource="@Items" @template="item"`，子元素是一行（只为可视区里的行创建控件，见[虚拟列表](/reference/lists#虚拟列表)） |
| 没有 `ItemsSource`，逐项写出来 | `@foreach (var item in Items) { … }` |
| `Command="{Binding Save}"` | `@onClick="Save"` |
| `{x:Null}`、`{OnPlatform …}`、`IValueConverter` | C# 表达式：`@((IBrush?)null)`、`@(OperatingSystem.IsMacOS() ? a : b)` |
| `x:Name` | `@ref="field"` |
| `Effect="blur(8)"`、`Transitions`、`Flyout`、`Theme` | 没有字符串形式，用 `@(...)` 表达式构造对象（`Flyout` 也没有标记写法） |
| `ContextMenu` | `<ContextMenu>` 写成元素的子元素，见[右键菜单](/reference/builtin#右键菜单)；也可以用 `@(...)` 赋一个在 C# 里建的 |

已端到端验证过（真实 Skia 渲染 + 交互）的有：`StackPanel` `Grid` `Border` `TextBlock` `TextBox` `Button` `CheckBox` `ToggleButton` `Slider`
`ScrollViewer` `ListBox` `ItemsControl` `TabControl` `Image` `PathIcon` `Ellipse`，以及作为宿主的 `Window`；其余控件验证到“生成 + 编译”这一层。

## 控制流

```razor
@if (Count < 0) {
    <TextBlock Text="负数" />
} else if (Count == 0) {
    <TextBlock Text="零" />
} else {
    <TextBlock Text="正数" />
}

@foreach (var item in Items) {
    <CheckBox @key="item.Id" Content="@item.Title" />
}

@switch (Level) {
    case "low":
        <TextBlock Text="低" />
        break;
    default:
        <TextBlock Text="高" />
        break;
}
```

- `@if`：只重建真正切换的那一个分支，分支内的控件和 effect 随分支一起创建和释放。
- `@foreach`：**键控协调**。集合变化时按 `@key` 复用已有的行（控件实例不变），就地新增 / 删除 / 重排；
  没变的行不重建，行内的绑定也不重跑。
  行内的绑定、`@if` 条件和嵌套循环都跟随该行的数据对象——对象需实现 `INotifyPropertyChanged`（或继承 `ReactiveObject`），
  而且只有这一行会更新；对象不发通知时，改它的属性不会反映到界面上。
  移动条目请用 `ReactiveList.Move`（一次变更通知，行只被重新排列）；先删后插是两次变更，行会重建。不带 `@key` 时按位置对齐。
  带 `@key` 时 key 要稳定且唯一；过滤或排序后的列表也会按 key 复用已有行。
  复用要求 key **和行数据都 `Equals` 相等**：行数据换成新对象时，这一行会重建；外层行重建时，里面的行也一起重建。
  例如用不可变 record 替换整棵状态、而外层 record 的嵌套集合已变化，外层行和其中的子行都会重建。
  要保留子行控件，优先用 `ReactiveList` 的 `Move` / 原地修改，或让需要跨更新保留的行数据对象保持相等。
  每一行都是真实的控件，行数上几百时改用 `@template`（见下一节）。
- 经典 `@for (…; …; …)` 暂不支持，用 `@foreach (var i in Enumerable.Range(0, n))`。`@while`、`@do`、`@try`、`@lock`、`@await` 和 `@{ … }` 代码块也不能写在标记里（ARZ0001）：语句写进 `@code` 的方法，循环用 `@foreach`，按条件显示用 `@if`。

## 页签（Tab）

两种写法都已端到端验证，示例窗口的第 8 块（`Tabs.arazor`）就是它们。

**自己的页签条 + `@switch`**：页签是普通按钮，`Classes` 标出当前页，显示哪一页由状态决定；只有被选中的那一页存在于控件树里。

```razor
<StackPanel Orientation="Horizontal" Spacing="4">
    @foreach (var page in Pages) {
        <Button Content="@page" Classes="tab @(Tab == page ? "active" : "")" @onClick="() => Tab = page" />
    }
</StackPanel>
@switch (Tab) {
    case "概览":
        <OverviewPage />
        break;
    case "明细":
        <DetailPage Lines="@Lines" />
        break;
}
```

- 切走的那一页随即释放，切回来是新的实例。要跨切换保留的状态（行数、筛选条件这类）放在**页面的上一层**——
  父组件的 `[State]` 或模型对象里，而不是页面组件自己的 `[State]`。
- 既要自定义页签条，又想切走后保留页面：第一次打开时创建，之后只用 `IsVisible` 切换，页面就不再释放。

  ```razor
  @if (SeenSettings) {
      <SettingsPage IsVisible="@(Tab == "settings")" />
  }
  ```

**原生 `TabControl`**：`<TabItem>` 直接写就是页签，`@bind` 不写属性名时绑定的就是 `SelectedIndex`（和 `ListBox` 一样）。

```razor
<TabControl @bind="Tab">
    <TabItem Header="首页">
        <TextBlock Text="首页内容" />
    </TabItem>
    <TabItem Header="设置">
        <SettingsPage />
    </TabItem>
</TabControl>
```

- 所有页面一开始就全部创建；切走的页只是不显示，实例和没绑定的输入内容都保留。
- 页签也可以用 `@foreach` 从集合生成，运行时增删页签都行，`@bind` 的写法不变。给页签写上 `@key`：增删时其它页签不重建，
  删掉前面的页签后选中项也留在原来那一页（不带 `@key` 按位置对齐，后面的页签都会重建，选中项会跳到第一页）。
  `TabStripPlacement="Left"` 把页签条放到左边。
- `@foreach` 不能直接写在 `<TabItem>` 里（它只接受一个子内容），要包一层 `StackPanel`。
