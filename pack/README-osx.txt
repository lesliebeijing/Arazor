Arazor.Demo — macOS Apple Silicon 原生包（NativeAOT，自包含）
============================================================

内容
  Arazor.Demo                       示例程序（原生机器码，不需要安装 .NET）
  libSkiaSharp.dylib                Skia / HarfBuzz / AvaloniaNative 原生库
  libHarfBuzzSharp.dylib
  libAvaloniaNative.dylib

运行
  ./Arazor.Demo

不开窗口的验证（退出码 0 表示通过）
  ./Arazor.Demo --check             响应式核心自检，应输出 "result: OK"
  ./Arazor.Demo --check-ui          用真实 Skia 构建整个界面并模拟点击 / 输入，
                                    应输出 21 行 [PASS] 和 "result: OK"，并在同目录生成截图 arazor-aot.png
                                    （只在带 ArazorHeadlessCheck=true 发布的包里存在）

开窗口的验证（需要桌面；窗口出现两秒左右后自己关掉，退出码 0 表示通过）
  ./Arazor.Demo --check-window      打开示例自己的窗口，走真实的平台、合成器和本机字体，
                                    应输出 14 行 [PASS] 和 "result: OK"，并在同目录生成截图 arazor-window.png 和 arazor-window-dialog.png
