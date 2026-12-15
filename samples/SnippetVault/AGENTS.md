# AGENTS.md

SnippetVault is a standalone Arazor desktop application. Read `SPEC.md` and `.agents/skills/arazor/SKILL.md` before changing code or documentation.

## Project

- Target: .NET 10, Arazor 0.5.0, Avalonia 12.2.1, Fluent theme.
- UI language: Simplified Chinese. Product name: Snippet Vault.
- Main UI: `MainView.arazor`; domain types: `Models/`; business logic and persistence: `Services/`; reusable UI components: `Components/`.
- There is no XAML, WebView, MVVM framework, dependency injection, or router. This is an Arazor application.
- The product and milestone scope lives in `SPEC.md`. Do not silently move work between milestones.

## Commands

```bash
dotnet build
dotnet run
dotnet test tests/SnippetVault.Tests/SnippetVault.Tests.csproj
```

The test project uses xUnit v3, Avalonia.Headless and Skia. Tests set `SNIPPET_VAULT_DATA` to a unique temporary file and disable parallelization because the environment variable is process-wide. A code change is not complete until the app builds, the relevant headless tests pass, and the affected UI flow has been considered in the running app.

## Architecture rules

- `MainView` owns the current page state: the `ReactiveList<Snippet>`, selected id, editor draft fields, and status. Do not bind nested properties of an object held in `[State]`; keep editor fields as separate `[State]` members.
- Editor drafts are committed to the selected `Snippet` only when the user saves. New snippets enter the list only after saving.
- When a `[Derived]` value must react to properties of an item, read that item directly through the `ReactiveList<Snippet>` (as `IsDirty` does). Do not route through another `[Derived]` that returns the same object reference: its value does not change, so downstream derivations are not invalidated.
- M0-M5 are implemented. Data lives in `Snippets` and is persisted through `Services/SnippetStore.cs`; imported snippets always receive new ids.
- Unsaved navigation/new use `ConfirmDialog`; deleting a snippet always requires confirmation. Keep these safety behaviors.
- Search and filter rules live in `Services/SnippetQuery.cs`; `TagSidebar` and `ConfirmDialog` are in `Components/`.
- The snippet list is a `ListBox` with `@template`; do not replace it with a non-virtualized list. `SelectedItem` is not the source of truth: row buttons call `Select`, while keyboard selection changes are cleared and routed through `Select` too. The tag list uses `@foreach` without `@key`.
- Do not put an `@foreach` inside an `@if` branch that is created later in the page lifetime. Keep loops alive from mount and toggle `IsVisible`, because Arazor 0.5.0 can throw while initially placing a loop in a newly created branch. Do not re-add `@key` to filtered lists until the Arazor issue recorded in `SPEC.md` is resolved.
- Keyboard shortcuts are wired in `MainWindow` and `MainView.HandleWindowKey`.
- Use plain C# for non-UI logic. Child components receive primitive/immutable parameters and notify their parent through callbacks.
- File paths and import/export rules must keep using the storage-provider stream APIs; do not depend on local paths.
- Do not add third-party packages unless the task explicitly requires one and the reason is recorded in the spec.
- Keep `.arazor` files to Arazor syntax. The Arazor skill is the authority for language constraints and diagnostics.

## Working agreements

- Keep changes scoped to the current milestone and preserve existing behavior.
- Do not edit generated files under `bin/` or `obj/`.
- Do not add tests to the app project; keep test-only packages and files under `tests/SnippetVault.Tests/` (excluded from the app compile).
- Do not commit, amend, rebase, or push unless the user asks.
- If a requirement is blocked by an Arazor or Avalonia limitation, stop and report it instead of switching to XAML or another framework.
- Update `SPEC.md` when an implementation decision changes product behavior or scope.
