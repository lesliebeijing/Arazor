# Arazor samples

Each folder is a complete desktop application — not a snippet library — with its own README and, for most, a headless test project.
They are meant to be read as whole applications: open the README for what it shows, then its `.arazor` files.

## Where to start

| Sample | What it shows |
|---|---|
| [SnippetVault](SnippetVault/README.md) | editors, dialogs, shortcuts, persistence, file import/export, 2,000-row virtualization |
| [FlowDeck](FlowDeck/README.md) | pointer drag, undo/redo, menus, async save, multiple boards |
| [LogLens](LogLens/README.md) | background log tail, batched UI updates, filters, 100,000-row lists |
| [Branch](Branch/README.md) | recursive components, keyed rows, a store with provide/context |
| [Lumen](Lumen/README.md) | custom drawing, async image decoding, thumbnail cache, multiple windows |
| [Inkstone](Inkstone/README.md) | inline text, Markdown, dynamic images, local file editing |
| [GitClient](GitClient/README.md) | real git repositories: status, staging, diff, commits, branches, history |
| [Zipster](Zipster/README.md) | archive manager: ZIP/TAR/GZ/7Z/RAR reading, creation, extraction, CRC |
| [SemiAvaloniaDemo](SemiAvaloniaDemo/README.md), [TKCodeArcDemo](TKCodeArcDemo/README.md) | third-party control libraries |
| [WebViewDemo](WebViewDemo/README.md), [VideoDemo](VideoDemo/README.md) | native WebView and video player |

## Note on the syntax in these samples

`FlowDeck`, `LogLens` and `SnippetVault` were rewritten when 0.8 arrived and show the current style: `@style` / `@theme`, `[Shortcut]`,
the `Dialog` and `Toast` services, the inner kit and `Arazor.Testing`. Some older samples still use the earlier C# forms — `Styles.Add(new Style(...))`
in `App.cs`, a window-level `KeyDown` handler, hand-built dialogs. **Those forms are still supported and tested**; they are kept as examples of
the longer-established way and as migration material. For new code prefer the [Cookbook](https://lesliebeijing.github.io/Arazor/cookbook/)
and the three samples above.

## Running the tests

Each test project is an xUnit v3 executable; run it directly or through `dotnet test`:

```bash
dotnet test samples/SnippetVault/tests/SnippetVault.Tests/SnippetVault.Tests.csproj
dotnet test samples/GitClient/tests/GitClient.Tests/GitClient.Tests.csproj
```

On 2026-12-23 all eight test projects (277 tests) passed on this checkout. The GUI samples need their platform backend
(Avalonia.Desktop); the tests use Avalonia.Headless and do not open a window.
