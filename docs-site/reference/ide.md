# IDE 支持

`.arazor` 有了语言服务（LSP）。先是 VS Code 扩展；Visual Studio 2022 和 2026 的扩展也接同一个服务端，Rider 之后接。打开一个 `.arazor`：

- **语法着色**：标记、指令属性（`@onClick` `@bind` `@ref` …）、属性值各有颜色，`@style` 块里的规则按标记着色，`@theme` 块里的关键字、变量名和值也各有颜色；其中的 C#（`@code` 块、
  `@(...)`、`@表达式`、`@if` 的条件）交给编辑器自带的 C# 着色。
- **诊断**：边写边出。标记这一层的（ARZ0001–0018）和 `dotnet build` 报的是同一段代码算出来的，编号、文字、行列都一样；波浪线画在
  整个名字上（属性名、标签名、`@if` 这类关键字）。写在文件里的 C# 也看——`@code`、`@(...)`、`@表达式`、`@if` / `@foreach` / `@switch`
  的条件、`case` 后面的、`@onClick` 的处理器、`@bind` 的目标：名字不存在、类型不对、成员少个分号、该警告的（用了标了 `[Obsolete]`
  的成员、声明了没用的变量…）。
  波浪线正好落在写它的那几个字符上，警告是黄色；和构建报的是同一批。
  **没写完的文件也读**：一个调用、一个块、一个标签还没闭合时，除了那一条 ARZ0001，文件的其余部分照常分析——补全、大纲、悬停、跳转都有，
  不用先把文件写完整。
- **悬停**：标签名 → 解析到的类型（组件还说明来自哪个 `.arazor`）；属性名 → 属性或事件的签名和 XML 文档，附加属性给
  `Grid.SetRow` 这样的静态方法；`@onClick` → 事件；`@ref` `@key` `@bind` `@slot` `@content` `@template` `@autofocus` → 一句说明；
  `@style` 块里的标签和属性名同上，`Classes` / `Name` → 它选中的是什么，规则上的 `@child` / `@template`、`@style` 这个词本身 → 一句说明；
  `@theme` 的变量名（声明或属性值里的 `var(名字)`）→ 亮色 / 暗色两个值和定义它的文件，`@theme` / `@dark` 本身 → 一句说明；
  `@using` / `@namespace` 里的命名空间 → 是哪个命名空间、来自哪些程序集；`@inherits` / `@implements` 里的名字 → 它是哪个类、哪个接口；泛型组件标签上的 `T="int"`、`@typeparam T` 里的 `T` → 它是哪个类型参数。
  文件里的 C#：`@code` 里的名字、表达式里的名字（`@count`、`@item.Title`、`@Math.Max(…)`）→ 编译器把它绑定到的东西（签名和 XML 文档），
  `[State]` `[Param]` `[Derived]` 说明是 Arazor 的哪一种；`.cs` 文件里同 C# 扩展。
- **签名帮助**（光标在调用的括号里，打 `(` `,` 时也弹）：方法每一种重载的签名和现在所在的那个参数；`new Foo(…)` 的构造函数、`list[…]`
  的索引器也有。表达式里、`@code` 里、`.cs` 文件里都有。
- **大纲和面包屑**（资源管理器的“大纲”视图、编辑器上方的那条路径）：视图按它的块列——`@if` 的每个分支、`@foreach`、`@switch` 的每个 `case`，
  `@style` 的规则（名字是选择器，说明里是它设的属性），`@theme` 的变量（深色的标出来），`@code` 的成员（说明里是特性和签名，`enum` 的成员
  在里面）；样式表、store 同理；`.cs` 文件按它声明的。只看文本，写到一半就有。
- **跳转定义**（F12、Ctrl+点击、Peek Definition）：跳到名字声明的地方，位置精确到那几个字符。组件标签（闭合标签也算）→ 它的
  `.arazor`；工程里自己写的控件 → 它的类；组件上的属性名、回调名 → 组件文件 `@code` 里的声明；`@count`、`@item.Title`、
  `@onClick="Enter"`、`@bind-Text="name"`、`@ref`、`@code` 里的任何名字、`@switch` 的条件和 `case` 后面的 → 本文件的 `@code`，
  或者工程自己的 `.cs` 文件里的那一行那一列；`@foreach` 的循环变量、`@template` 的行变量 → 写着它的那一处；`var(名字)` → 工程里 `@theme` 块中这个变量的亮色声明（没有亮色值就跳到暗色的那一处）。
  引用的程序集里的（Avalonia、.NET、别的工程编译出来的）→ 一个只读文档，里面是**反编译**出来的 C#，标题像 `Button [Avalonia.Controls].cs`，
  光标落在声明的那一行——是反编译出来的，不是原始源码；但引用的**工程**（`.csproj` 里 `ProjectReference` 的那些）里的名字 → 那个工程里
  声明它的源文件，第一次问到时那个工程被加载。`@using` / `@namespace` 里的命名空间 → 工程里声明的，去 `.cs` 里的声明；
  程序集里的，去一个列出它里面有哪些类型的文档，标题像 `System [namespace].cs`；`@inherits` / `@implements` 里的名字 → 声明它的 `.cs`；泛型组件标签上的 `T="int"` → 组件文件里 `@typeparam T` 的那一处。
  `.cs` 文件里的名字同样跳。
- **查找所有引用**（Shift+F12、Peek References）：光标在哪个名字上，就列出工程里用到它的全部地方。组件标签 → 其它文件里的
  `<Counter` `</Counter>`，C# 里的 `new Counter()`；组件上的属性、回调 → 声明、所有父文件里的这个属性、C# 里的 `new Counter { Title = … }`；
  `@code` 里的成员、方法、局部变量、参数 → 声明（可开关）、表达式、`@bind-X` 的目标、`@onClick="…"` 的处理器名、`@if` 的条件里；
  `@foreach` 的循环变量、`@template` 的行变量 → 写着它的那一处和块里用到的地方；Avalonia 控件的标签、属性 → 工程里用到它的地方；
  `@using` 里的命名空间 → `.cs` 里的声明和 `using`、`.arazor` 里的 `@using` / `@namespace` 行；`@inherits` / `@implements` 里的类和接口 →
  它的声明、这些行，和 C# 里写到它的地方；类型参数 → `@typeparam` 那一行、`@code` 里用到它的地方，和各个父文件里 `T="…"` 的属性名
  （重命名一起改）。生成代码里写了两遍的同一处
  （`@bind` 读一次写一次）只列一次。名字是引用的工程里声明的（或者它那边也写到）→ 那个工程的全部 `.arazor` 和 `.cs` 一起查，
  没打开的文件也在内；在 `.cs` 文件里问同样答。
- **调试**：`@code` 里的语句能和 `.cs` 一样打断点，用 C# 调试器按 F5 跑 Debug 构建就停；生成器用 `#line` 把生成代码的行
  指回 `.arazor`，PDB 里也是那个文件，见[扩展的说明](https://github.com/lesliebeijing/Arazor/blob/main/ide/vscode/README.md#断点调试)。热重载的命令不带调试器。
- **重命名**（F2）：改的就是上面列出的那些地方，没打开的文件也一起改；改到多个文件时编辑器随即存盘，只改当前文件时
  和普通编辑一样等你保存。组件的名字就是文件名：在标签上 F2，标签和文件一起改；在资源管理器里改文件名，用到它的标签
  和 C# 跟着改，改到的文件也跟着存盘（之前就有未保存内容的留给用户）。回调属性改名，`@onX` 跟着推出来：`OnTick` → `OnTap`，
  父文件里 `@onTick` → `@onTap`。跨工程：从声明它的工程里发起，引用它的工程里写到它的地方一起改；从引用它的工程里发起不给改
  （名字是引用来的程序集的），说去写它的工程里改。
- **文档高亮**：光标停在一个名字上，同一个文件里它的其它出现处都标出来；`.cs` 文件里也有。
- **代码操作**（灯泡、Ctrl+.）：写错了、而改法是确定的那几种，旁边给出改法。`@code` 或表达式里 C# 找不到的类型（CS0246）或名字（CS0103），
  项目引用的程序集或工程里正好有同名类型时，给一条“添加 @using 命名空间”（同名类型在几个命名空间里各有动作）。
  标记里的 `//` / `/*` 注释改成 `@* … *@`（ARZ0014）；
  根不止一个 → 用一个 `StackPanel` 包起来，`@style` / `@theme` / `@code` 留在外面（ARZ0003）；闭合标签写错 → 改成对应的那个（ARZ0003）；
  同一个属性或 `@key` 写了两次 → 删掉后写的（ARZ0002）；属性名拼错、大小写不对 → 改成类型上最接近的那个，最多三个
  （ARZ0006，`Foregroud` → `Foreground`）。每一条带着它要消掉的那条诊断，编辑器把它列在那条诊断下面。改法要靠猜的（标签名写错、
  字面量读不了、`@theme` 写错了地方…）不提供。
- **格式化**（格式化文档 Shift+Alt+F，格式化选中区域 Ctrl+K Ctrl+F）：标记按嵌套深度缩进（4 个空格，或编辑器自己的缩进设置）；
  `@code` 块交给 Roslyn 的 C# 格式化器（和 C# 扩展用的是同一个，默认规则——例如方法上的 `[Effect]` 会被放到自己的一行，单行的属性不会）；
  `@style` `@theme` 块、`@if` / `@foreach` / `@switch` 的花括号和 `case` 都按标记算，写在多行上的属性对齐到标签的第一个属性。只动空白：元素里的文字、多行注释、跨行的表达式保持原样（只去掉行尾空白），不合并、不拆分任何一行，所以格式化一段
  和格式化整个文件的结果一样。Visual Studio 的扩展接的是同一个服务端，这两项在那里还没有单独验证过。
- **C# 的 `override` 与参数名补全**：在类成员处开始写 `override` 时，补全列出基类可覆盖的方法（只列可重写的），选一个得到 `protected override void OnMount() { … }`
  这样完整的声明（`$0` 是方法体的位置，且不会补已经重写过的方法）。在方法调用或构造的参数表里，补全给出还没用过的参数名（`who: $0`）；
  已经用命名的参数不再给出，写了前缀就按前缀筛。
- **补全**（写到一半就有）：
  - 标记这一层：
    - `<` 后面是工程里的组件和 Avalonia 的控件，组件排前面，右边标出来自哪个 `.arazor`。标签还没闭合时接受一个，出来的是成对的一对，
      光标在中间。
    - 标签里空格之后是这个元素能写的属性（已写过的不再出现）、`@on` 开头的事件、`@bind` `@content` `@ref` `@autofocus` 这类指令属性
      （在 `@style` 的规则里只有 `Classes` `Name`、能按选择器设置的属性，和 `@child` `@template`）；
      写了 `Grid.` 之后是它的附加属性。接受一个带值的属性，名字和一对引号一起出来，光标在引号里；值填完按 Tab 跳到引号后面。
    - 属性的值是一个固定的列表时——枚举成员、`True` / `False`、画刷的名字、`@content` `@bind:event` `@slot` 的取值——写完属性名列表就
      出来了；`="` 之后也出。
    - `Classes` 的值是文件里已经在用的类名：视图里的控件给的是 `@style` 规则选中的类，规则里给的是视图里控件带上的类。
    - 能读设计变量的属性值里（画刷、`Thickness`、`CornerRadius`、文本这些有字面量形式的类型），`="` 之后或 `var(` 里是 `@theme` 里每个变量的
      `var(名字)`，说明里是它亮 / 暗两个值；接受时替换整个 `var(...)`；工程里没有 `@theme` 时不出现。
    - `@using` 这一行：`@using ` 之后是命名空间（工程自己的排前面），`.` 之后是下一级，`static` 和别名 `=` 后面是类型。
      `@using System.Li` 接受后连后面的字母一起补上；行尾的 `;` 跟着文件里其它行的写法。类型不在作用域里也给：写了 3 个字母以上
      才出现（`@Str` → `StringBuilder`），排在作用域里已有的后面，接受时在最后一个 `@using` 后面加一行（没有就加在文件开头）；
      `<` 之后写控件同理。
    - `@inherits` 这一行是文件的范围里能当基类的手写类（组件的是继承 `ArazorComponent` 的，store 的是继承 `ArazorStore` 的），`@implements` 这一行
      是接口，`,` 之后是下一个；行尾的 `;` 同样跟着文件里其它行的写法。
    - 泛型组件的标签里，类型参数和参数一起列出来（`T=""`，右边写着“类型实参”）；引号里是文件能写的类型名。
  - 文件里的 C#（属性值里的表达式、`@表达式`、`@if` / `@foreach` / `@switch` 的条件、`case` 后面的、`@code`），名字来自编译器：
    - `@` 之后是这里能写的名字：周围的变量、组件自己的成员（`[State]` `[Param]` 的和私有的都在内）、工程里的类型、关键字
      （`new` `null` `nameof` `typeof` 这些，常写的在前），离光标近的排前面；`@code` 的方法体里还有 `if` `foreach` `return` `var`
      这些开头的词。类型按写出来的名字给
      （`int` `string`，不是 `Int32`），右边标着它来自哪（`System.Math`、`App.Views.Page.Row`）。文本里 `@` 之后还有 Arazor 的块，
      接受后光标停在条件上。
    - `.` 之后是前面那个东西有的：值的成员（`@item.Title`、`@Rows.Count`）、类型的静态成员（`@Math.Max`）、命名空间里的类型。
      `@using System.Linq` 之后扩展方法也在。方法右边是签名，重载写着“+2 overloads”。
    - 写在哪就给哪种：写类型的地方（参数、`is` / `as`、强制转换、`catch`）给类型，声明成员的地方（`private ` 后面）还给 `static`
      `void` 这些词，`new` 之后只给能构造的；
      `[` 之后给特性，按写出来的名字（`State`，不是 `StateAttribute`）；`new Row { … }` 的大括号里给能设置的属性。
      声明名字的地方、字符串里、注释里不给。
    - 选中一项时右边的说明（完整的声明和 XML 文档）这时才取：一千多项的列表不带它。

  标记这一层给的都是构建接受的，会报 ARZ 的不给：组件上没有 `@bind`，`@key` 只在 `@foreach` 的根元素上，`@slot` 只在组件里，`@template` 只在
  `ItemsControl` 上，`@child` 和不带值的 `@template` 只在 `@style` 的规则里。标记没写完也能用：光标在哪是从文本本身看出来的，不看解析结果。C# 也一样：文件读到光标为止，再按光标所在的位置
  补上还没写的闭合（引号、`>`、`}`），拿去生成这个文件的类，所以写到一半就有。

它报的就是构建会报的：语言服务用你自己的 `dotnet` 对文件所在的工程做一次设计时求值（和构建用的是同一套 SDK、MSBuild、targets），
拿到引用、源文件、分析器（源生成器就在其中）和编译选项，再走和编译期相同的解析与绑定。生成的 C# 也真的编译一遍：工程自己的 C#，
加上别的源生成器的产出（Avalonia 的也在内），加上这些生成的类，拿去向语言服务自带的 C# 编译器要诊断——`NoWarn`、
`TreatWarningsAsErrors`、`Nullable` 这些设置都照工程的来。每次改动后：示例的 10 个组件重新绑定约 20 ms（100 个组件约 100 ms），
再把打开的文件编译、向编译器要诊断约 40 ms——这一段只算打开的文件，不随工程大小变；第一次约 1.5 秒，其中在语言服务里加载并运行
工程自带的源生成器约 0.4 秒。补全不用等这些（只有工程还没加载完的第一次等，最多 2 秒）：`<` 之后整列标签
第一次几十毫秒，之后 1 毫秒以内。跳转定义用的是 C# 诊断那一轮的编译结果，不再另算：工程加载完之后每次 2 毫秒以内。
C# 补全用的也是那份编译结果，加上把文件读到光标为止生成一遍类（示例工程里 2 毫秒）：`@` 之后整列（一千多项）第一次约 250 毫秒，
之后 70–110 毫秒；`.` 之后、已经输入几个字母之后 5–45 毫秒；选中一项再取它的说明 5 毫秒左右。
查找所有引用用的也是那份编译结果（Roslyn 自己的 `SymbolFinder`）：示例工程里第一次约 40 毫秒，之后 5 毫秒以内；重命名几十到
两百毫秒。跳进引用的程序集第一次约 0.8 秒（要反编译那个类型，每个类型只反编译一次），之后 30 毫秒左右。悬停、文档高亮、补全
等改动后的分析最多等 2 秒；F12、Shift+F12、F2 是点名要的，最多等 10 秒（比如刚打开编辑器、工程还在加载）；编辑器放弃了
（按 Esc），服务端也就不等了。

**安装**：扩展在扩展市场里，搜 “Arazor”（[lesliebeijing.arazor](https://marketplace.visualstudio.com/items?itemName=lesliebeijing.arazor)）。
也可以自己打包（需要 .NET 10 SDK 和 Node.js）：

```bash
sh ide/vscode/scripts/build.sh      # 发布语言服务、打包成 dist/arazor-vscode-<版本>.vsix，再把包解开检查一遍
```

再到 VS Code 的扩展面板里「… → 从 VSIX 安装」。运行扩展需要 .NET 10 或更新的运行时（[下载](https://dotnet.microsoft.com/download)）。

| 设置 | 默认 | 作用 |
|---|---|---|
| `arazor.diagnostics` | `true` | 边写边出诊断：Arazor 自己的（ARZ），和文件里 C# 的错误、警告。关掉只剩语法着色、悬停、跳转定义、查找引用、重命名和补全——比如 C# 扩展已经把同一批 ARZ 诊断报了出来。 |
| `arazor.dotnetPath` | 空 | 用来启动语言服务、由它去询问工程的 `dotnet`；[热重载](/reference/hot-reload#热重载)的命令也用它。留空先找 PATH 上的，再找默认安装位置，取第一个带 .NET 10 及以上运行时的。 |
| `arazor.log` | `false` | 把语言服务的日志写进扩展的全局存储目录；排障用。 |

命令面板里的 **Arazor: Run with Hot Reload** 带[热重载](/reference/hot-reload#热重载)运行工程（扩展 0.11.0 起），
**Arazor: Restart Language Server** 重启语言服务。

不开编辑器时，`--check` 把整个工程的诊断按 csc 的格式打出来，给脚本和 CI 用：ARZ 的，和文件里 C# 的错误、警告，一条一行，
`文件(行,列): error|warning 编号: 说明`。C# 那部分的行列是精确的（`dotnet build` 靠 `#line` 换算，行是准的，列不是）。退出码：
0 没有错误（有警告也是 0），1 有错误，2 看不了工程。

```bash
dotnet run --project src/Arazor.LanguageServer -- --check demo/Arazor.Demo/Arazor.Demo.csproj
```

**限制**

- 诊断、补全只看 `.arazor` 所在的那一个工程；它引用的其它工程用的是已生成的程序集，所以要先 build 过。查找引用、跳转定义、重命名
  会顺着 `ProjectReference` 把引用的工程也加载了，跨到那里去；没有引用关系的工程不加载。
- 文件有致命的解析错误（引号没闭合之类）时，只剩那一条诊断。
- C# 诊断只问打开的文件（`--check` 问全部）；不跑分析器，所以没有 IDE 的那一类诊断（IDExxxx）。
- C# 诊断只说落在你写的那几个字符上的：关于包装代码的不说（比如标签对应的组件找不到时，编译器对那个标签的抱怨——Arazor 自己的
  ARZ0005 已经说了）；`@code` 整块不是合法 C# 时，只报 `@code` 里的。
- 一个文件坏了，用到它的文件也会报编译器的错，和构建一样。
- 工程里有别的源生成器加载不了或者运行出错时，这个工程的 C# 诊断整个不报，并提示一次——它生成的东西缺了，报出来的一定是错的；
  C# 补全和 C# 那一层的跳转定义也一起没有，只剩标记这一层的补全和“组件标签 → 它的文件”。
  生成器在语言服务里加载一次之后不会重新加载：自己写的生成器改了，要重启语言服务。
- 服务端的 Roslyn 固定在 5.0.0（.NET 10 SDK 自带的是 4.14）。工程的 `LangVersion` 比它认识的最新的 C#（14）还新时（更新的 SDK），
  文件里的 C# 不报、不补全、不能跳转定义（除了“组件标签 → 它的文件”），并提示一次；标记这一层的诊断和补全不受影响。
- 跳进引用的程序集里打开的是**反编译**出来的 C#（ILSpy 的引擎），不是原始源码：只读，里面不能再跳转、不能查找引用。
  别的源生成器产出的类型不去。这些文档的语言是编辑器按名字给的（“名字 + 空格 + 一对方括号 + `.cs`”），名字恰好也是这个形状的普通
  文件会被同样着色；要改回去，在 `files.associations` 里写一条。
- 重命名只在 `.arazor` 文件里发起（从 `.cs` 文件里发起是 C# 扩展的事）；跨工程只到互相引用、都加载着的工程之间。不给改的：引用的
  程序集里的名字（Avalonia、.NET 的控件、属性、事件）、命名空间、`@key` `@ref` `@slot` 这类指令的名字。新名字只查：是不是合法的 C# 名字、同一个
  类型里有没有同名成员、同一层有没有同名的类型或命名空间、局部变量和周围的撞名；不做 Roslyn 那种全量检查（新名字遮住了别的
  名字这类不查），改完诊断立刻会显示。文件的 C# 读不通时（引号没闭合、`@code` 里有语法错）不给改，说先修好。
- 写在文件里的 C#（`@code`、表达式里的名字）里目前只有“找不到类型（CS0246）或名字（CS0103）时添加 @using”这一条代码操作。
- C# 补全给的是名字：`.` 之后的成员、写类型的地方的类型、周围能写的变量和成员；在类里打 `override` 时补全基类可覆盖的方法（带完整签名和空方法体），
  在调用的参数表里补全命名参数的名称（`who: $0`）；`@code` 里还没写出来的成员自然也没有。
- C# 补全把文件读到光标为止，光标后面没闭合的不要紧；光标前面有没闭合的引号时，它之后的会被当成那个属性的值，这时补全给的是
  标记这一层的（和构建报的“引号没闭合”是同一回事），把引号闭合就好了。
- 附加属性要写出 `Grid.` 才有。
- `.arazor` 不在任何工程里时只做语法诊断，并提示一次。

扩展自己的说明（构建、检查、F5 调试）在 [`ide/vscode/README.md`](https://github.com/lesliebeijing/Arazor/blob/main/ide/vscode/README.md)。

**Visual Studio**：Visual Studio 2022（17.x）和 2026（18.x）的扩展在 [`ide/vs/README.md`](https://github.com/lesliebeijing/Arazor/blob/main/ide/vs/README.md)，用的是
同一个语言服务；扩展对着 VS 2022 的 SDK 编译，Windows 上的验证是在 VS 2026 上做的。除了 VS Code 扩展的那些
（着色、诊断、悬停、补全、跳转定义——包括反编译文档、查找所有引用、重命名），Visual Studio 里还有接受带值属性后
弹出的属性值列表、`工具` 菜单里的热重载和重启语言服务命令、`工具 → 选项 → Arazor` 的设置（dotnet 路径、诊断、日志），
在解决方案资源管理器里改 `.arazor` 文件名时同步标签和其他引用。从 C# 里按 F12、Ctrl+点击或 Ctrl+悬停也能跳回
声明它的 `.arazor`（`new AppStyles()` 上的 `AppStyles` 打开 `AppStyles.arazor`，不是生成的 `.cs`）；普通的
C# 名字仍由 Roslyn 跳。还没有在 VS 2022 上实际装过；细节和限制见那份说明。

> **注意：** 用 Visual Studio 打开 Arazor 工程时，请用 **文件 → 打开 → 项目/解决方案** 选择 `.csproj`（或 `.sln`），
> **不要用“打开文件夹”**。文件夹视图下，保存 `.arazor` 后点运行可能被当成项目已是最新而跳过编译，仍然启动旧程序；
> 正常项目视图下的 F5 会重新编译。想在窗口不关闭的情况下刷新界面，用 `工具 → Arazor: Run with Hot Reload`。

**嵌进自己的编辑器**：语言服务是 [`src/Arazor.LanguageServer`](https://github.com/lesliebeijing/Arazor/tree/main/src/Arazor.LanguageServer) 里的 `ArazorSession`——给它工程的快照和文件的内容，
它答悬停、补全、定义、引用、签名帮助、大纲、重命名和诊断，不走 LSP、不起进程，`--check` 和测试用的就是它；外面那层 LSP
（`Server/` 里的那些处理器）只是把请求转给它。不想把它编进自己程序的，用 [`src/Arazor.LanguageClient`](https://github.com/lesliebeijing/Arazor/tree/main/src/Arazor.LanguageClient)：一个只靠
BCL 的客户端（.NET 8 起），把服务端当子进程起、经管道说 LSP，答的是普通的对象（`LspHover`、`LspCompletionItem`…），服务端没了时等着的问题
以 `LspRequestException` 结束。客户端是 NuGet 包 `Arazor.LanguageClient`（`dotnet add package Arazor.LanguageClient`，和 Arazor 同一次打包、
同一个版本，不依赖任何包）；服务端不在包里，也不单独发布：用 `dotnet publish src/Arazor.LanguageServer -c Release` 自己发布，把它的路径交给
客户端。`ArazorSession` 在语言服务那个工程里，用项目引用：

```csharp
await using var client = await LanguageServerClient.StartAsync(new LanguageServerStart(workspacePath, "dotnet", serverPath), cancellation);
await client.DidOpenAsync(file, text, 1, cancellation);
var hover = await client.HoverAsync(file, new LspPosition(line, character), cancellation);
```

`serverPath` 是 `Arazor.LanguageServer.dll`（`dotnet publish src/Arazor.LanguageServer -c Release` 的产物），`dotnet` 是启动它的
`dotnet`。不想自己找的，`LanguageServerLocator.FindServer()` / `FindDotnet()` 替你找：先看环境变量 `ARAZOR_LANGUAGE_SERVER`、
`ARAZOR_DOTNET`，再看程序旁边的 `server/`、`lsp/` 文件夹、`DOTNET_ROOT` 和 PATH。

---
