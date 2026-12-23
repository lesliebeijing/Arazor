# Arazor 0.9.0

0.9.0 是 0.8.0 之后的下一版：主题变量、属性条件样式、泛型组件和模板、跨类型绑定，以及一套更完整的桌面应用工具。
[0.8.0 的更新记录](whats-new-0.8.0.md) 保存在旁边。

完整的语法、约束和示例在[文档站](https://lesliebeijing.github.io/Arazor/)；按任务找做法看 [Cookbook](https://lesliebeijing.github.io/Arazor/cookbook/)。

这一版的 IDE 扩展是 VS Code **0.14.0**（新增签名帮助、文档大纲和代码操作）和 Visual Studio **0.4.0**（语言服务同步到同一批补全和诊断）。

## 样式与主题

- **`@theme` 设计变量。** 样式表里可以写一份亮色值、一份暗色值（`@dark`），标记和 `@style` 规则里用 `Background="var(Surface)"`、`Foreground="var(Ink)"` 读取。数字和枚举属性也读变量；主题一变，读了变量的 effect 重跑，控件实例不变。
- **`@when` 按属性值选规则。** `@when="IsEnabled=false"`、`|` 表示 Or、`!` 表示 Not、同一规则写多个 `@when` 表示 And。`=` 后面补全这个属性可取的值，悬停解释写法。
- **类型规则选择子类**，所以给 `Button` 写的规则也落在继承它的控件上。`Classes` 与规则对不上会给出 `ARZ0016` / `ARZ0017` 警告（只在规则自己说得出“是不是这个类”时）。

## 组件、模板与绑定

- **`@typeparam` 泛型组件。** 泛型组件和带类型参数的 store；类型实参可以写在标签上（`<Picker TItem="TodoItem" ... />`），也可以由参数推出来；支持 `where` 约束。改动泛型组件自己的文件需要重启应用（热重载提示 Restart），改使用它的地方不用。
- **`@inherits` / `@implements`。** 文件顶上写组件的基类或接口；基类成员在标记和 `@code` 里可直接使用，接口成员写在 `@code` 里。支持泛型基类。
- **带上下文的模板参数。** 组件把参数声明为 `Template<TItem>`，用 `@Row(item)` 显示一行；父组件用 `@slot="Row"` + `@template="item"` 把行模板交给它。列表也能用视图的 `Template<T>` 参数；条目变化时那一行原地更新，作用域随模板一起释放。
- **组件的双向绑定。** 组件有 `Value` / `ValueChanged`（或 `OnValueChanged`）就能写 `@bind-Value="_name"`；`@bind` 不写名字时绑唯一带回调的参数；`@bind:after` 指定写回后执行什么，控件和组件上都可写。
- **`@bind:format` / `@bind:converter`。** 文本和数字、日期、`Guid`、`bool`、`char`、枚举之间直接绑定，格式交给 `.ToString(格式)`、解析用当前文化；半截的数字或写错的日期不会写回，输入框有焦点时保留用户输入。自定义类型用 `@bind:converter="类型"` 指定静态的 `Convert` / `ConvertBack`。类型对不上是 `ARZ0007`。
- **`@template` 行根的 `@key`。** 带键的行滚出可视区后仍保留控件和状态，滚回来、列表插入或换一个装着同条目的源仍复用它；`ArazorRuntime.MaxKeptRows` 可以限制保留的行数。没有键的行仍是滚走释放。
- **`[Context]` 跟随被提供的值。** 提供者本身是 `[State]`、写入另一个实例后，后代里的 `[Context]` 会重新取得新的 store / 服务；读自己的值不会自触发。

## 应用套件与运行时

- **`ValidationField<T>`**：字段值、错误、`Validate()`、`ClearError()` 和 `Validators`（必填、长度、正则、自定义函数）。
- **`AsyncCommand`**：给按钮的异步命令，`IsRunning` 可直接读来改按钮文字，重复点击不会重入，`Cancel` 取消，`Error` 留异常。
- **`Toast`**：非模态的底部提示，`ToastKind` 决定颜色和读屏是否立即播报。
- **可响应本地化** `Arazor.Runtime.Localization`：`Lookup`、`Text`、`Format`、`SetCulture`、`Current`；切换文化后读它的文本会更新。
- **无障碍检查**：只有图标、没有 `AutomationProperties.Name` / `LabeledBy` 的按钮类控件发出 `ARZ0019`。
- **诊断 effect**：`Rx.EffectLog`、`Rx.Explain` 说明哪个状态变了、从什么到什么、读了什么；`EffectTrace` 保留最近的运行，`DevTools.Show(window)` 把它们列成窗口（耗时、文本过滤、暂停）。`EffectRun.ElapsedMilliseconds` 给出运行耗时。

## IDE、诊断和热重载

- **C# 那层也有人读。** `@code`、表达式里的名字可悬停、跳转定义、查引用、重命名；有签名帮助、文档大纲、代码操作和格式化；写到一半未闭合的文件其余部分照常分析。
- **跨工程**：在引用、被引用的已加载工程和 `.cs` 文件里查找引用、定义和重命名。
- **补全与修复**：`@when` 的值、`@bind:format` / `@bind:converter`、`@inherits` / `@implements` 和 `@typeparam` 的补全；缺类型或名字时添加 `@using` 的代码操作；`override` 与命名参数补全；`@template` 里的条目名可跳转、查引用、重命名。
- **语言服务客户端包**：`Arazor.LanguageClient` 不再只是仓库里的源码，而是 NuGet 包。可以把它启动的服务端当子进程，经管道说 LSP，用普通对象拿结果。
- **热重载**跟随新语法：改 `@inherits` / `@implements` 不重启；`[Context]` 值与 store 能更新；泛型组件的文件按上面的说明要求重启。

## 模板、测试与文档

- 新模板：`arazor-app`（带状态 store、两页、主题切换、Dialog、Toast、快捷键和 headless 测试的应用外壳）、`arazor-form`（带校验、异步保存、可编辑联系人的表单），以及 `arazor-tests`（给已有应用加测试工程）。模板都随包发布，`pack/nuget.sh` 会从打好的 nupkg 安装并测试。
- **`Arazor.Testing`**：`TestUi`、`TestApp`、`TestFiles`、`TempDirectory` 等写应用测试的公共辅助。
- **文档站**：VitePress 站点（<https://lesliebeijing.github.io/Arazor/>）包含快速开始、模板、Cookbook、完整语言参考和构建指南；原 README 的参考章节已拆成文档站页面，README 只留介绍和快速开始。
- 文档的 `razor` 代码块全部由 `DocumentationTests` 交给生成器与 C# 编译器，站点页面也会自动发现；目前 1084 个测试通过。

## 从 0.8.0 升级

没有发现需要手工迁移的语法或运行时破坏性变化：0.8.0 的写法仍然有效。新版本增加了若干警告（`ARZ0016`–`ARZ0019` 等），它们指向新检查出的问题，不会让原本的代码编译失败。
NativeAOT 仍只在 Debug + `dotnet watch` 下有热重载；使用时按上面的泛型组件说明区分要不要重启。
