# AGENTS.md

Branch is a standalone Arazor desktop application inside the Arazor repository. Read `SPEC.md`, `RECORD.md`, `RETROSPECTIVE.md` (when present), `.agents/skills/arazor/SKILL.md`, and the repository-level `AGENTS.md` before changing code or documentation.

## Project

- Target: .NET 10, the current Arazor source in this repository, Avalonia 12.2.1, Fluent theme.
- UI language: Simplified Chinese. Product name: Branch — a local hierarchical outliner.
- The main research subject is recursive `OutlineNodeView.arazor` components and their keyed child rows.
- M0–M5 are implemented and specified in `SPEC.md` (48 tests). Do not weaken the recursion requirement to make a test pass. If the framework fails, first make a minimal regression under `tests/Arazor.Tests`, fix the owning runtime/generator code, then return to Branch.

## Commands

```bash
dotnet build samples/Branch/Branch.csproj -p:NuGetAudit=false
dotnet test samples/Branch/tests/Branch.Tests/Branch.Tests.csproj -p:NuGetAudit=false
dotnet test tests/Arazor.Tests -p:NuGetAudit=false
dotnet publish samples/Branch/Branch.csproj -c Release -r osx-arm64 --self-contained true -p:PublishAot=true
```

Offline restore may emit `NU1900` audit warnings; `-p:NuGetAudit=false` gives a clean signal. The app references `src/Arazor.Runtime` and `src/Arazor.Generator` directly, so a framework fix is picked up immediately.

The screenshot test is opt-in: set `BRANCH_SCREENSHOT_PATH` and filter to `ScreenshotTests`; otherwise it returns without writing. `BRANCH_DOCUMENT` selects the document path; tests call `TestData.SetDocument`/`UseFreshDocument`.

## Architecture rules

- `OutlineNode` is the plain hierarchical model. `Title` and `Expanded` are backed by `Signal<T>`; `Children` is a `ReactiveList<OutlineNode>`; `IsSelected` is UI state. Node property writes call back into the owning `OutlineSession` to mark the document dirty.
- `OutlineSession` owns the roots, selection, dirty/revision state, focus requests, and all structural edits. Structural edits run on the UI thread and maintain `Parent`, `IsSelected`, expansion and selection rules.
- `OutlineNodeView.arazor` renders a node and recursively renders `<OutlineNodeView Node="@child" Session="@Session" />` for its children. Use stable `@key="child.Id"`; do not replace recursion with a flattened list.
- The self-reference is the point of this sample. `Components/RecursionProbe.arazor` is the minimal M0 probe and its test should stay. All recursion tests use real `OutlineNodeView` instances, not a flattened renderer.
- Only the expanded branch creates child components. Collapsing/removing a subtree must dispose those components; the session exposes mount/unmount counters for tests.
- Keep the document tree in the model (signals), not in per-component `[State]`, so collapse/recreate does not lose data. Component state is for transient input/focus only.
- The title is always a `TextBox`; do not add display/edit modes. Focus changes selection. `FocusRequested` must be honored after the target component enters the tree (post to the dispatcher rather than calling `Focus()` too early).
- Key-inside-a-title handling is in `OutlineNodeView.OnTitleKeyDown`: Enter adds a sibling, Ctrl/Cmd+Enter adds a child, Tab/Shift+Tab indent/outdent, Alt+↑/↓ move. Window-level Ctrl/Cmd+S/O/N is in `MainView.HandleWindowKey` and wired from `MainWindow`; dialogs block these shortcuts.
- Settings/file paths: the startup document path is `BRANCH_DOCUMENT` or `ApplicationData/Branch/outline.json`. Tests set `BRANCH_DOCUMENT` to a unique temp path and disable parallelization.
- All JSON uses the source-generated `BranchJsonContext`. Save uses a temp file plus atomic replace. Never overwrite an unreadable document during startup: back it up first.
- JSON source generation uses `MaxDepth=256`; without it .NET's default 64 depth limit cannot load the 100-level test outline. A missing version is an error; missing title/expanded/children get defaults. Missing/duplicate IDs are regenerated during load.
- Auto-save is a 600 ms `Task.Delay` debounce + `Dispatcher.UIThread.Post`, not a `DispatcherTimer` (the latter does not tick in the headless test driver). `_autoSaveDelay` is cancelled/replaced on every document revision. Flush on explicit save/open/new/close. `Window.Closing` calls `MainView.StopForClose`; root component `OnUnmount` is not guaranteed when a window closes.
- Dialogs are components rendered as the last child of the root `Panel`; they block keyboard shortcuts while open. Use the existing TextPromptDialog/ConfirmDialog patterns.
- Title TextBox styling lives in `App.cs`: the `TextBox.node-title` template's `PART_BorderElement` must stay transparent/thickness 0; otherwise Fluent's focused TextBox draws a blue border. The selected-row background is the focus indicator.

## Working agreements

- Do not edit generated files under `bin/` or `obj/`.
- Tests live only in `tests/Branch.Tests`, not in the app project.
- Record every milestone's build/test results, failures and Arazor findings in `RECORD.md`.
- Do not commit, amend, rebase or push unless the user asks.
- Update `SPEC.md` when product behavior or scope changes.
