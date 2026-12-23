# 对话框与确认

内置的确认、输入、提示是一个 `await`：

```razor
@using Arazor.Controls

<StackPanel>
    <Button Content="删除…" @onClick="DeleteAsync" />
</StackPanel>

@code {
    private async Task DeleteAsync()
    {
        if (!await Dialog.Confirm(this, "删除这一项？", "删除后无法恢复。", confirmText: "删除", danger: true))
            return;

        Toast.Show(this, "已删除", ToastKind.Success);
    }
}
```

- `Dialog.Prompt(this, "名字", "叫什么？", initialText, placeholder, validate: text => text == "" ? "不能为空" : null)` 返回 `string?`，
  取消是 null；`validate` 返回错误文本时弹窗不关。
- 自己的组件用 `Dialog.Show(this, new MyDialog()).Result`，弹窗里调用 `CloseDialog(result)` 关掉自己；结果用 `as`/模式匹配拿。
- `Dialog.Show` 和 `Dialog.Confirm` 等会盖住窗口的鼠标和键盘，`Escape` 取消、回车确定，焦点回到打开前的位置；
  快捷键在弹窗打开时不触发。
- 换肤靠类名：`dialog-backdrop`、`dialog-box`、`dialog-title`、`dialog-message`、`dialog-confirm` 等，一条 `@style` 规则就能改。

不需要阻塞等待的短反馈用 `Toast.Show(this, "已保存")`（默认 3 秒，`ToastKind.Error` 会让读屏立即播报）。
