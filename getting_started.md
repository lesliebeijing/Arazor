# Arazor 快速入门

**中文** | [English](getting_started.en.md)

Arazor 让你用 Razor 语法和 C# 写原生桌面界面，底层是 [Avalonia](https://avaloniaui.net/)。界面写在 `.arazor` 文件里，构建时由 Roslyn 源生成器直接翻译成 Avalonia 控件代码：没有 XAML，没有 RenderTree，也没有运行时的反射绑定。生成的是普通 C# 代码，因此也适合 NativeAOT 发布。

本文面向第一次接触 Arazor、但会基本 C# 的开发者。读完并跟着做一遍后，你应该能够：

- 新建并运行一个 Arazor 工程；
- 使用 `[State]`、`[Derived]`、`ReactiveList<T>` 写出会随数据更新的界面；
- 处理点击、键盘事件，做双向绑定；
- 用 `@if`、`@foreach` 渲染内容；
- 把界面拆成组件，用 `[Param]`、插槽和回调在组件之间传值。

> 本文基于 Arazor 0.7.x、Avalonia 12.2.x 和 .NET 10；也可以在 .NET 11 下构建和运行，见第 2 节的说明。后文假设工程名是 `Hello`；如果你用了别的名字，请把示例中的 `Hello` 换成你的工程的 `RootNamespace`。

## 1. Arazor 是什么

一个 `.arazor` 文件就是一个组件，也是一个普通的 Avalonia 控件类。下面这张表是理解 Arazor 的关键：

| 你写的 | 它实际上是什么 |
|---|---|
| `MainView.arazor` | 一个名为 `MainView` 的类，用的时候就是 `new MainView()` |
| `<Button Content="保存" />` | 创建一个 Avalonia `Button`，并设置 `Content` 属性 |
| 大写开头的非内置标签，例如 `<GreetingCard />` | 另一个 Arazor 组件 |
| `@code { ... }` | 这个组件类的 C# 成员 |
| `[State]` | 一个会通知界面更新的响应式成员 |
| `@onClick`、`@bind-Text` | 编译期生成的事件订阅、双向绑定代码 |

在 Razor 标记里，`@` 用来进入 C# 上下文。`@code` 里的内容就是普通的 C# 类成员，标记里的表达式就是普通的 C# 表达式。

Arazor 不是 Blazor 的桌面版：它没有 `@page`、`@inject`、`@layout`、RenderTree、依赖注入容器或路由。你需要的大多数东西就是 Avalonia 控件、C# 和 Arazor 提供的状态与绑定。

## 2. 创建并运行模板工程

需要 **.NET 10 SDK**。模板的默认目标框架是 `net10.0`；如果想用 .NET 11，请先看下面的说明。先确认一下：

```bash
dotnet --version
```

输出 `10.x`（使用 .NET 11 时为 `11.x`，见下面的说明）即可。然后安装项目模板、创建工程并运行：

```bash
dotnet new install Arazor.Templates
dotnet new arazor -n Hello
cd Hello
dotnet run
```

窗口会出现，显示模板自带的计数器。安装模板只需要做一次；以后可以直接使用 `dotnet new arazor`。

模板包里还有测试工程的模板：在 `Hello` 目录下运行 `dotnet new arazor-tests -n Hello -o tests`，再用 `dotnet test tests/Hello.Tests`
运行它带的那一个冒烟测试（应用的窗口在无头平台上打开、`+1` 计数、问候语跟着输入变）。以后写新的测试就放在这个工程里。

> **在 .NET 11 下运行**：安装 .NET 11 SDK，把生成工程里的 `<TargetFramework>` 从 `net10.0` 改为 `net11.0`，再运行 `dotnet run` 即可。Arazor 0.7.0 的包以 `net10.0` 为目标，但可以被 `net11.0` 工程引用。如果只安装了 .NET 11 运行时、却保留默认的 `net10.0` 目标，程序启动时仍会寻找 .NET 10 运行时；这时需要安装 .NET 10 运行时，或者把目标框架改成 `net11.0`。

如果机器上装过旧版模板，可以用版本号更新（本文所用版本为 0.7.0）：

```bash
dotnet new install Arazor.Templates@0.7.0
```

生成的工程大致是这样：

```text
Hello/
├── Hello.csproj
├── Program.cs
├── App.cs
├── MainWindow.cs
├── MainView.arazor
├── AppStyles.arazor
└── app.manifest
```

| 文件 | 作用 |
|---|---|
| `Hello.csproj` | 引用 `Arazor`、`Avalonia.Desktop`、`Avalonia.Themes.Fluent` 和 `Avalonia.Fonts.Inter` |
| `Program.cs` | 配置并启动 Avalonia |
| `App.cs` | 添加 Fluent 主题和应用自己的样式表，创建主窗口 |
| `MainWindow.cs` | 窗口本身，通过 `Content = new MainView();` 放入界面 |
| `MainView.arazor` | 窗口中显示的界面 |
| `AppStyles.arazor` | 应用的样式表：样式规则写在标记里（见第 10 节） |
| `app.manifest` | Windows 应用清单 |

`Arazor` 这个 NuGet 包同时包含运行时和源生成器，因此不需要再手工添加 `AdditionalFiles` 或分析器引用。模板生成的工程会自动使用与模板包相同版本的 `Arazor`。

界面为什么没有 `.xaml`？因为 `MainView.arazor` 会被编译成一个真正的 Avalonia 控件类，`MainWindow.cs` 直接 `new MainView()` 即可。以后新增页面时，也可以这样切换：

```csharp
Content = new TodoPage();
```

在工程目录里运行 `dotnet watch`，改完 `.arazor` 保存后，窗口会热更新，不用关闭重开：

```bash
dotnet watch
```

### 在已有的 Avalonia 工程中混用

可以。模板和示例不使用 XAML，但这只是模板的选择，不是 Arazor 的限制。现有 Avalonia 工程可以保留 `App.axaml`、`MainWindow.axaml` 和原有的启动方式，只需添加 `Arazor` 包引用；工程中的 `*.arazor` 会自动交给生成器（见 [文档站的「接入自己的项目」](https://lesliebeijing.github.io/Arazor/guide/existing-project)）。

Arazor 组件本身是 Avalonia 控件，两个方向都能混用。在现有 XAML 窗口里声明组件所在的命名空间（`YourApp` 换成你的工程命名空间），再把组件当成普通控件：

```xml
<Window xmlns="https://github.com/avaloniaui"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        xmlns:views="using:YourApp.Views"
        x:Class="YourApp.MainWindow">
    <views:HelloView Title="来自 XAML" />
</Window>
```

`Title` 是 `HelloView` 的 `[Param]` 属性，可以直接从 XAML 赋值。反过来，`.arazor` 里也可以使用 XAML 定义的 `UserControl` 或其它自定义控件：

```razor
@using YourApp.XamlControls

<StackPanel>
    <XamlBanner />
</StackPanel>
```

两个方向都使用各自的语言语法：`.axaml` 里仍是 Avalonia XAML，`.arazor` 里仍是 Arazor 语法。在 `.arazor` 中引用 XAML 类型时用 `@using` 导入命名空间，标签写类型名，不加 `views:` 前缀。Arazor 0.7.0 依赖 Avalonia 12.2.1，运行时库的目标框架是 `net10.0`（`net10.0` 和 `net11.0` 工程都可以引用）；混用时请让现有工程的 Avalonia 版本对齐，并把目标框架保持在 .NET 10 或更高。

## 3. 第一个 `.arazor` 组件

把 `MainView.arazor` 的内容替换为：

```razor
@* 这是一个 Razor 注释 *@
<StackPanel Margin="24" Spacing="12">
    <TextBlock Text="Hello, Arazor" FontSize="26" FontWeight="Bold" />
    <TextBlock Text="@($"你点击了 {Count} 次")" />
    <Button Content="+1" @onClick="Count++" />
</StackPanel>

@code {
    [State] public int Count { get; set; }
}
```

再次 `dotnet run`，你会看到两个文本和一个按钮。点按钮，数字会更新。这个文件里有几个必须知道的规则：

- **一个 `.arazor` 文件只能有一个根元素。** 这里根元素是 `StackPanel`。如果写了多个并列的根元素，会得到 `ARZ0003` 一类的模板结构错误，把它们包进一个容器即可。
- `<StackPanel>`、`<TextBlock>`、`<Button>` 都是 Avalonia 控件。标签名就是控件类型名，属性名就是控件属性名。
- `Text="Hello, Arazor"` 是字面量；`Text="@(...)"` 是 C# 表达式。带 `@` 的属性值会被编译成一个 effect，表达式读到的 `[State]` 变了，属性就会更新。
- `@onClick="Count++"` 订阅按钮的 `Click` 事件。这里直接写了一句 C# 语句。
- `@code { ... }` 里是这个组件的成员。`[State]` 标在 `Count` 上，所以读写 `Count` 会触发界面更新。
- `@* ... *@` 是 Razor 注释。要在界面上显示一个真正的 `@`，写成 `@@`。

这个 `MainView` 已经由 `MainWindow.cs` 放进窗口了，不需要再做注册或绑定。

## 4. 响应式状态

普通的 C# 字段或属性变了，界面不会知道。Arazor 用 `[State]` 告诉生成器：这个成员的值变化时，需要重新计算哪些界面绑定、派生值或副作用。

`[State]` 可以写在字段或自动属性上，名字和可访问性保持不变，使用时和普通成员完全一样：

```csharp
[State] private string _name = "";
[State] public int Count { get; set; }
```

### 4.1 状态、派生值和副作用

```razor
<StackPanel Margin="24" Spacing="8">
    <TextBlock Text="@($"计数：{Count}")" />
    <TextBlock Text="@($"两倍：{Doubled}")" />
    <Button Content="+1" @onClick="Count++" HorizontalAlignment="Left" />
</StackPanel>

@code {
    [State] public int Count { get; set; }

    [Derived] public int Doubled => Count * 2;

    [Effect] private void PrintCount() => Console.WriteLine($"Count = {Count}");
}
```

| 写法 | 含义 |
|---|---|
| `[State]` | 响应式状态。读取它的界面绑定、`[Derived]` 和 `[Effect]` 会在它变化时更新。 |
| `[Derived]` | 派生值。惰性求值并缓存，只有它读过的状态真的变了才重算。不要把可以直接算出来的东西再存一份状态。 |
| `[Effect]` | 副作用。组件挂载时执行一次，之后每次它读过的状态变化时再执行。示例里 `Count` 变了就会打印一次。 |

每次状态变化时，Arazor 只重新运行真正受影响的那些 effect，不会把整个界面重新构建一遍。

### 4.2 列表和对象也需要响应式

保存一组数据时，用 `ReactiveList<T>`，不要用普通的 `List<T>`：

```csharp
public ReactiveList<TodoItem> Items { get; } = new();
```

`ReactiveList<T>` 在增删改和重排时会通知界面。它还可以观察列表中对象的属性变化，但前提是对象实现 `INotifyPropertyChanged`，或者继承 Arazor 提供的 `ReactiveObject`。如果只修改 `item.Done`，而 `TodoItem` 不发属性变更通知，界面是不会跟着变的。

`[State]` 只对 `.arazor` 文件里的组件成员有效。普通 C# 数据模型放在 `.cs` 文件里时，可以这样写：

```csharp
using Arazor.Runtime;

public sealed class TodoItem : ReactiveObject
{
    private string _title = "";

    public string Title
    {
        get => _title;
        set => Set(ref _title, value);
    }
}
```

完整的 `TodoItem` 示例会在第 11 节出现。

在 `.arazor` 文件里，`[State]` 和 `ReactiveList<T>` 不需要额外 `@using`：生成器默认导入了 `Arazor` 和 `Arazor.Runtime`。只有普通 `.cs` 文件里使用 `ReactiveObject`、`ReactiveList<T>` 这类类型时，才需要自己写 `using Arazor.Runtime;`。

### 4.3 对象引用和对象属性

`[State]` 跟踪的是它标记的那个成员本身。对象类型的 `[State]`，要看这个对象会不会报告变化：

```razor
<TextBlock Text="@Person.Name" />

@code {
    [State] public Person Person { get; set; } = new();

    private void Rename() => Person.Name = "Bob";              // Person 继承 ReactiveObject 时会触发界面更新；普通类不会
    private void Replace() => Person = new Person { Name = "Bob" }; // 都会触发界面更新
}
```

- **会报告变化的对象**（继承 `ReactiveObject`，或实现 `INotifyPropertyChanged`）：读它的绑定、`[Derived]`、`[Effect]` 同时依赖于它，它的属性变了就重跑，不需要额外做什么。
- **不报告变化的对象**（普通的类、record）：只有整体替换引用才会更新。

`[State]` 只对 `.arazor` 文件生成的类的成员生效（组件和第 4.4 节的 store）。把 `[State]` 写在普通 `.cs` 类的属性上不会生成响应式代码。

跟随到交出来的那个对象为止：

- **`@foreach` / `@template` 的一行**：这一行监听行数据本身。行内 `Text="@person.Name"` 这样的绑定，在 `person` 报告变化时更新；经由 `person` 的属性再拿到的对象不跟随。
- **`ReactiveList<T>` 的条目**：列表会监听每个条目的属性变化；读取这个列表的 `Count`、索引器、枚举等的 effect 或 `[Derived]` 会重新读取。
- **经由另一个对象的属性拿到的对象**：不跟随。要跟随，为它写一个 `[Derived]`（`[Derived] public Customer? Buyer => Order.Customer;`），读 `Buyer` 的绑定就跟着 `Buyer` 的属性走。

不想跟随时用 `Rx.Untracked(() => Person)` 读。

### 4.4 状态搬出视图：store

状态和逻辑不属于某一个视图时，写进 **store**：只有 `@code`、没有标记的 `.arazor` 文件。它不是组件，`[State]`、`[Derived]`、`[Effect]` 的写法和组件里完全一样，只是没有视图。视图用一个普通属性持有它，在标记里读：

```razor
@* Stores/CounterStore.arazor *@
@code {
    [State] public int Count { get; set; }
    [Derived] public int Doubled => Count * 2;
    public void Add() => Count++;
}
```

```razor
<StackPanel>
    <TextBlock Text="@Counter.Count" />
    <Button Content="+" @onClick="@(() => Counter.Add())" />
</StackPanel>

@code {
    public CounterStore Counter { get; } = new();
    protected override void OnInit() => Scope.Own(Counter);
}
```

读 `Counter.Count` 的绑定照常被跟踪，不需要接线。store 的 effect 在写状态的那个线程上、写入返回之前跑完，所以不开窗口就能测：`new CounterStore()`、调方法、断言。谁创建谁释放：组件建的 store 交给组件的作用域（上面的 `Scope.Own`），应用级的不用释放。store 不能当标签写（`ARZ0013`），里面也不能用 `[Param]`（`ARZ0004`）。

## 5. 事件绑定与双向绑定

### 5.1 事件绑定

用 `@on事件名` 订阅控件自己的 C# 事件。事件名写控件上真实的那个事件：`Click` 对应 `@onClick`，`KeyDown` 对应 `@onKeyDown`。

```razor
<Button Content="+1" @onClick="Count++" />
<Button Content="添加" @onClick="Add" />
<Button Content="删除" @onClick="(_, e) => Items.RemoveAt(0)" />
<TextBox @onKeyDown="(_, e) => { if (e.Key == Key.Return) Add(); }" />
```

处理器有三种常见写法：

| 写法 | 适用场景 |
|---|---|
| `@onClick="Add"` | 调用一个方法；方法可以不带参数，也可以接收事件参数 |
| `@onClick="(_, e) => ..."` | Lambda；需要读取事件参数，或写一小段逻辑 |
| `@onClick="Count++"` | 一条语句；只能用于参数没有被使用的场景 |

Lambda 可以使用 `async`。事件处理器在生成代码里订阅控件事件，按钮、文本框等控件被释放时，订阅也会随控件一起消失，不需要手动退订。

注意 `@onXxx` 只认控件类型上声明的事件。`Border` 没有 `Click` 事件，所以不能写 `@onClick`；需要点击遮罩之类的交互时，用 `@onPointerPressed`、`@onPointerReleased`。

### 5.2 双向绑定

把输入控件的值写回状态，用 `@bind-属性名`：

```razor
<TextBox @bind-Text="_draft" PlaceholderText="输入待办事项" />
<CheckBox @bind-IsChecked="item.Done" Content="@item.Title" />
```

| 写法 | 绑定的属性 |
|---|---|
| `@bind-Text="_draft"` | `TextBox.Text` |
| `@bind-IsChecked="item.Done"` | `CheckBox.IsChecked` |
| `@bind="ThemeIndex"` | 控件类型的默认属性，例如 `ListBox`、`TabControl` 的 `SelectedIndex` |

绑定目标必须是一个可读写的成员，例如 `[State]` 或模型对象的属性。文本和数字、日期之间可以直接绑；`@bind:format` 写文本的格式（例如 `@bind:format="N0"`），`@bind:converter` 写自己的转换器类型（见 文档站的[绑定的格式与转换](https://lesliebeijing.github.io/Arazor/reference/components#绑定的格式与转换)）。`@bind-...` 也能写在自定义组件上，条件是组件有 `Xxx` 参数和 `XxxChanged` 回调（见第 9.2 节）。组件之间的传值请用下一节的 `[Param]` 和后面的回调。

`@bind` 和 `@onXxx` 的区别是：`@bind` 同时处理「控件 → 状态」和「状态 → 控件」两个方向；`@onXxx` 只处理控件事件发生时的调用。

### 5.3 字面量还是表达式

| 写法 | 含义 |
|---|---|
| `Text="你好"` | 静态字符串 |
| `Text="@_name"` | 表达式绑定 |
| `Text="@($"共 {Items.Count} 项")"` | 用 C# 字符串插值生成文本 |
| `IsEnabled="@(Items.Count > 0)"` | 复杂表达式，用 `@(...)` 包起来 |

`Text="Count"` 显示的是单词 `Count`，不是状态值；要显示状态值，必须写成 `Text="@Count"`。

### 5.4 快捷键

窗口级快捷键写在组件的 `@code` 里，不用动窗口类：

```razor
@code {
    [State] public string Draft { get; set; } = "";
    [Shortcut("Ctrl+S")] void Save() => File.WriteAllText("note.txt", Draft);
    [Shortcut("Delete")] void Clear() => Draft = "";
}
```

组件显示在窗口里时，按下这个键就运行这个方法；两个组件要同一个手势时，焦点所在的那个先。不带修饰键的键（`Delete`）在焦点位于输入框里时不触发。手势在编译期校验，写错报 `ARZ0007`。弹窗开着时（第 9.1 节）按键是弹窗的，快捷键等它关掉。

## 6. 条件渲染与列表

### 6.1 条件渲染

```razor
@if (Count < 0) {
    <TextBlock Text="负数" />
} else if (Count == 0) {
    <TextBlock Text="零" />
} else {
    <TextBlock Text="正数" />
}

@switch (Count) {
    case 0:
        <TextBlock Text="还没有点击" />
        break;
    default:
        <TextBlock Text="至少点过一次" />
        break;
}
```

`@if` 只会创建当前选中的那个分支。分支切换时，旧分支里的控件和组件会被释放；如果组件自己保存了 `[State]`，切走再切回来时状态不会保留。需要跨分支保留的数据，放在父组件的状态或数据模型里。

### 6.2 列表

```razor
@foreach (var item in Items) {
    <CheckBox @key="item.Id" Content="@item.Title" @bind-IsChecked="item.Done" />
}
```

- 数据源用 `ReactiveList<T>`，这样增删条目时界面会更新。
- `@key` 写在循环体的根元素上（行模板的根元素上也行，见 [文档站的「虚拟列表」](https://lesliebeijing.github.io/Arazor/reference/lists#虚拟列表)）。它让集合变化时按数据复用已有的行，而不是重建所有控件。通常用稳定的业务 ID。
- 行内的绑定跟随这一行的数据对象。对象属性变化后要通知界面，所以对象需要实现 `INotifyPropertyChanged`，或者继承 `ReactiveObject`（见第 4.3 节）。
- 需要用数字循环时，写 `@foreach (var i in Enumerable.Range(0, count))`；`@for (…)` 暂不支持。

`@foreach` 每一行都是真实的 Avalonia 控件，几十行没有问题，但行数到几百、几千时就要换成虚拟列表：

```razor
<ListBox ItemsSource="@Items" @template="item" Height="320">
    <CheckBox Content="@item.Title" @bind-IsChecked="item.Done" />
</ListBox>
```

`@template="item"` 表示只为可视区里的行创建控件，`item` 是行数据的变量名。它要求元素上有 `ItemsSource="@表达式"`，模板只有一个根元素，并且列表要有确定的高度。入门阶段用 `@foreach` 就够了；数据量大了再回来使用这个写法。完整约束见 [文档站的「虚拟列表」](https://lesliebeijing.github.io/Arazor/reference/lists#虚拟列表)。

如果列表里的行是“点了就打开、右键重命名或删除”的东西，用 `RowList`：点一行抛出 `RowSelected`，不留选中；`<ContextMenu>` 写成子元素，就是这一行的右键菜单：

```razor
@using Arazor.Controls

<RowList ItemsSource="@Files" @template="file" Height="160" @onRowSelected="Opened">
    <TextBlock Text="@file" Padding="8,4">
        <ContextMenu>
            <MenuItem Header="重命名…" @onClick="@(() => Rename(file))" />
            <Separator />
            <MenuItem Header="删除" @onClick="@(() => Remove(file))" />
        </ContextMenu>
    </TextBlock>
</RowList>

@code {
    public ReactiveList<string> Files { get; } = new() { "笔记.txt", "清单.md" };
    [State] public string Status { get; set; } = "";

    private void Opened(object? sender, RowSelectedEventArgs e) => Status = $"打开了 {e.Item}";
    private void Remove(string file) => Files.Remove(file);
}
```

`RowList` 是一个 `ListBox`，`@template` 照常用；鼠标左键点一行、或焦点在列表里（点过一行就在）按 `↑` `↓` `Home` `End`，才抛事件，右键不抛。右键菜单的规则只有一条：`<ContextMenu>` 是它所在元素的菜单，不是内容；写在 `@template` 里，每一行各有一份，`@onClick` 里的 `file` 就是当行的条目。`Rename` 可以是下一节的弹窗。

## 7. 组件传值

界面变大后，把一块内容拆成组件。新建 `Components/GreetingCard.arazor`：

```razor
<Border Background="#1E293B" CornerRadius="10" Padding="16">
    <StackPanel Spacing="6">
        <TextBlock Text="@Title" FontSize="18" FontWeight="Bold" Foreground="#F8FAFC" />
        <TextBlock Text="@($"被点击了 {Count} 次")" Foreground="#CBD5E1" />
    </StackPanel>
</Border>

@code {
    [Param] public string Title { get; set; } = "问候卡片";
    [Param] public int Count { get; set; }
}
```

文件放在 `Components` 文件夹下，生成的类命名空间就是 `Hello.Components`。命名规则是 `RootNamespace` 加上文件所在文件夹；用 `@namespace` 可以自己指定。因为父组件在根命名空间 `Hello` 里，使用这个组件前要导入它的命名空间。把 `MainView.arazor` 换成：

```razor
@using Hello.Components

<StackPanel Margin="24" Spacing="12">
    <GreetingCard Title="今日点击" Count="@_clicks" />
    <Button Content="+1" @onClick="_clicks++" HorizontalAlignment="Left" />
</StackPanel>

@code {
    [State] private int _clicks;
}
```

这里能看到组件传值的几个要点：

- `[Param]` 标在**可读写的自动属性**上。父组件在标记里用同名属性传值：子组件有 `Title`，父组件就写 `Title="..."`；有 `Count`，就写 `Count="@_clicks"`。
- 参数可以传字面量，也可以传表达式。整数、布尔、枚举等类型会按属性的真实类型转换；`Count="3"` 和 `Count="@_clicks"` 都可以。
- 父组件的 `_clicks` 变化时，子组件的 `Count` 会自动更新，不需要刷新整个子组件。
- 建议把 `[Param]` 当作父组件传给子组件的输入：子组件只读它，需要把结果告诉父组件时使用第 9 节的回调。
- 组件不需要注册。文件名是 `GreetingCard.arazor`，标签就是 `<GreetingCard />`；使用 PascalCase 命名文件。
- 如果组件和父组件在同一个命名空间里（例如都在根目录），就不需要那一行 `@using`。忘记导入子组件所在命名空间时，常见表现是找不到标签。

组件本身就继承自 Avalonia 控件，所以也可以在 C# 里直接使用（记得在 `.cs` 文件顶部写 `using Hello.Components;`）：

```csharp
Content = new GreetingCard { Title = "今日点击", Count = 3 };
```

要让组件有自己的基类和接口，在文件顶上写 `@inherits PageBase`（一个手写的、继承 `ArazorComponent` 的 C# 类）和 `@implements ILabeled`；基类的成员在标记和 `@code` 里直接用。详见 文档站的「基类和接口」。

组件可以有类型参数：文件顶上写 `@typeparam T`，`@code` 里就能写 `[Param] public T? Value`；用的地方写 `<Cell T="int" Value="@Count" />`，或者只给 `Value`、让生成器推出 `T`。详见 文档站的「泛型组件」。

### 7.1 不用逐层传：`[Provide]` 与 `[Context]`

一个值要传到很深的子组件时，不必每一层都写一个 `[Param]`。祖先交出来，后代取走，中间的组件不用知道：

```razor
@* 页面 *@
@code {
    [Provide] public Session Session { get; } = new();     // 交给里面的一切
}

@* 任意深处的子组件 *@
@code {
    [Context] public Session Session { get; set; } = null!;  // 取最近一个提供者的
}
```

按类型交、按类型取。`[Context]` 的类型写成可空（`Session?`）就是可选的，没人交时保持 `null`；不可空时必须有祖先提供，否则这个组件建不出视图（`[Arazor] … could not be built`）。提供者那一项和 `[State]` 同写、后来换成别的实例时，取的一方跟着换。它不是依赖注入容器：要显式传参、每个实例不同的场合仍然用 `[Param]`。

## 8. 默认插槽与具名插槽

有些组件不仅要接收数据，还要接收一段界面。比如一个卡片组件负责边框和内边距，具体内容由父组件决定。插槽（slot）就是干这个的。

先新建 `Components/Card.arazor`：

```razor
<Border Background="#1E293B" CornerRadius="10" BorderBrush="#334155" BorderThickness="1">
    <StackPanel>
        @if (Header != null) {
            <Border Padding="12,10" BorderBrush="#334155" BorderThickness="0,0,0,1"
                    Child="@Header()" />
        }
        <Border Padding="16" Child="@ChildContent()" />
    </StackPanel>
</Border>

@code {
    // 可选插槽：父组件没有提供内容时为 null
    [Param] public Func<Control>? Header { get; set; }

    // 默认插槽：<Card> 和 </Card> 之间没有 @slot 的内容
    public Func<Control>? ChildContent { get; set; }
}
```

在父组件里使用：

```razor
@using Hello.Components

<Card>
    <TextBlock Text="待办清单" @slot="Header" FontWeight="Bold" Foreground="#F8FAFC" />
    <TextBlock Text="这一段会进入默认插槽。" TextWrapping="Wrap" />
</Card>
```

说明：

- 插槽属性是 `Func<Control>?`，不是 Blazor 的 `RenderFragment`。子组件在需要的位置调用 `Header()` 或 `ChildContent()`，返回的控件就被放进界面。
- 写在子组件直接子元素上的 `@slot="Header"`，把这段内容传给名为 `Header` 的属性；没有 `@slot` 的直接子内容进入默认插槽 `ChildContent`。
- 如果要把多个元素放进同一个具名插槽，用 `StackPanel` 把它们包起来，并把 `@slot` 写在 `StackPanel` 上。
- `@slot` 只对子组件的直接子元素生效；写在更深一层的元素上，不会成为该组件的具名插槽。需要给插槽放多个元素时，把 `@slot` 写在包住它们的 `StackPanel` 上。
- 插槽里的绑定仍然属于父组件的状态作用域。父组件的状态变化时，插槽内的文本等绑定会继续更新。
- 上例的 `Header` 标了 `[Param]`，这样它作为一个可选插槽既可以被赋值，也可以在父组件里被设为 `null` 来隐藏；`ChildContent` 则沿用默认插槽的约定名。

### 8.1 模板参数：把一行的样子交给组件

插槽拿不到「这一行是谁」。自己不决定行长什么样、只负责列出的组件（选择器、表格、树），把参数声明成 `Template<T>`，由父组件写一行的样子。新建 `Components/TemplateList.arazor`：

```razor
<StackPanel Spacing="2">
    @foreach (var item in Items)
    {
        @Row(item)
    }
</StackPanel>

@code {
    [Param] public ReactiveList<TodoItem> Items { get; set; } = new();

    // 一行的样子：对每个条目调用一次，item 是这一行
    [Param] public Template<TodoItem>? Row { get; set; }
}
```

父组件把模板写在子元素上，`@slot` 指明参数，`@template` 给行数据起名：

```razor
@using Hello.Components

<StackPanel>
    <TemplateList Items="@Items">
        <Border @slot="Row" @template="item" Padding="8,2">
            <TextBlock Text="@item.Title" />
        </Border>
    </TemplateList>
</StackPanel>

@code {
    public ReactiveList<TodoItem> Items { get; } = new();
}
```

- `@Row(item)` 单独写：作为子内容，或者作为要一个控件的属性的值。它给这一行建控件，不能再用在表达式里。
- 条目报告变化时，这一行里的绑定原地更新，控件还是那些，行里的焦点和展开状态都留着。
- `Row` 是 `null`（父组件没给）时什么都不显示；模板换了，显示跟着换。
- 和插槽一样，`@slot` 只写在子组件的直接子元素上；不带 `@slot` 的内容交给叫 `ChildContent` 的那个参数。

## 9. 组件回调

子组件需要把消息、输入或操作结果交给父组件时，用回调。子组件声明一个委托类型的 `[Param]` 属性，父组件用 `@on属性名` 订阅它。

新建 `Components/Echo.arazor`：

```razor
<StackPanel Orientation="Horizontal" Spacing="8">
    <TextBox Width="220" PlaceholderText="输入后发送" @bind-Text="_text" />
    <Button Content="发送" @onClick="Send" />
</StackPanel>

@code {
    [State] private string _text = "";

    [Param] public Action<string>? OnSend { get; set; }

    private void Send()
    {
        var text = _text.Trim();
        if (text.Length == 0) return;

        OnSend?.Invoke(text);
        _text = "";
    }
}
```

父组件这样接：

```razor
@using Hello.Components

<StackPanel Margin="24" Spacing="8">
    <Echo @onSend="Receive" />

    @foreach (var message in Messages) {
        <TextBlock Text="@($"• {message}")" />
    }
</StackPanel>

@code {
    public ReactiveList<string> Messages { get; } = new();

    private void Receive(string text) => Messages.Add(text);
}
```

要点：

- `@onSend` 对应子组件上的 `OnSend` 属性。这个属性是 `Action<string>?`，不是 CLR 事件，也不需要写成 `EventCallback<T>`。
- 父组件可以把处理器写成方法组（`Receive`），也可以写 Lambda（`text => Messages.Add(text)`）。只有委托没有参数时，才可以只写一条语句。
- 子组件调用前要检查回调是否为 `null`，示例里用的是 `OnSend?.Invoke(text)`。
- 示例中的 `Messages` 是 `ReactiveList<string>`，所以添加消息后，父组件的 `@foreach` 会自动出现新行。

到这里，组件之间的三种通信方式可以简单归纳为：

| 需求 | 方式 |
|---|---|
| 父组件把数据传给子组件 | `[Param]` 属性 |
| 父组件把界面内容交给子组件摆放 | 默认插槽或具名插槽 |
| 子组件把消息或结果通知父组件 | 委托类型的 `[Param]` + `@onXxx` |
| 父组件把一行的样子交给子组件，行里要用到条目 | `Template<T>` 参数 + `@slot` / `@template`（第 8.1 节） |
| 父组件和子组件之间双向同步一个值 | `Xxx` 参数 + `XxxChanged` 回调，父组件写 `@bind-Xxx`（第 9.2 节） |

### 9.1 弹窗：确认、输入、提示

确认、输入一行字、给一条提示，各是一次调用，`await` 它的答案（`@using Arazor.Controls`）：

```razor
@using Arazor.Controls

<StackPanel Spacing="8">
    <TextBlock Text="@Current" />
    <StackPanel Orientation="Horizontal" Spacing="8">
        <Button Content="重命名…" @onClick="@(() => Rename())" />
        <Button Content="删除…" @onClick="@(() => Delete())" />
    </StackPanel>
    <TextBlock Text="@Status" />
</StackPanel>

@code {
    [State] public string Current { get; set; } = "笔记.txt";
    [State] public string Status { get; set; } = "";

    private async Task Rename()
    {
        var name = await Dialog.Prompt(this, "重命名", initialText: Current,
            validate: text => text.Trim().Length == 0 ? "名字不能为空" : null);
        if (name == null) return;               // 取消：取消按钮、Escape，或点了弹窗外面
        Current = name.Trim();                  // 返回的是输入框里的文字，原样，不 trim
        Status = $"改名为 {Current}";
    }

    private async Task Delete()
    {
        if (await Dialog.Confirm(this, "删除这项？", "删除后无法恢复。", confirmText: "删除", danger: true))
            Status = $"删除了 {Current}";
    }
}
```

要点：

- 第一个参数是弹窗所属的控件，在组件里写 `this`。弹窗盖住它所在的整个窗口，鼠标和键盘只到弹窗，页面的快捷键也等着；关掉后焦点回到原来的位置。
- `Dialog.Confirm` 返回 `bool`：确定是 `true`，取消按钮、`Escape`、点遮罩都是 `false`。`Dialog.Prompt` 返回输入的文字，取消是 `null`。`Dialog.Message(this, "标题", "内容")` 只有一个按钮。
- `validate` 收到输入的文字：返回一句错误，弹窗就带着这句错误留着；返回 `null` 才关。回车等于点确定。
- `Dialog.Show(this, new MyDialog())` 放的是自己的组件；组件里用 `CloseDialog(result)` 关掉自己，结果从 `Result` 拿。叠放、换肤和自己写的弹窗见 [文档站的「弹窗（Dialog）」](https://lesliebeijing.github.io/Arazor/reference/builtin#弹窗-dialog)。

### 9.2 输入类的组件：`@bind-Xxx`

回调叫 `XxxChanged`（或 `OnXxxChanged`）、最后一个参数是新值时，父组件可以直接对组件 `@bind`，和对控件一样。把第 5.2 节的文本框包成一个组件，新建 `Components/NameBox.arazor`：

```razor
<Border BorderBrush="Gray" BorderThickness="1" Padding="6,2">
    <TextBox Text="@Value" @onTextChanged="Changed" />
</Border>

@code {
    [Param] public string? Value { get; set; }

    // 最后一个参数是新值
    [Param] public Action<string?>? ValueChanged { get; set; }

    private void Changed(object? sender, RoutedEventArgs args)
    {
        var text = ((TextBox)sender!).Text;
        if (text != Value) ValueChanged?.Invoke(text);    // 外面给的值不再交回去
    }
}
```

父组件写 `@bind-Value`；`@bind:after` 说值写回之后运行什么（方法名，或几条语句）：

```razor
@using Hello.Components

<StackPanel>
    <NameBox @bind-Value="_name" @bind:after="Recount()" />
    <TextBlock Text="@_count" />
</StackPanel>

@code {
    [State] private string _name = "";
    [State] private int _count;

    private void Recount() { _count++; }
}
```

- `@bind` 不写参数名时，绑组件里唯一带这种回调的参数。
- 回调返回 `Task` / `ValueTask` 也可以，生成的处理器是 `async` 的。
- 文本和别的类型（数字、日期…）之间生成器自己转换；`@bind:format` 和 `@bind:converter` 在控件和组件上都能写，规则见 文档站的[绑定的格式与转换](https://lesliebeijing.github.io/Arazor/reference/components#绑定的格式与转换)。

## 10. 布局与样式

布局和普通 Avalonia 一样：用 `Grid`、`StackPanel`、`Border` 等控件，用它们的属性控制位置和尺寸。示例：

```razor
<Grid ColumnDefinitions="*,Auto" RowDefinitions="Auto,*" Margin="16">
    <TextBlock Text="标题" VerticalAlignment="Center" />
    <Button Grid.Column="1" Content="保存" HorizontalAlignment="Right" />
    <TextBox Grid.Row="1" Grid.ColumnSpan="2" Margin="0,8,0,0" Text="内容" />
</Grid>
```

- `Grid.Row`、`Grid.Column`、`Grid.ColumnSpan` 这类附加属性也可以直接写在标签上。
- 属性值会按属性的真实类型在编译期转换。例如 `Margin="16,6"`、`Foreground="#94A3B8"`、`Width="Auto"`、`Grid.Row="1"`。
- Arazor 默认能用的命名空间包括 `Avalonia.Controls`、`Avalonia.Controls.Primitives`、`Avalonia.Layout`、`Avalonia.Media`、`Avalonia.Input`、`Avalonia.Interactivity`，以及 Arazor 自己的命名空间。用其它命名空间里的类型时，在文件顶部 `@using`，例如 `@using Avalonia.Controls.Shapes`。

简单的外观可以直接写属性：

```razor
<Border Background="#1E293B" CornerRadius="10" Padding="16">
    <TextBlock Text="内容" Foreground="#F8FAFC" />
</Border>
```

需要复用时，把样式规则写在 `@style` 块里。一条规则就是一个带类名的标签，加上它要设置的属性；属性名和属性值与控件属性一样，在编译期检查：

```razor
<Button Classes="primary" Content="保存" />

@style {
    <Button Classes="primary" Background="#2563EB" Foreground="White" CornerRadius="6" />
    <Border Classes="card" Background="#1E293B">
        <TextBlock Classes="title" FontWeight="Bold" />      @* 嵌套的规则选的是 card 里面的控件 *@
    </Border>
}
```

写在组件文件里的 `@style` 只作用于这个组件的视图。整个应用共用的样式放进一个**样式表文件**：没有根元素、只有 `@style` 的 `.arazor`（模板工程里的 `AppStyles.arazor` 就是），在 `App.cs` 里加一次，加在哪里就作用于哪里：

```csharp
Styles.Add(new FluentTheme());
Styles.Add(new AppStyles());          // AppStyles.arazor
```

控件用 `Classes` 加入规则：

```razor
<Button Classes="primary" Content="保存" />
```

颜色要跟着亮 / 暗主题变时，用设计变量：样式表里 `@theme { … }` 写下每个变量在亮色主题下的值，`@dark { … }` 里写下暗色主题下的，属性里写
`Background="var(Surface)"`。模板工程的 `AppStyles.arazor` 已经这样写了（`Accent`、`Face`、`Ink`、`Muted`、`Line`）。写法、能用在哪些属性上、
换主题时发生什么，见 [文档站](https://lesliebeijing.github.io/Arazor/reference/styles#设计变量与亮-暗主题-theme)。

样式也照旧可以用 C# 写（`Styles.Add(new Style(...))`）。Arazor 没有 XAML 里的 `{StaticResource}`、`{Binding}` 这类标记扩展：资源、转换器、弹出层等用 C# 构造后传入。规则里还能写什么（伪类、`@child` / `@template`、带表达式的值）、热重载，见 [文档站](https://lesliebeijing.github.io/Arazor/reference/styles#样式)；动态 `Classes` 的写法（如 `Classes="tab @(...)"`）在 [文档站](https://lesliebeijing.github.io/Arazor/reference/syntax#属性) 里有说明。

## 11. 完整练习：待办清单

现在把前面的内容串起来，做一个能添加、勾选、自动统计剩余数量的小应用。

### 11.1 数据模型

新建 `Models/TodoItem.cs`：

```csharp
using Arazor.Runtime;

namespace Hello.Models;

public sealed class TodoItem : ReactiveObject
{
    private string _title;
    private bool _done;

    public TodoItem(int id, string title, bool done = false)
    {
        Id = id;
        _title = title;
        _done = done;
    }

    public int Id { get; }

    public string Title
    {
        get => _title;
        set => Set(ref _title, value);
    }

    public bool Done
    {
        get => _done;
        set => Set(ref _done, value);
    }
}
```

继承 `ReactiveObject` 是为了在 `Done` 或 `Title` 改变时发送属性变更通知。这样勾选复选框后，下面的「剩余数量」才能跟着改。

### 11.2 页面组件

把 `MainView.arazor` 的内容替换为：

```razor
@using Hello.Models

<StackPanel Margin="24" Spacing="12" MaxWidth="460">
    <TextBlock Text="待办清单" FontSize="24" FontWeight="Bold" />

    <StackPanel Orientation="Horizontal" Spacing="8">
        <TextBox Width="280"
                 PlaceholderText="输入待办事项，按回车添加"
                 @bind-Text="_draft"
                 @onKeyDown="(_, e) => { if (e.Key == Key.Return) Add(); }" />
        <Button Content="添加" @onClick="Add" IsEnabled="@(_draft.Trim().Length > 0)" />
    </StackPanel>

    <TextBlock Text="@($"剩余 {Remaining} 项 / 共 {Items.Count} 项")" />

    @if (Items.Count == 0) {
        <TextBlock Text="还没有待办事项" />
    } else {
        <StackPanel Spacing="6">
            @foreach (var item in Items) {
                <CheckBox @key="item.Id" Content="@item.Title" @bind-IsChecked="item.Done" />
            }
        </StackPanel>
    }
</StackPanel>

@code {
    [State] private string _draft = "";

    public ReactiveList<TodoItem> Items { get; } = new()
    {
        new(1, "读完 Arazor 快速入门", true),
        new(2, "亲手写一个组件", false),
    };

    [Derived] public int Remaining => Items.Count(item => !item.Done);

    private void Add()
    {
        var title = _draft.Trim();
        if (title.Length == 0) return;

        var nextId = Items.Count == 0 ? 1 : Items.Max(item => item.Id) + 1;
        Items.Add(new TodoItem(nextId, title));
        _draft = "";
    }
}
```

`MainWindow.cs` 不需要改，它已经把 `MainView` 放进了窗口。运行：

```bash
dotnet run
```

这个例子中：

- `TextBox` 的 `Text` 双向绑定到 `_draft`；输入内容后，「添加」按钮的可用状态也会更新。
- 按回车或点击「添加」会调用 `Add()`，把新条目加入 `ReactiveList`；列表、总数和剩余数量都会自动更新。
- 每个复选框通过 `@key="item.Id"` 对应一个稳定的条目，通过 `@bind-IsChecked="item.Done"` 修改模型；`Done` 的通知让 `Remaining` 重新计算。
- `@if` 控制空列表提示；`[Derived]` 让剩余数量只根据 `Items` 计算，不用再存一份状态。

可以继续尝试：给每条待办加一个删除按钮、做「全部 / 未完成」筛选，或把复选框那一行拆成带 `[Param]` 和回调的 `TodoItemRow` 组件。

## 12. 常见问题与限制

| 现象或问题 | 原因与处理 |
|---|---|
| `ARZ0003`，或提示根元素不对 | `.arazor` 文件和 `@template` 行模板必须有且只有一个根元素，用 `StackPanel` / `Grid` / `Border` 包起来 |
| `ARZ0005`，找不到标签 | 标签对应一个组件；检查组件文件名、所在文件夹的命名空间，以及父文件里是否写了 `@using Hello.Components` |
| `ARZ0013`，标签不是控件 | 那是一个 store 或普通类：store 在 `@code` 里 `new`，标记里读它的值（见第 4.4 节） |
| `ARZ0014`（警告）：注释显示成了文字 | 标记里不认 `//` 和 `/* */`，它们会原样显示出来。注释写 `@* … *@`；真要显示以 `//` 开头的文字，把斜杠写成 `&#47;` |
| `ARZ0015`，`@theme` 的问题 | `@theme` 只能写在样式表文件里（没有根元素的 `.arazor`），视图用 `var(名字)` 读；只在 `@dark` 里有值的变量，外面也要有亮色主题下的值 |
| `ARZ0016` / `ARZ0017`（警告）：类名没有规则选中它，或规则选的类名没有元素写 | 两边必有一边写错了，警告里带着相近的那个名字（`primry` → 是不是 `primary`），或者这个类名的规则选的都是别的类型。照着改类名或规则；只是给代码找控件用的标记类名不会报，不用管 |
| effect 跑得比想的多，想知道为什么 | 设 `Rx.EffectLog = Console.Out;`：每次运行写一行，因为哪个状态变了、从什么变成什么，或者哪个对象报告了变化。最常见的一种是列表换成了新的一个——条目都一样，但它是另一个对象（见 文档站的「响应式状态」） |
| `ARZ0001`，说 `@while` / `@try` / `@await` / `@{ … }` 不能写在标记里 | 标记里只有标记和表达式：语句写进 `@code` 的方法，循环用 `@foreach`，按条件显示用 `@if`，异步加载写成 `[Effect] async Task` 方法再把结果写进状态 |
| 想写右键菜单，或要一个确认框 | `<ContextMenu>` 写成元素的子元素就是它的右键菜单（见第 6.2 节）；确认、输入、提示用 `Dialog.Confirm` / `Prompt` / `Message`（见第 9.1 节） |
| 改了字段，界面没反应 | 字段/属性没有标 `[State]`，或者只是普通的 C# 成员；集合用了 `List<T>` 而不是 `ReactiveList<T>`；列表项没有发属性变更通知 |
| 点了按钮没有反应 | 事件漏写或写错了 `@onClick`；控件上不存在这个事件（例如 `Border` 没有 `Click`，要用指针事件） |
| `@bind` 不生效 | 绑定目标不是可读写的成员；或者两边的类型之间没有转换（报 `ARZ0007`：文本和数字、日期等可以，别的类型写 `@bind:converter`） |
| 想写 `@for (int i = 0; ...)` | 当前不支持经典 `@for`，改用 `@foreach (var i in Enumerable.Range(0, n))` |
| 写了 `@page`、`@inject`、`@layout` | 这些是 Blazor 专有指令，Arazor 没有 RenderTree、依赖注入容器和路由，会明确报错 |
| 想在标记里写 `{Binding}`、`{StaticResource}`、`{OnPlatform}` | 不支持。样式写在 `@style` 块里（见第 10 节），资源、转换器用 C# 构造后传入 |
| `.arazor` 里报 C# 错误 | 标记里的 C# 也由 C# 编译器检查，错误会指回 `.arazor` 的原始行列；先看第一个错误，后面的常是连带错误 |

查看构建错误时，优先找 `ARZ` 开头的诊断（它们来自 Arazor 自己的解析和绑定）以及 C# 编译器给出的行列信息。遇到标签或属性名错误时，先确认拼写、命名空间导入和对应控件是否真的声明了这个事件。

还有两个值得注意的边界：

- `@foreach` 不是虚拟化列表，数据到几千行时改用 `@template`（见第 6.2 节）。
- 组件从控件树上移除时会被释放，同一个组件实例不支持重新挂回控件树。需要保留的数据放在父组件或模型里。

更多当前版本的限制见 [文档站的「已知限制」](https://lesliebeijing.github.io/Arazor/reference/limitations#已知限制)。GitHub Actions 在 macOS、Windows、Linux 三个系统上各开一次真实窗口验证示例（`--check-window`，Linux 用虚拟显示器）；人工在真桌面上验证过的是 macOS arm64 和 Windows x64，Linux 的真实桌面还没有，如果要在 Linux 桌面使用，建议先在自己的环境里跑一遍示例。

## 13. 下一步

- 打开 [语法与标记](https://lesliebeijing.github.io/Arazor/reference/syntax) 的「语法」一节，系统了解属性转换、控件支持、控制流、虚拟列表、弹窗和诊断。右键菜单和弹窗服务在 [文档站的「语法」](https://lesliebeijing.github.io/Arazor/reference/syntax) 里也有完整说明。
- 运行仓库里的示例工程，看完整用法：

  ```bash
  dotnet run --project demo/Arazor.Demo
  ```

- 参考 [示例主界面](demo/Arazor.Demo/Components/MainView.arazor) 和 [示例组件](demo/Arazor.Demo/Components) 理解多个组件的组合方式。
- 用 `dotnet watch` 开热重载，改 `.arazor` 看效果。
- 安装 IDE 扩展：VS Code 扩展市场搜索 **Arazor**（[lesliebeijing.arazor](https://marketplace.visualstudio.com/items?itemName=lesliebeijing.arazor)）；Visual Studio 2026 的扩展说明在 [ide/vs/README.md](ide/vs/README.md)。
  边写边出诊断、补全、悬停（`@code` 里的名字也有）、签名帮助、大纲、跳转定义、查找引用、重命名；文件写到一半也能用。
- 修改第 11 节的待办应用：加删除、筛选、组件拆分，继续练习 `[State]`、`[Param]`、插槽和回调。
