# NativeAOT

| macOS arm64 · .NET 10.0.7 · Avalonia 12.2.1 | 结果 |
|---|---|
| AOT / 裁剪分析告警 | 0（`TrimMode=partial` 与 `full` 都是 0） |
| 原生可执行文件（Mach-O arm64） | 18.00 MB |
| Skia / HarfBuzz / AvaloniaNative 原生库 | 20.2 MB（15.2 + 2.9 + 2.1） |
| `--check`（响应式核心） | OK，`dynamic code: False` |
| `--check-ui`（整个界面 + 交互，无窗口） | 26 / 26 断言通过（含从程序集资源解码图片） |
| `--check-window`（真实窗口，见下一节） | 16 / 16 断言通过 |
| 进程启动 → 完成整个界面检查（构建 + 布局 + 首帧 + 点击/输入 + 截图） | 原生约 750 ms，JIT Release（`dotnet Arazor.Demo.dll`）约 1.2 秒 |
| 进程启动 → 仅响应式核心自检 `--check` | 原生约 6 ms，JIT 约 27 ms |
| 发布产物 | 38.2 MB / 5 个文件，自包含；框架依赖的 JIT 版是 32.0 MB / 38 个文件，另外还需要安装 .NET 10 运行时 |

运行时和生成的代码都不用反射，也不需要动态生成代码，所以 AOT 分析是零告警。唯一的例外是[热重载](/reference/hot-reload#热重载)那一条路
（`HotReload`、`ReusePool`）：它用反射读新版本的组件，方法上都标了 `RequiresUnreferencedCode`，只有 `dotnet watch` 启动的
进程才走得到；NativeAOT 发布里，换实例的那一段被编译器整个去掉（原生二进制里找不到它）。完整裁剪（`-p:TrimMode=full`）
同样零告警，三种检查都通过，体积只差 0.03 MB（可执行文件的大头是 Avalonia 自身，不在裁剪范围内），示例因此保留较保守的 `partial`。

计时是外部计时的中位数（每项 15 次，另有 2 次预热不计入），只说明趋势：界面代码越多，JIT 预热的差距越大。
以上数字在本机测得；Windows 和真实桌面的情况见下一节。

**发布自己的应用**：在应用工程上运行 `dotnet publish MyApp.csproj -c Release -r osx-arm64 -p:PublishAot=true`
（Windows 用 `win-x64`）。Arazor 的运行时和生成代码不需要反射；应用自己用 `System.Text.Json` 等反射机制的地方要按 .NET 的
AOT 指南处理，例如为 DTO 加 `JsonSerializerContext`。完整应用示例是 [SnippetVault](https://github.com/lesliebeijing/Arazor/blob/main/samples/SnippetVault/README.md)，它的
[SnippetJsonContext.cs](https://github.com/lesliebeijing/Arazor/blob/main/samples/SnippetVault/Services/SnippetJsonContext.cs) 演示了 JSON 源生成，并带有
[headless 测试工程](https://github.com/lesliebeijing/Arazor/tree/main/samples/SnippetVault/tests/SnippetVault.Tests)。另一个完整示例是
[FlowDeck](https://github.com/lesliebeijing/Arazor/blob/main/samples/FlowDeck/README.md)：鼠标拖拽、撤销/重做、异步保存和多看板，同样带
[headless 测试工程](https://github.com/lesliebeijing/Arazor/tree/main/samples/FlowDeck/tests/FlowDeck.Tests)。第三个示例
[LogLens](https://github.com/lesliebeijing/Arazor/blob/main/samples/LogLens/README.md) 演示后台流式读取、批量 UI 更新和虚拟化列表。这三个示例用的是这一版的整套写法：[弹窗服务](/reference/builtin#弹窗服务)、
[快捷键](/reference/builtin#快捷键)、`@style` 样式表，SnippetVault 的列表是 `RowList`，LogLens 的状态和逻辑在一个 [store](/reference/reactivity#store-没有视图的响应式类) 里。第四个示例
[Branch](https://github.com/lesliebeijing/Arazor/blob/main/samples/Branch/README.md) 演示递归组件、层级大纲和 keyed 子组件生命周期。第五个示例
[Lumen](https://github.com/lesliebeijing/Arazor/blob/main/samples/Lumen/README.md) 演示自绘控件、异步图片解码、缩略图缓存和多窗口。第六个示例
[Inkstone](https://github.com/lesliebeijing/Arazor/blob/main/samples/Inkstone/README.md) 演示 `TextBlock` 内联元素、动态图片路径绑定和本地 Markdown 笔记编辑器。
只想看一个控件的用法可以读 [WebViewDemo](https://github.com/lesliebeijing/Arazor/blob/main/samples/WebViewDemo/README.md)（内嵌原生 WebView）和
[VideoDemo](https://github.com/lesliebeijing/Arazor/blob/main/samples/VideoDemo/README.md)（`TKCode.Arc.Video` 的 `VideoPlayer`）。
需要完整的窗口应用示例时，[GitClient](https://github.com/lesliebeijing/Arazor/blob/main/samples/GitClient/README.md) 演示本机 Git 仓库的状态、
暂存、差异、提交、分支、历史和同步操作。
另一个完整示例是 [Zipster](https://github.com/lesliebeijing/Arazor/blob/main/samples/Zipster/README.md)：WinRAR 风格的压缩管理器，浏览、预览和解压
ZIP / TAR / TAR.GZ / GZ / 7Z / RAR，创建 ZIP / TAR / TAR.GZ，删除 ZIP 条目并做 CRC32 校验。
