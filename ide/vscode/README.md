# Arazor for VS Code

`.arazor` 在 VS Code 里的支持：语法着色、诊断、悬停、补全、跳转定义。能做什么、设置、限制见仓库 README 的「[IDE 支持](../../README.md#ide-支持)」。

## 这个目录里有什么

| | |
|---|---|
| `syntaxes/arazor.tmLanguage.json` | 语法着色（TextMate）。标记、指令属性和属性值是这里自己的规则；其中的 C# 引用编辑器内置的 C# 语法（`source.cs#…`），`package.json` 里的 `embeddedLanguages` 再把标了 `source.cs` 的区域当成 C#。 |
| `language-configuration.json` | 括号、自动闭合（包括 `@*` → `*@`）、缩进。 |
| `src/extension.js` | 扩展入口：启动语言服务，让文档、设置、磁盘上的文件跟着编辑器走，把诊断、悬停、补全、跳转定义、消息、进度接到窗口上。 |
| `src/lsp-client.js` | LSP 客户端，不依赖任何 npm 包：stdio 分帧、请求、通知、取消。 |
| `package.json` | 扩展的清单：语言、语法、设置、命令。 |
| `server/` | 发布出来的语言服务（`dotnet Arazor.LanguageServer.dll --stdio`）。`scripts/build.sh` 生成，不入库。 |
| `scripts/` | 构建、两个检查、三个语法样例。不进 vsix。 |

语言服务本体在仓库的 `src/Arazor.LanguageServer/`，和编译期走的是同一段解析与绑定（`src/Arazor.Generator/` 里的 `ArzCompiler`）。

## 构建和检查

```bash
sh ide/vscode/scripts/build.sh              # 发布语言服务（Release）→ 打包 dist/arazor-vscode-<版本>.vsix → 把包解开检查一遍
sh ide/vscode/scripts/build.sh --no-pack    # 只发布：F5 和两个检查用的是这个
```

打包之后 `build.sh` 会把 vsix 解开，对解出来的那一份跑 `check-extension.mjs`（`--extension <文件夹>`）：装到别人机器上的是包里的
文件，不是仓库里的，所以检查的也是包里的。`.vscodeignore` 漏了什么，在这里、在任何人安装之前就露出来。两个检查也可以自己跑：

```bash
node ide/vscode/scripts/check-extension.mjs    # 扩展和真实发布的语言服务，对着示例工程
node ide/vscode/scripts/check-grammar.mjs      # 语法，用 VS Code 自己的着色引擎
node ide/vscode/scripts/check-grammar.mjs --tokens "@foreach"   # 再打印含有这段文字的行里，每一段被叫作什么
```

**`check-extension.mjs`** 不把扩展装进 VS Code。它用 `scripts/vscode-stub.js` 顶替 `vscode` 模块，像编辑器那样加载扩展入口、
把文档交给它，然后两头都看：扩展发给服务端的是不是编辑器给它的，服务端发回来的是不是到了编辑器该显示的地方。
从启动、注册文件监听、打开文档、改动后出 ARZ0006、`@code` 里写错名字出 CS0103、表达式类型不对、编译器的警告、一次改多处、
设置开关、悬停、跳转定义、补全、服务端死掉和重启，到关闭、退出，一路走到底。
替身守着编辑器的一个特点：它的 `Range` 变成 JSON 时是四个数的数组，`Position` 是对象。发出去的每条消息都按协议的形状核对过
——曾有一处把 `Range` 原样放进了消息，服务端读不了、丢掉了它，打字于是没有任何反应，而这个检查当时没看出来。
文档里的内容是检查自带的，示例工程里的文件随便改。

**`check-grammar.mjs`** 给示例工程的每个 `.arazor` 和 `scripts/samples/` 里的三个样例逐行着色，看三件事：文件结束时有没有停在
某条规则里（那之后整篇的颜色都是错的）、C# 语法有没有说哪一段是 invalid、`@code` 块有没有被 C# 里的一个 `}` 提前结束。
它需要编辑器内置的 C# 语法文件：会去 VS Code 的安装目录里找，找不到就 `--csharp <csharp.tmLanguage.json>` 指一个。
第一次运行会把 `vscode-textmate` 和 `vscode-oniguruma` 装进 `.textmate/`（不入库）。

不用运行就能看的在 `dotnet test` 里（`GrammarTests`）：每条正则都能编译、capture 只引用存在的分组、引用的规则都在
（内置 C# 语法的那部分在没装 VS Code 的机器上跳过）、清单和服务端说的是同一种语言和设置、样例本身没有解析错误。

## 补全是怎么接上的

候选都来自服务端，扩展只做换算：种类按名字从协议的编号换成编辑器的（两边的编号不对应），文档转成 `MarkdownString`，
要替换的范围和要插入的文字照搬——带 `$1` 的是片段，转成 `SnippetString`。服务端用 `null` 说“这里没有可给的”，扩展原样返回
`null`，编辑器就不弹空的列表。

- **触发字符**（`<` `@` `.` `=` `"` `'` 和空格）说了两遍：`package.json` 里语言的那一条给编辑器看，服务端在 `initialize` 的回答里
  也报一遍。两处必须一样，`GrammarTests` 和 `WireTests` 各守着一处。
- **值列表**：接受一个带值的属性后，光标在一对引号中间，这时该出这个属性的值。编辑器不会自己再问一次（引号里算字符串，
  默认不自动触发），扩展也不去改编辑器的设置（改了，`@code` 里写字符串时也会弹出文档里的单词）。做法是服务端在这种项上带一条
  命令 `arazor.suggestValue`，编辑器把文字放进去之后执行它，扩展稍等一下调用 `editor.action.triggerSuggest`。
  只有值确实是一个列表时才带这条命令：Arazor 没有可给的而编辑器又被要求显示列表时，它会退回去显示文档里的单词。
- **取消**：连续打字时编辑器不等前一个回答，取消令牌原样传给请求，服务端收到后放弃计算。

检查里对着的替身只认注册了什么：触发字符、每条消息的形状、项上的命令、以及那条命令确实让扩展去要了列表。列表在真的编辑器里
长什么样、过滤和排序是不是想要的，要在真的 VS Code 里看。

## C# 诊断是怎么来的

扩展这一头没有新东西：服务端发来的诊断带着严重程度（1 错误、2 警告），`publish()` 换成编辑器的 `DiagnosticSeverity`，
其余和 ARZ 的诊断走同一条路。

都在服务端：它把每个 `.arazor` 生成的 C#，和工程自己的 C#、工程里别的源生成器的产出（Avalonia 的也在内）一起编译，向 C# 编译器
要诊断，再按生成时留下的对照表换算回文件里的位置——用户写的每一段 C# 都是原样进生成代码的，所以换算是精确的，波浪线落在写它的
那几个字符上，而不是一行。只问打开的文件。ARZ 的和 C# 的在同一次发布里一起到，所以不会先出一种、再换成另一种地闪。
哪些不说、为什么宁可不说，见仓库 README 的「[IDE 支持](../../README.md#ide-支持)」。

## 跳转定义是怎么来的

扩展这一头只做换算：发 `textDocument/definition`，把回来的位置换成编辑器的 `Location`，没有可去的原样返回 `null`。服务端只有一处
可去时发的是一个位置，几处时是一个数组——协议允许两种写法，扩展都接。

都在服务端，分两层。标签名、属性名走悬停那条路：绑定器解析出类型和成员，组件的成员再到编译结果里按名字找到它在组件文件 `@code`
里的声明。用户写的 C# 走 C# 诊断那一轮的编译：按生成时留下的对照表，把光标在文件里的位置换成生成代码里的位置，问编译器这个名字
指什么，再把编译器说的声明位置换算回文件。所以是精确的，落在声明的那个名字上；工程加载完之后每次 2 毫秒以内，不用再编译什么。
引用的程序集里（Avalonia、.NET）没有源码可去，回答 `null`，编辑器自己显示“未找到定义”。

## F5 调试

用 VS Code 打开仓库根目录，按 F5（配置在 `.vscode/launch.json`）：先把语言服务发布到 `ide/vscode/server`，再开一个
Extension Development Host 并打开示例的 `VirtualList.arazor`。扩展的输出在那个窗口的「输出 → Arazor」；
打开设置 `arazor.log` 还能看到服务端自己的日志。

## 发布

还没有发布到扩展市场。`build.sh` 打出的 vsix 可以在扩展面板里「… → 从 VSIX 安装」。
