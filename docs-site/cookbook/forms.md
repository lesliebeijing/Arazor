# 表单校验与异步提交

`ValidationField<T>` 放字段的值与错误，`AsyncCommand` 防重复点击并给出运行状态，`Toast` 给结果反馈。

```razor
@using Arazor.Controls

<StackPanel Spacing="8">
    <TextBox @bind-Text="_name.Value" PlaceholderText="名字" />
    <TextBlock Text="@(_name.Error ?? "")" Foreground="#EF4444" />
    <Button Content="@(_save.IsRunning ? "保存中…" : "保存")" Command="@_save" />
</StackPanel>

@code {
    private readonly ValidationField<string> _name = new("", Validators.Required());
    private AsyncCommand _save = null!;

    protected override void OnInit() => _save = new AsyncCommand(SaveAsync);

    private async Task SaveAsync()
    {
        if (!_name.Validate()) return;          // 错误写进 _name.Error，界面跟着变
        await Task.Delay(200);                   // 换成真正的保存
        Toast.Show(this, "已保存", ToastKind.Success);
    }
}
```

- 校验规则是普通的 `Func<T, string?>`：`Validators.Required()`、`Validators.MinLength(3)`，也可以写自己的 lambda。
  规则按顺序跑到第一条不通过为止；值改了不会自动校验，由提交或一个 `[Effect]` 调用 `Validate()`。
- `AsyncCommand.IsRunning` 是 `Signal<bool>`，在标记里读它就能换按钮文字、显示转圈；运行中 `CanExecute` 是 false。
- 失败时 `_save.Error` 留着异常（取消不算），通过按钮触发时还会交给 `Rx.OnError`；需要显示在表单里就用
  `Text="@(_save.Error?.Message)"`。
- 要不要在字段失焦时校验？给 `TextBox` 写 `@onLostFocus="() => _name.Validate()"` 即可；整表校验在提交时做。
