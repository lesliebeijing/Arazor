# 给窗口写 headless 测试

用模板建测试工程：

```bash
dotnet new arazor-tests -n MyApp -o tests
dotnet test tests/MyApp.Tests
```

环境是 `Avalonia.Headless` + 真实 Skia。测试里直接构造窗口、模拟点击/输入，再断言控件或状态。

```csharp
using Avalonia.Headless.XUnit;
using Arazor.Testing;
using Xunit;

public sealed class WindowTests
{
    [AvaloniaFact]
    public void The_add_button_adds_a_row()
    {
        var window = new MainWindow();
        window.Show();
        TestUi.Settle(window);

        TestUi.Click(window, TestUi.Button(window, "添加"));

        var rows = TestUi.FindAll<TextBox>(window); // 或者自己的控件类型
        Assert.NotEmpty(rows);
        window.Close();
    }
}
```

- `TestUi.Find<T>` / `FindAll<T>` / `ByName<T>` 在**可视树**里找，`Dialog` 服务的弹窗也能找到；`TestUi.Button(root, "文本")` 按按钮文字找。
- `Settle` 运行 dispatcher 队列和几帧渲染；`WaitUntil(window, condition, timeoutMs)` 一直推到条件成立，超时会抛异常。
- 指针拖动用 `MouseDown` / `MouseMove` / `MouseUp`；键盘用 `Key(window, PhysicalKey.S, RawInputModifiers.Control)` 或 `Type(window, textBox, "文字")`。
- 无头的 `DispatcherTimer` 不会随 `Settle` 自动 Tick：测去抖就让时间真的过去再用 `WaitUntil`，或者把时间做成可注入的。
- 只测逻辑就用 store：`new TodoStore()`，调用方法、断言数据，不必开窗口。完整项目模板有可运行的 headless 测试；Arazor 自己的 `Arazor.Testing` 还提供 `TempDirectory` 与 `TestFiles`。
