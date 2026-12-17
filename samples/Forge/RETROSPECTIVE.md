# Forge — Retrospective

## 做成了什么

把一个小而完整的 Arazor 专用 IDE 从探针推到可用：AvaloniaEdit 工作台、自有 LSP 子进程、构建/运行、工作区搜索、
netcoredbg DAP 调试、状态恢复和 dogfooding 测试。Forge 没有重写文本编辑内核、语言服务或调试器内核。

## 最值得记住的几件事

1. **NativeAOT 和 AvaloniaEdit 主题**：C# `new StyleInclude` 在 headless 能用，但 AOT 报 IL2026 且运行时
   `XamlLoadException`。把 `<StyleInclude>` 放进编译时 `App.axaml` 才是可行解。
2. **Window 级快捷键**：headless 里把 `KeyDownEvent` tunnel 挂在 MainView 上收不到 Ctrl+P；挂到 Window 才可靠。
3. **netcoredbg 的顶点 frame id 可以是 0**：不要把 0 当“没有帧”。这是 M4 中变量一直为空的原因。
4. **停止调试必须先 DAP disconnect**：只杀 adapter 会留下 debuggee；`terminateDebuggee: true` 才会干净结束。
5. **LSP 的 diagnostics 有版本与加载时序**：项目加载前可能先有空的 diagnostics，必须继续等非空；旧版本响应不能覆盖新状态。
6. **断点 verified 是异步的**：`setBreakpoints` 初回 `verified:false` 只是 pending，后面 `breakpoint` event 才变 true。
7. **JsonNode AOT 坑**：`JsonArray.Add<T>` 在泛型处会触发 trimmer 警告；明确转成 `JsonNode` 调非泛型 Add。
8. **自定义 gutter 要自己让 hit-test 可见**：`AbstractMargin.Render` 里铺透明背景后 pointer 才会命中。
9. **长任务必须有生命周期**：debugging、build、run、search 都带 cancellation；窗口关闭需要显式 Shutdown，
   Arazor 的根组件不会自动 OnUnmount。

## 接下来真正值得做的

- 分发打包：把 `Arazor.LanguageServer` 与 netcoredbg 随 Forge 一起装好，不再依赖仓库路径或环境变量。
- 把 LanguageServer 包固定版本 / 配套下载安全校验；正式发布时 pin 版本与 SHA。
- Debugger 的下一个层次：对象变量展开、条件断点、异常过滤器 UI、attach。
- 解决 rename 的 file operations，completion 的 snippet/additionalTextEdits，以及 IME/large-workspace 压测。
