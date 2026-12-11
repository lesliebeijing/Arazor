Arazor.Demo — Windows x64 原生包（NativeAOT，自包含）
======================================================

内容
  Arazor.Demo.exe          示例程序（原生机器码，不需要安装 .NET）
  libSkiaSharp.dll 等      Skia / HarfBuzz / AvaloniaNative 原生库

运行
  双击 Arazor.Demo.exe，或在 PowerShell / 命令提示符里执行 .\Arazor.Demo.exe

不开窗口的验证（在 PowerShell 或命令提示符里运行，退出码 0 表示通过）
  .\Arazor.Demo.exe --check        响应式核心自检，应输出 "result: OK"
  .\Arazor.Demo.exe --check-ui     用真实 Skia 构建整个界面并模拟点击 / 输入，应输出 21 行 [PASS] 和 "result: OK"
                                   （只在带 ArazorHeadlessCheck=true 发布的包里存在；会在同目录生成截图 arazor-aot.png）

开窗口的验证（窗口出现两秒左右后自己关掉，退出码 0 表示通过）
  .\Arazor.Demo.exe --check-window  打开示例自己的窗口，走真实的平台、合成器和本机字体，
                                    应输出 14 行 [PASS] 和 "result: OK"，并在同目录生成截图 arazor-window.png 和 arazor-window-dialog.png

说明
  可执行文件没有数字签名，首次运行可能出现 SmartScreen 提示。
