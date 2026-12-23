# 参考索引

这里是 Arazor 的完整参考。原来的 README 参考章节已经拆成下面这些页面；README 只保留项目介绍和快速开始。

第一次来，先看[快速开始](/guide/getting-started)或[模板与项目骨架](/guide/templates)；想解决一个具体问题，直接翻 [Cookbook](/cookbook/)。

## 语言与样式

- [语法与标记](/reference/syntax)：一个文件是什么，属性按真实类型转换，`@if` / `@foreach` / `@switch`，`TextBlock` 内联元素，页签，`@ref` 和其它指令。
- [响应式状态、store 与上下文](/reference/reactivity)：`[State]`、`[Param]`、`[Derived]`、`[Effect]`，只有 `@code` 的 store，`[Provide]` / `[Context]`，取消与错误。
- [列表、虚拟列表与 RowList](/reference/lists)：`@foreach` 的 keyed 复用，`@template` 只创建可视行，`@key`、`MaxKeptRows`、`RowList` 和带按钮的行。
- [组件、插槽、模板与泛型](/reference/components)：组件、插槽与回调，带上下文的模板参数，组件上的 `@bind`，格式与转换，基类 / 接口，泛型组件。
- [样式与主题](/reference/styles)：`@style` 规则与选择器，`@theme` 的设计变量，亮 / 暗主题和 `var(Name)`。
- [桌面内置套件](/reference/builtin)：快捷键、右键菜单、`Dialog`、`Toast`、`AsyncCommand`、表单校验字段，无障碍与本地化。

## 工具与项目

- [诊断](/reference/diagnostics)：`ARZ0001`–`ARZ0019` 的编号、含义和例子。
- [IDE 支持](/reference/ide)：语言服务、VS Code / Visual Studio 扩展、补全、重构、调试和语言服务器的用法。
- [热重载](/reference/hot-reload)：`dotnet watch` 下改 `.arazor` 存盘，状态和窗口怎么变。
- [架构](/reference/architecture)：解析 → 生成 → 编译的流水线，运行时各层，和 Jazor 的对应。
- [三方 UI 库支持](/reference/third-party)：Semi.Avalonia、TKCode.Arc 和自定义控件的用法。
- [已知限制与路线图](/reference/limitations)：平台支持、还不能做什么、以后打算做什么。

## 构建与安装

- [NativeAOT](/guide/native-aot)：发布体积、计时、裁剪和 JSON 源生成。
- [真实窗口的验证](/guide/real-window)：`--check-window` 在真实桌面上的检查。
- [打包](/guide/packaging)：发布包、平台产物和 CI。
- [接入自己的项目](/guide/existing-project)：在已有 Avalonia 或 .NET 工程里加 Arazor。

## 示例与更新

- [Cookbook](/cookbook/)：按任务找的最短可复制做法。
- [模板](/guide/templates)：`arazor`、`arazor-app`、`arazor-form` 和 `arazor-tests`。
- [samples](https://github.com/lesliebeijing/Arazor/tree/main/samples)：八个完整应用及其测试。
- [更新记录](https://github.com/lesliebeijing/Arazor/blob/main/docs/whats-new.md)：每个版本改了什么。

本站的 `razor` 和 `csharp` 代码块由 `DocumentationTests` 交给 Arazor 生成器和 C# 编译器校验；完整说明见仓库的 [`tests/Arazor.Tests/DocumentationTests.cs`](https://github.com/lesliebeijing/Arazor/blob/main/tests/Arazor.Tests/DocumentationTests.cs)。
