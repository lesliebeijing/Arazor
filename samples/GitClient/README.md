# GitClient — Arazor Git 客户端示例

![GitClient](Screenshot.png)

一个可以直接用的桌面 Git 客户端示例：打开本机仓库，查看更改，暂存 / 取消暂存，阅读 diff，
写提交说明并提交，浏览历史提交，切换分支，以及拉取 / 推送。

它把 Git 操作放在 `Services/GitService.cs`，界面全部写在 `MainView.arazor`。示例直接调用系统
`git` CLI，而不是 LibGit2Sharp 或自己实现 Git 对象模型。

## 运行

需要 .NET 10 和 PATH 上的 `git`：

```bash
dotnet run --project samples/GitClient/GitClient.csproj
```

在空状态可以：

- 输入仓库或任意子目录的路径，点“打开路径”；
- 点“选择文件夹…”；
- 点“打开当前目录” —— 在仓库根目录运行时会直接打开 Arazor 仓库。

打开后顶部会显示仓库名、路径和当前分支。界面分三栏：

| 区域 | 内容 |
|---|---|
| 左栏 | 本地分支（点击切换）、最近 100 个提交（点击查看完整 `git show`） |
| 中栏 | 更改列表：已暂存 / 未暂存分别显示；每行有“暂存”或“取消暂存”；下方是提交说明和提交按钮 |
| 右栏 | 当前选中文件的工作区 / 暂存区 diff，或选中提交的 `git show` |

`Ctrl+Enter`（macOS 也可 `⌘+Enter`）提交已暂存内容。顶部“拉取”使用 `git pull --ff-only`，
“推送”使用 `git push`。操作完成后自动刷新状态。

## 核心用法

`GitService` 的 API 很小，UI 只调用这些方法：

```csharp
var root = await GitService.ResolveRepositoryAsync(path);
var status = await GitService.GetStatusAsync(root.Output);      // git status --porcelain=v1 -z
var branches = await GitService.GetBranchesAsync(root.Output);  // git branch
var commits = await GitService.GetCommitsAsync(root.Output);    // git log
var diff = await GitService.GetDiffAsync(root.Output, "README.md", staged: false);

await GitService.StageAsync(root.Output, "README.md");
await GitService.StageAllAsync(root.Output);
await GitService.CommitAsync(root.Output, "Update README");
await GitService.SwitchBranchAsync(root.Output, "feature");
```

`GitService.ToRows(status)` 把 porcelain 状态转成界面行；同一个文件同时有 staged 和 unstaged
修改时，会显示成两行，各有独立的“暂存 / 取消暂存”按钮。详情见
[`Models/GitModels.cs`](Models/GitModels.cs) 和 [`Services/GitService.cs`](Services/GitService.cs)。

窗口内的状态、列表和差异都由 Arazor 的 `[State]` / `ReactiveList` / `@template` 驱动；
分支和更改按钮分别调用 `SwitchBranchAsync`、`ToggleStageAsync`。真正的操作都发生在
`GitService` 里，不会在 UI 里拼 shell 字符串（使用 `ProcessStartInfo.ArgumentList`）。

## 测试

测试会在临时目录创建真实 Git 仓库，设置本地 `user.name` / `user.email`，然后运行真实的 Git 命令：

```bash
dotnet test samples/GitClient/tests/GitClient.Tests/GitClient.Tests.csproj \
  -p:NuGetAudit=false
```

覆盖：

- `status` / `branch` / `log` / 工作区 diff / 暂存区 diff / 未跟踪文件 diff；
- `add` / `restore --staged` / `add -A` / `commit`、分支创建与切换；
- porcelain 改名和带空格路径解析；
- headless UI 打开仓库、选择更改查看 diff、暂存、提交、查看新提交。

可选截图：

```bash
GITCLIENT_SCREENSHOT_PATH=samples/GitClient/Screenshot.png \
  dotnet test samples/GitClient/tests/GitClient.Tests/GitClient.Tests.csproj \
  --filter FullyQualifiedName~ScreenshotTests -p:NuGetAudit=false
```

## 边界

这是一个客户端示例，不是完整 Git 工具：没有 merge / rebase 解决器、cherry-pick、stash、tag UI、
远程管理、历史重构或冲突解决 UI；历史只取最近 100 条。部分操作会真实修改当前仓库（暂存、
提交、切换分支、拉取、推送），适合先在测试仓库里试用。没有文件系统 watcher，外部改动后点“刷新”即可。
