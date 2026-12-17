# FlowDeck × Arazor 试水复盘

- 日期：2026-12-16（Asia/Shanghai）
- 范围：FlowDeck M0–M5（独立示例，不含 Arazor 仓库其他改动）
- 代码位置：`samples/FlowDeck`
- 技术栈：.NET 10、Arazor 仓库当前源码、Avalonia 12.2.1、Fluent 主题
- 依据：[SPEC.md](SPEC.md)、[RECORD.md](RECORD.md)、最终构建/测试/发布结果、headless 性能探针

> 先说结论：本轮没有发现需要修改 `src/` 的 Arazor 运行时或生成器 bug。43 个 FlowDeck 测试、Arazor 仓库 549 个测试、NativeAOT 发布和启动都通过。
> 但这不等于“Arazor 没有问题”：这次最有价值的产出是把一个新的真实交互场景变成了一套回归资产，并暴露了两个框架文档/类型交互上的缺口。

## 1. 结论先行

- **M0–M5 全部完成**。应用代码 12 个源文件、2063 行，其中 `.arazor` 文件 1198 行；测试 16 个文件、1478 行、43 个测试。
- **最终验证**：`dotnet build samples/FlowDeck/FlowDeck.csproj` 0 警告 0 错误；FlowDeck 测试 43/43；Arazor 仓库测试 549/549。
- **NativeAOT**：发布成功，原生可执行文件约 17 MB，用独立数据文件启动后存活 3 秒。
- **性能探针**（本机 Debug/headless/macOS arm64，3 列 × 80 张卡片）：240 张卡片加载渲染 74 ms、创建 240 个卡片控件；过滤到 1 张 12 ms；在 80 张卡片的列中移动一张 29 ms。
- **没有 ARZ 诊断，没有运行时槽位异常**。编译失败只有 5 次、7 条 C# 诊断，全部是应用作者对 Avalonia API/类型转换的使用问题，不是 Arazor 错误。
- **Arazor 生成器和运行时本次不需要改**。新的验证面：指针捕获与拖拽、`InputHitTest` 落点计算、多层键控列表、动态看板页签、右键菜单 C# 构造、`@ref` 与 `@bind` 同时使用、窗口级快捷键、弹窗焦点与 Esc、撤销/重做。
- **最重要的发现**：`@foreach` 的 `@key` 只有在 key **和行数据都相等**时才复用行。用不可变 record 整体替换状态时，外层 record 的嵌套集合变化会让外层行和其中的子行一起重建。我们把它写进了根 README 和 skill，并改用按卡片 Id 恢复焦点。
- **次重要发现**：带 `@` 的条件表达式是普通 C# 表达式，`Foreground="@(flag ? "#..." : "#...")"` 的 `string` 不参与画刷字面量转换，会报 `CS0029`。已补进文档。
- **skill 主观评分 8.5/10**，AI 自评整体 8.5/10。主要短板不是语法，而是已知框架交互边界、测试配方和原生交互验收。

## 2. 时间与规模

时间按工具时间戳粗计，不把同一轮里的长时间分析拆成精确秒数；没有记录逐次工具调用耗时。

| 阶段 | 时间（约） | 结果 |
|---|---|---|
| M0 工程 | 22:50–22:51 | 工程、窗口、测试冒烟通过 |
| M1 数据与只读看板 | 22:51–22:53 | 模型、纯函数、只读键控看板 |
| M2 编辑与持久化 | 22:53–22:56 | 弹窗、CRUD、异步加载与原子保存、恢复与失败测试 |
| M3 拖拽与键盘 | 22:56–22:59 | 指针拖拽/落点/取消、键盘移动、焦点恢复 |
| M4 撤销/搜索/自动保存 | 22:59–23:02 | 撤销重做、搜索、防抖、快捷键 |
| M5 多板与收尾 | 23:02–23:10 | 多看板、上下文菜单、性能、AOT、截图、文档、复盘 |

- M0–M5 粗计约 **20 分钟**。
- 应用源文件（不含测试）：`.arazor` 1198 行，C# 865 行，合计 **2063 行**；其中 `MainView.arazor` 1004 行。
- 测试：16 个 `.cs` 文件、**1478 行**、**43 个测试**。

## 3. 构建、测试与修复

### 3.1 编译失败

共 **5 次失败的构建、7 条去重诊断**，没有 ARZ 诊断，也没有运行时异常。

| 阶段 | 工程 | 诊断 | 原因与修复 |
|---|---|---:|---|
| M1 | FlowDeck | 2 × `CS1501` | `IReadOnlyList<T>` 没有 `CopyTo(array, index)` 重载；改用 `for` 复制 |
| M2 | FlowDeck | 1 × `CS0029` | 条件表达式返回 `string` 绑定 `Foreground`；改为 `[Derived] IBrush` |
| M2 | FlowDeck.Tests | `CS0246`、`CS1061` | 测试帮助类缺少 `using Avalonia`，`Point` 和 `TranslatePoint` 不可见 |
| M3 | FlowDeck | 1 × `CS0246` | Avalonia 移动事件参数是 `PointerEventArgs`，没有 `PointerMovedEventArgs` |
| M3 | FlowDeck | 1 × `CS1061` | `Point - Point` 没有 `.Length`；改用手算平方距离 |

另外出现过 13 条 xUnit 分析器警告（10 × `xUnit1051`、3 × `xUnit2029`），全部通过传取消令牌和改用 `Assert.DoesNotContain` 消除。

### 3.2 测试失败与发现

首轮或中途失败的测试用例共 **8 个**，最终全部修复；失败集中在测试预期和应用层交互细节，不是 Arazor 运行时错误。

| 阶段 | 现象 | 结论 |
|---|---|---|
| M1 | 2 个失败：一个测试断言写错；一个假设“整棵工作区替换后同列 `@key` 卡片仍复用” | 后一个暴露了关键的键控行复用条件，见第 4 节；测试改为检查未变化列里的卡片行 |
| M2 | 2 个失败：确认文案断言写错；未知版本错误文案不够具体 | 把底层异常消息放进“数据文件损坏”的备份提示 |
| M3 | 3 个失败：跨列索引预期写错；用子 `Border.IsVisible` 检查浮层而实际隐藏的是外层 `Canvas` | 测试改为 `IsEffectivelyVisible`；修正索引语义 |
| M4 | 1 个失败：过滤测试把目标列原有卡片断言为空 | 修正测试；另外发现并修复“过滤时拖拽被当成点击编辑”的应用层问题（`_pressMoved`） |
| M5 | 没有失败用例；新增测试首轮全部通过 | 3 条 xUnit 警告修正 |

### 3.3 最终验证

- `dotnet build samples/FlowDeck/FlowDeck.csproj`：0 警告、0 错误。
- `dotnet test samples/FlowDeck/tests/FlowDeck.Tests/FlowDeck.Tests.csproj`：**43/43** 通过，约 16 秒。
- `dotnet test tests/Arazor.Tests`：**549/549** 通过，约 19 秒。
- NativeAOT：`dotnet publish samples/FlowDeck/FlowDeck.csproj -c Release -r osx-arm64 --self-contained true -p:PublishAot=true` 成功，17 MB，启动存活 3 秒。
- 截图测试生成 1280×800 [Screenshot.png](Screenshot.png)，人工检查了标题、页签、列、卡片、搜索框和状态栏。
- 240 张卡片的性能探针结果见第 1 节；这组数字是单机、Debug、headless，不是正式 benchmark。

## 4. Arazor 发现与反馈

### 4.1 [文档/交互] 键控行复用要求 key 和行数据都相等

这是本轮最重要的发现，也是唯一改变了我们应用架构的框架细节。

`ForEachSlot` 在复用已有行时同时检查：

1. `@key` 相等；
2. 行数据对象 `Equals` 相等。

FlowDeck 的工作区是不可变 record 树。移动或编辑一张卡片会替换所在的列 record，列里的 `Cards` 列表引用变了，列 record 就不再相等。于是列行重建，列内部的卡片行也随之重建；即使卡片自己的 `@key` 没变。

最小形状：

```razor
@foreach (var column in _workspace.Boards[0].Columns) {
    <Border @key="column.Id">
        @foreach (var card in column.Cards) {
            <Border @key="card.Id" ... />
        }
    </Border>
}
```

把 `_workspace` 替换为内部集合变化的新不可变 record 后，外层监听列和内层卡片都会重建。测试
[BoardRenderTests.A_keyed_card_row_survives_a_change_in_another_column](tests/FlowDeck.Tests/BoardRenderTests.cs)
确认了边界：未变化的列仍保留自己的卡片行，变化列则重建。

**影响**

- 不可变整体替换的状态设计仍然可用，但不能假设“key 不变控件就一定保留”；
- 焦点、滚动或临时视觉状态不能只依赖控件实例存活，需要按业务 Id 重新定位；
- 想要子行控件复用，应让对应行的数据对象保持相等，例如用 `ReactiveList.Move`、原地修改或稳定子对象，而不是每次都重建外层 record。

**已做的反馈**

- 根 [README.md](../../README.md) 的 `@foreach` 一节补上这条条件，说明了不可变 record 场景；
- 根 [.agents/skills/arazor/SKILL.md](../../.agents/skills/arazor/SKILL.md) 与 FlowDeck 的 skill 副本同步；
- 我们**没有**修改 Arazor 生成器去“按 key 强制复用”。生成的行绑定闭包捕获行数据局部变量，换行数据需要重建行内绑定；贸然复用可能引入更难定位的错误。

**建议**

- 在 skill/README 中继续保留这条说明，并可在性能/响应式章节加一个正反例；
- 如果未来要支持“key 相同但行数据换成新实例”的复用，需要把行内绑定的数据引用改成可更新的单元，并补 `ForEachSlot` 回归测试，不适合作为一次小修。

### 4.2 [类型] 条件表达式不参与字面量画刷转换

`Foreground="@(Active ? "#38BDF8" : "#94A3B8")"` 会报 `CS0029`：条件表达式是 `string`，不会走字面量的画刷转换。

我们改为 `[Derived] IBrush` 属性，并在根 README 的属性字面量一节和根 skill 里补充了说明。这属于有意的类型严格性，不是 bug，但对写惯了 XAML 类型转换器的人很容易踩到。

### 4.3 [标记能力] ContextMenu/Flyout 仍用 C# 构造

卡片右键菜单通过：

```csharp
private ContextMenu CardMenu(Guid columnId, Guid cardId)
{
    var edit = new MenuItem { Header = "编辑" };
    // ...
    var menu = new ContextMenu();
    menu.Items.Add(edit);
    return menu;
}
```

再在标记里写 `ContextMenu="@CardMenu(column.Id, card.Id)"`。这在 Arazor 和 headless 测试里都能工作，菜单项回调也与鼠标/键盘走同一组方法。

限制是真实存在的：菜单只能在 C# 中构造；这已经写在 README，本轮补进了 skill。测试直接触发菜单项回调，真实 popup 打开未自动化。

### 4.4 正向验证

这一轮确认了以下 Arazor 能力在实际应用里稳定工作：

- 指针捕获、`PointerMoved`/`PointerReleased`/`PointerCaptureLost` 事件和 headless 鼠标模拟；
- 用 `InputHitTest` + 视觉树找目标列，用 `Canvas.Left`/`Canvas.Top` 做拖拽浮层和插入线；
- 多层嵌套键控 `@foreach`、过滤后动态增删、列/看板行重建；
- 动态看板页签和当前看板 `[State]` 切换；
- 三个弹窗的 `@autofocus`、Tab 循环、Esc、键盘控制；
- `@ref` 和 `@bind-Text` 放在同一个 `TextBox` 上、程序化修改文本后的绑定回流；
- `[State]` 的 `IBrush` 派生属性、`IsEnabled` 条件绑定；
- 窗口级快捷键对卡片焦点生效，同时在文本框焦点时让出 `Ctrl/Cmd+Z`；
- C# 构造 `ContextMenu` 赋给卡片的 `ContextMenu` 属性。
- 现有 Arazor 测试 549 个保持通过，说明本轮没有引入仓库回归。

## 5. skill 的作用与差距

**评分：8.5/10。**

skill 在组件划分、弹窗、回调、窗口级事件、`@bind`、源生成 JSON、AOT 和 headless 测试骨架方面仍然非常有用；FlowDeck 的 `.arazor` 没有产生任何 ARZ 诊断，组件和事件模型基本一次写对。

这次通过实际项目补上的差距：

- 键控行复用要求 key 和行数据都相等（已补 README 和 skill）；
- 条件表达式返回 `string` 不能绑定 `IBrush`（已补 README 和 skill）；
- `ContextMenu`/`Flyout` 没有标记写法，需要 C# 构造（skill 已补）；
- headless 下可以用鼠标按下/移动/抬起和指针捕获测试拖拽（skill 已补测试提示，FlowDeck 提供完整示例）。

仍然缺少或需要后续补充的：

- 指针捕获丢失、窗口失焦、跨窗口拖拽的测试配方；
- 右键菜单 popup 真实打开、IME、无障碍读屏的验收方法；
- 异步加载态（在测试中稳定停留）和保存防抖精确调用的测试方式；
- 大列表虚拟化与拖拽同时存在时的模式；
- 多窗口、系统级输入自动化和 Windows/Linux 真实验证。

## 6. AI 写 Arazor 的自评

| 维度 | 评价 | 说明 |
|---|---|---|
| Arazor 语法与组件化 | 9/10 | 组件、插槽、回调、绑定、弹窗、`@ref` 基本一次成功；没有 ARZ 诊断 |
| 交互与 Avalonia 集成 | 8.5/10 | 拖拽和键盘交互完整；上下文菜单 popup、自动滚动、原生验收仍是空白 |
| 响应式状态与生命周期 | 8.5/10 | 不可变整体替换避免了对象属性通知陷阱；但键控复用条件需要专门学习 |
| 测试与验证意识 | 8.5/10 | 43 个 headless 测试、性能探针和 AOT；加载态/捕获丢失/popup 仍未自动化 |
| 自主交付能力 | 8.5/10 | 从 SPEC 到 M0–M5、文档、复盘完整交付；原生交互仍有验证盲区 |
| **整体** | **8.5/10** | 能独立完成真实可用应用，但需要测试与人工验收兜底 |

一句话：**Arazor 在交互密集、异步保存、多视图看板这类真实应用上没有出现新的框架级缺陷；真正需要补的是已知交互规则的文档、以及更细的桌面验收工具。**

## 7. 尚未覆盖、下一步建议

未自动化或未实现：

- 右键菜单 popup 的真实 right-click 打开与键盘菜单导航；
- 指针捕获丢失（窗口失焦、系统打断）和拖拽自动滚动；
- 加载态的稳定停留测试、保存防抖的精确调用次数测试；
- Windows/Linux 真实桌面，以及真实鼠标/键盘/输入法；
- 多窗口、动画/Transitions、自定义绘制、触摸、外部文件拖入；
- 1000+ 张卡片的真实性能、持续高频更新和跨线程压力。

建议下一步：

1. 再做一个以**异步/流式/高频更新**为主的项目（例如日志跟随器），补上 FlowDeck 没覆盖的异步生命周期、取消、背压和大量增量更新；
2. 或做一个**自定义绘制 + 多窗口**的小工具，验证 Skia/Avalonia 互操作和窗口生命周期；
3. 在 Arazor 仓库里把 FlowDeck 的拖拽/焦点/菜单用例保留为示例回归资产，并在 Windows/Linux 上跑同一套 headless 测试；
4. 继续在 skill 中积累“不可变快照 + 键控行”这类真实项目才暴露的规则。

## 8. 产物清单

- [SPEC.md](SPEC.md)：产品、数据、交互、架构和 M0–M5 验收
- [RECORD.md](RECORD.md)：每个阶段的构建/测试、失败、Arazor 发现、设计决定
- [README.md](README.md)：功能、运行、快捷键、性能、工程结构、已知限制
- [AGENTS.md](AGENTS.md)：后续编码代理的工作约定
- [Screenshot.png](Screenshot.png)：1280×800 主界面截图
- [tests/FlowDeck.Tests](tests/FlowDeck.Tests)：43 个 headless/模型测试
- 根 [README.md](../../README.md) 和 [skill](../../.agents/skills/arazor/SKILL.md)：补充 FlowDeck 示例链接、键控行复用条件、条件画刷绑定和右键菜单/指针测试说明
- `src/` 无修改；本轮没有提交、rebase 或推送
