# 桌面内置套件

## 快捷键

```razor
@code {
    [Shortcut("Ctrl+S")] void Save() => Document.Save();
    [Shortcut("Ctrl+Shift+K")] async Task Open() => await PickAsync();
    [Shortcut("Delete")] void Remove() => Selected?.Remove();
    [Shortcut("Ctrl+Z"), Shortcut("Meta+Z")] void Undo() => History.Undo();   // 每个平台一个键
}
```

- 写在无参、返回 `void` / `Task` / `ValueTask` 的方法上。手势是“修饰键 + 按键名”：修饰键 `Ctrl` `Shift` `Alt` `Meta`（也认 `Cmd` `Win`），按键名是 `Key` 的成员
  （`S`、`F5`、`Delete`、`Return`…），不分大小写。它在**编译期**校验（写错报 ARZ0007）并直接编译成 `KeyGesture`，运行时不解析字符串。
- **一个方法可以写几个 `[Shortcut]`**：`Ctrl` 和 `Meta` 各是各的，框架不按平台替换，所以两个平台都要的快捷键就写两个手势
  （`[Shortcut("Ctrl+Z"), Shortcut("Meta+Z")]`），按下哪一个都运行它。
- 组件显示在窗口里时生效，离开窗口就不再触发。不用再手写 `MainWindow.KeyDown`，窗口类也不用知道页面有什么快捷键。
- **焦点在哪个组件里，就先问哪个**：两个组件要同一个手势时，焦点所在的最内层那个运行，并把按键标记为已处理；焦点不在任何控件上时，最深的那个先。
- **在 `TextBox` 里，两类手势让位**，按键留给输入框自己：不带修饰键的（如 `Delete`）——那是用户在打字；正好是平台的文本编辑键的——撤销、重做、剪切、复制、粘贴、全选、
  跳到行首 / 行尾 / 文档头 / 文档尾（macOS 是 `Cmd`，别的系统是 `Ctrl`，以平台自己的配置为准）。别的不让：`Ctrl+S`、`Ctrl+F` 在输入框里照常生效。
- **弹窗开着时不触发**：[弹窗服务](/reference/builtin#弹窗服务)的弹窗盖在窗口上时，按键是弹窗的（`Escape` 取消、回车确定），页面和组件的快捷键都等它关掉。
- 异步方法抛出的异常交给 `Rx.OnError`。

## 右键菜单

`<ContextMenu>` 写成某个元素的**子元素**时不是它的内容，而是它的右键菜单：生成器照常把它建出来，再赋给父元素的 `ContextMenu` 属性。
父元素只有一个内容名额（`Button`、`Border` 的 `Content` / `Child`）时，菜单不占那个名额。

```razor
<ListBox ItemsSource="@Items" @template="item" Height="300">
    <TextBlock Text="@item.Name" Padding="8,4">
        <ContextMenu>
            <MenuItem Header="打开" @onClick="@(() => Open(item))" />
            <Separator />
            <MenuItem Header="删除" @onClick="@(() => Delete(item))" />
        </ContextMenu>
    </TextBlock>
</ListBox>
```

- 规则只有这一条。写进 `@foreach` / `@template` 里，每一行各有一份菜单，`@onClick` 的闭包捕获的是当行的条目。
- 一个元素里写两个 `<ContextMenu>` 报 ARZ0002。能带子元素的元素都能带菜单，`Image` 这种不放内容的也能——菜单不算内容。
- `MenuItem` 里再放 `MenuItem` 是子菜单；`Header`、`Icon`、`@onClick` 照常写。菜单由主题画，弹在平台的弹出层里。
- `Flyout` 仍然没有标记写法，用 `@(...)` 构造后传给 `Flyout` 属性。

## 弹窗（Dialog）

确认、输入一行字、给一条提示，用**弹窗服务**：一次调用，`await` 答案。自己设计的弹窗也由服务放：一个普通的组件，`Dialog.Show(this, new MyDialog())`
把它盖在窗口上，组件里用 `CloseDialog(结果)` 关掉自己（FlowDeck 的卡片编辑器 [CardEditorDialog.arazor](https://github.com/lesliebeijing/Arazor/blob/main/samples/FlowDeck/Components/CardEditorDialog.arazor)）。
`@if` 显示的组件、自己画遮罩的写法见下面的[自定义弹窗](/reference/builtin#自定义弹窗-用-if-显示的组件)。示例窗口的第 11 块（`KitDemo.arazor`）用的是服务，第 9 块（`ConfirmDialog.arazor`）是后一种。

### 弹窗服务

```razor
@using Arazor.Controls

<Button Content="删除…" @onClick="@(() => Delete())" />

@code {
    private async Task Delete()
    {
        if (await Dialog.Confirm(this, "删除这项？", "删除后无法恢复。", confirmText: "删除", danger: true))
            Store.Remove(_selected);
    }
}
```

| 调用 | 返回 |
|---|---|
| `Dialog.Confirm(owner, title, message = "", confirmText = "", cancelText = "", danger = false, closeOnBackdrop = true)` | `Task<bool>`：确定是 `true`；取消按钮、`Escape`、点遮罩都是 `false` |
| `Dialog.Prompt(owner, title, label = "", initialText = "", placeholder = "", confirmText = "", validate = null)` | `Task<string?>`：输入框里的文字原样返回（不 trim）；取消是 `null` |
| `Dialog.Message(owner, title, message = "", okText = "")` | `Task`：只有一个按钮 |
| `Dialog.Show(owner, content)` | `DialogSession`：`Result` 是 `Task<object?>`，`Close(result)` 关它；`content` 是自己的组件或控件 |

- `owner` 是弹窗所属的控件，通常写 `this`。弹窗盖住它所在的**整个窗口**（放在窗口的装饰层里）：鼠标和键盘只到弹窗，到不了后面的页面，
  页面和组件的[快捷键](/reference/builtin#快捷键)也等着。`owner` 还没显示在窗口里时抛 `InvalidOperationException`。
- 进去时焦点交给输入框，没有输入框就交给第一个按钮；Tab 只在弹窗里循环；关掉后焦点回到原来那里。几个弹窗可以叠放，最上面的先答。
- 回车等于点确定，`Escape` 等于取消。`Prompt` 的 `validate` 收到输入的文字：返回一句错误就写在弹窗里、弹窗不关，返回 `null` 才带着答案关掉。
- `danger: true` 给确定的按钮加上类 `danger` 和红底，给收不回来的操作用。`closeOnBackdrop: false` 让点遮罩不关。
- 按钮上的字在 `Dialog.Text.Ok` / `Dialog.Text.Cancel` 里改，默认是“确定 / 取消”。
- 自己的弹窗是一个普通的组件，用 `CloseDialog(result)` 关掉自己：

```razor
@* NamePrompt.arazor *@
<StackPanel Spacing="8">
    <TextBox @bind-Text="_name" PlaceholderText="名字" />
    <Button Content="确定" @onClick="@(() => CloseDialog(_name))" />
    <Button Content="取消" @onClick="@(() => CloseDialog())" />
</StackPanel>

@code {
    [State] private string _name = "";
}
```

```csharp
string? name = await Dialog.Show(this, new NamePrompt()).Result as string; // 取消是 null
```

- **关掉就释放**：弹窗关闭时，作为 `content` 的组件随之释放（和 `@if` 撤掉它一样），里面起的东西在 `OnUnmount` 里收尾；
  被释放的组件不再显示，要再开一次就再 `new` 一个。
- **换肤**：弹窗的每个部分带一个类——`dialog-backdrop`（遮罩）、`dialog-box`（框）、`dialog-title`、`dialog-message`、`dialog-label`
  （输入框上面那行）、`dialog-input`、`dialog-error`、`dialog-confirm`、`dialog-cancel`，`danger` 另加在确定的按钮上。运行时给的默认外观
  （深色的框、变暗的页面）排在样式之下，样式表里一条规则就能改：

```razor
@* AppStyles.arazor *@
@style {
    <Border Classes="dialog-box" Background="#FFFFFF" BorderBrush="#E2E8F0" />
    <TextBlock Classes="dialog-title" Foreground="#0F172A" />
    <TextBlock Classes="dialog-message" Foreground="#334155" />
}
```

  新建工程的样式表里写着全部默认规则（模板的 `AppStyles.arazor`，用 `@theme` 的变量写的：`var(Face)`、`var(Ink)`…，亮色、暗色主题各一套
  颜色，见[设计变量与主题](/reference/styles#设计变量与亮-暗主题-theme)）。运行时的默认是深色的，不用变量的工程照上面这样换成自己的颜色。

### 自定义弹窗：用 `@if` 显示的组件

Arazor 没有专门的弹窗语法：弹窗是一个用 `@if` 显示的组件，放在**根 `Panel` 的最后一个子元素**上，
盖住整个页面。服务之外的样子——带插槽的正文、自己的布局——这样写：

![弹窗](/arazor-dialog.png)

```razor
<Panel>
    <ScrollViewer>
        …页面内容…
    </ScrollViewer>

    @* 弹窗层：根 Panel 的最后一个子元素。打开和关闭只是一个状态。 *@
    @if (Dialog == "delete") {
        <ConfirmDialog Title="删除这项？" Message="删除后无法恢复。" ConfirmText="删除"
                       @onConfirm="ConfirmDelete" @onCancel="CancelDialog" />
    }
</Panel>
```

弹窗组件本身是两层 `Border`。让它成为“模态”的是两件事，挡住鼠标和键盘：

```razor
<Border Background="#99000000" KeyboardNavigation.TabNavigation="Cycle"
        @onKeyDown="OnKey" @onPointerReleased="ReleasedOnBackdrop">
    <Border Width="360" Padding="20" CornerRadius="12" Background="#1E293B"
            HorizontalAlignment="Center" VerticalAlignment="Center" @onPointerReleased="ReleasedOnBox">
        @* 标题、正文、按钮 *@
        <Button Content="取消" @onClick="Cancel" @autofocus />
    </Border>
</Border>
```

- **挡鼠标**：遮罩 `Border` 有背景，页面上的点击都落在它上面，到不了下面的控件。在它上面处理 `@onPointerReleased`
  可以做到“点遮罩关闭”（`Border` 没有 `Click` 事件），弹窗框自己把这个事件标记为已处理，点框本身就不会关。
- **挡键盘**：遮罩挡不住 Tab 和回车。弹窗里的按钮写 `@autofocus`，出现时焦点进入弹窗；加上
  `KeyboardNavigation.TabNavigation="Cycle"`，Tab 只在弹窗内循环；焦点在弹窗里，`Escape` 就能在弹窗的 `@onKeyDown` 里处理。
- **正文**：写在组件标签之间的内容是它的默认插槽，可以直接绑定父页面的状态（示例里的“新建文件夹”）。
- **状态**：弹窗每次打开都是新实例，写在自己 `[State]` 里的内容关闭即丢；要保留的放在父页面。

以上行为都有端到端测试。另外几种形式也实测能跑通，没有收进示例和测试：

- **独立窗口**：`new Window { Content = new SettingsPage { … } }`，`await dialog.ShowDialog<string>(owner)`。
  窗口里就是普通组件，用 `Close(结果)` 把结果带回去；后面窗口点不动由操作系统保证。
- **`Popup`**：`IsOpen="@Open"` 跟随状态。Avalonia 12.2.1 的 `Popup` 没有“点外面自动关闭”，要自己用状态做。
- **Flyout**：没有标记写法，用 `@(...)` 构造后传进去（`Flyout="@Menu"`）；右键菜单有标记写法，见[右键菜单](/reference/builtin#右键菜单)；
  `ToolTip.Tip="…"` 可以直接写。
- **系统文件选择框**：在 `@code` 里调 `TopLevel.GetTopLevel(this).StorageProvider`；文件选择器类型在 `Avalonia.Platform.Storage`
  命名空间里。导入/导出建议使用 `OpenReadAsync` / `OpenWriteAsync` 返回的流；[SnippetVault 示例](https://github.com/lesliebeijing/Arazor/blob/main/samples/SnippetVault/MainView.arazor)
  有完整写法。原生打开/保存对话框本身尚未做自动化测试。

## 异步命令（AsyncCommand）

`Arazor.Controls.AsyncCommand` 是给按钮用的 `ICommand`：`new AsyncCommand(() => SaveAsync())`，或者接一个
`Func<CancellationToken, Task>`；`CanExecute` 可以另给一个条件。运行期间 `IsRunning` 是 true（它由 `Signal<bool>` 读出，
可以写 `IsVisible="@_save.IsRunning"` 驱动转圈或文字），`CanExecute` 变成 false，按钮不能点第二次。`Cancel()` 取消当前这次；
`Error` 留着最近一次异常（取消不算），通过 `Execute` 从按钮触发时异常还会交给 `Rx.OnError`，直接 `await ExecuteAsync()` 则原样抛出。
它是普通类：不用控件，也不用窗口就能测。

`Arazor.Controls.ValidationField<T>` 是一个表单字段的值加错误：`Value` 和 `Error` 都是可跟踪的（`HasError` 也读得到），
在构造函数里给规则（`Func<T, string?>`，返回消息或 null），`Validate()` 按顺序跑到第一条不通过为止并把消息放进 `Error`，
`ClearError()` 清掉；也可以 `Validate(rule)` 只跑本次的规则。`Validators.Required()`、`MinLength(n)`、`MaxLength(n)`、
`Pattern(regex)` 返回这样的一条规则。值用 `@bind-Text="_email.Value"` 写，错误用 `Text="@(_email.Error)"` 显示；值改变不会自动校验，
由提交按钮或 `[Effect]` 调用 `Validate()`。它是普通类，可以脱离窗口做测试。

`Arazor.Controls.Toast.Show(owner, message, kind = ToastKind.Info, duration = null)` 在窗口底部弹出一条非模态的消息：不挡点击、可叠放，
默认三秒后自己关（`TimeSpan.Zero` 则等 `ToastSession.Close()`），返回的 `ToastSession` 有 `Content` 和 `IsOpen`。四个 kind 是
`Info` / `Success` / `Warning` / `Error`，对应类 `toast` 和 `toast-info` 等，文字是 `toast-message`；默认外观在样式之下所以样式表能换肤。
它是无障碍的 live region（错误用 assertive，其余 polite），可访问名是消息文本。

## 无障碍与本地化

- Avalonia 的 `AutomationProperties` 直接用：先 `@using Avalonia.Automation`，再写
  `<Button AutomationProperties.Name="关闭图标" … />`；`LabeledBy`、`HelpText`、`AutomationId` 同样可用。
  图标按钮的内容只有图形时，没有 `AutomationProperties.Name`（或 `LabeledBy`）会得到 **ARZ0019 警告**；有文字内容、
  动态 `Content="@…"` 或 `AutomationProperties.Name` 的按钮不说，`@style` 规则里的按钮也不是控件、不会被说。
  Avalonia 的其它 `AutomationProperties`（`HelpText`、`AccessibilityView` 等）照常可用。
- `Arazor.Runtime.Localization` 是应用当前的文化和文本入口：设置 `Localization.Lookup = (key, culture) => …` 给出
  查表（比如资源管理器），读 `Localization.Text("save")` 或 `Localization.Format("hello", name)`。这两个读取是响应式的：
  `Localization.SetCulture("en-US")` 会同时设置 `CultureInfo.CurrentCulture` / `CurrentUICulture`，读过它的绑定和 effect 重跑；
  不重建控件。`Localization.Current` 是当前文化。没有内置字符串目录，也没有内置翻译：应用自己的 `.resx` 或字典就是 lookup。
- 测试里 `TestUi.ByAccessibleName<T>(root, "Save")` / `TestUi.FindAllByAccessibleName<T>(root, "Save")` 按
  `AutomationProperties.Name` 找控件，和无障碍工具看到的名字一致。
