# 剪贴板

剪贴板在 `TopLevel` 上，读写文本的扩展方法在 `Avalonia.Input.Platform` 命名空间里；它不保证存在，也可能被系统拒绝。

```csharp
using Avalonia.Input.Platform;

var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
if (clipboard is null) return;
await clipboard.SetTextAsync(text);
var pasted = await clipboard.GetTextAsync();
```

把它放在一个 `async Task` 的 `@onClick` 或命令里；`null` 或空字符串是正常返回值。需要反馈时用
`Toast.Show(this, "已复制", ToastKind.Success)`。参见 [SnippetVault 的复制按钮](https://github.com/lesliebeijing/Arazor/blob/main/samples/SnippetVault/MainView.arazor)。
