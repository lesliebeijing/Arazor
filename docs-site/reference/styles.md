# 样式与主题

## 样式

样式规则写在标记里。`@style` 块里的一条规则，就是一个带类名的标签加上它要设置的属性：属性名和属性值走和控件属性
一样的编译期检查（`ARZ0006` / `ARZ0007`），补全、悬停、跳转定义、查找引用、重命名也都有。

```razor
<Button Classes="primary" Content="Save" />

@style {
    <Button Classes="primary" Background="#2563EB" Foreground="White" Padding="16,6" CornerRadius="6" />
    <Button Classes="primary:pointerover" Background="#1D4ED8" />         @* 伪类接在类名后面 *@

    <Border Classes="card" Background="#1E293B">                        @* 嵌套：选的是它里面的控件 *@
        <TextBlock Classes="title" FontWeight="Bold" FontSize="16" />
        <StackPanel @child>                                               @* 只选直接子级 *@
            <TextBlock Classes="hint" Foreground="@(Muted)" />            @* 读到状态：变了这条规则就重建 *@
        </StackPanel>
    </Border>

    <TextBox Classes="boxed" @template>                                  @* 选控件模板里的部件 *@
        <Border Name="PART_BorderElement" Background="#F59E0B" />
    </TextBox>
}
```

| 规则里写的 | 选中的是什么 |
|---|---|
| 标签名 | 这个类型及其子类的控件：组件、`@using` 进来的三方控件一样可以。 `<Button>` 也选得到第三方的按钮子类、`RowList`。 |
| `Classes="a b"` | 带这些类名的。每一项是一个类；以 `:` 开头的项是伪类（`:pointerover` `:disabled` `:focus` …），也可以接在类名后面（`primary:pointerover`）。 |
| `Name="PART_X"` | 名字是这个的控件（模板里的部件通常这样选）。它是选择器的一部分，不是赋值。 |
| 嵌套的规则 | 外层规则选中的控件**里面**任意一层的。外层规则自己不设属性时只是个容器，不生成 `Style`。 |
| 外层规则上的 `@child` | 嵌套的规则选的是**直接**放在它选中的控件里的。不带值。 |
| 外层规则上的 `@template` | 嵌套的规则选的是它选中的控件的**模板里**的部件。不带值。 |
| 规则上的 `@when="属性=值"` | 再按一个属性的值选，例如 `@when="IsEnabled=false"`（值按属性类型在编译期读，属性要带 `XxxProperty`）。`|` 连接几个条件表示“或”，`!` 放在条件前取反；同一规则写多个 `@when` 则要求全部成立。 |
| 其它属性 | 要设置的值。字面量按属性类型转换（和控件属性同一张表）；`X="@表达式"` 按它的 C# 类型编译，是 `string` 时按属性的字面量形式读（和[控件属性](/reference/syntax#属性)一样）；类型不对，编译期就报错。 |

- **作用域**：组件文件里的 `@style` 只作用于这个组件的视图，按视觉树匹配，子组件里面的控件也算（和 Avalonia 的 `Styles`
  一样）。同一处后写的规则优先；组件里的规则比应用级的近，也优先。
- **样式表**：没有根元素、只有 `@style` / `@theme` 的 `.arazor` 文件是样式表，可以写 `@using` `@namespace` `@accessibility` `@implements`，不能写 `@code`，也不能写 `@inherits` 和 `@typeparam`（样式表的类固定是那个 `StyleSheet`）。
  它生成的类继承 `StyleSheet`，加到哪里就作用于哪里；和任何 `Styles` 一样，一个实例只属于一个宿主：

  ```csharp
  Styles.Add(new FluentTheme());
  Styles.Add(new AppStyles());          // AppStyles.arazor
  ```

- **表达式**：规则里的 `@(...)` 和绑定属性一样是响应式的——读到的状态变了，这一块规则整体重建。组件的 `@style` 读组件自己的
  `[State]`，样式表读静态成员。
- **热重载**：`@style` 跟着视图一起换新；样式表文件改了，已经加在应用（或窗口）上的那个实例原地换成新规则，不用重启；
  `@theme` 里的值改了，读过变量的 effect 重跑（见[热重载](/reference/hot-reload#热重载)）。窗口关掉时，它的样式表的 effect 和组件的一起停掉。
- **写错的报错**：规则里出现文本、`@if`、`@on…`、`@bind`、`@ref`，或者一条规则既不设属性也没有嵌套的规则，是 `ARZ0010`；
  设置一个没有样式属性的普通属性（`[State]` `[Param]`、自己写的 CLR 属性）是 `ARZ0011`；样式表里写 `@code` 是 `ARZ0012`。
  `Classes` 里把类名写错了、和规则要的只差一两个字母（或者类名的规则选的都是别的类型），编译期警告 ARZ0016，规则那边是 ARZ0017；
  一点不相近的查不出来（见[已知限制](/reference/limitations#已知限制)）。
- 选择器没有语法层面的括号：`@when` 的优先级是 `!` 高于 `|`，多个 `@when` 之间是“与”。

### 设计变量与亮 / 暗主题：`@theme`

应用的颜色、间距、圆角写在一处，标记和规则里按名字读。`@theme` 写在样式表文件里（和 `@style` 同一个文件，或者单独一个只有 `@theme`
的文件），`@dark { … }` 里是暗色主题下的值，没写的沿用外面的：

```razor
@* AppStyles.arazor *@
@theme {
    Surface: #FFFFFF;
    Ink: #0F172A;
    Muted: #64748B;
    Line: #E2E8F0;
    Accent: #2563EB;
    Radius: 8;

    @dark {
        Surface: #0B1120;
        Ink: #F1F5F9;
        Muted: #94A3B8;
        Line: #1E293B;
        Accent: #60A5FA;
    }
}

@style {
    <Border Classes="card" Background="var(Surface)" BorderBrush="var(Line)" BorderThickness="1" CornerRadius="var(Radius)" Padding="16" />
    <TextBlock Classes="hint" Foreground="var(Muted)" />
}
```

一行一个变量 `名字: 值`：名字是标识符，值写到行尾（后面带不带 `;` 都行）。读它是 `var(名字)`，标记里的属性和规则里的属性都行：

```razor
<Border Background="var(Surface)" BorderBrush="var(Line)" Padding="16">
    <TextBlock Foreground="var(Ink)" Text="Hello" />
</Border>
```

- **变量的类型跟着属性走。** 变量是字符串，按属性类型的字面量形式读（和[字符串表达式](/reference/syntax#属性)同一套）：给画刷读成画刷，给
  `CornerRadius` 读成圆角，给 `Text` 就是文本。所以 `Radius: 8` 既能给 `CornerRadius`，也能给 `Padding`、`Width`、`FontSize`；
  数值按不变文化读，枚举按名字读（`Weight: Bold` 可以给 `FontWeight`）。值在编译期就按属性查过，亮色、
  暗色两个值都查：`CornerRadius="var(Ink)"` 报 `ARZ0007`，消息里说是哪个变量、哪个主题的值读不了。属性类型没有字面量形式的
  （例如控件模板）读不了变量，`Classes` 也不行。
- **换主题不重建界面。** `var(…)` 在组件的 effect 里读：`Application.RequestedThemeVariant` 改了、或者跟着系统变了，读过变量的 effect
  重新跑一遍，只重新赋那几个属性；规则同理重建。控件实例不变。
- **代码里也能读。** `Arazor.Runtime.ThemeVariables.Current` 是正在显示的主题（`ThemeVariant.Light` / `Dark`），`ThemeVariables.Text("Surface")`
  是变量当前的值；读它们同样是响应式的，`[Derived]`、`[Effect]` 里都能用。要按主题换类名，就这样写：

  ```razor
  @using Avalonia.Styling

  <TextBlock Classes="@(Night ? "dim" : "")" Text="Hello" />

  @code {
      [Derived] public bool Night => ThemeVariables.Current == ThemeVariant.Dark;
  }
  ```

- **写错的报错**：`@theme` 写在带标记的文件里是 `ARZ0015`（变量是整个应用的，视图只读它）；同一个变量给同一个主题写了两遍是 `ARZ0002`；
  只在 `@dark` 里有值是 `ARZ0015`；一行读不懂是 `ARZ0001`，报在这一行，块里其余的照常读。工程里有 `@theme`、而 `var(…)` 的名字不在里面，
  是一条**警告** `ARZ0015`（主题也可能写在另一个工程里）。
- **热重载**：改了 `@theme` 里的值，读过变量的 effect 重跑，界面立刻换色（见[热重载](/reference/hot-reload#热重载)）。
- **IDE**：`@theme` 块有语法着色；在能读变量的属性值里，`="` 之后和 `var(` 里，补全给出 `@theme` 里每个 `var(名字)`，带着它亮 / 暗两个值；悬停变量名（声明或 `var(名字)`）显示亮 / 暗值和定义它的文件，F12 从 `var(名字)` 跳到它的亮色声明。
