# VideoDemo — VideoPlayer 控件示例

这个 Arazor 工程演示 [TKCode.Arc.Video](https://github.com/AIDotNet/TKCode.Arc) 的 `VideoPlayer`。
玩家带内置控件：播放/暂停、时间轴、音量、倍速、字幕和全屏；视频画面由 `VideoSurface` 绘制在
Avalonia 的合成树里。

## 运行

```bash
dotnet run --project samples/VideoDemo/VideoDemo.csproj
```

需要 .NET 10。示例使用 `TKCode.Arc.Video` 1.3.4 和 `TKCode.Arc.Video.Native` 1.3.4：
macOS 使用 AVFoundation，Windows 使用 Media Foundation，Linux 使用 GStreamer。原生库随 NuGet 包的
`runtimes/<rid>/native` 分发；原生后端不可用时会退到模拟后端。

## 关键用法

在 `Program.cs` 注册 Arc 和原生视频后端：

```csharp
.UseArc(arc => arc
    .UseArcControls()
    .UseArcVideoNative()
    .WithTheme(t => t.Appearance(ArcAppearance.System).Accent(ArcAccentPreset.Blue)))
```

在 `MainView.arazor` 中使用控件：

```razor
@using ArcVideoPlayer = TKCode.Arc.VideoPlayer
@using ArcVideoSource = TKCode.Arc.VideoSource

<ArcVideoPlayer Source="@_source" Title="Arazor Video Demo"
                Volume="0.8" IsLooping="True" ShowControls="Always" />

@code {
    [State] private ArcVideoSource? _source;

    protected override void OnMount()
    {
        base.OnMount();
        _source = ArcVideoSource.FromFile(
            Path.Combine(AppContext.BaseDirectory, "Assets", "sample.mp4"));
    }
}
```

右上角的“选择本地视频…”调用系统文件选择器，再执行
`_source = ArcVideoSource.FromFile(path)`。播放远程地址用
`ArcVideoSource.FromUri(new Uri("https://.../video.mp4"))`。
`Assets/sample.mp4` 是仓库自带的小视频（测试图 + 提示文字），随构建复制到输出目录。

## 文件

- `MainView.arazor` — `VideoPlayer`、示例视频加载和本地视频选择。
- `Assets/sample.mp4` — 示例视频。
- `Program.cs` / `App.cs` — Avalonia、Arc 和视频后端注册。
