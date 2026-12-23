# 打包

```bash
pack/osx-arm64-aot.sh       # 在 macOS 上运行 → dist/Arazor.Demo-osx-arm64-aot.zip（原生，Apple Silicon）
pack/win-x64-jit.sh         # 在 macOS 上运行 → dist/Arazor.Demo-win-x64-jit.zip（Windows 自包含，JIT，不是原生）
pack\win-x64-aot.cmd        # Windows 上运行      → dist\Arazor.Demo-win-x64-aot.zip（原生，x64）
pack/nuget.sh               # 任何系统           → dist/nuget/ 下的 Arazor、Arazor.Testing、Arazor.LanguageClient 和 Arazor.Templates 四个 .nupkg，先按使用者的方式各验证一遍
```

**最省事的出包方式是 GitHub Actions**：推送到 `main`（只改了 `*.md` 或 `LICENSE` 的推送不算），或者在 Actions 页面手动运行
「Native AOT packages」，
[`.github/workflows/native-aot.yml`](https://github.com/lesliebeijing/Arazor/blob/main/.github/workflows/native-aot.yml) 会在 macOS arm64 和 Windows 的 runner 上各跑一遍
上面两个原生包的脚本，把 `Arazor.Demo-osx-arm64-aot.zip` 和 `Arazor.Demo-win-x64-aot.zip` 挂在该次运行页面的
Artifacts 里（下载需要登录 GitHub，保留期默认 90 天，以仓库设置为准）。每个 job 还会把打好的 zip 解开，从解开的目录里
再跑一遍 `--check` 和 `--check-ui`，所以 job 是绿色的就表示包在目标系统上能跑；体积、SHA-256 和构建用的 SDK 版本
写在这次运行的标注（Notice）里。两个 job 各两分钟左右。还有一个 job 在 Linux 的 runner 上跑单元测试（不开窗口）：
它失败了，这次运行就算失败，发布和 Release 也都不进行。还有一组 `window` job，在三个系统的 runner 上各用 JIT 构建示例、开一次真窗口
（见[真实窗口的验证](/guide/real-window#真实窗口的验证)）。名字是 `ci-*` 或 `ci/*` 的分支推送时，整个工作流照样跑（打包但不发布）。推送 `0.1.0` 或 `v0.1.0` 这样的版本 tag 时，这两个包和两个 IDE 扩展的 `.vsix` 还会发布成一个
GitHub Release（说明里带 SHA-256）：在仓库的 [Releases](https://github.com/lesliebeijing/Arazor/releases) 页面里（比如
[0.1.0](https://github.com/lesliebeijing/Arazor/releases/tag/0.1.0)），不用登录就能下载，也不会过期。

NativeAOT 不能跨操作系统编译（在 macOS 上发布 `win-x64` 时 SDK 直接报 `Cross-OS native compilation is not supported`），
所以 Windows 的原生包必须在 Windows 上生成。自己构建的话：把工程目录拷过去（去掉 `bin`、`obj`、`dist`），运行 `pack\win-x64-aot.cmd`。那里需要 .NET 10 SDK 和 Visual Studio 2022 的「使用 C++ 的桌面开发」工作负载
（提供 `link.exe` 和 Windows SDK）；脚本在发布后会自动运行 `--check` 和 `--check-ui`，两者都通过才打出 zip。

上面的脚本都带 `ArazorHeadlessCheck=true`，所以两个平台的包验证方式相同（包内有 `README.txt`）；
去掉这个属性就是不含 `--check-ui` 的普通发布（`--check-window` 仍然在）。在 Windows 上 `Arazor.Demo.exe` 是窗口程序，`--check` / `--check-ui`
会把输出写到启动它的那个控制台窗口里。

**NuGet 包用受信任发布（Trusted Publishing），哪里都不用保存 API key。** `nuget` job 在每次运行时都打包：`Arazor` 本身，测试辅助包
`Arazor.Testing`，项目模板 `Arazor.Templates`，以及语言服务的客户端 `Arazor.LanguageClient`（只含客户端程序集，不依赖任何包）。它把 `Arazor` 交给两个只引用了包的工程去用（`tests/Package/`：一个用 Arazor 写的小类库，
一个只通过这个类库拿到 Arazor 的测试工程），再从模板包启动一个应用和它的测试工程、在仓库之外编译一遍并把测试跑一遍（`templates/`），
所以每次推送到 `main` 都会知道这四个包是不是还好的。NuGet.org 上这个仓库的受信任发布策略要认得这四个包 id。
只有版本 tag 才发布：`publish-nuget` job 声明 `id-token: write`，GitHub 给它一个签名令牌，`NuGet/login` 拿它向 NuGet.org 换一个
有效期一小时的临时 API key，然后 `dotnet nuget push`。NuGet.org 登记的受信任发布者认的是工作流文件的名字（`native-aot.yml`），
所以推送的 job 只能放在这个文件里。推到 NuGet.org 的版本收不回来，同版本也不能重传，因此先验证、后发布，GitHub Release 也排在它后面：
一个版本 tag 要么全部发出去，要么重跑。在 Actions 页面手动运行只做到换取 API key 这一步，不推送，可以在花掉一个版本号之前
确认发布者配置是对的。

**IDE 的两个扩展也在这里构建，并随版本 tag 发布。** `vscode-extension` job 在 Linux 的 runner 上运行 `ide/vscode/scripts/build.sh`，
`vs-extension` job 在带 Visual Studio 2026 的 `windows-2025` runner 上运行 `ide\vs\scripts\build.ps1`；两边都是把语言服务发布进扩展、
把包打出来、再解开检查一遍，两个 `.vsix` 每次运行都作为 artifact 上传。只有版本 tag 才发布：`publish-vscode` 用
`vsce publish --oidc`；`publish-vs` 用 `Microsoft.VSSDK.BuildTools` 18.11.1098 里的 `VsixPublisher.exe`，工作流自己用 GitHub 的
OIDC 令牌换一个 15 分钟有效的凭据，再以 `-personalAccessToken` 交给它（18.13 的 VsixPublisher 上传会得到 VS30063，18.12.1606
认证会得到 VsixPub0031，18.11.1098 的 `-oidc` 交换没带 api-version、VsixPub0047）。和 NuGet 一样是受信任发布（job 声明
`id-token: write`，不用保存 PAT）。
在 publisher `lesliebeijing` 的 Trusted Publishing 页面建一条 policy：
Repository owner `lesliebeijing`、Repository `Arazor`、Workflow `native-aot.yml`；两个市场都认它。扩展在
[VS Code Marketplace](https://marketplace.visualstudio.com/items?itemName=lesliebeijing.arazor) 和
[Visual Studio Marketplace](https://marketplace.visualstudio.com/items?itemName=lesliebeijing.lesliefangarazor)，
两个 `.vsix` 也挂在同一个 GitHub Release 上。扩展的版本是各自清单里的（`ide/vscode/package.json` 的 `version`、
`ide/vs/Arazor.VisualStudio/Arazor.VisualStudio.csproj` 的 `Version`，VSIX 清单里的版本一起改），跟 tag 的版本无关：tag 发的是当时
清单里的扩展版本。VS Code 市场里已有的版本会跳过（`--skip-duplicate`），Visual Studio 的同版本会被覆盖，所以重跑同一个 tag 也没有问题。
