# AGENTS.md

Inkstone is a standalone Arazor desktop application inside the Arazor repository. Read `SPEC.md`, `RECORD.md`, `RETROSPECTIVE.md` (when present), `.agents/skills/arazor/SKILL.md`, and the repository-level `AGENTS.md` before changing code or documentation.

## Project

- Target: .NET 10, the current Arazor source in this repository, Avalonia 12.2.1, Fluent light theme with a paper/ink palette.
- Product: a single-document local Markdown editor with live rich preview, file operations, and inline Arazor text support.
- Research target: `TextBlock` inline elements (Run/Span/Bold/Italic/Underline/LineBreak) and dynamic `Image.Source="@stringPath"` binding.
- M0–M5 are complete in `SPEC.md`; the project is the sixth and final sample. Final suite: **30 Inkstone tests**, **554 Arazor tests**.

## Commands

```bash
dotnet build samples/Inkstone/Inkstone.csproj -p:NuGetAudit=false
dotnet test samples/Inkstone/tests/Inkstone.Tests/Inkstone.Tests.csproj -p:NuGetAudit=false
dotnet test tests/Arazor.Tests -p:NuGetAudit=false
```

Offline NuGet restore may emit `NU1900` warnings; use `-p:NuGetAudit=false`. The app references `src/Arazor.Runtime` and `src/Arazor.Generator` directly.

## Architecture rules

- `MainView` owns `_markdown`, `_savedText`, `_filePath`, and the modal `_promptOpen` / `_confirmDiscardOpen` states. `IsDirty` is derived from `_markdown != _savedText`; never write a separate dirty bool.
- Open/save are async. `_openCts` cancels an older read; `_saveGate` serializes writes; each save writes the snapshot passed at call time, not the latest text. UTF-8 is strict on read, UTF-8 without BOM on write, CRLF is normalized to LF, files over 4 MiB are rejected. Save failure keeps dirty.
- `MarkdownParser` is a hand-written subset parser (no Markdig). `PreviewBlocks` is a `[Derived]` parse of `_markdown` plus the document directory. Blocks receive the parser's index+kind `Key`, used by the preview `@foreach` + `@key`.
- Runtime Markdown inlines are data-dependent: `Services/InlineRenderer.cs` builds native `InlineCollection`/`Run`/`Span` objects. Arazor's compile-time inline syntax is used for the empty-state hint and is tested by `InlineProbe`. Do not try to express dynamic inline lists as Arazor inline markup; `@if/@foreach` inline content is not supported.
- `MarkdownImageBlock` loads local images off the UI thread, shows error cards for missing/remote/unsaved-relative paths, reloads on path changes, and disposes/resets on unmount. `MainView.StopForClose` walks `GetLogicalDescendants()` for image blocks because window close does not run descendant `OnUnmount`.
- Markdown image blocks deliberately use a `Bitmap` state, not `Image.Source="@string"` dynamic binding: `ToImageSource` is synchronous and keeps a permanent process cache. Dynamic string binding is tested in `tests/Arazor.Tests`; use `Bitmap` when cancellation/disposal matters.
- Arazor generator additions: `ArzKind.Inlines`; inline-type detection in `ArzBinder`; `Emitter.EmitInlineChildren`; `EmitElementContent` rejects invalid inline children/control flow; `BoundStatement` wraps `IImage`+string bindings in `ArazorRuntime.ToImageSource`. Keep the codegen of `Text` and `IImage` expressions unchanged (existing generator tests assert them).
- Format-button editing changes `_markdown` then posts editor selection; keep `ClearSelectionOnLostFocus="False"` on the editor. Set `Focus()`, then `CaretIndex`, then `SelectionStart`/`SelectionEnd` (setting caret after selection collapses it).
- Do not use `@if (Block is MdHeading heading)` then reference `heading` inside nested markup attrs — Arazor does not put the pattern variable into those generated expressions (CS0103). Use a cast or helper. Also avoid `[Param]` names that hide inherited Control properties (e.g. `Content`, `FontSize`, `Foreground`); they cause CS0108.
- `Image.Source="@string"` is now supported through `ArazorRuntime.ToImageSource(expr, typeof(component).Assembly)`. A path can be a file path or avares; absolute Unix file paths must be checked with `File.Exists` before the `/` resource fallback. `null`/whitespace clears the source. Do not wrap `IImage`/`Bitmap` expressions.
- Closing the window does not prompt for dirty text (v1 limitation) and does not call root/descendant OnUnmount. `MainWindow.Closing` calls `MainView.StopForClose`.
- No commit, amend, rebase, or push unless the user asks.

## Rules

- Do not edit generated output under `bin/` or `obj/`.
- Tests use temporary files under `Path.GetTempPath()`; never read real user documents.
- `INKSTONE_FILE` and `INKSTONE_SCREENSHOT_PATH` are test-only environment inputs; clear them after use.
- New generator/binder behavior belongs in `tests/Arazor.Tests` and must keep the language server consistent.
- Update `SPEC.md` when actual behavior changes, and record each milestone's build/test results and failures in `RECORD.md`.
- Do not commit, amend, rebase, or push unless the user asks.
