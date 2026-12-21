# Arazor for Visual Studio

`.arazor` 在 Visual Studio 2022（17.x）和 Visual Studio 2026（18.x）里的支持。语言服务随扩展打包，由扩展用 `dotnet`
启动；它和 VS Code 扩展用的是同一个服务端。

- 语法着色：标记、`@` 指令和属性值，以及嵌入的 C#。
- 边写边出的诊断：Arazor 的 ARZ 诊断和文件里 C# 的编译器诊断，编号、文字、行列和 `dotnet build` 一样。
- 悬停、补全（标记、`@using` 和 C#）、跳转定义（包括跳进引用的程序集里反编译出的文档）、查找所有引用、重命名、文档高亮。
- `工具 → Arazor: Run with Hot Reload`：在终端里用 `dotnet watch run` 运行选中的工程。
- `工具 → Arazor: Restart Language Server`；在解决方案资源管理器里改 `.arazor` 文件名时，用到它的标签和 C# 也跟着改。
- `工具 → 选项 → Arazor → General`：`dotnet` 的路径、诊断开关和日志。

支持 Visual Studio 2022（17.0 或更新）和 Visual Studio 2026（18.x），amd64 和 arm64。

## 要求

- .NET 10 或更新的 SDK，用来运行语言服务。
- 扩展按设置里的 `dotnetPath`、环境变量 `ARAZOR_DOTNET`、PATH、常见安装位置的顺序找 `dotnet`。

## 安装

在「扩展 → 管理扩展」里搜 Arazor 安装；也可以从 [Releases](https://github.com/lesliebeijing/Arazor/releases) 下载
`.vsix`，用「扩展 → 管理扩展 → 从 VSIX 安装」。

## 了解 Arazor

- [README：语言、运行时和 IDE 支持](https://github.com/lesliebeijing/Arazor/blob/main/README.md)
- [IDE 支持](https://github.com/lesliebeijing/Arazor/blob/main/README.md#ide-支持)
- [Visual Studio 扩展的说明和已知限制](https://github.com/lesliebeijing/Arazor/blob/main/ide/vs/README.md)
