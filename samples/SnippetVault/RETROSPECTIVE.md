# Snippet Vault × Arazor 试水复盘

- 日期：2026-12-15（Asia/Shanghai）
- 范围：Snippet Vault M0–M5（独立应用），不含本复盘本身的编写
- 代码位置：`/Users/lesliefang/Desktop/SnippetVault`
- 技术栈：.NET 10、Arazor 0.5.0、Avalonia 12.2.1、Fluent
- 数据来源：本次 DSH 会话的轮次边界与命令输出、工程文件时间戳、最终构建/测试结果
- 相关文档：[README.md](./README.md)、[SPEC.md](./SPEC.md)、[AGENTS.md](./AGENTS.md)

> 发布后注：Arazor 0.6.1 已修复本文记录的两个 P0 槽位问题，README 与 skill 中的 P1/P2 建议也已落地；示例工程已升级到 0.6.1，标签列表恢复了动态 `@if` 分支 + `@key`，片段列表保留 `@template` 虚拟化。以下内容保留当时的 0.5.0 记录。

> 说明：时间按“轮次开始 → 轮次结束”统计，包含模型思考和工具执行，不包含轮次之间用户离开的时间。
> “实现轮次”指 M0/M1 与 M2–M5 两轮；“选型/规划”指提出 Snippet Vault 与制定 spec 的两轮。

## 1. 结论先行

- **M0–M5 已全部完成**：1,243 行应用代码（其中 805 行 `.arazor`，11 个源文件）、728 行测试代码、18 个 headless 测试，最终 `dotnet build` 0 警告 0 错误。
- **实现用时 35 分 24 秒**：M0/M1 10 分 23 秒，M2–M5 25 分 01 秒。若算上选型与规划轮次，共 39 分 11 秒。
- **编译器失败 4 次、去重后 8 条错误诊断**：应用工程 2 次失败 / 3 条，测试与临时探针 2 次失败 / 5 条。全部在同轮内修复；最终 0 警告 0 错误。
- **测试迭代**：40 次测试结果摘要中 29 次通过、11 次失败（失败含同一问题反复调试；累计失败用例 18 次）。最终 18/18 通过。
- **发现两个 Arazor 0.5.0 运行时行协调问题**，均会抛 `ArgumentOutOfRangeException`，都不是编译期能发现的。当前只在 SnippetVault 中做了结构规避，**Arazor 仓库本身没有改动**。
- **skill 的作用很明显**：Arazor 语法、组件拆分、参数/回调/插槽、`@template` 的基本写法都被正确指导；主要缺口是运行时陷阱、测试配方和 AOT 配方。主观评分：**8/10**。
- **AI 写 Arazor 的表现**：能独立交付一个真实的中等复杂度桌面应用，但必须靠测试驱动和运行时迭代；Arazor 语法和组件化较强，响应式语义和 Avalonia 控件集成仍需反复验证。主观评分：**8/10**。
- **正向信号**：`@template` 性能收益非常明显；NativeAOT 发布成功并可启动；Arazor 组件模型、回调和插槽实际写起来顺；ARZ 错误信息可读。

## 2. 时间统计

| 阶段 | 轮次 | 开始 | 结束 | 轮次时长 |
|---|---:|---|---|---:|
| 选型讨论：推荐 Snippet Vault | 11 | 17:43:15 | 17:44:19 | 1 分 04 秒 |
| 设计 spec | 12 | 17:49:35 | 17:52:18 | 2 分 43 秒 |
| M0/M1 实装 | 13 | 17:55:48 | 18:06:11 | 10 分 23 秒 |
| M2–M5 实装 | 14 | 18:52:32 | 19:17:33 | 25 分 01 秒 |

- **M0–M5 实装合计：35 分 24 秒**
- **含选型/规划：39 分 11 秒**
- **M0 开始到 M5 结束的墙钟时间：81 分 45 秒**（17:55:48–19:17:33）
  - 中间 M1 结束（18:06:11）到 M2 开始（18:52:32）有 **46 分 21 秒**没有文件改动，不计入轮次时长。
- **从首次提出 Snippet Vault 到 M5 结束的墙钟时间：94 分 18 秒**（17:43:15–19:17:33）
- 工程文件时间与轮次基本吻合：最早源文件 17:57:48，最终 AOT 产物 19:16:58。

> 会话级参考（**包含此前 Arazor 文档、AGENTS、skill 工作，不是本项目单独口径**）：整个 DSH 会话共有 15 轮、436 个 step，模型推理累计约 54 分 25 秒，工具执行约 9 分 41 秒，输出 token 709,512。

## 3. 编译与测试

### 3.1 编译失败

统计的是“导致构建失败的调用”和“去重后的编译器诊断”；MSBuild 在错误汇总里重复打印同一诊断，没有重复计数。

| 轮次 | 工程 | 诊断数 | 错误 | 原因/修复 |
|---|---|---:|---|---|
| turn 13（M1） | SnippetVault 应用 | 2 | `CS1061`、`CS0103` | 缺少 `Avalonia.Input.Platform` 的 using，导致 `IClipboard.SetTextAsync` 扩展不可见；引用了不存在的 `StatusMessage`。补 using、改成已有状态字段后通过 |
| turn 13（M1） | 临时测试工程 | 3 | 3 × `CS0103` | 测试诊断代码缺少 `using System.Reflection`，`BindingFlags` 不可见。补 using 后通过 |
| turn 14（M5） | SnippetVault 应用 | 1 | `ARZ0007` | 给 `ListBox` 写 `SelectionMode="None"`，Avalonia 12 的枚举只有 `Single/Multiple/Toggle/AlwaysSelected`。改为 `Single` 并自行管理选中状态 |
| turn 14（M5） | 临时测试探针 | 2 | 2 × `CS0117` | `PhysicalKey.Down` 不存在，应为 `PhysicalKey.ArrowDown` |

- **合计：4 次编译失败、8 条去重诊断**。
  - 应用工程：2 次失败、3 条诊断。
  - 测试/临时探针：2 次失败、5 条诊断。
- 应用工程最终 0 警告 0 错误；NativeAOT 发布无警告无错误。
- 永久测试工程首次构建有 2 条 xUnit 分析器警告（`xUnit2031`、`xUnit2017`），改成对应断言重载后消除，最终无警告。
- 没有编译错误与 Arazor 语法本身直接相关；唯一一条 Arazor 诊断 `ARZ0007` 是 Avalonia 枚举值误用，且诊断信息足够清楚（列出了可用成员）。

### 3.2 测试与运行时问题时间线

40 次测试结果摘要中：29 次通过、11 次失败；失败摘要累计包含 18 个失败用例（同一问题多次重跑会重复计数）。主要失败根因如下：

| 阶段 | 现象 | 根因/处理 |
|---|---|---|
| M1 | 删除后集合仍非空，`IsDirty` 一直为真；3 次失败运行 | Arazor 响应式错误：`IsDirty` 通过一个返回同一对象引用的缓存 `[Derived]` 读取选中项，属性变化没有让下游失效。改为直接在 `ReactiveList<Snippet>` 上读取选中项 |
| M2 | M1 旧测试 2 个失败；3 次失败运行 | 产品行为已从“状态栏阻止切换”改为“确认弹窗”，旧测试预期需要更新。属于测试适配，不是回归 |
| M2 | 过滤测试找错按钮；1 次失败运行 | 测试把标签按钮写成了 `"C#  2"`，实际标签是 `"one  2"`。属于测试定位错误，修正后继续暴露下一个问题 |
| M2 | 过滤测试抛 `ArgumentOutOfRangeException`；2 次失败运行 | Arazor 0.5.0 带 `@key` 的过滤列表在行数增加、需要在已有行前后插入新行时崩溃。去掉 `@key` 后通过 |
| M4 | 给侧栏加上导入/导出按钮后，首次保存即抛同类异常；2 次失败运行、每次 3 个失败用例 | 标签 `@foreach` 首次创建在一个新出现的 `@if` 分支里时崩溃。改为循环从一开始就挂载，用 `IsVisible` 切换显示 |
| M5 | 没有测试失败，但截图检查发现原生的 `ListBox` 选中样式与行按钮选中不一致；键盘方向键还会产生“幽灵选中” | 最终把 `ListBox` 只当作虚拟化宿主：`SelectedItem` 不作为状态；行按钮负责鼠标选择，键盘选择变化先清空原生选中再走同一 `Select` 确认流程 |

> 这些失败不是“编译错误”，但它们是本次试水里真正有价值的反馈：两个 Arazor 运行时问题如果没有 headless UI 测试，很容易带进交付版本。

### 3.3 最终验证

- `dotnet build`：0 警告、0 错误。
- `dotnet test tests/SnippetVault.Tests/SnippetVault.Tests.csproj`：18 个测试全部通过。
- 2000 条数据下模板虚拟化测试：列表只创建可视区行控件（测试断言 1–50 行，实测 8 行）。
- NativeAOT：`dotnet publish SnippetVault.csproj -c Release -r osx-arm64 --self-contained true -p:PublishAot=true` 成功，生成约 17 MB 的原生可执行文件；启动冒烟运行 5 秒存活。
- 未自动化的部分：原生文件选择器的实际点击、剪贴板内容的回读。存储流、导入合并、导出内容和错误路径已通过服务层与测试用入口覆盖。

## 4. skill 的作用与差距

### 4.1 实际帮到了什么

arazor skill 在本会话中于 turn 9、12、14 被加载。SnippetVault 阶段的规划轮（turn 12）和 M2–M5 开始轮（turn 14）明确加载；M0/M1 轮（turn 13）沿用此前上下文。

有效覆盖的部分：

- 一个 `.arazor` 一个组件、单根元素、`@code`、命名空间和默认 using；
- `[State]`、`[Derived]`、`[Effect]` 的基本分工；
- `ReactiveList<T>` 用于变化集合、`ReactiveObject` 通知的实际边界；
- `[Param]` + 委托回调 + `Func<Control>?` 插槽，不能用 `@bind` 绑组件参数；
- `@if`/`@foreach` 以及 `@template` 的行模板约束；
- 没有 XAML、没有 Blazor 风格（RenderFragment、`@page`、`@inject` 等）。

结果：

- 805 行 `.arazor` 只产生 **1 条 Arazor 编译器诊断**（还是枚举误用，不是语法/绑定问题）；
- 组件拆分、插槽、回调、自定义样式类基本一次写对；
- AI 没有引入 XAML、WebView、MVVM 框架或路由。

### 4.2 需要补的 gap

1. **缓存对象 `[Derived]` 的失效陷阱（已在实际开发中踩到）**
   - 当 `IsDirty` 通过“返回选中对象”的 `[Derived]` 读取对象属性时，对象引用不变，下游派生不会失效。
   - 建议把本次的可复用规则写进 skill：依赖条目属性的派生值必须直接从 `ReactiveList<T>` 读取条目，不要经由返回同一对象引用的缓存派生值。
   - 这是 M1 的误导性 bug，测试发现后已修复，但 skill 没有提前警告。

2. **`@foreach` + `@key` 的运行时边界**
   - skill 建议 `@foreach` 使用 `@key`，但在 Arazor 0.5.0 的过滤列表行插入场景会崩溃。
   - 修复前应在 skill 中标明已知问题和规避方式，或直接说明“过滤列表暂时不要用 @key”。（见第 6 节）

3. **动态 `@if` 分支中的 `@foreach`**
   - skill 没有提到“循环第一次创建在稍后才出现的分支”可能触发槽位初始化异常。
   - 建议提醒：列表循环从挂载起一直存在，用 `IsVisible` 控制；等修复后再恢复分支写法。

4. **`ListBox` + `@template` 的选中、视觉和无 `SelectionMode=None`**
   - Avalonia 12 没有 `None`；把 ListBox 当纯虚拟化宿主、行内按钮负责选择时有若干细节。
   - 建议补充“自定义行按钮的虚拟化列表”参考实现，以及原生选中样式/键盘导航的处理。

5. **测试配方**
   - skill 目前更偏语言和组件本身，缺少可复制的 Arazor Headless 测试工程模板：包版本、`AvaloniaTestApplication`、`UseHeadless+UseSkia`、测试进程的临时数据目录、暂停并行以避免环境变量互相污染等。
   - 本次先生成临时测试工程，再提升为永久工程；如果模板就有，会省不少时间。

6. **NativeAOT 配方**
   - 本次实测成功：`dotnet publish ... -p:PublishAot=true`，配合 `System.Text.Json` 源生成上下文即可。
   - 建议把这套发布和验证步骤写进 README/skill，否则 AI 可能默认采用反射序列化，错过 AOT 机会。

7. **常见 using / Avalonia API 提示**
   - 剪贴板扩展需要 `@using Avalonia.Input.Platform`；
   - 文件选择器需要 `@using Avalonia.Platform.Storage`；
   - `@template` 在 Grid 的 `*` 行里、由布局约束高度时也能工作；skill 里“需要有确定高度”可补充为“布局给出确定的可用高度即可”。

### 4.3 skill 评价

**8/10。**
它是一个很有效的语法/架构入门，让 AI 避开了大量 Blazor/XAML 误用；但在“真实应用可靠性”上，需要更积极地列出已知运行时陷阱和可复制的测试/AOT 配方。本次发现的两个 Arazor 运行时 bug 一旦写入 skill 的“已知限制”，会立刻降低后续 AI 试错成本。

## 5. AI 写 Arazor 的表现

### 5.1 规模与工作方式

- 应用代码：11 个源文件、1,243 行，其中 `.arazor` 805 行。
- 测试代码：728 行、18 个测试。
- M0–M5 两轮内：270 个 step、276 次工具调用；其中 `bash` 181 次、`apply_patch` 75 次。
- 最终成果：18/18 测试通过、NativeAOT 成功、README/SPEC/AGENTS 与实际行为同步。

工作方式上的优点：

- 先按里程碑拆分，再把临时验证工程提升成正式测试工程；
- 遇到 Arazor 运行时异常会去读 `ForEachSlot` 相关源码、用最小测试定位，而不是直接绕过；
- 实测 1000/3000 条列表性能后，才决定从 `@foreach` 迁到 `ListBox` + `@template`；
- 主动补测试、NativeAOT 发布和文档，最后对照 SPEC 校验了关键行为。

### 5.2 做得好的地方

- **Arazor 语法和组件化**：单根组件、`@code`、`[Param]`、回调、插槽、`@ref`、样式类、生命周期钩子等基本没有给 AI 制造障碍。
- **响应式模型**：`ReactiveList`、独立拖动草稿字段、`IsDirty` 直接读列表项等规则在修复后保持稳定。
- **性能判断**：没有停留在“@foreach 也能跑”，而是用数据证明 `@template` 的价值。
- **测试和安全**：未保存确认、删除确认、切换确认、损坏文件备份、保存失败路径都覆盖了；不只是 happy path。
- **范围控制**：没有引入 XAML、WebView、DI、路由或第三方 UI 框架。

### 5.3 还需要改进的地方

- **M1 的 `IsDirty` 语义 bug**：这是典型的 Arazor 响应式缓存对象陷阱，AI 在第一次实现时没有预判到；虽然有 skill，但这个细粒度规则不在 skill 里。修复后 AI 把它写进了 AGENTS/SPEC。
- **运行时迭代较多**：两个 Arazor 槽位异常、ListBox 键盘/视觉问题、一次错误的 `SelectionMode.None` 都让流程多走了几轮。编译器错误少，并不代表语义错误少。
- **临时测试自身的编译错误**：缺 `using System.Reflection`、写错 `PhysicalKey.Down`，属于工具性错误，虽然没有流入应用代码，但拖慢了验证。
- **原生 UI 无法自动验收**：文件选择器、剪贴板回读、原生对话框交互需要人工或平台级自动化；本报告只能靠 stream seam 和状态栏覆盖内部逻辑。
- **部分实现是“框架补丁式”的**：为了规避 Arazor 行协调问题，列表循环的结构被调整为 `ListBox` + `@template`、标签循环始终挂载。这是正确的工程规避，但不等同于框架修复。

### 5.4 主观评价

| 维度 | 评价 | 说明 |
|---|---|---|
| Arazor 语法与组件化 | 9/10 | 语法错误极少，组件/回调/插槽一次成功 |
| 响应式语义与运行时调试 | 7.5/10 | M1 踩坑，后续靠测试和读源码修复 |
| Avalonia 控件/UI 集成 | 7/10 | 文件选择器、ListBox 选中、键盘导航需要多轮试错 |
| 测试与验收意识 | 8.5/10 | headless 测试、截图、性能探针、AOT 冒烟都有 |
| 自主交付能力 | 8/10 | 能独立完成，但仍需测试和人工验收兜底 |
| **整体** | **8/10** | 比 demo 级明显更完整，但还不是零验收的工程代理 |

一句话：**AI 可以写 Arazor，而且能写出真实可用的应用；Arazor 语法本身对 AI 友好，真正需要补的是运行时语义、已知 bug 的书面化和测试/AOT 模板。**

## 6. 需要反馈并反哺到 Arazor 的问题

### 6.1 [P0] 带 `@key` 的过滤列表在插入行时崩溃

**触发场景**

- 组件用 `@foreach` 渲染一个过滤后的集合（本次是 `[Derived] List<Snippet>`），并给行根加 `@key`。
- 列表从“单行”恢复到“多行”，且需要在已有行前后插入新行时，抛：

```text
ArgumentOutOfRangeException: Index must be within the bounds of the List. (Parameter 'index')
  at System.Collections.Generic.List<T>.Insert(...)
  at Avalonia.Collections.AvaloniaList<T>.Insert(...)
  at Arazor.Runtime.ChildList.PanelChildList.Insert(...)
  at Arazor.Runtime.Slot.Insert(...)
  at Arazor.Runtime.ForEachSlot<T>.PutNewRowsIn(...)
  at Arazor.Runtime.ForEachSlot<T>.Apply(...)
  at Arazor.Runtime.ForEachSlot<T>.Place(...)
```

- 本次测试序列里，结论是：旧的单行会保留，新的行既有插在它前面、也有插在它后面的；无 `@key` 时同样的过滤序列可以通过。
- 相关应用代码后来已经改成 `ListBox` + `@template`，因此当前工程里没有原始复现；修改前临时测试中的失败序列可以参考上面的描述。

**当前规避**

- `TagSidebar` 的标签列表不再使用 `@key`；
- 主片段列表迁移到 `ListBox` + `@template`。

**建议**

- 给 `ForEachSlot` 增加一次“从 `[B]` 到 `[A,B,C]`，且已有键不变的插入”回归测试；重点检查 `PutNewRowsIn`、`followingAt`、`IndexBefore` 在有并列兄弟节点时的索引。
- 查明后恢复 skill 中 `@foreach` + `@key` 的常规建议，至少在过滤列表场景给出明确警告。

### 6.2 [P0/P1] 首次出现在动态 `@if` 分支中的 `@foreach` 初始化崩溃

**触发场景**

- 标签区的原始结构近似：

```razor
@if (Tags.Count == 0) {
    <TextBlock Text="暂无标签" />
} else {
    <StackPanel>
        @foreach (var tag in Tags) {
            <Button ... />
        }
    </StackPanel>
}
<StackPanel> <!-- 后面还有其他并列控件 -->
    <Button Content="导入" />
    <Button Content="导出" />
</StackPanel>
```

- 初始没有标签；第一次保存使 `Tags.Count` 从 0 变成 1，`@if` 的 else 分支首次创建，分支中的 `@foreach` 也开始初始化。
- 此时出现与 6.1 相同的 `ArgumentOutOfRangeException`，栈里能看到 `ForEachSlot<T>.Initialize → IfSlot.Update → PutNewRowsIn`。
- 在给侧栏加导入/导出按钮之前，同样形状的标签循环没有崩；加上后置兄弟控件后开始崩。因此复现用例建议同时保留后续兄弟控件。
- 后续改成“循环从一开始就挂载，外层用 `IsVisible` 切换显示”后稳定。

**建议**

- 增加“循环第一次位于一个稍后才成立的 `@if` 分支中，且该 `@if` 后面有兄弟控件”的测试。
- 检查 `IfSlot` 创建分支内容时，循环初始化对后继节点索引的计算。
- 在修复前，skill / README 可提醒应用作者：**不要把 `@foreach` 放进首次出现于生命后期的分支**，优先让循环常驻并用 `IsVisible` 控制。

### 6.3 [P1] 把 `ListBox` 当虚拟化宿主时的文档缺口

这不是 Arazor 的 bug，但会显著影响真实应用：

- Avalonia 12 的 `SelectionMode` 没有 `None`；
- 用 `ListBox` + `@template` 渲染自定义行按钮时，原生选中状态、键盘方向键和视觉高亮很容易和业务选中状态冲突；
- 本次最终采用：
  - `SelectionMode="Single"`；
  - 行按钮负责鼠标选择；
  - `ListBox.SelectionChanged` 只用来接收键盘选择，随后清空 `SelectedItem`，再走统一的 `Select` 确认流程；
  - `SelectedItem` 永远不是业务状态。
- 建议在 skill/README 增加一页“自定义行按钮的虚拟化列表”模式，或者提供一个 Arazor 侧的辅助方式，让列表可以虚拟化但不暴露原生选择。

### 6.4 [P1] skill 补充：缓存派生对象的失效规则

这是本次 M1 唯一一个语义级 Arazor 错误，建议原文写进 skill 的 Reactivity 段：

> 如果 `[Derived]` 依赖于某个条目的属性，必须直接从 `ReactiveList<T>` 读取条目；不要先通过另一个 `[Derived]` 返回同一个对象引用，再读取该对象的属性。引用不变时，下游派生值不会失效。

本次具体形式：

```csharp
[Derived] public Snippet? SelectedSnippet => ...; // 返回同一个对象引用

[Derived] public bool IsDirty
{
    get
    {
        var selected = SelectedSnippet; // 对象引用没变，属性变化不触发 IsDirty
        ...
    }
}
```

正确做法是在 `IsDirty` 内直接：

```csharp
var selected = _selectedId is Guid id
    ? Snippets.FirstOrDefault(item => item.Id == id)
    : null;
```

### 6.5 [P2] 文档/体验小点

- 剪贴板扩展需要 `@using Avalonia.Input.Platform`，否则 `IClipboard.SetTextAsync` 在编译期不可见；试水时先踩了这一点。建议在常用 API 表中明确。
- 文件选择器需要 `@using Avalonia.Platform.Storage`；建议给出 stream 方式的导入/导出示例。
- `@template` 放在 Grid 的 `*` 行中、靠布局获得确定高度时也能正常工作；“必须有确定高度”可以补充为“布局必须给出确定可用高度，不一定显式写 Height”。
- Arazor 可以鼓励应用作者把 headless 验证工程纳入仓库；本次先临时工程、后永久工程，如果模板自带会更快。

### 6.6 正向反馈：值得保持的部分

- **`@template` 收益显著**。本地 Debug headless 探针（非正式 benchmark）：
  - `@foreach`：1000 条约 679 ms 加载、3000 条约 1,543 ms，行控件 1000/3000 个；
  - `ListBox` + `@template`：1000 条约 90 ms、3000 条约 483 ms，视口只创建 8 行控件。
- **NativeAOT 成功**。`SnippetVault` 使用 Arazor 0.5.0 + Avalonia 12.2.1，在 macOS arm64 上按上面的命令发布成功；启动后的原生可执行文件运行正常。配合 `System.Text.Json` 源生成即可，不需要运行时反射序列化。
- **组件模型可靠**。`[Param]`、`@on...` 回调、默认插槽、`@ref`、样式类、生命周期钩子都按 skill 描述工作，没有出现需要改写成 XAML 的情况。
- **诊断友好**。`ARZ0007` 直接列出了枚举可用值；Arazor 编译错误次数少且可读。
- **AI 友好性**。一个此前没有为 Arazor 写过应用的人（AI）在 skill + 编译反馈下，35 分钟内完成了 M0–M5；真实应用的主要挑战集中在运行时边界，而不是语法学习。

### 6.7 建议的 Arazor 动作顺序

1. 修 6.1 和 6.2 的槽位行协调异常，并补回归测试；
2. 在修好前，先按 6.1/6.2 更新 skill 的“已知运行时陷阱”；
3. 补 6.4 的缓存派生对象规则；
4. 加 6.3 的 `ListBox` + `@template` 自定义行参考和 6.5 的 AOT/测试配方；
5. 把“带 `@key` 的过滤列表”从无条件的推荐改成有条件说明。

## 7. 附：可复现的最小骨架

### 7.1 带 `@key` 的过滤列表

```razor
<!-- 近似结构；关键点是源集合会从 [B] 变为 [A,B,C] -->
@foreach (var snippet in VisibleSnippets) {
    <Button @key="snippet.Id" ...>...</Button>
}
```

建议测试：同一个组件里先显示 `[B]`，再在一次状态变化后显示 `[A,B,C]`；断言控件顺序为 A、B、C，且已有 B 的控件/状态保留。

### 7.2 动态分支中的循环

```razor
@if (Items.Count == 0) {
    <TextBlock Text="empty" />
} else {
    <StackPanel>
        @foreach (var item in Items) {
            <Button ...>@item</Button>
        }
    </StackPanel>
}
<StackPanel>
    <Button Content="sibling after the branch" />
</StackPanel>
```

建议测试：初始 `Items.Count == 0`，在挂载后再让 `Items` 变为多个值；同时保留 `@if` 后面的兄弟内容。

## 8. 附：会话级指标

以下为整个 DSH 会话的累计值，**包含此前 Arazor 文档、AGENTS、skill 工作**，不是 SnippetVault 项目单独口径：

- 15 轮、436 个 step；
- 模型推理：54 分 25 秒；
- 工具执行：9 分 41 秒；
- 输出 token：709,512；
- skill 加载：turn 9、12、14。

## 9. 其他需要说明的事实

- Arazor 仓库本次没有修改；两个 Arazor 运行时问题和相应规避只记录在 SnippetVault 的 [SPEC.md](./SPEC.md) 和 [AGENTS.md](./AGENTS.md) 中。
- SnippetVault 尚未初始化为 Git 仓库，也未做提交。
- 原生文件选择器和真实剪贴板内容未做自动化点击/回读验收；这是当前验证的主要盲区。
- 本报告没有复现出 Arazor 上游仓库中的最小测试；第 7 节给出了建议的最小骨架，实际修复时仍需要在 `tests/Arazor.Tests` 中补正式回归用例。
