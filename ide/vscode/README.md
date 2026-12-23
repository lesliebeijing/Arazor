# Arazor for VS Code

`.arazor` 在 VS Code 里的支持：语法着色、诊断、悬停（`@code` 和表达式里的名字也有）、签名帮助、大纲和面包屑、跳转定义
（包括跳进引用的程序集，和引用的工程里的源文件）、查找所有引用、重命名、文档高亮、补全（标记这一层的、`@using` `@inherits` `@implements` 这几行，和文件里的 C#）、
代码操作（灯泡）、格式化（文档、选中区域），还有一条带热重载运行工程的命令。文件写到一半也能用。
能做什么、设置、限制见文档站的「[IDE 支持](https://lesliebeijing.github.io/Arazor/reference/ide#ide-支持)」，热重载见「[热重载](https://lesliebeijing.github.io/Arazor/reference/hot-reload#热重载)」。

## 这个目录里有什么

| | |
|---|---|
| `syntaxes/arazor.tmLanguage.json` | 语法着色（TextMate）。标记、指令属性和属性值是这里自己的规则；其中的 C# 引用编辑器内置的 C# 语法（`source.cs#…`），`package.json` 里的 `embeddedLanguages` 再把标了 `source.cs` 的区域当成 C#。 |
| `language-configuration.json` | 括号、自动闭合（包括 `@*` → `*@`）、缩进。 |
| `syntaxes/arazor-csharp.tmLanguage.json`、`language-configuration-csharp.json` | 语言 `arazor-csharp`，只给服务端提供的反编译文档用，编辑器按名字的形状认它（见“引用程序集里的文档是怎么来的”）；着色引用编辑器内置的 C# 语法。不用 C# 文件自己的语言：那会让 C# 扩展去管一个没有文件的文档。 |
| `src/extension.js` | 扩展入口：启动语言服务，让文档、设置、磁盘上的文件跟着编辑器走，把诊断、悬停、跳转定义、查找引用、重命名、文档高亮、补全、签名帮助、大纲、代码操作、格式化、消息、进度接到窗口上；编辑器选中一个 C# 的补全项时，再向服务端要它的说明；资源管理器里改文件名时问服务端要跟着改的，改完存盘；用文件系统提供器把服务端反编译出来的只读文档交给编辑器；一条命令在终端里用 `dotnet watch` 运行工程（热重载）。 |
| `src/lsp-client.js` | LSP 客户端，不依赖任何 npm 包：stdio 分帧、请求、通知、取消；握手完成前不发请求，也不发通知。 |
| `package.json` | 扩展的清单：语言、语法、设置、命令。 |
| `licenses/` | 随包带上的第三方许可证：反编译用的 ILSpy 库（`ICSharpCode.Decompiler`，MIT）。 |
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
设置开关、悬停、跳转定义（包括跳进反编译的只读文档）、查找引用、文档高亮、重命名（名字、组件连文件、资源管理器里改文件名和改完存盘）、
签名帮助（打 `(` 和 `,` 的时候，重载和光标所在的参数）、大纲（块、规则、`@code` 的成员，写到一半的文件也有）、
代码操作（拼错的属性名改成最接近的、写了两次的属性删掉后写的：每条带着它消掉的那条诊断，和界面上显示的那条一模一样）、
格式化（整篇按编辑器的缩进设置来；选中区域只动碰到的行，结果和整篇一样；该是的什么都不给）、
补全（标记这一层的；`@using`；文件里的 C#，连同选中一项时才取说明），提问失败时输出里留一行、编辑器放弃时服务端被告知，
服务端死掉和重启，热重载命令挑哪个工程、怎么问、问过一次就记住（对着替身的终端和选择框，不真的运行什么），到关闭、退出，
一路走到底。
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
- **取消**：每一种提问都一样——连续打字时的补全、光标移走了的悬停、改名框里按了 Esc。编辑器不等前一个回答，取消令牌传给请求
  （`$/cancelRequest`），服务端收到后不等了。没被取消、又没答上来的提问，在「输出 → Arazor」里留一行。
- **启动时的提问**：扩展一激活，编辑器就可能来问补全、悬停，而这时服务端还在握手、还不知道打开着哪些文档。握手完成前
  发过去的问题，服务端会搁置起来并且永远不回答；文档还没告诉它就问，它回答“没有”。所以客户端把问题留到发了 `initialized`
  之后，扩展再留到它把打开的文档告诉服务端之后（`lsp-client.js` 的 `request`、`extension.js` 的 `start`）。通知也一样，而且更糟：
  握手完成前发过去的 `didOpen`，服务端直接丢掉、不吭声，它就不知道这个文档开着。所以通知也留到 `initialized` 之后，先发的先走。
  `check-extension.mjs` 第一步就守着这条：把 `initialized` 扣住不放，先问一句。

检查里对着的替身只认注册了什么：触发字符、每条消息的形状、项上的命令、以及那条命令确实让扩展去要了列表。列表在真的编辑器里
长什么样、过滤和排序是不是想要的，要在真的 VS Code 里看。

## C# 补全是怎么来的

扩展这一头多了一件事。文件里 C# 的那一列有一千多项，每一项的说明（完整的声明加 XML 文档）不随列表发——太大了——列表里
每一项只带两样：哪个文档、这一项是列表里的第几个。编辑器显示列表、用户把光标移到某一项上时，会调 `resolveCompletionItem`，
扩展这时才发 `completionItem/resolve`，把回来的说明放到那一项上，于是右侧的说明面板里出现签名和文档。标记这一层的项（标签、
属性、固定的值）本来就带着说明来的，扩展不会为它们再问一次。

都在服务端。写到一半的文件解析不了，所以服务端不看整个文件：把文件读到光标为止，在光标处补一个名字，再按光标所在的位置补上
还没写的闭合（属性的引号、标签的 `>`、块的 `}`、元素 `@code` 之前没闭合的括号），后面接上文件自己的 `@code`——拿这一段去生成
这个文件的类，换进上一次编译的结果里，然后问编译器：这个位置能写哪些名字（`@` 之后）、前面那个东西有哪些成员（`.` 之后）、
这里是在写类型、写特性还是在写对象的初始化器。所以 `@code` 还没写出来的成员不会有，而写到一半的标记不碍事。
排序也在服务端：每一项带着给它的 `sortText`，离光标近的（局部变量、组件自己的成员）在前，然后是关键字、工程里的类型，
最后是别的程序集里的类型；编辑器按输入过滤，再按它的匹配和这个顺序排。

## C# 诊断是怎么来的

扩展这一头没有新东西：服务端发来的诊断带着严重程度（1 错误、2 警告），`publish()` 换成编辑器的 `DiagnosticSeverity`，
其余和 ARZ 的诊断走同一条路。

都在服务端：它把每个 `.arazor` 生成的 C#，和工程自己的 C#、工程里别的源生成器的产出（Avalonia 的也在内）一起编译，向 C# 编译器
要诊断，再按生成时留下的对照表换算回文件里的位置——用户写的每一段 C# 都是原样进生成代码的，所以换算是精确的，波浪线落在写它的
那几个字符上，而不是一行。只问打开的文件。ARZ 的和 C# 的在同一次发布里一起到，所以不会先出一种、再换成另一种地闪。
哪些不说、为什么宁可不说，见文档站的「[IDE 支持](https://lesliebeijing.github.io/Arazor/reference/ide#ide-支持)」。

## 跳转定义是怎么来的

扩展这一头只做换算：发 `textDocument/definition`，把回来的位置换成编辑器的 `Location`，没有可去的原样返回 `null`。服务端只有一处
可去时发的是一个位置，几处时是一个数组——协议允许两种写法，扩展都接。

都在服务端，分两层。标签名、属性名走悬停那条路：绑定器解析出类型和成员，组件的成员再到编译结果里按名字找到它在组件文件 `@code`
里的声明。用户写的 C# 走 C# 诊断那一轮的编译：按生成时留下的对照表，把光标在文件里的位置换成生成代码里的位置，问编译器这个名字
指什么，再把编译器说的声明位置换算回文件。所以是精确的，落在声明的那个名字上；工程加载完之后每次 2 毫秒以内，不用再编译什么。
引用的程序集里（Avalonia、.NET）没有源码可去：回答的是服务端自己提供的一个地址，见下一节。别的源生成器产出的类型不去，回答 `null`。

## 引用程序集里的文档是怎么来的

跳转定义落在 Avalonia、.NET 的类型或成员上时，服务端回的地址是它自己的方案，像
`arazor-metadata://avalonia.controls/TextBlock%20%5BAvalonia.Controls%5D.cs?type=Avalonia.Controls.TextBlock&assembly=…`，范围落在声明的那一行。
扩展为这个方案注册了一个**只读的文件系统提供器**：编辑器打开这个地址时来问它 `stat`、`readFile`，它向服务端要文本（`arazor/metadata`）。
服务端用 ILSpy 的反编译库把那个类型反编译成 C#——每个类型只反编译一次，之后从缓存给。

编辑器按文件名判断语言，名字以 `.cs` 结尾的是 C# 文件——C# 扩展接手每一个这样的文档，磁盘上有没有这个文件都一样。所以语言
`arazor-csharp` 在清单里按名字的形状声明（`filenamePatterns`：`*[[]*[]].cs`，即“一个名字、一个空格、一对方括号、`.cs`”），服务端给的
地址一律是这个形状（类型的 `Button [Avalonia.Controls].cs`，命名空间的 `System [namespace].cs`）：编辑器据此从一开始就把它们放进这个
语言，C# 扩展看不见它们。通配符里 `[` `]` 是字符组，字面量写成 `[[]`、`[]]`；单独一个 `]` 会变成空的字符组，整条规则就作废，而且不报错。

不由扩展在文档打开时去切换语言。编辑器每次重新做一份文档都按名字把语言改回去，扩展再改过来，两边一来一回，C# 扩展每回都要接手一个
新打开的 C# 文档——渲染进程、扩展宿主和 C# 的语言服务就这样一起忙个不停。名字恰好也是这个形状的普通文件会被放进这个语言；要改回去，
在 `files.associations` 里写一条（用户设置优先于扩展声明的）。

文档是只读的（注册时说了 `isReadonly`，写入、改名、删除一律拒绝），磁盘上没有文件，所以什么也不监听。

编辑器对提供器是整个要的：`watch`、`stat`、`readDirectory`、`createDirectory`、`readFile`、`writeFile`、`delete`、`rename` 八个方法一个不少，
还得有 `onDidChangeFile`——少一个，扩展根本激活不了。替身按编辑器的方式逐个核对。

## 查找引用、重命名是怎么来的

扩展这一头接了三样。`textDocument/references`（Shift+F12）和 `textDocument/documentHighlight`（光标停在一个名字上时标出本文件里的其它
出现处）是直接问。重命名分两步：`prepareRename` 说光标下要改的是哪几个字符、框里放什么名字，`textDocument/rename` 说改完之后每个文件里
是什么，扩展把它换成编辑器的 `WorkspaceEdit`——按文档的地址（`Uri`）设文字改动，组件改名时还有文件改名。编辑器只认这两个名字：提供器
上叫别的名字的方法（比如 `provideRenameRange`）它从来不问，什么都不发生。服务端拒绝时回的是一个错误，原因在内层；扩展把原因原样抛给
编辑器，编辑器显示在光标旁（改名框）或者一条通知里（拒绝改名）。

第三样在资源管理器里。改一个 `.arazor` 的文件名，编辑器先发 `onWillRenameFiles`，扩展问服务端 `workspace/willRenameFiles`，把回来的改动
作为 `WorkspaceEdit` 交给编辑器。组件的名字就是文件名，所以 `Counter.arazor` 改成 `Tally.arazor` 时，所有 `<Counter` 和 C# 里的 `Counter`
一起改。编辑器把这些改动做上去，但**不存盘**（它只给编辑器里按 F2 的改名存盘）。所以扩展记下这次说出的改动里哪些文件之前是干净的，
等编辑器发 `onDidRenameFiles` 时把它们存盘；之前就有未保存内容的留给用户，`files.refactoring.autoSave` 关掉时也不存。

都在服务端，分两层。用户写的 C# 走 C# 诊断那一轮的编译结果，用 Roslyn 自带的 `SymbolFinder` 在整个工程里找——对象初始化器、`nameof`、
特性、构造函数这些特例它都处理了；位置按对照表换算回文件。标记这一层的名字（标签名、属性名、回调）不在那段 C# 里，逐个文件走文件模型，
用绑定器解析成符号再比。两层的结果按（文件，范围）去重：`@bind` 在生成代码里读一次写一次，只算一处。

改名之前服务端先看新名字：是不是合法的 C# 名字，同一个类型里有没有同名成员，同一层有没有同名的类型或命名空间，局部变量和周围撞不撞名。
不做 Roslyn 那种全量检查（新名字遮住别的名字这类不查）——改完诊断立刻会显示。

F12、Shift+F12、F2 可能要等。刚打开编辑器时工程还在加载（几秒）：悬停、文档高亮等 2 秒就放弃，这三样最多等 10 秒；等的途中文件又变了，
就等新一轮，而不是干等到超时。编辑器放弃了，取消令牌传到服务端，它立刻停。

## 代码操作、格式化是怎么来的

都是直接问，不改回答的内容。`textDocument/codeAction`（灯泡、Ctrl+.）带着编辑器给的范围去问；回来的每一条是一个动作，带着它要消掉的那条诊断
和它的改动。扩展把它换成编辑器的 `CodeAction`：`kind` 是 `quickfix`，`diagnostics` 是那一条诊断（编辑器据此把动作列在诊断下面），
`edit` 是本文件的文字改动（和重命名用的是同一个换算）。`context.diagnostics` 没有送过去：服务端按范围自己找诊断，不依赖编辑器当时显示的是哪几条。

`textDocument/formatting`（Shift+Alt+F）和 `textDocument/rangeFormatting`（Ctrl+K Ctrl+F）带着编辑器的缩进设置去问（`tabSize`、`insertSpaces`），
服务端按它缩进；回来的是每一行的一段改动（行首到行尾，前面加上缩进），`@code` 块是整块一段（Roslyn 可能把一个花括号挪到自己的一行）。
没有要改的就是 `null`，提供器回 `undefined`，编辑器什么都不做。

Visual Studio 的扩展接的是同一个服务端，这两项在那里还没有单独验证过。

## 热重载命令是怎么来的

扩展这一头只做三件事：挑工程、开终端、记住选过什么。命令 **Arazor: Run with Hot Reload**（`arazor.hotReload`）：

- **挑工程**：`findFiles('**/*.csproj')`，去掉 `bin`、`obj`、`node_modules`、`.git` 里的。能运行的（工程文件里写着
  `<OutputType>Exe` 或 `WinExe`）、带 `.arazor` 的排在前面；只有库的时候退而求其次。不问 MSBuild，读工程文件就够了。
  几个都行时取当前编辑器里那个文件所在的工程；再不行弹一次选择框，记住选的那个，编辑器开着就不再问（选的那个不在了才再问）。
- **开终端**：`createTerminal({ shellPath: dotnet, shellArgs: ['watch', 'run', '--project', …] })`——让终端直接运行 `dotnet`，
  不是给 shell 发一行命令。这样路径不用加引号，PowerShell、cmd、bash 都一样；`dotnet` 就是设置 `arazor.dotnetPath` 里那个，
  没设的话按语言服务的办法找。不加 `--non-interactive`：粗鲁编辑要重启时，`dotnet watch` 就在这个终端里问。
- **一个工程一个终端**：命令再执行一次，只是切回那个终端，不开第二个 `dotnet watch`；终端关了（或者 `dotnet watch` 退出了），
  下次再开一个新的。

热重载本身不在这里：监听、编译、把增量送进应用是 `dotnet watch` 的事，换实例在运行时里（文档站的「热重载」）。
扩展只是让它一条命令就能开始。

## 断点调试

`@code` 里也能打断点（0.12.0 起），用的就是 `.cs` 用的那个 C# 调试器。生成器给生成的 C# 写了 `#line`，指回 `.arazor`
文件，所以 PDB 里的语句位置本来就在 `.arazor` 里；调试器能绑上，`.cs` 一样停。

要做的只有两件事：

- 扩展的清单里给 `arazor` 语言声明了 breakpoint（`package.json` 的 `contributes.breakpoints`）。VS Code 只允许在
  有这种声明的语言里打断点；没有这一条，点行号左边什么也不会出现（或者只对 `.cs` 有效）。这一点跟调试器无关：
  编辑器先不让打，调试器就收不到。旧版扩展没有这一条，临时的办法是在设置里打开 `"debug.allowBreakpointsEverywhere": true`
  ——它对所有语言都有效。
- 用 **Debug** 构建跑工程，和调试 `.cs` 一样：已经有 C# 的启动配置（C# Dev Kit 给这个工程生成的，或者 `.vscode/launch.json`
  里的 `coreclr`）就直接按 F5；没有的话新建一个，指向工程的 `bin/Debug/net10.0/<工程名>.dll`，先 build 再启动。
  Release 构建里代码会被优化，断点可能不生效或停在别处；调试用 Debug。

热重载的命令（**Arazor: Run with Hot Reload**）跑的是 `dotnet watch run`，没有接调试器，那里的断点不会停；
要调试就按上面的办法启动。标记里的 C# 表达式也按同样的方式指回去，但只有真的生成了代码的那几行有位置；断点打在
普通标记行上可能一直不生效，落在 `@code` 的语句或表达式上。

## F5 调试

用 VS Code 打开仓库根目录，按 F5（配置在 `.vscode/launch.json`）：先把语言服务发布到 `ide/vscode/server`，再开一个
Extension Development Host 并打开示例的 `VirtualList.arazor`。扩展的输出在那个窗口的「输出 → Arazor」；
打开设置 `arazor.log` 还能看到服务端自己的日志。

## 发布

扩展在扩展市场里：[Arazor](https://marketplace.visualstudio.com/items?itemName=lesliebeijing.arazor)。热重载的命令从 0.11.0 起。
市场上的版本还没跟上时，`build.sh` 打出的 vsix 可以在扩展面板里「… → 从 VSIX 安装」。

GitHub Actions 的 `native-aot.yml` 每次运行都跑 `build.sh`（`vscode-extension` job），把 `dist/arazor-vscode-<版本>.vsix` 作为
artifact 上传；推送版本 tag 时 `publish-vscode` 用受信任发布（`npx @vscode/vsce@4.1.1 publish --oidc --skip-duplicate --packagePath`）
把它推到 Marketplace，GitHub Release 也挂着它。版本是 `package.json` 的 `version`，和仓库 tag 的版本无关：要发新的扩展版本就改它；
已经在市场里的版本会被跳过。这个 job 的 `id-token: write` 换来的凭据由 publisher `lesliebeijing` 的 Trusted Publishing policy 认
（Repository owner `lesliebeijing`、Repository `Arazor`、Workflow `native-aot.yml`）。
