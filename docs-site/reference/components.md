# 组件、插槽、模板与泛型

## 组件、插槽、回调

大写开头的未知标签就是 Arazor 组件（同项目或引用程序集里的 `.arazor`，或任何继承 `ArazorComponent` 的类）。

```razor
<Card Header="@HeaderFactory">                      @* 属性 → 组件的 [Param] *@
    <TextBlock Text="标题" @slot="Header" />        @* 具名插槽 → 属性 Header *@
    <TodoApp />                                     @* 没写 @slot 的内容 → 属性 ChildContent *@
</Card>

<Echo @onSend="Receive" />                         @* 回调 → 属性 OnSend（或 Send），须是委托类型 *@
```

子组件一侧：

```csharp
[Param] public Func<Control>? Header { get; set; }        // 具名插槽
public Func<Control>? ChildContent { get; set; }          // 默认插槽
[Param] public Action<string>? OnSend { get; set; }       // 回调
```

插槽内容编译成「控件工厂」：由父组件的子作用域拥有，父组件的状态变化时在子组件内部原地更新。
回调的处理程序同样可以是方法组、Lambda 或语句（语句形式要求委托无参数）。

### 模板参数：带上下文的插槽

插槽拿不到「这一行是谁」。要写一个自己不决定行长什么样、只负责列出和选中的组件（`Picker<T>`、`DataGrid<T>`、树形容器），
把参数声明成 `Template<T>`：外面写一行的样子，组件对每一个条目调用它。

```razor
@* TemplateList.arazor *@
<StackPanel Spacing="2">
    @foreach (var item in Items)
    {
        @Row(item)                          @* 这一行：条目变了原地更新，控件还是那些 *@
    }
    <Border Child="@Row(Selected)" />       @* 选中的一项：换了一项就重新显示，之前那份连同它的作用域一起释放 *@
</StackPanel>

@code {
    [Param] public System.Collections.Generic.IList<TodoItem>? Items { get; set; }
    [Param] public Template<TodoItem>? Row { get; set; }
    [Param] public TodoItem? Selected { get; set; }
}
```

使用它的视图把模板写在组件的子元素上：`@slot` 说明是哪个参数，`@template` 给行数据起名，这段内容里用它写绑定。

```razor
<StackPanel>
    <TemplateList Items="@Rows" Selected="@Picked">
        <Border @slot="Row" @template="item" Padding="8,2">
            <TextBlock Text="@item.Title" />
        </Border>
    </TemplateList>
</StackPanel>

@code {
    [Param] public ReactiveList<TodoItem> Rows { get; set; } = new();
    [Param] public TodoItem? Picked { get; set; }
}
```

- `@Row(item)` 是一次调用，单独写：作为子内容，或作为 `Child` 这类要一个控件的属性的值；写在更大的表达式里
  （`@(Row(item) as Border)`、`"文字 @Row(item)"`）报 `ARZ0002`。模板没有给（`Row` 是 `null`），或者条目是 `null`，什么都不显示。
- **循环里的那一行原地更新**：条目报告变化（发 `INotifyPropertyChanged`）时，模板里读它的 effect 重跑，控件还是那些，
  行里输入框的焦点、展开状态都留着。`@Row(Selected)` 这样一次显示一项的，也是读它里面的变化原地更新；换了项、或者换了模板才重新显示，
  之前那份连同它的作用域一起释放。
- **模板建在组件交给它的作用域里**（`Template<TItem>` 的第一个参数），里面的 effect 属于这一行，行释放时一起走。
  模板里照常放控件、组件、`@if`、嵌套的 `@foreach`。模板抛异常时和别的构建一样：显示占位文本，异常交给 `Rx.OnError`。
- **模板换了，显示跟着换**：`Row` 是 `[Param]`，把另一个模板交给组件（热重载时父视图重建也是这样），显示着的行按新模板重建。
  手写的 C# 里调用它是 `Row?.Invoke(scope, version, item)`，`version` 是这一行的版本信号，读它的 effect 在条目变化时重跑。
- 默认插槽也可以是模板参数：参数叫 `ChildContent`、类型是 `Template<T>` 时，子内容不写 `@slot` 就是给它的。
  `@template` 写在不是模板参数的插槽上、`@slot` 指的参数不存在、同一个插槽里的 `@template` 起了不同的名字，都报错。

### 组件上的双向绑定

组件有 `Xxx` 参数和 `XxxChanged`（或 `OnXxxChanged`）回调、回调的最后一个参数是新值时，父组件可以对它 `@bind`，和对控件一样：

```razor
@* NameBox.arazor：一个输入组件 *@
<Border BorderBrush="Gray" BorderThickness="1" Padding="6,2">
    <TextBox Text="@Value" @onTextChanged="Changed" />
</Border>

@code {
    [Param] public string? Value { get; set; }
    [Param] public Action<string?>? ValueChanged { get; set; }      // 最后一个参数是新值

    private void Changed(object? sender, RoutedEventArgs args)
    {
        var text = ((TextBox)sender!).Text;
        if (text != Value) ValueChanged?.Invoke(text);               // 外面给的不再交回去
    }
}
```

```razor
<StackPanel Spacing="6">
    <NameBox @bind-Value="_name" @bind:after="Recount()" />
    <NameBox @bind="_other" @bind:after="_count++" />
    <TextBlock Text="@_count" />
</StackPanel>

@code {
    [State] private string _name = "";
    [State] private string _other = "";
    [State] private int _count;

    private void Recount() { _count++; }
}
```

- 生成的代码和控件的一样是两段：一个 effect 把目标交给参数（`v.Value = _name`），回调里把新值写回目标
  （`v.ValueChanged = (string? value) => { _name = value; Recount(); }`）。回调的参数照它的声明写，最后一个一定是新值；
  回调返回 `Task` / `ValueTask` 时写成 `async`。`@bind:event` 在组件上没有意义，报 `ARZ0002`。
- `@bind` 不写参数名时，绑组件里唯一带这种回调的参数；一个都没有（`ARZ0008`，附怎么声明回调）或者有好几个（让你写明）都报错。
- 回调交回来的类型写不进目标、目标给不了参数，报 `ARZ0007`；回调的最后一个参数不是参数的类型、或者返回的不是 `void` / `Task`，报 `ARZ0008`。
- 输入类的组件只在用户改了的时候回调（上面的 `text != Value`）：外面给的值又交回去，`@bind:after` 会多跑一次。
  `@bind:after` 在控件上同样可用：值写回目标之后运行，写一个方法名或者几条语句。

### 绑定的格式与转换

绑定的两边不是同一个类型时，生成器在编译期就定下怎么转（不经过反射，也不用写转换表达式）：

```razor
<StackPanel>
    <TextBox @bind-Text="_count" @bind:format="N0" />
    <TextBox @bind-Text="_due" @bind:format="yyyy-MM-dd" />
    <Slider @bind-Value="_count" />
    <ListBox ItemsSource="@_rows" @bind-SelectedItem="_picked" />
</StackPanel>

@code {
    [State] private int _count;
    [State] private DateTime _due;
    [State] private object? _picked;
    private List<object> _rows = new();
}
```

- **一边是文本**（`TextBox.Text` 这类，或者组件的参数是 `string`）：数字、`DateTime`、`DateTimeOffset`、`DateOnly`、`TimeOnly`、`TimeSpan`、`Guid`、`bool`、`char`
  和枚举都能直接绑。往控件写是 `ToString()`，`@bind:format="N0"`、`@bind:format="yyyy-MM-dd"` 交给 `ToString(格式)`；读回来用当前区域
  （`CultureInfo.CurrentCulture`）：数字用 `NumberStyles.Any`，但末尾还是小数点或分组符的（`12.`）不算数字；日期时间 / `Guid` / `TimeSpan`
  有格式时 `TryParseExact`、没有时 `TryParse`，`bool` / `char` / 枚举按名字。
- **读不了就不写**：还没输完的 `12.`、写错的日期，目标保持原值，`@bind:after` 也不运行。可空的目标把空文本当作 `null`（写回空文本），
  没有值时显示为空。输入框有焦点时，目标变了不往框里写——否则输入 `1` 就被 `N0` 改成 `1.00`、光标跑掉——失去焦点时再按目标、按格式显示。
- **数字之间**窄的（`Slider.Value` 是 `double`，目标是 `int`）直接强制转换；`ListBox.SelectedItem` 这样的 `object` 用 `is` 看它装的是不是
  目标的类型，没有选中（null）就清掉可空的目标。`@bind:event` 写的事件照旧，转换也跟着走。
- **转换器**：自己的类型写 `@bind:converter="类型名"`。这个类有两个静态方法：`Convert(目标的值)` 返回控件要的值，`ConvertBack(控件交回的值)`
  返回目标的类型；它抛 `FormatException` 的文本不写回。`@bind:format` 和 `@bind:converter` 只能写一个。
- 组件上照同样的规则：`@bind-Value` 的参数是 `string`、目标是 `int`，或者反过来，生成器在两边转换；`@bind:format`、`@bind:converter`
  也能写。两个类型怎么也说不到一起是 `ARZ0007`（`@bind:converter` 的类型找不到是 `ARZ0005`）。

```razor
<TextBox @bind-Text="_price" @bind:converter="MoneyText" />

@code {
    public readonly record struct Money(decimal Amount);

    public static class MoneyText
    {
        public static string Convert(Money value) => value.Amount.ToString("0.00");
        public static Money ConvertBack(string text) => new(decimal.Parse(text)); // FormatException：不写回
    }

    [State] private Money _price;
}
```

组件的生命周期钩子（在 `@code` 里重写）：

| 钩子 | 何时调用 | 那一刻的注意点 |
|---|---|---|
| `OnInit()` | 构造函数末尾。状态信号已初始化；参数还没赋值，控件还没创建。 | 只适合准备数据。 |
| `OnMount()` | 组件第一次进入可视化树。参数都已赋值，控件树刚刚构建完。 | 适合订阅、启动计时器。**内容此刻还没进可视化树，也没布局**：不能在这里 `Focus()` 或量尺寸，把焦点交给某个控件用 `@autofocus`。 |
| `OnUnmount()` | 组件被释放前：被 `@if` / `@foreach` 从树上移除时，所在的窗口关闭时（根组件和所有子组件，从深到浅）。 | 释放在 `OnMount` 里申请的资源。`Closing` 被取消的窗口不算关闭；不在窗口的可视树上的（Flyout、右键菜单这类弹层里的）不在此列。 |

组件可以在自己的标记里再次使用自己的标签来递归渲染层级（如树、大纲）。递归行也支持 `@key`：keyed 行在
同层插入或 `ReactiveList.Move` 时会保留未改动的组件实例，折叠/删除子树时会释放其组件。完整示例见
[Branch](https://github.com/lesliebeijing/Arazor/blob/main/samples/Branch/README.md)。

普通 Avalonia `Control` 子类也可以直接当标签用，只要 `@using` 它的命名空间。Lumen 的
[ZoomableImage](https://github.com/lesliebeijing/Arazor/blob/main/samples/Lumen/Controls/ZoomableImage.cs) 就是一个用 `Render(DrawingContext)` 自绘、处理滚轮和指针事件的控件；
`StyledProperty<T>` 可以用普通的 `@expression` 绑定。窗口关闭时，里面的组件都会释放（`OnUnmount` 会跑，`Scope.CancellationToken` 被取消）；不属于任何窗口的服务，它的资源仍由服务自己收尾。

## 基类和接口

文件生成的类可以有自己写的基类和接口，写在文件顶上、根元素之前：

```razor
@inherits TitledPage
@implements ILabeled, IReloadable

<StackPanel>
    <TextBlock Text="@Title.Value" />
    <TextBlock Text="@Label" />
</StackPanel>

@code {
    public string Label => "label: " + Title.Value;
}
```

- `@inherits` 写一个**手写的 C# 类**，它要继承 `ArazorComponent`（store 的文件里是 `ArazorStore`）；一个文件最多一条。`@implements` 写接口，
  逗号隔开，可以写好几条。它们就是生成类的基类列表：基类的成员在标记和 `@code` 里直接用，接口的成员在 `@code` 里实现，
  这个组件也能当接口的类型用（`view is ILabeled`）。
- 基类是手写的 C#，所以里面没有 `[State]`（Arazor 只读 `.arazor` 文件）。要响应式的成员，自己写一个 `Signal<T>`：
  `public readonly Signal<string> Title = new("标题", "TitledPage.Title");`，基类和子组件里都读 `Title.Value`、写 `Title.Value = …`，
  和组件的状态一样被跟踪。子组件自己的状态照常写在 `@code` 里。
- 名字要在本文件的范围里：不在的先用 `@using` 引进来。找不到报 `ARZ0005`；`@inherits` 写的类不继承 `ArazorComponent`、写的是另一个
  `.arazor` 文件生成的组件（它的另一半是生成的，会和这里的挤在一起）、`@implements` 写的不是接口、一个文件写了两条 `@inherits`、
  `@inherits` 写在样式表里，报 `ARZ0002`。
- 带类型参数的基类和接口也能写（`@inherits PageBase<T>`、`@implements IComparer<T>`）：文件先写 `@typeparam T`，见[泛型组件](/reference/components#泛型组件)。
- 改这两行和改标记一样可以热重载：加上、换掉、删掉基类或接口，组件换成一个新类型的实例，状态照旧接管（见[热重载](/reference/hot-reload#热重载)）。

## 泛型组件

组件可以有类型参数（`@typeparam`）：`Picker<TodoItem>`、`DataGrid<Row>` 这类不必把行的类型写死，用的地方给实参。

```razor
@* Cell.arazor *@
@typeparam T

<Border Padding="4">
    <TextBlock Text="@Text" />
</Border>

@code {
    [Param] public T? Value { get; set; }
    [Derived] public string Text => Value?.ToString() ?? "";
}
```

```razor
@* 用它的地方 *@
<StackPanel>
    <Cell T="int" Value="@Count" />
    <Cell Value="@Caption" />
</StackPanel>

@code {
    [State] public int Count = 3;
    [State] public string Caption = "three";
}
```

- `@typeparam T` 写在文件顶上（一个一行，或者逗号隔开，也可以写好几行），生成的类就是 `class Cell<T>`。`@code` 里参数、状态、派生值
  都能用它：`[Param] public T? Value`、`[Param] public IList<T>? Items`、`[Param] public Template<T>? Row`。store 也可以带类型参数。
  约束写在 `@typeparam` 后面，和 C# 一样：`@typeparam T where T : class, new()`；几个类型参数可以写成
  `@typeparam TKey, TValue where TKey : notnull where TValue : class`。约束的写法与所用类型由 C# 编译器照常检查，位置指向这一行。
- 用的地方给每个类型参数一个实参，两种写法。**写在标签上**：属性名就是类型参数名，值是类型名（`T="int"`、`TItem="TodoItem"`），
  和 `@inherits` 一样要在本文件的范围里。**或者不写，由生成器推**：看标签上别的参数给的值——参数的类型就是 `T`
  （`Value="@Count"`，`T` 是 `int`），或者带着 `T`（参数 `IList<T>`、值是 `List<TodoItem>`，`T` 是 `TodoItem`；`Template<T>`、
  `@bind-Value="Selected"` 同理）。字面量值（`Value="7"`）按 `string` 算，只在没有别的可推时才用它。
- 推不出来、或者两处推出来的不一样，报 `ARZ0018`，消息里说是从哪里推的、该在哪里写 `T="类型"`；标签上写的类型找不到报 `ARZ0005`，
  写成 `T="@表达式"` 报 `ARZ0002`。出错的那个标签不生成（位置上是一行占位文字），文件的其余部分照常。
- 泛型组件里再用泛型组件，把自己的类型参数传下去：`<Cell T="T" />`。
- `@style` 规则不能按泛型组件选类型（规则按精确类型选，报 `ARZ0002`：样式写在它自己的文件里，或者给它套一个非泛型的外壳）。
- **热重载下改它要重启应用。** 别的组件一改就是一个新类型，泛型类换不出新类型：`[CreateNewOnMetadataUpdate]` 标在泛型类上，
  `dotnet watch` 在第一次改动时就栈溢出退出；就地更新也不行，同一个文件改到第 3～4 次时运行时会拒绝这次更新
  （`The assembly update failed`），之后这个进程什么都不再应用。所以生成的泛型类不标那个属性、留着版本戳：每次改泛型组件的
  文件，`dotnet watch` 都提示 `Restart is needed`（交互模式下问要不要重启：Yes / No / Always / Never；`--non-interactive` 下自动
  重启），重启后就是新代码。
  改**用它的地方**照旧不用重启：换类型实参（`T="int"` → `T="string"`）、改给它的参数、改父组件，都是新类型、状态接管
  （见[热重载](/reference/hot-reload#热重载)）。
