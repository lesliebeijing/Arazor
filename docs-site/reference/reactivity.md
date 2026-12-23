# 响应式状态、store 与上下文

## 响应式状态（写在 `@code` 里）

| 写法 | 含义 |
|---|---|
| `[State] private int _count = 0;`<br>`[State] public string Title { get; set; } = "";` | 响应式状态。字段或自动属性都行，**名字和可访问性保持不变**，读写它就像普通成员；实现在幕后是一个隐藏的 `Signal<T>`。 |
| `[Param] public int Step { get; set; } = 1;` | 组件参数：由父组件的标记赋值，两端都是响应式的。 |
| `[Derived] public int Doubled => Count * 2;` | 派生值：惰性求值并缓存，只有它读过的信号真的变了才重算；归组件作用域所有，组件释放时停止订阅。 |
| `[Effect] void Log() { Console.WriteLine(Count); }` | 副作用：挂载时执行一次，之后每次它读过的信号变化就再执行。等价于 Jazor 的 `$effect()`。可以是 `async Task`（带 `CancellationToken`），也可以返回 `IDisposable`，见下文。 |
| `[Provide]` / `[Context]` | 祖先交出来、后代取走的值，不用逐层传：见[上下文](/reference/reactivity#上下文)。 |

在 effect / `[Derived]` / `[Effect]` 方法里**读**状态会登记依赖，**写**状态只会重跑真正受影响的那几个。

**会报告变化的对象，读到它的地方就跟随它。** 对象实现了 `INotifyPropertyChanged`（或继承 `ReactiveObject`）时，它被 `[State]` / `[Param]` 持有，
或者被一个 `[Derived]` 交出来，读它的 effect / `[Derived]` 就同时依赖于这个对象：它的属性变了，读它的就重跑，哪怕交出来的还是同一个实例。
所以一个 `[Derived]` 经由另一个 `[Derived]` 读对象的属性也是对的：

```csharp
[Derived] public Snippet? SelectedSnippet => _selectedId is Guid id ? Snippets.FirstOrDefault(item => item.Id == id) : null;
[Derived] public bool IsDirty => SelectedSnippet is { } selected && selected.Title != _savedTitle;
```

`selected.Title` 改了，`IsDirty` 跟着改。之前这里是个陷阱：要先绕开 `SelectedSnippet`，直接在 `ReactiveList<T>` 上读条目。

- **跟随到交出来的那个对象为止。** 经由它的属性再拿到的对象不跟随；要跟随，为那个对象写一个 `[Derived]`（`[Derived] public Customer? Buyer => Order.Customer;`），
  读 `Buyer` 的就跟着 `Buyer` 的属性走。
- **不报告变化的对象只能整体替换**：普通的类、record 没有属性变更通知，读 `Person.Name` 的绑定看不到 `Person.Name = …`。
- **不想要跟随时用 `Rx.Untracked` 读**（`var person = Rx.Untracked(() => Person);`）。
- **effect 在自己运行期间改了它读的对象，不会让自己再跑一遍**：自己的修改就是它要的结果，别人改的才是重跑的理由。
  信号不是这样：普通 effect 运行中被写入的信号仍会让它再跑（异步 effect 见下文，它写什么都不让自己重跑）。

`ReactiveList<T>` 的读取（`Count`、索引器、枚举）会被跟踪，集合变化和条目属性变化都会通知；`ReactiveObject` 提供
属性变更通知，由 `ReactiveList` 的条目和 `@foreach` / `@template` 的行监听。

**`[Effect]` 方法可以是异步的，也可以返回要释放的东西。**

| 写法 | 含义 |
|---|---|
| `[Effect] void Log() { … }` | 同步副作用。 |
| `[Effect] IDisposable Watch() { …; return subscription; }` | 返回的东西在下一次运行之前、组件释放时被释放：计时器、订阅、打开的文件。 |
| `[Effect] async Task Follow(CancellationToken token) { … }` | 异步副作用：第一个 `await` 之前读到的是它的依赖；`token` 在它要再运行时和组件释放时被取消。也可以不带参数（`async Task Follow()`），或返回 `ValueTask`。 |

- 依赖跟踪覆盖 effect 同步调用到的代码，到第一个 `await` 为止：之后读到的**不**算依赖。
- 异步 effect 自己写状态不会让自己重跑，第一个 `await` 之前和之后都一样；别人改了它读过的状态才是重跑的理由。重跑时上一次运行先停下
  （`token` 被取消），所以每个 `await` 之后都要能停下来：把 `token` 传给 `Task.Delay`、`await foreach` 这类调用。
- 第一个 `await` 之后抛出的异常交给 `Rx.OnError`（没设置就抛出）；`token` 取消不算错误。
- 在 `OnMount` 里启动、不属于某个 effect 的工作，用 `Scope.CancellationToken`：作用域释放时它被取消（组件被 `@if` / `@foreach` 移除、模板行滚出可视区、窗口关闭）。
- 在 `[Effect]` 里不 `await` 地调用一个 `async` 方法（`_ = LoadAsync();`）时，它在第一个 `await` 之前读的状态仍然算依赖，之后写的状态会让这个 effect 重跑。
  能写成 `async Task` 的 `[Effect]` 就直接写；要延后启动用 `Dispatcher.UIThread.Post`，不应登记依赖的读取用 `Rx.Untracked` 包住。

**这个 effect 为什么又跑了？** 把 `Rx.EffectLog` 设成一个 `TextWriter`，每次运行写一行：哪个 effect、第几次运行、因为什么——哪个状态变了、
从什么变成什么；哪个对象报告了变化；还是第一次运行，或者被人手动 `Run()` 的——末尾是它这次读了什么，新读的、不再读的各是哪个。
生成器给它做出来的东西都起了名：状态和派生值是 `类名.成员`，`[Effect]` 方法是 `类名.方法`，绑定的 effect 是 `类名.属性@行`。

```csharp
Rx.EffectLog = Console.Out;   // 设一次；要自己挑着看的，用 Rx.OnEffectRun 拿到 EffectRun，再用 Rx.Explain(run) 说成一行
```

要做一个诊断面板或让测试看最近的运行，用 `Arazor.Runtime.Diagnostics.EffectTrace`：`EffectTrace.Start(200)` 之后它接上
`Rx.OnEffectRun`，把最近 200 次运行（`EffectRun`、`Rx.Explain` 的一行、时间）留着；`Snapshot()` 拿一份副本，`Recorded`
每记下一次就回调，`Stop()` 把钩子还原，`Clear()` 清空。没有启动时它什么都不做、也不占开销。`DevTools.Show(window)` 打开一个
小诊断窗口：最近的运行新的在前，带每次运行的耗时（`EffectRun.ElapsedMilliseconds`）、按名字或原因的过滤、暂停列表、次数和“清空”；没启动时它自己启动，关窗时还原。

```
Counter.Watch#12 run 1: first run; reads count
Counter.Watch#12 run 2: because count 0 → 1; reads count, show (newly: show)
MainView.Text@17#13 run 2: because what Selected holds reported a change: Snippet#3f1a9c; reads Selected
MainView.Text@9#14 run 2: because Items List`1(3)#1a2b3c → List`1(3)#4d5e6f; reads Items (no longer: Query)
```

最后一行是最常见的那种“明明没变却重跑了”：条目都一样，但列表是新做的一个——末尾的号码不同。`#` 后面是 effect 自己的编号，同名的 effect
（比如每一行里同一个绑定）靠它区分；自己组件的状态只写成员名，别的对象的（store 的）带类名。值是这样说的：字符串带引号，数字、枚举照写，
别的对象写类型、数量和一个号码。一个批次里改了两次以上的状态只说“改了几次、现在是多少”。没设置时不写、也不为它多存什么；
`Rx.Describe(value)` 是说一个值的那条规则。

## store：没有视图的响应式类

状态和逻辑可以搬出视图。只有 `@code`、没有标记的 `.arazor` 不是组件，是 **store**：`[State]` / `[Derived]` / `[Effect]` 的写法和组件里完全一样，只是没有视图。
生成的是 `partial class TodoStore : ArazorStore`（一个 `IDisposable`，有自己的 `Scope`），所以不开窗口就能测。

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

```razor
@* 视图：每一行都在读 store，用户的操作写它 *@
<TextBlock Text="@($"剩余 {Store.Remaining} 项")" />
<Button Content="添加" @onClick="@(() => Store.Add())" />

@code {
    public TodoStore Store { get; } = new();            // 普通属性
    protected override void OnInit() => Scope.Own(Store);
}
```

- **读写照常被跟踪**：视图里读 `Store.Remaining` 的绑定和 effect，跟踪的是 store 里的信号，不需要任何接线；它们仍然属于视图自己的作用域，在 UI 线程上重跑。
- **store 的 effect 在写状态的那个线程上、写入返回之前跑完**（它的作用域不绑定 UI 线程）：测试里 `new TodoStore()`、调方法、断言，不用窗口。
  不要在 store 的 effect 里改控件。
- **谁创建谁释放**：`Dispose()` 之后它的 effect 和 `[Derived]` 停止订阅。组件建的 store 交给组件的作用域（`OnInit` 里 `Scope.Own(store)`），组件释放时一起释放；
  应用级的 store 不用释放；store 里套着别的 store，在 `OnDispose()` 里释放。两个钩子：`OnInit()`（构造末尾，effect 启动之前）和 `OnDispose()`。
- **热重载时它是普通类**：`dotnet watch` 下改它的方法体，原地更新，store 里的状态原样保留（组件是换成新类型、重建视图）。
- **不能当标签用**：`<TodoStore />` 报 ARZ0013。store 在 `@code` 里 `new`，标记里读它的值。`[Param]` 在 store 里没有意义（没有父级给它赋值），报 ARZ0004。
- 也可以用 C# 手写：继承 `ArazorStore`，在 `__effects()` 的重写里 `Scope.Effect(Observe)`。普通 `.cs` 类里写 `[State]` 仍然不起作用——要响应式的逻辑放进 store 文件。

## 上下文

服务和 store 不必一层层往下传。祖先组件用 `[Provide]` 交出来，任意深处的后代用 `[Context]` 取，中间的组件不用知道：

```razor
@* MainView.arazor *@
@code {
    [Provide] public TodoStore Todos { get; } = new();       // 交给里面的一切
    [Provide] [State] public AppStore App { get; set; } = new();  // 和 [State] 同写：交出去的是状态，换成别的实例时后代跟着换
}

@* 任意深处的子组件 *@
@code {
    [Context] public TodoStore Todos { get; set; } = null!;  // 必需：上面没有，视图就建不出来
    [Context] private Theme? _theme;                         // 类型可空 = 可选，没人交就保持 null
}
```

- `[Provide]` 写在实例字段或属性上，按**类型**交：后代要哪个类型，就拿到最近一个提供该类型的祖先的成员当前值。
- `[Context]` 的写法同 `[State]`（字段或自动属性）：视图构建时取最近的提供者交出来的那一个，之后跟着它——提供者把那一项写成别的实例，
  后代手里的跟着换，读了它的标记、`[Derived]`、`[Effect]` 照常重跑。提供者那一项不是状态（普通属性）时，取到的就是那一个值。
  组件自己给 `[Context]` 成员写了值：留着，直到提供者换了交出来的那一个。
- 向上找的是逻辑树（没有逻辑父级时用视觉树）；从弹出层（`Popup`）里出来，落到它挂靠的控件上；到窗口为止。
- 必需的（类型不可空）找不到提供者时，组件显示 `[Arazor] X could not be built: …`，和其它构建异常一样交给 `Rx.OnError`。
- 这不是依赖注入容器：没有注册表，没有构造函数注入，只有“谁在里面谁就能拿到”。要显式传参、每个实例不同的场合仍然用 `[Param]`。
- 两者都只属于组件，写在 store 里报 ARZ0004。
