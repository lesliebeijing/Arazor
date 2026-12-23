# 选择和保存文件

用 `TopLevel.GetTopLevel(this)?.StorageProvider`。拿到的 `IStorageFile` 通过 `OpenReadAsync` / `OpenWriteAsync` 给出的流读写，
不要假设它有本地路径——在沙盒、移动端或不同平台上路径可能不存在。

```razor
@using Avalonia.Platform.Storage

<StackPanel Spacing="8">
    <Button Content="打开文本…" @onClick="OpenAsync" />
    <TextBlock Text="@_text" TextWrapping="Wrap" />
</StackPanel>

@code {
    [State] private string _text = "";

    private async Task OpenAsync()
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = false });
        if (files.Count == 0) return;

        await using var stream = await files[0].OpenReadAsync();
        using var reader = new StreamReader(stream);
        _text = await reader.ReadToEndAsync();
    }
}
```

保存用 `SaveFilePickerAsync(new FilePickerSaveOptions { SuggestedFileName = "note.txt", DefaultExtension = "txt" })`，
`await file.OpenWriteAsync()` 后写流。用户取消时返回空列表或 null，直接 return，不要当错误。

完整例子见 [SnippetVault](https://github.com/lesliebeijing/Arazor/blob/main/samples/SnippetVault/MainView.arazor)（导入 / 导出）。
