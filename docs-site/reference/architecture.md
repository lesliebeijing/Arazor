# 架构

```
.arazor 文件
   │  ① 解析（逐文件缓存；C# 词法感知，字符串 / 插值 / Lambda 里的 {} 不会被误判）
   ▼
语法树  ──② 类外壳（只有成员，没有 Build 体）──▶ 加入用户编译产物的「副本」
   │                                                  │
   │  ③ 语义绑定：标签 → 类型，属性 → 真实属性符号，字面量 → 按类型转换     │
   ▼                                                  ▼
生成的 partial class ◀── ④ 发射（#line 映射回 .arazor）──────────────────┘
   • [State]/[Param]/[Derived] 成员变换
   • protected override Control Build()：构建控件树（一次；热重载时重建）
```

源生成器拿不到「包含自己生成代码」的编译产物，所以把所有 `.arazor` 的类外壳加进一份**编译产物副本**里做查找——
这样组件的 `[Param]` 和 Avalonia 控件的属性就能在同一趟里按真实类型解析。副本只用于查找，不会进入用户的编译。

**解析与绑定、发射之间有一条线。** ① 解析出来的语法树只知道「标记和 C#」，不知道 Avalonia：`Lexer`、`ArzParser`、`Model`、`Code`
四个文件连 Roslyn 都不依赖。标签是什么类型、字面量怎么转换、生成的代码里写哪些类型，这些对目标的假设只放在生成器的
`Target.cs`（`ArzTarget`）一处，绑定和发射都去那里取。`ArchitectureTests` 把这四个文件单独拿去只用 BCL 编译，并检查其它文件里
不再出现 `Avalonia`。这样分不是为了预留别的后端，是为了让「哪些是语法、哪些是 Avalonia」一眼能看出来。

## 运行时（约 5200 行，其中 575 行是热重载、520 行是内置套件；热重载那一条路用反射，其余不用）

| 概念 | 作用 |
|---|---|
| `Signal<T>` | 可写值。读它时如果正处于 effect / 派生值中，就登记依赖。 |
| `Computed<T>` | 惰性、带缓存的派生值（`[Derived]` 的底座），只在依赖真的变了才重算，从不发布中间值。 |
| `Effect` | 依赖变化时重跑的副作用；同一轮调度里合并成一次。可以返回要释放的东西，也可以是异步的（见「响应式状态」）。 |
| `Rx.Batch` / `Rx.Untracked` | 合并多次修改 / 读而不登记依赖。 |
| `Rx.OnError` / `Rx.OnEffectRun` | effect 抛出的异常交给谁（默认重新抛出）；每次 effect 运行之后调用的钩子，带上是它读过的哪些依赖变了才运行（`EffectRun`；`Effect.RunCount` 是运行次数）。默认都不设，不设时只多一次判断。 |
| `ReactiveScope` | 拥有 effect、派生值、子作用域和槽位；释放一个作用域就释放它拥有的一切。它给出的 `CancellationToken`（`Scope.CancellationToken`）在释放时取消。 |
| `ReactiveList<T>` | 读取（`Count`、索引器、枚举）会被跟踪；集合变化和条目属性变化都会通知。 |
| `ReactiveObject` | 最小的 `INotifyPropertyChanged` 基类；`ReactiveList` 的条目和 `@foreach` / `@template` 的行监听它来响应属性变化。 |
| `Slot` / `ChildNode` / `ChildList` | 模板里的动态区间（`@if` 分支、`@foreach` 行）。控件树只构建一次，之后只是在这些区间里插入 / 移除 / 复用。 |
| `RowTemplate<TItem>` | `@template` 生成的行模板，交给 `ItemsControl.ItemTemplate`。Avalonia 为进入可视区的行调用它建一行；行离开时把这一行的作用域整个释放。 |
| `ArazorComponent` | 组件基类（一个 `ContentControl`）：首次挂载时 `Build()`，释放时释放作用域。热重载时由它重建视图、按名字登记每个插槽显示的是什么。 |
| `ArazorStore` | store 文件生成的类的基类，不引用任何控件：有自己的 `ReactiveScope`（不绑定 UI 线程），构造时先 `OnInit()` 再启动 `[Effect]` 方法，`Dispose()` 时让它们停止。 |
| `Dialog` | [弹窗服务](/reference/builtin#弹窗服务)（命名空间 `Arazor.Controls`）：确认、输入、提示是一次 `await` 的调用，`Show(owner, content)` 放自己的控件。弹窗放在窗口的装饰层里，拿走鼠标和键盘；默认外观排在样式之下，样式表的规则改得动。 |
| `RowList` | `ListBox` 的子类（命名空间 `Arazor.Controls`）：左键点一行、或焦点在列表里按 `↑` `↓` `Home` `End`，抛 `RowSelected`，原生选中随即清掉；方向键从 `CursorIndex` 出发。 |
| `HotReload` / `ReusePool` | [热重载](/reference/hot-reload#热重载)：登记活着的实例，收到 .NET 的更新后把旧实例换成新版本的，新视图从旧视图里接管子组件。只在 `dotnet watch` 启动的进程里走得到。 |
| `StyleSheet` | 样式表文件生成的类的基类（它自己就是一个 `Styles`）：`Fill()` 是文件的规则，在一个 effect 里展示，读到状态变了就重建；热重载时实例留在宿主里，由新版本的类重新填充。 |

**响应式核心不依赖控件。** 上表从 `Signal<T>` 到 `ReactiveObject` 的那几行，连同 `[State]` 等特性，都在 `Signals.cs`、`ReactiveCollections.cs`、
`Attributes.cs`、`ItemListener.cs` 四个文件里（store 的基类 `ArazorStore` 在 `ArazorStore.cs`），不引用任何 Avalonia 类型，也不引用 `Control`；`ArchitectureTests` 把它们单独拿去只用 BCL 编译。
核心和 UI 线程之间只隔着一个两方法的接口 `IReactiveDispatcher`（`CheckAccess` / `Post`）：`ArazorComponent` 把自己的作用域绑定到
Avalonia 的 UI 线程（`UiDispatcher`），调度器只认这个接口，所以核心在没有 UI 框架的地方（控制台程序、单元测试）照样能跑。
其余几个（`Slot`、`RowTemplate<T>`、`ArazorComponent`、`HotReload`）是控件层，本来就是 Avalonia 的。

没有虚拟 DOM，也没有 diff：每个绑定就是一个直接写控件属性的 effect，信号变化时精确地重跑受影响的那几个。

**状态可以在任何线程上写。** 组件的 effect（绑定、`[Effect]`）会改控件，所以只在 UI 线程上运行：别的线程写了状态，
它们等 UI 线程来跑，不需要自己 `Dispatcher.UIThread.Post`。不带组件的普通 `ReactiveScope` 没有控件，它的 effect
仍在写它的那个线程上、写入返回之前同步运行（控制台程序和单元测试就是这样用的）；只有另一个线程正在跑这个 effect、
或正在跑同一轮里其它 effect 的时候例外：写入不等它，由那个线程接着把它跑完。两点要留意：`ReactiveList`
内部加锁，别的线程读到的总是一致的内容，但多个操作连在一起时的一致性要自己保证；`CollectionChanged` /
`PropertyChanged` 事件仍在写入线程上触发，订阅它们时不要直接改控件。

## 与 Jazor 的对应

| 概念 | Jazor（Web / JS） | Arazor（桌面 / C#） |
|---|---|---|
| 状态 | `$state(0)` | `[State] int _count = 0;` |
| 派生 | `$derived(() => …)` | `[Derived] int X => …;` |
| 组件入参 | `$props()` | `[Param]` 属性 |
| 副作用 | `$effect(() => …)` | `[Effect] void M() { … }` |
| 条件 / 分支 / 循环 | `@if` `@switch` `@for` + `@key` | `@if` `@switch` `@foreach` + `@key` |
| 虚拟列表 | 还没有 | `ItemsSource="@Rows" @template="row"` |
| 双向绑定 | `@bind` `@bind:event` | `@bind-Prop` `@bind:event` |
| 插槽 | `@slot="name"` / `@children` | `@slot="name"` / `ChildContent` |
| 开发时的热更新 | 还没有（Web 上是 Vite 的 HMR，另一套机制） | `dotnet watch`（见[热重载](/reference/hot-reload#热重载)）。思路是一样的：视图重建，状态留着 |
| 渲染目标 | DOM | Avalonia 控件 |

---
