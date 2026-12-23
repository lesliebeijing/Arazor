# 模板与项目骨架

`Arazor.Templates` 里有三种应用起点，另有一个给已有应用加测试的模板。都来自同一次发布，项目引用的 Arazor 版本和模板版本一致。

```bash
dotnet new install Arazor.Templates
dotnet new list arazor
```

| 模板 | 适合 | 里面有什么 |
|---|---|---|
| `arazor` | 第一次接触 Arazor、写一个小页面 | 一个窗口和一个 `MainView.arazor`：`[State]`、`@bind`、`@if`、`@style`、`@theme` 样式表。测试另用 `arazor-tests` 生成。 |
| `arazor-app` | 多页面的桌面应用 | 侧边栏导航、两个页面、store 和 `[Provide]` / `[Context]`、`@theme` 亮暗切换、`Dialog`、`Toast`、`[Shortcut]`，**自带 headless 测试工程**。 |
| `arazor-form` | 有校验和异步提交的表单、CRUD 页 | `ValidationField<string>` 规则与错误显示、`AsyncCommand` 的“保存中…”状态、`Dialog.Confirm` 删除确认、`Toast` 反馈、可编辑的 `ReactiveList<Contact>` 行列表，**自带 headless 测试工程**。 |
| `arazor-tests` | 给已有的 `arazor` 应用加测试 | 一个引用应用的测试工程、无头应用入口和一个冒烟测试，使用 `Arazor.Testing`。 |

```bash
dotnet new arazor -n Hello -o Hello
dotnet new arazor-app -n MyApp -o MyApp
dotnet new arazor-form -n MyApp -o MyApp
```

## `arazor-app`

生成的是一个小而完整的骨架：

- `AppStore.arazor`：只有 `@code` 的响应式 store（`Page`、`Name`、`Greeting`）；
- `MainView.arazor`：侧边栏 + `@if` 切换页面，`[Provide] public AppStore Store`，并 `Scope.Own(Store)`；
- `HomeView.arazor`：`[Context] public AppStore Store`；改名字，问候语跟着变，`Toast.Show` 给反馈；
- `SettingsView.arazor`：系统 / 浅色 / 深色主题按钮（`Application.RequestedThemeVariant`）与 `Dialog.Message`；
- `AppStyles.arazor`：`@theme` 亮暗变量、导航与卡片样式、`Dialog` 的类；
- `[Shortcut("Ctrl+H")]` / `[Shortcut("Ctrl+E")]`；
- `tests/<名字>.Tests/`：`MainWindow` 打开、页面切换的 headless 测试。

## `arazor-form`

- `Contact.cs`：不可变 `record`，编辑时替换整条；
- `MainView.arazor`：左边表单（名字、邮箱、两个 `ValidationField`、`AsyncCommand`），右边 `@foreach` + `@key` 的联系人列表；
- `Validators.Required(...)` 与邮箱正则规则；`Validate()` 失败时错误文字出现在字段下；
- 异步保存有“保存中…”状态，成功后 `Toast.Show`；
- “编辑”填回表单，“删除”走 `Dialog.Confirm`；
- `tests/<名字>.Tests/`：空表单校验、填好后添加的 headless 测试。

## 起完之后

```bash
cd MyApp
dotnet run
dotnet test tests/MyApp.Tests
dotnet publish -c Release -r osx-arm64 -p:PublishAot=true
```

Windows 把 `-r` 换成 `win-x64`。生成的项目都自带 `tests/**` 排除，测试工程不会被应用编译进去。模板里的代码都是最新写法；
若要换成别的前端壳子，删掉页面和导航即可，`App.cs` / `Program.cs` 仍是普通的 Avalonia 启动代码。

完整模板说明见 [模板包的 README](https://github.com/lesliebeijing/Arazor/blob/main/templates/README.md)；
如果只是想加一个页面，参考 [Cookbook](/cookbook/) 或 [参考索引](/reference/)。
