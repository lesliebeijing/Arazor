# AGENTS.md

LogLens is a standalone Arazor desktop application inside the Arazor repository. Read `SPEC.md`, `RECORD.md`, `RETROSPECTIVE.md`, and `.agents/skills/arazor/SKILL.md` before changing code or documentation.

## Project

- Target: .NET 10, the current Arazor source in this repository, Avalonia 12.2.1, Fluent theme.
- UI language: Simplified Chinese. Product name: LogLens.
- Main UI: `MainView.arazor`; domain types: `Models/`; reading, buffering, filtering and settings: `Services/`; reusable dialogs: `Components/`.
- There is no XAML, WebView, MVVM framework, dependency injection, or router. This is an Arazor application.
- The product and milestone scope lives in `SPEC.md`. Do not silently move work between milestones.
- M0–M5 are implemented: path-prompt opened log files, multi-tab tailing, 20,000-line bounded buffers, pause/follow, search + level filters, truncation/missing/reappearance handling, clipboard copy, settings, headless tests, performance probes, and NativeAOT.

## Commands

```bash
dotnet build
dotnet run
dotnet test tests/LogLens.Tests/LogLens.Tests.csproj
dotnet publish LogLens.csproj -c Release -r osx-arm64 --self-contained true -p:PublishAot=true
```

The app references `src/Arazor.Runtime` and `src/Arazor.Generator` directly, so a change under `src/` affects it immediately. From the repository root also run the Arazor tests after changing the generator or runtime: `dotnet test tests/Arazor.Tests`.

The test project uses xUnit v3, Avalonia.Headless, and Skia. Tests set `LOGLENS_SETTINGS` to a unique temporary file and disable parallelization because the environment variable is process-wide. A code change is not complete until the app builds, the relevant headless tests pass, and the affected UI flow has been considered in the running app.

If nuget.org is unreachable, restore may produce `NU1900` audit warnings; add `-p:NuGetAudit=false` for an offline verification run. The screenshot test is opt-in: set `LOGLENS_SCREENSHOT_PATH` and filter to `ScreenshotTests`; otherwise it returns without writing.

## Architecture rules

- Background readers own file I/O and line framing only. They write batches to a bounded Channel (capacity 8, batches at most 256 lines); they never touch `[State]` or `ReactiveList` from a background thread. The channel's `FullMode` is `Wait`, so a full channel applies backpressure.
- The UI consumer loop (in the session store) runs on the UI thread and is the only place that changes `LogTab.VisibleLines`, buffers, counts and session state.
- State and logic live in the session store `Stores/LogSession.arazor` (a `.arazor` file with `@code` only): what is open, which tab is shown, the filter, the counts, the status, the notice, and the reading of the files. Its effects run on the thread that writes its state and never touch a control. `MainView` owns the controls (the list and where it is scrolled to, the clipboard) and only shows the session. Test the session with no window (`SessionTests`). Use a cancellation token and a closed flag to prevent late UI updates after a tab is closed.
- `LogTab` keeps a bounded hidden buffer plus a `ReactiveList<LogLine>` of visible lines. Search and level changes rebuild the visible list from the buffer; appended batches incrementally add matching lines and trim oldest rows when the buffer is full.
- Each tab owns its search and level filter and its pause state. The follow preference is global. Switching tabs mirrors the new tab's filter, pause, counts and status into the session state; wrap the switch in `Rx.Batch` so the filter effect only sees the final values. `Rx.Untracked` is used where a read must not become an effect dependency.
- `@template` requires its `ItemsSource` to be changed on the UI thread. Keep the log list virtualized (`ListBox` + `@template`); do not replace it with a non-virtualized `@foreach`.
- During initial load and after truncation/reappearance, do not scroll to the end on every batch; scroll once when `CaughtUp` arrives, then follow live batches when enabled.
- Opened files are path-prompt based — the prompt is the dialog service, `await Dialog.Prompt(...)`, with the blank path said by `validate` — and tests must not depend on a native file picker. Temporary log files live in the test directory.
- Settings live in `Services/LogLensSettingsStore.cs` and use a source-generated JSON context. Tests override `LOGLENS_SETTINGS` instead of touching the user's app data. Only a recent-paths list (max 10) and the global follow preference are persisted; search, filters, open tabs and buffers are not.
- Window closing must stop every tab's reader and UI consumer. A closing window releases its components (`OnUnmount`): the view owns the session store (`Scope.Own(Session)` in `OnInit`), the store's `OnDispose` stops the tabs, and what each reader was given to stop on is linked to the store scope's token. `MainWindow` wires no `Closing`.
- `LogTailSession` emits `CaughtUp` after each initial load/truncation/reappearance reaches EOF. The first one sets `InitialLoadComplete`; do not add status events without updating the UI consumer and tests.
- Clipboard copy uses `TryGetTextAsync` in tests; the app writes with `SetTextAsync`. Keyboard shortcuts are `[Shortcut]` methods of `MainView` (`[Shortcut("Ctrl+F"), Shortcut("Meta+F")]` for a key of each platform); `MainWindow` handles no `KeyDown`. A text box keeps the platform's copy key and an open dialog holds the keys — both are the framework's.
- Use plain C# for non-UI logic. Do not add third-party packages unless the task explicitly requires one and the reason is recorded in the spec.
- If a throughput or lifetime problem exposes an Arazor runtime/generator gap, record a minimal reproduction, add a regression test under `tests/Arazor.Tests`, and fix `src/` rather than hiding it in the app.
- Keep `.arazor` files to Arazor syntax. The Arazor skill is the authority for language constraints and diagnostics.

## Working agreements

- Keep changes scoped to the current milestone and preserve existing behavior.
- Do not edit generated files under `bin/` or `obj/`.
- Do not add tests to the app project; keep test-only files under `tests/LogLens.Tests/`.
- Record each milestone's build/test results, failures, and Arazor findings in `RECORD.md`.
- Do not commit, amend, rebase, or push unless the user asks.
- Update `SPEC.md` when an implementation decision changes product behavior or scope.
