Arazor.Demo — Windows x64 自包含包（JIT，不是 NativeAOT）
=========================================================

说明
  这个包是在 macOS 上生成的。NativeAOT 不支持跨操作系统编译，原生版必须在 Windows 上编译
  （工程里的 pack\win-x64-aot.cmd，一条命令）。本包自带 .NET 10 运行时，不需要安装 .NET，
  可以先用来验证 Arazor / Avalonia 在 Windows 上的行为；原生版的行为应当与它一致。

内容
  Arazor.Demo.exe          启动器
  Arazor.Demo.dll 等       程序与 .NET 运行时
  libSkiaSharp.dll 等      Skia / HarfBuzz / AvaloniaNative 原生库

运行
  双击 Arazor.Demo.exe，或在 PowerShell / 命令提示符里执行 .\Arazor.Demo.exe

不开窗口的验证（在 PowerShell 或命令提示符里运行，退出码 0 表示通过）
  .\Arazor.Demo.exe --check        响应式核心自检，应输出 "result: OK"
  .\Arazor.Demo.exe --check-ui     用真实 Skia 构建整个界面并模拟点击 / 输入，应输出 21 行 [PASS] 和 "result: OK"
                                   （会在同目录生成截图 arazor-aot.png）

开窗口的验证（窗口出现两秒左右后自己关掉，退出码 0 表示通过）
  .\Arazor.Demo.exe --check-window  打开示例自己的窗口，走真实的平台、合成器和本机字体，
                                    应输出 14 行 [PASS] 和 "result: OK"，并在同目录生成截图 arazor-window.png 和 arazor-window-dialog.png

注意
  可执行文件没有数字签名，首次运行可能出现 SmartScreen 提示（“更多信息” → “仍要运行”）。
  请先完整解压再运行，不要在压缩包预览里直接双击。
