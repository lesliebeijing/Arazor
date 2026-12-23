# Arazor 重大更新发布0.8.0版本

这是最近Arazor最大最重要的一次更新，从能用逐渐走向好用。

主题只有一句话：**把每个工程都在重复手写的东西收进框架，并且写进标记里。**

样式、状态、快捷键、右键菜单、弹窗、沿树传递的服务，以前都要在 C# 里拼，或者一个工程抄一遍。现在它们各有一种写在 `.arazor` 里的写法，和标记、`@code` 在同一个文件里，受同一套编译期检查，也都有 IDE 支持。

每一节按同一个顺序讲：**原来卡在哪** → **现在的写法** → **为什么这样设计**。老写法的代码都取自仓库的样例工程迁移之前的版本（FlowDeck、LogLens、SnippetVault 现在已经按这一版的写法重写，见第 8 节），它们至今仍然能用：样例工程的测试在新运行时上全部通过。

| 改进 | 以前 | 现在 |
|---|---|---|
| [样式](#1-样式写进标记style) | 在 `App.cs` 里用 C# 拼 `Style` 对象 | 组件里的 `@style` 块，应用的样式表文件 |
| [状态](#2-状态搬出视图只有-code-的-store) | 和视图挤在一个文件的 `@code` 里，或者在 `.cs` 里手写 `Signal<T>` | 只有 `@code` 的 `.arazor` 文件：store |
| [快捷键](#3-快捷键shortcutctrls) | 窗口类接 `KeyDown`，再转给页面 | `[Shortcut("Ctrl+S")]` 写在方法上 |
| [右键菜单](#4-右键菜单写进标记contextmenu-作为子元素) | 在 `@code` 里 `new MenuItem`，再用表达式挂上去 | `<ContextMenu>` 写成元素的子元素 |
| [传递](#5-不用逐层传provide-与-context) | `[Param]` 一层层往下传 | 祖先 `[Provide]`，后代 `[Context]` |
| [弹窗](#6-弹窗await-dialogconfirm) | 每个工程写一遍组件，页面里存一套状态 | `await Dialog.Confirm(...)` |
| [列表](#7-点了就报一行rowlist) | 40 多行配方，清掉 `ListBox` 的选中 | `RowList` |

## 1. 样式写进标记：`@style`

**原来卡在哪。** Arazor 里没有 XAML，样式只能用 C# 拼，通常拼在 `App.cs` 里。样例里 8 个应用的 `App.cs` 都是这样的（另外 4 个是单文件的小演示，没有样式）：

```csharp
// SnippetVault/App.cs（迁移前的摘录）
Styles.Add(new Style(selector => selector.OfType<Button>().Class("snippet"))
{
    Setters =
    {
        new Setter(Button.BackgroundProperty, Brushes.Transparent),
        new Setter(Button.BorderThicknessProperty, new Thickness(0)),
        new Setter(Button.PaddingProperty, new Thickness(12, 10)),
    },
});
Styles.Add(new Style(selector => selector.OfType<Button>().Class("snippet").Class("selected"))
{
    Setters =
    {
        new Setter(Button.BackgroundProperty,
                new SolidColorBrush(Color.Parse("#1E293B"))),
        new Setter(Button.BorderBrushProperty,
                new SolidColorBrush(Color.Parse("#334155"))),
        new Setter(Button.BorderThicknessProperty, new Thickness(1)),
    },
});
```

一行样式拆成好几行，选择器、属性、值各占一处。`Setter` 收的值是 `object`，类型对不上要到运行时才知道。而用了这些类名的标记在另一个文件里。

**现在。** 规则写在标记里，就是一个带类名的标签加上它要设的属性：

```razor
<Button Classes="snippet" Content="保存" />

@style {
    <Button Classes="snippet" Background="Transparent" BorderThickness="0"
            Padding="12,10" />
    <Button Classes="snippet selected" Background="#1E293B"
            BorderBrush="#334155" BorderThickness="1" />
}
```

整个应用共用的规则放进样式表文件，它是一个没有根元素、只有 `@style` 的 `.arazor`：

```razor
@* AppStyles.arazor *@
@style {
    <Border Classes="pill" CornerRadius="999" BorderThickness="1" />
    <Button Classes="tab" Background="Transparent" BorderThickness="0,0,0,2"
            Padding="12,6" />
    <Button Classes="tab active" Foreground="White" BorderBrush="#38BDF8" />
}
```

```csharp
// App.cs，和加任何 Styles 一样
Styles.Add(new FluentTheme());
Styles.Add(new AppStyles());
```

**为什么这样设计**

- 规则的形状就是“选择器长在标签上”：标签是类型，`Classes` 是类名，其余属性是要设的值。属性名和字面量转换与控件属性走同一套编译期检查，写错报 `ARZ0006` / `ARZ0007`。
- 能选的够用：嵌套的规则选它里面的控件，`@child` 只选直接子级，`@template` 选控件模板里的部件，伪类接在类名后面（`primary:pointerover`）。
- 规则里的 `@(...)` 是响应式的：它读到的状态变了，这条规则就重建。
- 两种作用范围：组件文件里的 `@style` 只作用于这个组件的视图；样式表文件加到应用或窗口上，处处生效。
- 生成的就是 Avalonia 的 `Style`。没有第二套语言，C# 里的 `Styles.Add(new Style(...))` 也照样能用。
- IDE 一视同仁：`@style` 块里有着色、补全、悬停、跳转定义、查找引用、重命名。`dotnet watch` 下改样式表，已经加在应用上的那个实例原地换成新规则。

**边界。** 规则按精确类型选，选不到子类，例如 `<Button … />` 选不到第三方的按钮子类。没有 `Or` / `Not` / 按属性值选择。设计变量与亮暗主题在下面第 8 节里。

## 2. 状态搬出视图：只有 `@code` 的 store

**原来卡在哪。** `[State]` / `[Derived]` / `[Effect]` 只对 `.arazor` 组件生效，所以状态和逻辑只能和视图住在同一个文件里。8 个样例应用的首页，`@code` 占了七到八成：Zipster 的 `MainView.arazor` 有 1235 行，其中 977 行是 `@code`；FlowDeck 是 1004 行里的 811 行。

想在 `.cs` 里写一个响应式的类也可以，但一切都是手写的：

```csharp
// Branch/Services/OutlineSession.cs（摘录）
public sealed class OutlineSession
{
    // 构造函数里：Roots = new ReactiveList<OutlineNode>();

    public ReactiveList<OutlineNode> Roots { get; }

    public Signal<OutlineNode?> Selected { get; } = new(null);

    public Signal<bool> Dirty { get; } = new(false);

    public Signal<int> Revision { get; } = new(0);

    // 派生值、副作用、什么时候停止订阅：都要自己接线
}
```

视图里读它的每一处都要经过 `.Value`，比如 Branch 首页里的 `if (_session.Dirty.Value) return "等待保存…";`。

**现在。** 一个只有 `@code`、没有标记的 `.arazor` 文件就是一个 store：

```razor
@* Stores/TodoStore.arazor *@
@code {
    [State] public string Draft = "";

    public ReactiveList<TodoItem> Items { get; } = new();

    [Derived] public int Remaining => Items.Count(x => !x.Done);

    public void Add()
    {
        var text = Draft.Trim();
        if (text.Length == 0) return;
        Items.Add(new TodoItem(Items.Max(x => x.Id) + 1, text, false));
        Draft = "";
    }
}
```

视图只剩标记，读它就像读普通属性：

```razor
@* Components/TodoApp.arazor（摘录） *@
@* TodoStore 是一个类型：像别的类型一样，先 @using 它所在的命名空间 *@
<StackPanel Spacing="12">
    <TextBox @bind-Text="Store.Draft"
             PlaceholderText="新增待办，按回车添加" />
    <TextBlock Text="@($"剩余 {Store.Remaining} 项 / 共 {Store.Items.Count} 项")" />
    <Button Content="添加" @onClick="@(() => Store.Add())" />
</StackPanel>

@code {
    // 见第 5 节：不用自己 new，也不用传进来
    [Context] public TodoStore Store { get; set; } = null!;
}
```

**为什么这样设计**

- store 就是一个类。生成的 `partial class TodoStore : ArazorStore` 里，`[State]`、`[Derived]`、`[Effect]` 的写法和含义与组件里完全相同，只是没有视图。
- 没有 `Control`，所以它的 effect 在写状态的那个线程上同步跑完，写入返回之前就结束。结果是**不起窗口就能单元测试**。
- 谁创建谁释放：组件里建的 store 交给组件的作用域（`Scope.Own(store)`），应用级的 store 不释放。
- `dotnet watch` 下 store 当普通类热重载：改方法体原地生效，状态不丢。
- IDE 把它的 `@code` 当普通代码：诊断、补全、跳转定义、查找引用、改名都有效。
- 手写的 `Signal<T>` 类没有作废。

**边界。** `[Param]`、`[Provide]`、`[Context]`、`[Shortcut]` 只属于组件，写进 store 报 `ARZ0004`；store 也不能当标签用（`ARZ0013`）。

## 3. 快捷键：`[Shortcut("Ctrl+S")]`

**原来卡在哪。** 窗口级快捷键要自己写一个窗口类接按键，再转给页面：

```csharp
// FlowDeck/MainWindow.cs（迁移前的摘录）
public sealed class MainWindow : Window
{
    public MainWindow()
    {
        …
        var view = new MainView();
        Content = view;
        …
        KeyDown += (_, e) => view.HandleWindowKey(e);
    }
}
```

页面里再用一个方法接住所有的键，并且自己处理那些每次都要重想的细节：

```csharp
// FlowDeck/MainView.arazor 的 @code（迁移前的摘录）
public void HandleWindowKey(KeyEventArgs e)
{
    if (e.Handled) return;
    …
    // 弹窗开着时不能触发
    if (_cardEditorOpen || _promptOpen || _confirmOpen) return;
    …
    // 焦点在不在输入框里
    var textFocused =
        TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement()
        is TextBox;
    if (e.Key == Key.Z)
    {
        // 输入框里的撤销要留给输入框
        if (textFocused) return;
        e.Handled = true;
        if (shift) Redo(); else Undo();
    }
    …
}
```

8 个样例应用里有 6 个的窗口类各写了一遍，一共 7 处。

**现在。** 快捷键写在它所做的事旁边：

```razor
@code {
    [Shortcut("Ctrl+Z")] void Undo() => History.Undo();
    [Shortcut("Ctrl+Shift+Z")] void Redo() => History.Redo();
    [Shortcut("Ctrl+F")] void Find() => SearchBox?.Focus();
    [Shortcut("Ctrl+S")] async Task Save() => await SaveAsync();
}
```

**为什么这样设计**

- 手势在**编译期**校验，并直接编译成 `KeyGesture`，写错报 `ARZ0007`。NativeAOT 下不解析字符串，也不靠反射。
- 组件显示在窗口里时生效，离开窗口自动撤销。窗口类不用知道页面有哪些快捷键。
- 焦点在哪个组件里，就先问哪个；两个组件要同一个手势时，焦点所在的最内层那个运行。
- 几个细节框架代劳：焦点在 `TextBox` 里时，不带修饰键的手势不触发，因为那是用户在打字；平台的文本编辑键（撤销、重做、剪切、复制、粘贴、全选，macOS 是 Cmd、别的系统是 Ctrl）也不触发，留给输入框自己——上面那段手写代码里“输入框里的撤销要留给输入框”就是这一条；弹窗开着时不触发；异步方法抛出的异常交给 `Rx.OnError`。

**边界。** 手势是“修饰键 + 按键名”，不是按键序列。`Ctrl` 和 `Meta` 各是各的，框架不按平台替换；两个平台都要的快捷键在一个方法上写两个手势：`[Shortcut("Ctrl+Z"), Shortcut("Meta+Z")]`。

## 4. 右键菜单写进标记：`<ContextMenu>` 作为子元素

**原来卡在哪。** 没有标记写法，只能在 `@code` 里拼，再用表达式挂上去。这是 12 个样例应用里唯一的一处右键菜单：

```csharp
// FlowDeck/MainView.arazor 的 @code（迁移前）
private ContextMenu CardMenu(Guid columnId, Guid cardId)
{
    var edit = new MenuItem { Header = "编辑" };
    edit.Click += (_, _) => BeginEditCard(columnId, cardId);
    var delete = new MenuItem { Header = "删除" };
    delete.Click += (_, _) => RequestDeleteCard(columnId, cardId);
    var menu = new ContextMenu();
    menu.Items.Add(edit);
    menu.Items.Add(delete);
    return menu;
}
```

```razor
@* 同一个文件，卡片上（迁移前，摘录，只留有关的属性） *@
<Border Classes="card" ContextMenu="@CardMenu(column.Id, card.Id)">
    …卡片内容…
</Border>
```

**现在。** 菜单写在它所属的元素里面：

```razor
@* 同一个位置：卡片上 *@
<Border Classes="card">
    …卡片内容…
    <ContextMenu>
        <MenuItem Header="编辑"
                  @onClick="@(() => BeginEditCard(column.Id, card.Id))" />
        <MenuItem Header="删除"
            @onClick="@(() => RequestDeleteCard(column.Id, card.Id))" />
    </ContextMenu>
</Border>
```

放进 `@foreach` / `@template` 的行里，每一行各有一份菜单，`@onClick` 里的闭包捕获的就是当行的数据。下面右键点到哪一行，`file` 就是哪一行：

```razor
@using Arazor.Controls

<ListBox ItemsSource="@Files" @template="file" Height="160">
    <TextBlock Text="@file" Padding="8,4">
        <ContextMenu>
            <MenuItem Header="重命名…" @onClick="@(() => Rename(file))" />
            <Separator />
            <MenuItem Header="删除" @onClick="@(() => Remove(file))" />
        </ContextMenu>
    </TextBlock>
</ListBox>

@code {
    public ReactiveList<string> Files { get; } =
        new() { "规范.md", "生成器.cs" };

    // 弹窗是一次 await，见第 6 节
    private async Task Rename(string file)
    {
        var name = await Dialog.Prompt(this, "重命名", initialText: file);
        if (string.IsNullOrWhiteSpace(name) || name == file) return;
        Files[Files.IndexOf(file)] = name;
    }

    private void Remove(string file) => Files.Remove(file);
}
```

**为什么这样设计**

- 规则只有一条：出现在子元素位置的 `<ContextMenu>` 不是内容，而是这个元素的右键菜单。生成器照常把它建出来，再赋给父元素的 `ContextMenu` 属性。没有新语法，也没有新指令。
- 它不占内容名额。`Button`、`Border` 这种只有一个 `Content` / `Child` 的元素照样放自己的内容；`Image` 这种不放内容的也能带菜单。
- `MenuItem` 里再放 `MenuItem` 就是子菜单；`Header`、`Icon`、`@onClick` 照常写，事件绑定和别处一样是编译期检查的。
- 一个元素里写两个报 `ARZ0002`。

**边界。** `Flyout` 仍然没有标记写法。

## 5. 不用逐层传：`[Provide]` 与 `[Context]`

**原来卡在哪。** 一个服务、一个 store，要从页面走到深处的一个组件，中间每一层都得声明一个 `[Param]` 再原样传下去。样例的 22 个组件文件里一共有 100 个 `[Param]`。递归的界面尤其明显：Branch 的大纲树里，每个节点视图都要带着会话往下传。

```razor
@* Branch/Components/OutlineNodeView.arazor（摘录） *@
@if (Node.Expanded && Node.Children.Count > 0) {
    <Border Classes="node-children">
        <StackPanel>
            @foreach (var child in Node.Children) {
                @* 再传给每个子节点 *@
                <OutlineNodeView @key="child.Id" Node="@child"
                                 Session="@Session" />
            }
        </StackPanel>
    </Border>
}

@code {
    [Param] public OutlineNode Node { get; set; } = null!;
    // 每个节点都要接一次
    [Param] public OutlineSession Session { get; set; } = null!;
    …
}
```

**现在。** 祖先交出来，后代取走，中间的层不用知道：

```razor
@* 页面 *@
<Panel>
    …页面内容…
</Panel>

@code {
    // 交给里面的一切
    [Provide] public OutlineSession Session { get; } = new();
    // 和 [State] 同写：交出去的是状态，变了跟着变
    [Provide] [State] public AppStore App { get; set; } = new();
}
```

```razor
@* 任意深处的节点视图 *@
@if (Node.Expanded && Node.Children.Count > 0) {
    <Border Classes="node-children">
        <StackPanel>
            @foreach (var child in Node.Children) {
                @* 不再传 Session *@
                <OutlineNodeView @key="child.Id" Node="@child" />
            }
        </StackPanel>
    </Border>
}

@code {
    // 每个节点自己的，仍然用 [Param]
    [Param] public OutlineNode Node { get; set; } = null!;
    // 必需：上面没有，视图就建不出来
    [Context] public OutlineSession Session { get; set; } = null!;
    // 类型可空 = 可选，没人交就保持 null
    [Context] private Theme? _theme;
    …
}
```

**为什么这样设计**

- 按**类型**匹配，取最近的提供者。中间隔多少层都一样；两个祖先提供同一种类型时，近的那个赢。
- `[Context]` 是状态成员，初值是视图构建时最近的提供者交出来的那一个；提供者后来把交出来的那一项换成别的实例（`[Provide]` 和 `[State]` 同写，再赋值），
  后代手里的跟着换。组件自己写了它的值，留着，直到提供者换了。
- 向上找的是逻辑树，没有逻辑父级时用视觉树；从弹出层（`Popup`）里出来，落到它挂靠的控件上；到窗口为止。
- 必需的找不到时不是静默的 `null`：组件显示 `[Arazor] … could not be built`，和其它构建异常一样交给 `Rx.OnError`。
- 它刻意**不是**依赖注入容器：没有注册表，没有构造函数注入，只有“谁在里面谁就能拿到”。要显式传参，或者每个实例的值不同，`[Param]` 仍然是对的。

**边界。** 两者都只属于组件，写在 store 里报 `ARZ0004`。

## 6. 弹窗：`await Dialog.Confirm(...)`

**原来卡在哪。** 确认一件事、输入一个名字、给一条提示，每个应用都自己写一遍弹窗组件。迁移之前，样例里有 13 个手写的弹窗组件：`ConfirmDialog` 5 个，每个 40 行上下；`TextPromptDialog` 4 个，每个 71 行。

组件只是一半，另一半在页面里：要为“哪个弹窗开着、里面写什么、确定之后做什么”各存一份状态，业务逻辑被拆成一串回调。FlowDeck 为了一个确认框是这样写的（迁移前）：

```razor
@* FlowDeck/MainView.arazor（迁移前的摘录） *@
<Panel>
    …页面内容…
    @* 根 Panel 的最后一个子元素，盖住整页 *@
    @if (_confirmOpen) {
        <ConfirmDialog Heading="@_confirmHeading"
                       Message="@_confirmMessage"
                       ConfirmText="@_confirmText"
                       @onConfirm="ConfirmDialogConfirmed"
                       @onCancel="ConfirmDialogCancelled" />
    }
</Panel>
```

```razor
@* 同一个文件的 @code（迁移前的摘录） *@
@code {
    [State] private bool _confirmOpen;
    [State] private string _confirmHeading = "";
    [State] private string _confirmMessage = "";
    [State] private string _confirmText = "删除";
    private Action? _confirmAction;

    private void RequestDeleteCard(Guid columnId, Guid cardId)
    {
        var card = BoardOps.FindCard(_workspace, cardId);
        if (card == null) return;
        RequestConfirm("删除卡片",
                $"确定删除卡片「{card.Title}」吗？删除后可以撤销。",
                "删除", () =>
        {
            // 删除这件事被放进了回调
            var next = BoardOps.DeleteCard(_workspace, ActiveBoard.Id,
                    columnId, cardId);
            …
        });
    }
}
```

它的输入框弹窗存了 7 个字段，确认框 5 个，另有 `OpenPrompt` / `SubmitPrompt` / `CancelPrompt` / `RequestConfirm` / `ConfirmDialogConfirmed` / `ConfirmDialogCancelled` 六个方法。

**现在。** 弹窗是一次调用，答案用 `await` 接：

```razor
@using Arazor.Controls

<StackPanel>
    <Button Content="删除卡片…"
        @onClick="@(() => DeleteCard(ActiveColumn.Id, ActiveCard.Id))" />
</StackPanel>

@code {
    private async Task DeleteCard(Guid columnId, Guid cardId)
    {
        var card = BoardOps.FindCard(_workspace, cardId);
        if (card == null) return;
        if (!await Dialog.Confirm(this, "删除卡片",
                $"确定删除卡片「{card.Title}」吗？删除后可以撤销。",
                confirmText: "删除"))
            return;
        // 一条线读完
        var next = BoardOps.DeleteCard(_workspace, ActiveBoard.Id, columnId,
                cardId);
        …
    }

    private async Task RenameBoard(Board board)
    {
        var name = await Dialog.Prompt(this, "重命名看板", "看板名称",
                initialText: board.Title, confirmText: "保存",
            validate: text =>
                text.Trim().Length == 0 ? "名字不能为空" : null);
        // 取消：取消按钮、Escape，或点了弹窗外面
        if (name == null) return;
        …
    }

    private async Task SayDone() => await Dialog.Message(this, "提示",
            "保存好了。");
}
```

自己设计的弹窗（表单、带插槽的正文）照旧是一个组件，交给服务去放，在组件里关掉自己：

```razor
@* NamePrompt.arazor *@
<StackPanel Spacing="8">
    <TextBox @bind-Text="_name" PlaceholderText="名字" />
    <Button Content="确定" @onClick="@(() => CloseDialog(_name))" />
    <Button Content="取消" @onClick="@(() => CloseDialog())" />
</StackPanel>

@code {
    [State] private string _name = "";
}
```

```csharp
// 取消是 null
string? name = await Dialog.Show(this, new NamePrompt()).Result as string;
```

**为什么这样设计**

- 弹窗盖住的是**整个窗口**，不是页面里的一块。它放在窗口的装饰层里，盖在一切之上：鼠标和键盘只到弹窗，后面的页面点不到，页面和组件的快捷键也等着它关掉。
- 键盘和焦点框架代劳：进去时焦点交给输入框，没有输入框就交给第一个按钮；Tab 只在弹窗里循环；关掉后焦点回到原处。回车是确定，`Escape` 是取消，点遮罩也是取消，这个行为可以关掉。几个弹窗可以叠放，最上面的先答。
- `validate` 返回一句错误，弹窗就带着这句话留着，校验逻辑不必变成状态。
- 外观可换。每个部分带一个类名（`dialog-box`、`dialog-title`、`dialog-input`……），运行时给的默认外观排在样式之下，样式表里一条规则就能改。新建工程的样式表里已经写着全部默认规则，按钮上的字在 `Dialog.Text` 里改。
- 不需要反射。NativeAOT 下一样。
- 用 `@if` 显示组件的写法没有作废，它是自定义弹窗的正路；示例窗口里两种都在。

**边界。** 默认外观是深色的，亮色主题的应用用样式规则换成自己的颜色。

## 7. 点了就报一行：`RowList`

**原来卡在哪。** `ListBox` 的选中会留在行上、跟着滚动、行重建后还在。如果列表只是“点一行打开，右键重命名或删除”，就得把原生选中清掉：README 里一段 40 多行的配方，`SelectionMode="Single"`，在 `SelectionChanged` 里带回入保护地清空 `SelectedItem`，再自己转发点击。

**现在。**

```razor
@using Arazor.Controls

<RowList ItemsSource="@Files" @template="file" Height="120"
         @onRowSelected="Opened">
    <TextBlock Text="@file" Padding="8,4">
        <ContextMenu>
            <MenuItem Header="重命名…" @onClick="@(() => Rename(file))" />
        </ContextMenu>
    </TextBlock>
</RowList>

@code {
    public ReactiveList<string> Files { get; } =
        new() { "规范.md", "生成器.cs", "样例.arazor" };

    [State] public string Status { get; set; } = "";

    private void Opened(object? sender, RowSelectedEventArgs e) => Status =
        $"打开了 {e.Item}（第 {e.Index} 行）";

    private async Task Rename(string file)
    {
        var name = await Dialog.Prompt(this, "重命名", initialText: file);
        if (string.IsNullOrWhiteSpace(name) || name == file) return;
        Files[Files.IndexOf(file)] = name;
    }
}
```

**为什么这样设计**

- 它就是 `ListBox`。`@template`、虚拟化、右键菜单都照常，行里的写法不用改。
- 点一行，抛一次 `RowSelected`，带着条目和它的序号，随即清掉原生选中。没有高亮留下，也不滚动。
- 焦点在列表里时（点过一行就在），`↑` `↓` `Home` `End` 也抛 `RowSelected`：从 `CursorIndex`（上一次点的那一行，没点过是 `-1`）出发，把那一行滚进可视区，到头就停。切换前的未保存确认也就有了着落：页面不认这一次，把 `CursorIndex` 改回还在显示的那一行，下一次按键还从它出发。
- 右键是在要这一行的菜单，不抛事件。行里有输入框时，焦点在输入框里，方向键是输入框自己的。
- 需要高亮的“当前选中项”这个状态的列表仍然用 `ListBox`，那段配方也仍然有效。

## 8. 这一版还有的

- **响应式更可预期。** 会报告变化的对象，读到它的地方就跟随它。一个 `[Derived]` 经由另一个 `[Derived]` 读对象的属性也是对的（`IsDirty => SelectedSnippet is { } selected && selected.Title != _savedTitle`），以前这里是个陷阱。`[Effect]` 方法可以是异步的，带一个在重跑和释放时会被取消的 `CancellationToken`；也可以返回要释放的东西。每一次 effect 的运行都能观测：`Effect.RunCount` 是运行次数，`Rx.OnEffectRun` 在每次运行之后被调用，并带上是哪些依赖变了。窗口关闭时，里面的组件被释放，它的样式表的 effect 也一起停掉。
  `Rx.Batch` 里的写入由这一批所在的线程在批次结束时运行一次：别的线程的 flush 不再在批次做到一半时把它排队的 effect 抢先运行（多线程并行写状态时偶现）。
- **架构上划了一条线。** 响应式核心和解析前端不依赖 Avalonia，一个架构测试把它们单独拿去只用 BCL 编译。哪些是语法、哪些是 Avalonia，一眼能看出来。
- **IDE 跟上了新写法。** `@style` 规则里的补全、悬停、跳转定义、查找引用、重命名；store 文件里的诊断和导航；`[Provide]` / `[Context]` / `[Shortcut]` 的补全和诊断；能读变量的属性值里补全 `var(名字)`。
- **代码操作和格式化。** 以前语言服务只有诊断，没有改法，`.arazor` 文件也没有格式化器。现在灯泡给出改法确定的那几种——标记里的 `//` 注释改成 `@* … *@`、几个根包进一个 `StackPanel`、闭合标签改成对应的、删掉写了两次的属性、拼错的属性名改成最接近的（最多三个），每条带着它消掉的诊断；格式化按嵌套深度缩进标记，`@code` 块交给 Roslyn 的 C# 格式化器，只动空白、不动一行字。
- **三个系统上各开一次真窗口。** `--check-window` 在 GitHub Actions 的 macOS、Windows、Linux runner 上各跑一遍：经过真实的平台后端、合成器和本机字体，操作一遍示例窗口再关掉。Linux 上的示例因此第一次在 Linux 上构建并开窗。
- **新样例。** GitClient（桌面 Git 客户端）、Zipster（压缩包管理器）、WebViewDemo（内嵌浏览器）、VideoDemo（视频播放器）。
- **字符串表达式按属性的类型读。** `Foreground="@(_saveFailed ? "#F87171" : "#94A3B8")"` 这样的写法以前报 `CS0029`：条件表达式是 `string`，属性要的是 `IBrush`，只能再写一个 `[Derived] IBrush`。现在表达式是 `string`、属性是有字面量形式的类型（画刷、`Thickness`、`GridLength`、`FontFamily`、`Parse` 类）时，运行时按字面量的写法读它；表达式里写死的颜色编译期就查；画刷按颜色缓存。绑定时能定型的表达式也多了：`"#@(Tone)"`、`Pad + ",0"` 这类带运算符的，以前在绑定器里定不了型（它把表达式放在类的成员之间读，隐式 `this` 在那里不成立），现在放在一个方法的代码里读。
- **设计变量与亮 / 暗主题：`@theme`。** 以前亮色、暗色两套颜色要么在每个工程里各写一份 `_dark` 字段和一堆 `[Derived]`，要么干脆只有深色。现在样式表里一个 `@theme` 块写下每个变量在两个主题下的值（`@dark { … }` 里是暗色的），标记和规则里写 `var(Surface)` 读它。
  变量是字符串，按属性类型的字面量形式读（和字符串表达式同一套），所以 `Radius: 8` 既能给 `CornerRadius` 也能给 `Padding`，值在编译期就按属性查过。
  换主题（`RequestedThemeVariant` 改了，或跟着系统变了）时读过变量的 effect 重跑，只重新赋那几个属性，控件实例不变；代码里读 `ThemeVariables.Current` 也是响应式的。
  模板工程的样式表已经用变量写了：弹窗的各部分跟着主题走。IDE 在能读变量的属性值里补全每个 `var(名字)`。
- **测试工程模板和共享的测试辅助。** 8 个样例的测试脚手架（无头入口、找控件、点击、输入、等待、临时目录）以前是同一份代码抄了 8 遍。现在它们在包 `Arazor.Testing` 里（`TestUi`、`TestApp`、`TestFiles`、`TempDirectory`），每个样例的测试工程里只剩下自己的那一部分（打开哪个窗口、找自己的卡片和标签）；`dotnet new arazor-tests -n Hello -o tests` 直接起一个带冒烟测试的测试工程，`pack/nuget.sh` 每次都从两个模板各起一个工程并跑一遍。
- **单元测试重新是发布的门槛。** 以前发布的 job 不等单元测试：它偶现失败，查出来是两个竞态——上面那个批次的，和测试里模拟编辑器的两个线程同时往服务端的管道里写（消息交错，服务端读不了）；都修了，各有测试守着。现在有一组按种子随机生成 `.arazor` 文件的测试：解析器对它无话可说、生成的代码编译器接受、格式化之后生成的一样；把文件随机弄坏，读取不抛异常，每条诊断和每个改法都落在文件里。
  一个列表页对着一份模型随机点 120 步（增、删、改、勾选），每一步界面都和模型一致；`@if` 去掉的一支和关掉的弹窗都被回收。
  CI 里三个发布 job 都等单元测试通过：版本 tag 推上去而测试失败时，什么都不发布。
- **三个样例按这一版的写法重写。** FlowDeck、LogLens、SnippetVault 不再有自己的确认框、输入框和窗口级按键转发：弹窗用服务，快捷键是 `[Shortcut]`，样式在样式表里，右键菜单写在标记里。LogLens 的状态和逻辑搬进了 store（不开窗口就能测）；SnippetVault 的列表换成了 `RowList`，工程也从发布版包改为引用仓库源码，和其它样例一样。上面各节“原来卡在哪”的代码，就是它们迁移之前的样子。

- **带上下文的模板参数。** `@template` 以前只有 `ItemsControl` 上的一种形式，自定义组件拿不到带行数据的行模板：`Picker<T>`、`DataGrid<T>`、树形容器写不出来，Forge 的主视图因此写到了三千多行。现在组件把参数声明成 `Template<TodoItem>`（`[Param] public Template<TodoItem>? Row { get; set; }`），用 `@Row(item)` 显示一行；父组件把一行的样子写在子元素上：`@slot="Row"` 指明参数，`@template="item"` 给行数据起名。循环里的那一行在条目变化时原地更新（控件还是那些，焦点和展开状态留着），一次显示一项的 `@Row(Selected)` 换了一项才重新显示，之前那份连同作用域一起释放；模板换了显示跟着换，列表也能用（`@template="Row"` 的值是视图的 `Template<T>` 参数）。IDE 里 `@template` 的悬停按写在哪里说它的意思，行数据的名字能跳转、查找引用、重命名。
- **组件上的双向绑定和 `@bind:after`。** 输入类的组件以前要同时写 `Value="@_name"` 和 `@onValueChanged`。现在组件有 `Value` 参数和 `ValueChanged` 回调（最后一个参数是新值）就能 `@bind-Value="_name"`，`@bind` 不写参数名时绑唯一带回调的那个；`@bind:after="Recount()"` 说值写回之后运行什么，控件上也能写。回调交回来的类型写不进目标、目标给不了参数，编译期报 `ARZ0007`。转换器和格式化字符串仍然没有：要转的值在组件里转好再交回去。
- **语言服务：`@code` 里的名字、签名帮助、大纲、跨工程，和写到一半的文件。** 以前悬停、跳转定义只管标记这一层，`@code` 和表达式里的名字点了没有反应，文件里一个调用没闭合就整份读不出来。现在 `@code` 和表达式里的名字能悬停（`[State]` `[Param]` `[Derived]` 说明是 Arazor 的哪一种）；光标在调用的括号里，每一种重载和现在所在的参数列出来，`new Foo(…)` 和索引器也有；编辑器的大纲和面包屑按视图的块、`@style` 的规则、`@theme` 的变量、`@code` 的成员列出来，只看文本，写到一半就有；调用、块、标签还没闭合时文件的其余部分照常分析。查找引用、跳转定义、重命名顺着 `ProjectReference` 走到引用的工程里去（声明在那个工程的源文件里，用到它的地方也在内）；`.cs` 文件里也答悬停、签名帮助、大纲、跳转定义和引用。
- **把语言服务嵌进自己的编辑器。** 不走 LSP 的用法是 `ArazorSession`：给它工程的快照和文件的内容，它直接答。要走 LSP、又不想把服务端编进自己程序的，用新加的 `Arazor.LanguageClient`（.NET 8 起，只靠 BCL）：把服务端当子进程起、经管道说 LSP，答的是普通的对象，服务端没了时等着的问题以一个异常结束。它是 NuGet 包 `Arazor.LanguageClient`，和 Arazor 同一次打包、同一个版本，不依赖任何包；
服务端不在包里，用 `dotnet publish src/Arazor.LanguageServer` 发布后把路径交给它。
- **类名写错了，编译期说出来。** `Classes="primry"` 以前什么都不报，界面上只是没有样式。现在它是警告 `ARZ0016`，带着规则里相近的那个名字（“是不是 'primary'？”）；规则那边写了错的，是 `ARZ0017`，报在规则上。只在规则自己说明有错时才说：只差一两个字母，或者这个类名的规则选的都是别的类型。给代码找控件用的标记类名、写在 XAML 或别的工程里的规则，不报。
- **`@inherits` / `@implements`：组件自己的基类和接口。** 以前这两个指令和 `@page`、`@inject` 一起被拒，理由是“这里没有 RenderTree”——和它们没有关系。现在写在文件顶上就是生成类的基类列表：`@inherits PageBase`（手写的、继承 `ArazorComponent` 的类；store 的文件里继承 `ArazorStore`），`@implements ILabeled, IReloadable`。基类的成员在标记和 `@code` 里直接用，接口的成员在 `@code` 里实现。名字找不到报 `ARZ0005`，不是能当基类的类、不是接口、写了两条报 `ARZ0002`。IDE 里这两个名字能悬停、跳转定义、查找引用、重命名，关键字后面补全能写的类和接口。热重载下改它们和改标记一样。泛型的基类和接口也能写（`@inherits PageBase<T>`：文件先写 `@typeparam T`）。
- **泛型组件：`@typeparam`。** 以前带模板参数的组件只能把行的类型写死成一种。现在文件顶上写 `@typeparam TItem`，生成的类就是 `class Picker<TItem>`，`@code` 里参数、状态、派生值都能用它；store 也可以带类型参数。用的地方写 `<Picker TItem="TodoItem" Value="@Selected" />`，或者什么都不写，由生成器推：看标签上别的参数给的值——参数的类型就是 `TItem`（`Value="@Selected"`），或者带着它（`IList<TItem>`、`Template<TItem>`、`@bind-Value` 也算）；推不出来、或者两处推出来的不一样报 `ARZ0018`。IDE 里标签悬停成泛型类，`TItem="int"` 能悬停、跳转定义、查找引用、重命名，标签名后面把类型参数和参数一起补全。热重载下它和别的组件不一样：改泛型组件自己的文件，`dotnet watch` 要重启应用（.NET 的热重载换不出带类型参数的新类型，原因写在 README「泛型组件」里），改用它的地方照旧。
- **这个 effect 为什么又跑了。** `Rx.EffectLog = Console.Out;` 设一次，每次运行写一行：哪个 effect、第几次运行、因为哪个状态变了（从什么变成什么）、或者哪个对象报告了变化、还是第一次运行或者被人手动 `Run()` 的，末尾是它这次读了什么。生成器给它做出来的状态、派生值、effect 都起了名，行里写的就是 `count`、`Selected`、`Text@17` 这样的名字。最常见的那种“明明没变却重跑了”——列表换成了新的一个，条目都一样——一眼能看出来：两边的号码不同。没设置时不写，也不为它多存什么。

- **`@bind` 的格式和转换：`@bind:format` 与 `@bind:converter`。** 以前两边的类型必须一样：`TextBox.Text` 是 string，数字得自己转成 string 再存。现在文本和数字、日期时间、`Guid`、`bool`、`char`、枚举直接绑：写出去是 `ToString()`，`@bind:format="N0"` / `yyyy-MM-dd` 交给 `ToString(格式)`，读回来按 `CultureInfo.CurrentCulture` 解析。没输完的 `12.`、写错的日期什么都不写（目标原样，`@bind:after` 也不跑）；可空目标被空文本清成 null；输入框有焦点时目标变了不往框里写（否则 `1` 被 `N0` 改成 `1.00`，光标跳走），失去焦点时再按格式显示。数字窄化（`Slider.Value` 的 double 到 int）用强制转换，`ListBox.SelectedItem` 这种 `object` 用类型判断（没有选中就清空）。自己的类型写 `@bind:converter="类型名"`：静态 `Convert` / `ConvertBack` 两个方法，读不了的文本抛 `FormatException`。组件上的 `@bind-Value` 也按这些规则转；两个类型怎么也对不上是编译期 `ARZ0007`。语言服务会补全 `@bind:format` / `@bind:converter`，悬停有说明。
- **`@template` 行的 `@key`。** 行模板的根元素可以写 `@key`：同一个 key（和 `Equals` 相等的条目）的行在滚出可视区之后再滚回来、或者列表插入 / 移动 / 换了一个装着同样条目的源之后，还是原来的控件和状态，不重建；key 不在列表里的行照常释放。不写 `@key` 的行和以前一样，滚走就释放、滚回来新建；带键的行在条目还在列表里时一直留着控件，滚过很多行内存会跟着长。语言服务在行模板的根元素上补全 `@key`。
这一版还没有的：选择器的 `Or` / `Not`；泛型组件的 `where` 约束的写法（现在写进手写的 partial 类）；真实输入法、多显示器切换这些只有真桌面能验证的部分，仍然是一份手工清单。

## 进一步阅读

每一项的完整约束都在 README 里：

## 设计从未停止

用AI做真实项目还是能够发现很多问题的，之后可能还要做更多的项目来进行迭代优化。
