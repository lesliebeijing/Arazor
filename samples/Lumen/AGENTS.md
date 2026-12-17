# AGENTS.md

Lumen is a standalone Arazor desktop application inside the Arazor repository. Read `SPEC.md`, `RECORD.md`, `RETROSPECTIVE.md` (when present), `.agents/skills/arazor/SKILL.md`, and the repository-level `AGENTS.md` before changing code or documentation.

## Project

- Target: .NET 10, current Arazor source in this repository, Avalonia 12.2.1, Fluent dark theme.
- UI language: Simplified Chinese. Product name: Lumen — a local image browser.
- The main research subject is a custom-drawn `ZoomableImage` Avalonia control used from `.arazor`, async thumbnail/full-image loading, virtualized thumbnail rows, and a multi-window detail view.
- M0–M5 are implemented and specified in `SPEC.md` (33 tests). Do not replace the custom control with a built-in viewer or hide an Arazor problem in app-only work.

## Commands

```bash
dotnet build samples/Lumen/Lumen.csproj -p:NuGetAudit=false
dotnet test samples/Lumen/tests/Lumen.Tests/Lumen.Tests.csproj -p:NuGetAudit=false
dotnet test tests/Arazor.Tests -p:NuGetAudit=false
dotnet publish samples/Lumen/Lumen.csproj -c Release -r osx-arm64 --self-contained true -p:PublishAot=true
```

Offline restore may emit `NU1900` warnings; `-p:NuGetAudit=false` gives a clean signal. The app references `src/Arazor.Runtime` and `src/Arazor.Generator` directly.

`LUMEN_FOLDER` is the startup folder; tests set it before constructing `MainWindow` and clear it after. `LUMEN_SCREENSHOT_PATH` makes `ScreenshotTests` write the image; otherwise the test returns. Do not use real user photos in tests: `TestImages.Png` creates temp PNGs with `RenderTargetBitmap`.

## Architecture rules

- `ZoomableImage` in `Controls/` is a normal Avalonia `Control`; it owns its drawing and pointer-wheel/drag handling. Arazor markup uses it by importing `Lumen.Controls`. Zoom is relative to fit (1.0 = fit); `CurrentScale` is DIPs per image pixel. If it is conditionally removed from the tree, focus is lost on image switch; keep the control mounted and change `Source` instead.
- All `[State]`, `ReactiveList` and UI changes run on the UI thread. Scanning, thumbnail decode, and full-image decode run on background threads; results return to the UI with cancellation guards.
- `ThumbnailTile` (the `@template` row root itself) is a component per visible virtualized row. Acquire in `OnMount`, cancel and release in `OnUnmount`; never touch state after the row is gone.
- `ThumbnailService` owns thumbnail Bitmaps through a bounded LRU (192 entries, 160px-wide decode, 3 decode slots) with active leases. Active leases are not evicted. `Dispose` retires the service and frees unleased entries; `DisposeAll` forces shutdown cleanup. Use `DisposeAll` from `MainView.StopForClose`: **window close does not run descendant components' OnUnmount**, so the normal lease release never happens. Use graceful `Dispose` after a folder switch, when old rows have unmounted.
- The full image is owned by the current window / current selection, one at a time. Cancel old loads with a token/version and dispose a replaced Bitmap only after the viewer no longer references it.
- `PhotoLibrary` owns the folder path, immutable `ImageEntry` list, and its `ThumbnailService`. Replace the library only after a successful scan; preserve the current library on errors.
- Multi-window detail views have independent image ownership. `Window.Closing`/`Closed` call explicit StopForClose/cleanup; root `OnUnmount` is not reliable on window close.
- `MainView` exposes child windows for headless tests. Main close closes children.
- Headless tests should generate PNG files with `RenderTargetBitmap` in temp directories. Do not use real user photos.
- The desktop root `OnUnmount` is not guaranteed; `MainWindow.Closing` calls `MainView.StopForClose`.
- `Task.Delay` + `Dispatcher.UIThread.Post` is the reliable debounce/slideshow pattern in this headless driver; `DispatcherTimer` did not tick in Branch's tests.
- `[Effect]` dependency tracking includes state reads in synchronous helper calls, including the part of an async method before its first `await`. `SelectedEntryChanged` uses `Dispatcher.UIThread.Post` to start `LoadSelectedImageAsync`; do not call that loader synchronously inside the effect (it reads `_fullImage`/`_imageError` and would reenter/cancel itself).
- `ListBox.SelectedItem` is `object`; `@bind-SelectedItem` to a typed `[State] ImageEntry?` fails with `CS0266`. The list uses one-way `SelectedItem="@_selectedEntry"` plus `@onSelectionChanged`. Programmatic selection sets `_selectedEntry`.
- The folder prompt is modal: `MainView.HandleWindowKey` returns while `_promptOpen`; `BeginOpenFolderPrompt` only runs via the button or Ctrl/Cmd+O. Failed scans keep the current library and show `_notice`.
- The slideshow uses a cancellable `Task.Delay(2500)` loop; it stops on the toolbar toggle, Esc, folder change, and window close. `ThumbnailService.CacheCount` is a `Signal<int>` read by the status bar (cross-thread signal writes are intentional).
- Image `Source` from a `Bitmap` state is supported. `Source="@stringExpression"` fails C# binding with `CS0029`; this is still the known dynamic-image roadmap limitation. Use a `Bitmap` state + explicit async load; do not use synchronous `ArazorRuntime.LoadImage` for folder browsing.

## Working agreements

- Do not edit `bin/` or `obj/`; tests live only under `tests/Lumen.Tests`.
- Record each milestone's build/test results, failures and Arazor findings in `RECORD.md`.
- Do not commit, amend, rebase, or push unless the user asks.
- Update `SPEC.md` when actual behavior changes.
