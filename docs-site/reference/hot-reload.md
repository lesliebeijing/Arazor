# 热重载

应用跑着的时候改 `.arazor`，存盘就生效：窗口不关，不用切回去。

```bash
dotnet watch --project demo/Arazor.Demo          # 示例；自己的工程换成它的 .csproj
```

VS Code 里是命令面板的 **Arazor: Run with Hot Reload**（扩展 0.11.0 起）：在工作区里找能运行、带 `.arazor` 的工程，
在终端里跑 `dotnet watch run`。有几个时取当前文件所在的那个，否则问一次，之后记住这个选择；再执行一次只是切回那个终端。
用包的工程不用配什么（包里的属性文件已经让 `dotnet watch` 看 `.arazor`），从源码引用的要自己加一行 `Watch`
（见[接入自己的项目](/guide/existing-project#接入自己的项目)）。

| 改动 | 结果 |
|---|---|
| 标记：文字、颜色、布局、加减元素、`@if` / `@foreach` / `@switch` | 视图换新，状态留着 |
| `@style` 块；样式表文件（只有 `@style` 的 `.arazor`） | 组件的规则跟着视图换新；样式表已经加在应用（或窗口）上的那个实例原地换成新规则 |
| store 文件（只有 `@code` 的 `.arazor`） | 当普通类原地更新，方法体换成新的，store 里的状态原样保留；没有组件换新 |
| `@code` 里改方法体、加处理方法、加 `[State]` / `[Param]` / `[Derived]` | 不重启；新加的状态是初始值 |
| `@inherits` / `@implements` 行：加、换、删基类或接口 | 不重启；组件换成一个新类型的实例，状态照旧接管（见[基类和接口](/reference/components#基类和接口)） |
| 给 `[State]` / `[Derived]` 改名字、改类型 | 不重启；改了名字的是一个新状态，从初始值开始 |
| 父组件的文件 | 它换新，里面的子组件**原实例**接管，计数、输入内容都留着 |
| 子组件的文件（带插槽的也算） | 它换新，包含它的组件也换新；插槽里的组件原实例接管 |
| 存盘时文件还解析不了 | 窗口里那个组件的位置显示一行“没能解析”的占位文字，应用不崩；改好之后状态照旧 |
| 手写的组件（C# 里继承 `ArazorComponent` 的） | 视图重建，实例不变 |
| 泛型组件的文件（带 `@typeparam` 的） | 要重启应用：`dotnet watch` 提示 `Restart is needed`（交互模式下问 Yes / No / Always / Never，`--non-interactive` 下自动重启）；改用它的地方照旧，不用重启（见[泛型组件](/reference/components#泛型组件)） |
| 其余的 `.cs` | 和普通的 .NET 热重载一样，就地更新 |

**留不住的**（和 Avalonia 的热重载一样）：视图换新的那一部分里，焦点、滚动位置、没绑状态的输入框文字会重置；
标记里删掉的组件，它的状态随之回收，再加回来是新实例；新标记不再给子组件写某个插槽时，那个插槽留着旧内容；
你的 C# 里存着的组件引用，换实例后指向旧实例。手写代码里 `new` 出来的 `.arazor` 组件会就地换新，但那段 C# 自己不被
重新编译的话，之后再 `new` 出来的还是它当初编译时的那个版本——要全换成新的，得重启。只有 Debug 构建、在 `dotnet watch`
（或调试器的“应用更改”）下才有；NativeAOT 没有热重载，发布流程不变。

**怎么做的。** 接在 .NET 自己的热重载管线上（`dotnet watch` 监听文件 → 重新编译 → 把增量送进运行中的进程），没有另造
一套；Avalonia 官方的热重载也是建在这条管线上的。一个 `.arazor` 生成一个类，整份标记是 `Build()` 的方法体。.NET 的就地
更新对它不合适：标记一改，里面的 lambda 全部重新编号，旧视图撤下时会调到已被删掉的那个，这接不住，`dotnet watch` 会
直接重启进程（实测过）。所以：

- **整类替换。** 生成的类都标了 `[CreateNewOnMetadataUpdate]`（泛型组件除外，见[泛型组件](/reference/components#泛型组件)）：文件一改就是一个新类型，旧类型原样留着，由运行时
  （`Arazor.Runtime.HotReload`，一个 `[MetadataUpdateHandler]`）把活着的旧实例换成新实例——.NET 给 Blazor 组件开的那条路。
- **版本戳。** 只有改过的文件才生成新类型，没改的父组件照样 `new` 旧的子类型。所以每个生成的类里有一个 `__arzVersion`：
  自己生成的代码加上它用到的组件文件的版本，算到不再变为止。父组件的版本因此跟着变，它的新代码引用的才是新的子类型。
- **状态跟着走。** 新实例按“同名、同类型”的字段接管旧实例的（`[State]`、`[Param]` 和普通字段；`[Derived]` 重新算）。
- **复用。** 父组件的视图重建时，新视图建子组件的地方（标记里、`@if` / `@foreach` 里、插槽里）不再直接 `new`，而是从旧视图
  里按类型和顺序接管还没释放的旧实例；新视图里没有的才回收（`ReusePool`）。
- **打到一半也不丢。** 文件解析不了时生成器给出一个兜底类，它没有任何字段；旧实例的状态先由运行时寄存着，等文件改好、
  字段回来了再还回去。
- **实例登记**只在进程支持热重载时才有（`dotnet watch` 启动时；弱引用），平时每个组件的构造函数里只多一次布尔判断。
  这一条路用反射（方法上都标了 `RequiresUnreferencedCode`），其余照旧不用。

**对不热重载的构建和运行的影响。** 入口只有一个（.NET 在应用了更新之后调用的 `UpdateApplication`），不是 `dotnet watch`
起的进程里没有任何东西调它：`dotnet watch` 靠环境变量 `DOTNET_MODIFIABLE_ASSEMBLIES` 打开元数据更新，别的启动方式下它是关的，
运行时第一次被问到时看一次就记住了。留在每次构建里的是这些，都不改变行为：

- 生成的类上多一个 `[CreateNewOnMetadataUpdate]`、一个 `__arzVersion` 常量；建子组件的地方是 `__reuse<T>(() => new T())`
  而不是 `new T()`，写插槽的地方经过 `__slot`。前两样只是元数据；后两处在没有热重载时各多一次读一个静态字段，
  `__reuse` 把构造包在委托里调一次（委托不捕获任何东西，编译器缓存着）。都发生在建视图的时候，不多分配对象，也不多留任何引用。
- 包里的 `Watch` 项只有 `dotnet watch` 读，`dotnet build` / `run` / `publish` 不看它。
- 运行时程序集多了 `HotReload`、`ReusePool` 两个类，和对测试工程的 `InternalsVisibleTo`。Release 构建里
  `MetadataUpdater.IsSupported` 是编译期常量 `false`。NativeAOT 发布里换实例的那一段被编译器去掉。
- 体积（示例，Release，热重载之前 → 之后）：`Arazor.Runtime.dll` 49 → 63 KB，生成代码多的 `Arazor.Demo.dll` 81 → 85 KB，
  NativeAOT 的二进制 17.999 → 18.032 MB（+0.18%）。Release 构建和 NativeAOT 发布（`TrimMode=partial` 和 `full`）都还是 0 告警。

示例上实测（`dotnet watch`，Debug）。从存盘到生效：改 `Counter.arazor` 的字体颜色，第一次 0.8 s，之后 0.3 s 左右，
其中 `dotnet watch` 报的“已应用”是 0.04–0.14 s，运行时换实例用 10–30 ms。同样的改动不热重载：增量构建 1.1 s，加上
应用启动到第一帧 1 s 多。改 `MainView.arazor`，1 个换新、16 个接管；改 `Card.arazor`，
9 个 `Card` 和 `MainView` 换新，插槽里的 `TodoApp`、`Echo`、`Tabs` 等 6 个原样接管；三个文件一起存盘，运行时 15 ms。
每次在终端里打一行：`[arazor] hot reload: Counter ×1, MainView ×1 (2 replaced, 15 taken over, 0 gone) in 29 ms`。

---
