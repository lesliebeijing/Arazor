# Forge — working notes for agents

Follow the repository root [AGENTS.md](../../AGENTS.md) first. This file adds the Forge-specific rules.

## Project map

- `Forge.csproj`, `MainWindow.cs`, `MainView.arazor`, `App.axaml` — the product desktop app.
- `Models/`, `Services/` — workspace tree, tabs/documents, state, commands, file watcher.
- `Lsp/` — production LSP JSON-RPC client/session and server locator.
- `Editor/` — AvaloniaEdit background renderers for diagnostics and document highlights.
- `tests/Forge.Tests/` — all headless/integration tests (M0 probe tests are kept here too).
- `Probes/` — frozen M0 probe application and debug fixture; do not add product features to it.

## Commands

```bash
dotnet build src/Arazor.LanguageServer/Arazor.LanguageServer.csproj
dotnet build samples/Forge/Forge.csproj
FORGE_NETCOREDBG=/tmp/forge-m0-tools/netcoredbg/netcoredbg/netcoredbg \
  dotnet test samples/Forge/tests/Forge.Tests/Forge.Tests.csproj
```

`Forge.Tests` uses one Avalonia headless application (`Forge.App`) and disables test parallelization;
the state file and language-server log directory are injected into a temp folder by test helpers. Tests
that need netcoredbg skip when `FORGE_NETCOREDBG` is unset.

## Rules that have already cost time

- **AvaloniaEdit's Fluent theme must be included from compiled XAML** (`App.axaml`). A C# `StyleInclude`
  is fine in JIT/headless but fails in NativeAOT with IL2026 and a `XamlLoadException`.
- Window-level keyboard shortcuts must be registered with
  `Window.AddHandler(KeyDownEvent, ..., RoutingStrategies.Tunnel)`. A handler on `MainView` alone did
  not see Ctrl+P in the headless driver.
- A custom `AbstractMargin` needs a transparent fill in `Render` to receive pointer hits.
- Stop debugging with DAP `disconnect { terminateDebuggee: true }`; killing only the adapter leaves the
  debuggee alive.
- LSP full-text didChange is debounced 160 ms; the document version increments only when the change is
  actually sent. Ignore diagnostics with a version older than the tab's current version.
- Language-server documents use `.arazor` only. `.cs` is only sent as watched-file metadata.
- Do not add reflection-heavy JSON serialization. Use `JsonNode` with non-generic `JsonArray.Add(JsonNode)`;
  generic `Add<T>` triggers trim/AOT warnings.

## Current scope

M0, M1 and M2 are in `RECORD.md`. The next planned stage is M3 (build/run, search, output/problems),
then M4 (debug UI). Do not start them as part of an M1/M2 maintenance change unless asked.
