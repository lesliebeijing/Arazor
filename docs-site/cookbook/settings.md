# 保存设置

设置放到 `Environment.SpecialFolder.ApplicationData` 下应用自己的目录。JSON 用源生成的
`JsonSerializerContext`，这样发布 NativeAOT 时不需要反射的路由。

```csharp
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed record AppSettings(string Theme = "System", int FontSize = 14);

[JsonSerializable(typeof(AppSettings))]
internal partial class SettingsJson : JsonSerializerContext
{
}

static class SettingsFile
{
    public static string Path { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MyApp", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(Path)) return new AppSettings();
            return JsonSerializer.Deserialize(File.ReadAllText(Path), SettingsJson.Default.AppSettings) ?? new AppSettings();
        }
        catch (Exception) // 文件坏了或没有权限：用默认值，不拦住启动
        {
            return new AppSettings();
        }
    }

    public static void Save(AppSettings settings)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        File.WriteAllText(Path, JsonSerializer.Serialize(settings, SettingsJson.Default.AppSettings));
    }
}
```

在页面里加载一次 `Load()`，把结果放进 `[State]` 或 store；用户改设置时调用 `Save(...)`。
如果设置会写很多次，像 FlowDeck 那样先写临时文件再替换，避免写到一半断电留下半个 JSON。
