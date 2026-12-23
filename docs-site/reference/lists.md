# 列表、虚拟列表与 RowList

## 虚拟列表

`@foreach` 给每一行都建控件，行数一多，内存和首帧都吃不消。行数上几百时改用 `@template`：写在 `ItemsControl` 类的控件上，
子元素是**一行**的样子，只为可视区里的行创建控件，滚出去就释放。示例窗口的第 10 块（`VirtualList.arazor`）是十万行的列表，
任何时候只有几行有控件：

```razor
<ListBox ItemsSource="@Rows" @template="row" Height="300" AutoScrollToSelectedItem="False">
    <CheckBox @key="row.Id" Content="@row.Title" IsChecked="@row.Done" />
</ListBox>

@code {
    public ReactiveList<TodoItem> Rows { get; } = new();
}
```

- **`@template="名字"`**：名字是行数据的变量，子元素里用它写绑定。同一个元素上要有 `ItemsSource="@表达式"`，
  条目从那里来，表达式的类型也就是行数据的类型。
- **模板有且只有一个根元素**，和组件一样。根元素里面照常写绑定、`@if`、嵌套的 `@foreach` 和组件；
  行内的绑定跟随这一行的数据对象（和 `@foreach` 一样，要求对象发通知）。
- **`@key`：行的键。** 写在行模板的根元素上（`<CheckBox @key="row.Id" … />`）：带键的行滚出可视区时留着——控件、effect、
  对数据对象的订阅都还在——同一个 key、`Equals` 相等的条目再进来时还是原来那一行，展开状态、控件里的东西都跟着在。
  条目从列表里删掉，它的行才释放；列表插入、移动或换了一个装着同样条目的 `ItemsSource`，带键的行也照这样复用。
  没有 `@key` 的行和以前一样，滚走连同 effect、订阅一起释放，滚回来按数据重建一行。key 要稳定、唯一；
  没有行号变量。选中项按序号记，滚走再滚回来还在。
- **留住多少由你定。** 带键的行默认留到它的条目离开列表为止，滚过很多行控件就一直攒着。给列表写
  `ArazorRuntime.MaxKeptRows="200"` 可以设上限：超过时最久没回到视图的那一行被释放，它的条目再回来时按数据重建一行
  （原来那份展开状态、控件里的内容就没了）。`0` 或不写是不设上限，负数同 `0`。
- **列表要有确定的高度**：`Height="300"`，或者放进 `Grid` 的星号行。被外层的 `ScrollViewer` / `StackPanel` 撑开的列表
  同样只建可视区里那几行的控件，只是它自己就不能滚了。
- **集合要在 UI 线程上改**。这是 Avalonia 对 `ItemsSource` 的要求；`@foreach` 没有这个限制，别的线程改了集合，UI 线程会跟上。
  `ReactiveList<T>` 实现了 `IList`，可以直接当 `ItemsSource`。
- **是否虚拟化由控件决定**：`ListBox` 默认虚拟化；`ComboBox` 只为打开的下拉列表建行；`ItemsControl` 要加上
  `ItemsPanel="@ArazorRuntime.VirtualizingPanel()"`；`TabControl` 不虚拟化，写了 `@template` 也是每一项一行。
  这些控件上行的创建和释放都有测试；滚动只在 `ListBox` 上验证过。
- **模板行的根可以是一个组件**：把 `<ThumbnailTile Entry="@entry" … />` 写成行根，组件会随可视行的创建/销毁拿到 `OnMount`/`OnUnmount`。
  `ListBox.SelectedItem` 是 `object`，`@bind-SelectedItem` 到 `ImageEntry?` 这样的类型直接就行：绑定按目标的类型看它是不是一个
  `ImageEntry`，没有选中（null）就清空。
- **行模板可以是外面给的**：`@template` 的值是本视图一个 `Template<T>` 参数的名字时（`<ListBox ItemsSource="@Rows" @template="Row" />`），
  行用那个模板建，模板是 `null` 时一行什么都不显示；参数换了，行跟着重建。参数声明成 `[Param] public Template<TodoItem>? Row { get; set; }`，
  写自己的那种组件（把行的样子交给外面）见[模板参数](/reference/components#模板参数-带上下文的插槽)。

同一个 CheckBox 行的两种写法，`Arazor.Demo --bench-lists` 在这台机器上量的（NativeAOT，每项 15 次取中位数；
数据对象在计时之前建好，不计入）：

| 写法 | 条目数 | 首帧 | 可视树里的控件数 | 常驻内存 | 有控件的行 |
|---|---|---|---|---|---|
| `@foreach` | 1,000 | 226 ms | 12,003 | 102 MB | 1,000 |
| `@template` | 1,000 | 1.3 ms | 107 | 0.9 MB | 5 |
| `@foreach` | 10,000 | 2.5 秒 | 120,003 | 1,024 MB | 10,000 |
| `@template` | 10,000 | 1.4 ms | 107 | 0.9 MB | 5 |
| `@template` | 100,000 | 1.5 ms | 107 | 0.9 MB | 5 |

一个 CheckBox 行展开后是 12 个控件，常驻约 100 KB：`@foreach` 一千行就是 100 MB，一万行是 1 GB。
同样的 CheckBox 不经 Arazor 直接放进 `StackPanel`，数字几乎一样，这是 Avalonia 控件本身的成本。
`@template` 的一行多一层 `ListBoxItem` 容器，约 150 KB，但只有可视区里那几行。

### RowList：点了就报一行，不留选中

`ListBox` 的选中会留在行上、跟着滚动，行重建后还在。如果列表里的行是“点了就打开、重命名、删除”的东西，用 `RowList`：
鼠标左键点一行抛一次 `RowSelected`，带着条目和它的序号，随即清掉原生选中——没有高亮留下，也不滚动。焦点在列表里时（点过一行就在），
`↑` `↓` `Home` `End` 同样抛 `RowSelected`，并把那一行滚进可视区。它是 `ListBox` 的子类，`@template`、虚拟化和[右键菜单](/reference/builtin#右键菜单)都照常。
示例窗口的第 11 块（`KitDemo.arazor`）：

```razor
@using Arazor.Controls

<RowList ItemsSource="@Files" @template="file" Height="120" @onRowSelected="Opened">
    <TextBlock Text="@file" Padding="8,4">
        <ContextMenu>
            <MenuItem Header="重命名…" @onClick="@(() => Rename(file))" />
            <Separator />
            <MenuItem Header="删除" @onClick="@(() => Remove(file))" />
        </ContextMenu>
    </TextBlock>
</RowList>

@code {
    private void Opened(object? sender, RowSelectedEventArgs e) => Status = $"打开了 {e.Item}（第 {e.Index} 行）";
}
```

- 只有**左键点**一行和 `↑` `↓` `Home` `End` 才算：右键是在要这一行的菜单，不抛事件；带着 `Ctrl` / `Alt` / `Meta` 的方向键也不是列表的（留给快捷键）。
  行里有 `TextBox` 时，焦点在输入框里，这四个键是输入框自己的。
- **方向键从 `CursorIndex` 出发**：上一次点的行（点过或按过方向键），没点过是 `-1`，这时 `↓` 去第一行、`↑` 去最后一行；到头了就停，不循环，
  也不为同一行再抛一次。页面不认这一次（比如当前文档没保存、用户选了不离开），把 `List.CursorIndex` 改回还在显示的那一行，下一次按键就从它出发，
  列表也滚回它。
- 要“高亮的当前选中项”这个状态的列表仍然用 `ListBox`，见下一节。

### 自定义行按钮

如果列表的每一行是带按钮的卡片，鼠标选择由行按钮负责，业务选中态和高亮由页面自己维护，可以把 `ListBox` 只当作虚拟化宿主
（没有要维护的选中态时，上面的 `RowList` 就够了）。Avalonia 12 的 `SelectionMode` 没有 `None`；下面用 `Single`，
但把 `ListBox` 的原生选中项清掉，不让它和业务状态冲突：

```razor
<ListBox @ref="List"
         ItemsSource="@Rows"
         @template="row"
         Height="300"
         SelectionMode="Single"
         AutoScrollToSelectedItem="False">
    <Button Classes="row @(ReferenceEquals(row, _selected) ? "selected" : "")"
            @onClick="() => Select(row)">
        <TextBlock Text="@row.Title" />
    </Button>
</ListBox>

@code {
    [State] private TodoItem? _selected;
    public ListBox? List { get; set; }
    private bool _syncing;

    protected override void OnMount()
    {
        base.OnMount();
        if (List != null) List.SelectionChanged += OnSelectionChanged;
    }

    protected override void OnUnmount()
    {
        if (List != null) List.SelectionChanged -= OnSelectionChanged;
        base.OnUnmount();
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncing || List == null || e.AddedItems.Count == 0 || e.AddedItems[0] is not TodoItem item) return;
        _syncing = true;
        List.SelectedItem = null;
        _syncing = false;
        if (!ReferenceEquals(_selected, item)) Select(item);
    }
}
```

上面的 `Rows` 沿用上一节的 `ReactiveList<TodoItem>` 声明。

`Select` 是页面自己的选择方法（忽略已经选中的项，切换前可以弹未保存确认），`row` / `selected` 是用 C# `Style` 定义的样式类（写进 `@style` 块也一样，见[样式](/reference/styles#样式)）。
`List` 的原生 `SelectedItem` 只负责接住键盘方向键产生的临时选中，随后立刻清空；行按钮产生的高亮始终由 `_selected` 决定。
这样既保留了 `ListBox` 的虚拟化和键盘导航，也不会出现原生选中框和自定义高亮同时对不上的问题。

完整应用见 [SnippetVault 的列表实现](https://github.com/lesliebeijing/Arazor/blob/main/samples/SnippetVault/MainView.arazor) 和它的 [测试](https://github.com/lesliebeijing/Arazor/tree/main/samples/SnippetVault/tests/SnippetVault.Tests)：
“正在编辑哪一个”就是这样的页面状态（行上的 `selected` 类），切换前走同一个未保存确认。它的列表用的是上面的 `RowList`——点一行或按方向键抛
`RowSelected`，被取消的那一次选择把 `CursorIndex` 改回当前片段。上面这段配方留给行里确实有按钮、要自己接住键盘的场合。
