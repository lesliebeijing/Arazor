# 参考索引

这一页是 Arazor 能力的索引；逐项说明、边界和完整示例在
[GitHub 上的 README](https://github.com/lesliebeijing/Arazor/blob/main/README.md) 里持续维护。

## 一个文件是什么

| 文件 | 是什么 |
|---|---|
| 有根元素的 `.arazor` | 一个组件类，类名来自文件名，命名空间来自 `RootNamespace` + 文件夹或 `@namespace` |
| 只有 `@code` 的 `.arazor` | 一个 store：没有视图的响应式类，可以脱离窗口测试 |
| 只有 `@style` / `@theme` 的 `.arazor` | 一个样式表：加到窗口或应用的 `Styles` 上 |

## 语言

- **标记**：单个根元素；`@if` / `@switch` / `@foreach`（带 `@key`）；文本与 `@表达式` 混排；`TextBlock` 的内联元素。
- **响应式**：`[State]`、`[Param]`、`[Derived]`、`[Effect]`（同步、异步、可返回 `IDisposable`）、`[Provide]` / `[Context]`、`ReactiveList<T>`。
  `Rx.Batch`、`Rx.Untracked`、`Scope.CancellationToken` 和 `Rx.OnError` 是它的几个开关。
- **属性**：字面量按真实类型在编译期转换（`Thickness`、画刷、枚举、数值、`GridLength` 等）；`@表达式` 是 effect；
  `@onEvent` 是事件；`@bind-X` 是双向绑定，两边类型不同时在编译期转换，支持 `@bind:format` / `@bind:converter` / `@bind:after`。
- **组件与组合**：`[Param]`、`[Provide]`/`[Context]`、`@slot` 插槽、`Template<T>` 的 `@slot` + `@template`、组件上的 `@bind`、`@inherits` / `@implements`、`@typeparam`（含 `where` 约束）。
- **列表**：`@foreach` 的 keyed 复用；`@template` 只给可视区建行，行根可写 `@key`，`ArazorRuntime.MaxKeptRows` 可以限制留多少行；`RowList` 用于点一下报一行的场景。
- **样式**：`@style` 规则按类型（含子类）、类名、伪类、`Name`、`@child`、`@template`、`@when` 选择；`@theme` 定义亮 / 暗设计变量，写 `var(Name)` 读取。
- **桌面工具**：`[Shortcut("Ctrl+S")]`、标记里的 `<ContextMenu>`、`Dialog` 服务、`Toast`、`AsyncCommand`、`ValidationField<T>`。

## 诊断

`ARZ0001`–`ARZ0019` 的编号、说明和何时发警告见
[完整参考的诊断表](https://github.com/lesliebeijing/Arazor/blob/main/README.md#诊断)。

## IDE 与工具

- 语言服务（LSP）：诊断、悬停、跳转定义（包括反编译的程序集）、查找引用、重命名、补全、代码操作、格式化。
- `@code` 与表达式里的 C#：悬停、签名帮助、大纲、跨工程定义 / 引用；`override` 与命名参数补全。
- 热重载：`dotnet watch`（Debug）；`Rx.EffectLog` / `Rx.Explain` / `EffectTrace` / `DevTools.Show(window)` 看 effect 为什么重跑。

## 从 NuGet 安装

```xml
<ItemGroup>
  <PackageReference Include="Arazor" Version="0.8.0" />
</ItemGroup>
```

版本以 [NuGet](https://www.nuget.org/packages/Arazor) 和 [Releases](https://github.com/lesliebeijing/Arazor/releases) 为准。
测试辅助在 `Arazor.Testing`，模板在 `Arazor.Templates`，编辑器客户端在 `Arazor.LanguageClient`。
