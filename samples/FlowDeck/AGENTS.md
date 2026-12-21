# AGENTS.md

FlowDeck is a standalone Arazor desktop application inside the Arazor repository. Read `SPEC.md`, `RECORD.md`, `RETROSPECTIVE.md`, and `.agents/skills/arazor/SKILL.md` before changing code or documentation.

## Project

- Target: .NET 10, the current Arazor source in this repository, Avalonia 12.2.1, Fluent theme.
- UI language: Simplified Chinese. Product name: FlowDeck.
- Main UI: `MainView.arazor`; domain types: `Models/`; pure rules and persistence: `Services/`; the card editor dialog and its answer: `Components/`; application styles: `AppStyles.arazor`.
- There is no XAML, WebView, MVVM framework, dependency injection, or router. This is an Arazor application.
- The product and milestone scope lives in `SPEC.md`. Do not silently move work between milestones.
- M0–M5 are implemented: multiple boards, board/column/card CRUD, search, undo/redo, pointer drag, keyboard moves, context menus, debounced autosave, NativeAOT, screenshots.

## Commands

```bash
dotnet build
dotnet run
dotnet test tests/FlowDeck.Tests/FlowDeck.Tests.csproj
dotnet publish FlowDeck.csproj -c Release -r osx-arm64 --self-contained true -p:PublishAot=true
```

The app references `src/Arazor.Runtime` and `src/Arazor.Generator` directly, so a class-library change under `src/` affects it immediately. From the repository root also run the Arazor tests after changing the generator or runtime: `dotnet test tests/Arazor.Tests`.

The test project uses xUnit v3, Avalonia.Headless, and Skia. Tests set `FLOWDECK_DATA` to a unique temporary file and disable parallelization because the environment variable is process-wide. A code change is not complete until the app builds, the relevant headless tests pass, and the affected UI flow has been considered in the running app.

The screenshot test is opt-in: run the test project with `FLOWDECK_SCREENSHOT_PATH` set to an absolute path and filter to `ScreenshotTests`; without the variable the test returns without writing anything.

## Architecture rules

- Models (`Workspace`, `Board`, `BoardColumn`, `BoardCard`) are immutable records. Change them only through pure `BoardOps` functions. Replace the whole `[State] Workspace` instead of mutating nested objects; `@foreach` rows use stable `@key`s. Arazor reuses a keyed row only when the key and the row item are equal; changing an outer record such as a column rebuilds its rows, so focus restoration after moves looks the card up again by id.
- `MainView` owns the current workspace, active board id, search text, undo/redo stacks, and drag state. Dialogs are calls that await an answer, not state.
- Undo snapshots cover workspace data only. History is global across boards; switching the active board, the search text, open dialogs, focus, and save status are not history entries. Switching boards clears the search text. If undo/redo removes the active board, fall back to the first board.
- At least one board always exists. New boards get the three default columns. Card context menus are written in markup: a `<ContextMenu>` child of the card is its menu. Their items call the same edit/delete methods as clicks and keyboard shortcuts.
- Drag uses pointer events and pointer capture, not Avalonia's native DragDrop. Keep the drop index computation and model moves in testable code. Drag is disabled while search text filters cards.
- Persistence is asynchronous and serialized; the 300ms debounce must never let an older snapshot overwrite a newer one. `MainView.OnUnmount` (a closing window releases its components) cancels pending writes and flushes the latest snapshot synchronously through the store's write gate; `MainWindow` handles no `Closing`.
- Filtering disables drag, keyboard moves, and the add-card button, but allows editing and deleting matching cards. Start of a drag must not turn into an edit click when the filter takes away drag support.
- `FlowDeckStore` uses a source-generated JSON context and atomic temp-file replacement. DTOs stay separate from domain records.
- File paths and data file access use `Services/FlowDeckStore.cs`; tests must override `FLOWDECK_DATA` instead of touching the user's app data.
- Name prompts and confirmations are the dialog service: `await Dialog.Prompt(...)` / `await Dialog.Confirm(...)`, and what follows the `await` is what becomes of the answer. The card editor is a component shown with `Dialog.Show(this, new CardEditorDialog { ... })`; it keeps its draft state locally and answers with `CloseDialog(new CardEdit(...))`, never through callback parameters. The service gives a dialog the focus and takes `Escape`.
Window keys are `[Shortcut]` methods of `MainView` (`[Shortcut("Ctrl+Z"), Shortcut("Meta+Z")]` for a key of each platform); `MainWindow` handles no `KeyDown`.
- The card list inside a column is a nested keyed `@foreach`; do not switch it to `@template` without revisiting drag hit-testing and the SPEC. The column list is horizontal and may scroll; do not add drag auto-scroll silently.
- `FlowDeckStore` is the only place that touches the data file. Keep DTOs and the JSON source-generated context in sync with `Models/Workspace.cs`; bump the version when the format changes.
- Use plain C# for non-UI logic. Do not add third-party packages unless the task explicitly requires one and the reason is recorded in the spec.
- Keep `.arazor` files to Arazor syntax. The Arazor skill is the authority for language constraints and diagnostics.

## Working agreements

- Keep changes scoped to the current milestone and preserve existing behavior.
- Do not edit generated files under `bin/` or `obj/`.
- Do not add tests to the app project; keep test-only packages and files under `tests/FlowDeck.Tests/`.
- Record each milestone's build/test results, failures, and Arazor findings in `RECORD.md`.
- If a requirement is blocked by an Arazor or Avalonia limitation, stop and report it instead of switching to XAML or another framework. Fix the framework under `src/` with a regression test in `tests/Arazor.Tests` when that is the right place.
- Do not commit, amend, rebase, or push unless the user asks.
- Update `SPEC.md` when an implementation decision changes product behavior or scope.
