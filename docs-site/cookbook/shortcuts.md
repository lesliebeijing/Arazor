# 快捷键与右键菜单

把 `[Shortcut]` 写在它要做的事旁边：组件显示在窗口里时生效，焦点所在的最内层组件先处理。

```razor
<StackPanel Spacing="8">
    <TextBox @bind-Text="_draft" PlaceholderText="按 Ctrl+S 保存" />
    <Border Padding="8" Background="#1E293B">
        <TextBlock Text="@_status" Foreground="White" />
        <ContextMenu>
            <MenuItem Header="保存" @onClick="Save" />
        </ContextMenu>
    </Border>
</StackPanel>

@code {
    [State] private string _draft = "";
    [State] private string _status = "未保存";

    [Shortcut("Ctrl+S")]
    private void Save() => _status = "已保存";
}
```

- 手势在编译期校验并直接变成 `KeyGesture`；修饰键写 `Ctrl` / `Shift` / `Alt` / `Meta`（也认 `Cmd`、`Win`），不分平台替换——macOS 要 Cmd 就写 `Cmd+S`。
- 不带修饰键的手势（如 `Delete`）在 `TextBox` 里有焦点时不触发；弹窗打开时页面和组件的快捷键都不触发。
- `[Shortcut]` 方法可以是 `async Task`，异常交给 `Rx.OnError`。支持一个方法上写多个手势。
- `<ContextMenu>` 作为子元素不占内容名额；写在 `@template` / `@foreach` 行里时，每一项都有自己的菜单并捕获当行数据。
- 菜单键盘可达：菜单项用 `Header`，子菜单直接嵌套 `<MenuItem>`。
