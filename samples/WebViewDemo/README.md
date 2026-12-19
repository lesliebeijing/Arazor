# WebViewDemo — 内嵌 WebView 示例

这个 Arazor 工程演示 `Avalonia.Controls.WebView` 的 `NativeWebView`：在窗口里嵌入系统浏览器，
带地址栏、前进/后退/刷新，以及本地 HTML 和 JavaScript → C# 消息。

## 运行

```bash
dotnet run --project samples/WebViewDemo/WebViewDemo.csproj
```

需要 .NET 10。macOS 使用系统自带的 WKWebView，无需额外安装；Windows 需要 WebView2 Runtime；
Linux 需要 WebKitGTK/WPE。`Avalonia.Controls.WebView` 的版本是 12.1.2，配合本仓库的 Avalonia 12.2.1。

## 关键用法

`MainView.arazor` 里的控件：

```razor
<NativeWebView @ref="_webView"
               Source="@_webSource"
               @onNavigationCompleted="OnNavigationCompleted"
               @onWebMessageReceived="OnWebMessageReceived" />
```

```csharp
[State] private Uri? _webSource = new("about:blank");
private NativeWebView? _webView;

// 导航到 URL 或本地 HTML
_webView?.Navigate(new Uri(LocalPagePath));
_webSource = new Uri("https://example.com/");

// 页面脚本 → C#
private void OnWebMessageReceived(object? sender, WebMessageReceivedEventArgs e)
    => _status = "收到页面消息：" + e.Body;
```

本地页在 `Assets/webview-demo.html`，其中按钮调用
`window.invokeCSharpAction('你好，来自内嵌页面！')`，消息会进入 C# 的 `WebMessageReceived` 事件。
`GoBack()`、`GoForward()`、`Refresh()` 和 `Navigate(Uri)` 都在同一份 `MainView.arazor` 的 code 块中。

要改成一开始加载远程页面，只需把 `_webSource` 的初始值改成目标 `Uri`（或去掉 `OnMount` 里的
`ShowLocalPage()` 调用）。这个例子只允许地址栏输入 `http` / `https`；本地演示通过文件 URI 导航。

## 文件

- `MainView.arazor` — 工具栏、地址栏、`NativeWebView` 和事件处理。
- `Assets/webview-demo.html` — 离线演示页，随构建复制到输出目录。
