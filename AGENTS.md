# AGENTS.md

Repository-level instructions for coding agents. Read this before changing code or documentation.

## Project

Arazor is a desktop UI framework for .NET. `.arazor` files combine Razor markup and C#, and a Roslyn source generator compiles them into ordinary Avalonia controls at build time. The normal path has no XAML, no render tree, and no runtime reflection-based binding; the generated code is intended to stay NativeAOT-friendly.

| Path | Role |
|---|---|
| `src/Arazor.Generator` | Parser, binder, and emitter; a `netstandard2.0` Roslyn source generator. The parser front-end (`Lexer.cs`, `ArzParser.cs`, `Model.cs`, `Code.cs`) knows no UI framework, and what a tag stands for is named in `Target.cs` alone |
| `src/Arazor.Runtime` | Component base, signals and effects, slots, reactive collections, hot reload; `net10.0`. The reactive core (`Signals.cs`, `ReactiveCollections.cs`, `Attributes.cs`, `ItemListener.cs`) knows no control type and no Avalonia type; the rest is the control layer |
| `src/Arazor.LanguageServer` | Language server built on the same parser, binder, and emitter; `net10.0` |
| `demo/Arazor.Demo` | Showcase application and runtime checks |
| `tests/Arazor.Tests` | xUnit v3 tests, including Avalonia.Headless tests with real Skia rendering |
| `src/Arazor.Testing` | The `Arazor.Testing` package: what the tests of an application were copying from project to project (`TestUi`, `TestApp`, `TestFiles`, `TempDirectory`); `net10.0`, no test framework of its own |
| `templates` | The `Arazor.Templates` package: `arazor` (minimal app), `arazor-app` (shell), `arazor-form` (CRUD form), `arazor-tests` (test project) |
| `ide/vscode`, `ide/vs` | VS Code and Visual Studio 2026 extensions |
| `README.md` | Project introduction and quick start, written in Chinese |
| `docs-site/` | The VitePress documentation site (Chinese): guide, Cookbook, templates and the full reference pages under `reference/` |
| `getting_started.md`, `getting_started.en.md` | Chinese and English getting-started guides |

The templates in `templates/` (`arazor`, `arazor-app`, `arazor-form`, `arazor-tests`) are not projects in `Arazor.slnx`; they are packed into `Arazor.Templates`. Their `Arazor` and `Arazor.Testing` package references deliberately say `0.0.0`; packing stamps in the real version. Do not replace that placeholder by hand. `pack/nuget.sh` packs the three packages and starts, builds and tests a project from each template; it deletes `dist/nuget` first.

## Required reading

Before writing or editing Arazor markup, read:

- [`.agents/skills/arazor/SKILL.md`](.agents/skills/arazor/SKILL.md): the AI-facing guide to Arazor syntax, semantics, and common failure modes.
- [README.md](README.md): the project introduction and quick start.
- [docs-site/reference/](docs-site/reference/index.md): the full language and runtime reference (the site at https://lesliebeijing.github.io/Arazor/reference/).
- [getting_started.en.md](getting_started.en.md) or [getting_started.md](getting_started.md): the step-by-step introductions.
- Existing examples in `demo/Arazor.Demo/Components` and `tests/Arazor.Tests/Fixtures`.

For implementation work, also inspect the generator, runtime, or language-server files that own the behavior being changed.

## Commands

The repository targets .NET 10. `global.json` intentionally pins the .NET 10 SDK; do not retarget repository projects or edit `global.json` unless the task asks for that. Run commands from the repository root:

```bash
dotnet --version                             # should be 10.x
dotnet build Arazor.slnx
dotnet test tests/Arazor.Tests
dotnet test tests/Arazor.Tests --filter FullyQualifiedName~SignalsTests
dotnet run --project demo/Arazor.Demo
dotnet watch --project demo/Arazor.Demo
dotnet run --project src/Arazor.LanguageServer -- --check demo/Arazor.Demo/Arazor.Demo.csproj
cd docs-site && npm ci && npm run build     # the VitePress site; dead links fail the build
```

The Arazor package can be consumed by a `net11.0` app too, but that is an application choice (change that app's `<TargetFramework>`); the repository itself stays on .NET 10.

## Design rules

- Keep generated code plain, compile-time C#. The normal runtime and generator path must not add reflection, dynamic code generation, or runtime binding. Hot reload is the documented exception.
- The generator resolves tags, properties, events, and literals at compile time. Do not introduce a render tree or an interpreted XAML layer in the normal path.
- The parser, binder, and emitter are shared by the generator and the language server. A change to syntax, binding, or diagnostics must keep `dotnet build` and the language server in agreement, with tests on both sides.
- Keep the reactive core and the parser front-end free of the UI framework, for the sake of the architecture and not for other backends: no Avalonia type, no control type and no UI-thread call in `Signals.cs`, `ReactiveCollections.cs`, `Attributes.cs`, `ItemListener.cs` or the parser front-end. A scope gets its thread by being bound to an `IReactiveDispatcher` (`ArazorComponent` binds Avalonia's, `UiDispatcher`), and a name of the UI framework goes in `ArzTarget` (`Target.cs`). `ArchitectureTests` builds those files on their own and fails when this is broken.
- Keep target frameworks stable: `Arazor.Generator` is `netstandard2.0`; `Arazor.Runtime` and `Arazor.LanguageServer` are `net10.0`. Do not change them without an explicit request.
- Never edit generated files under `bin/` or `obj/`, and do not commit build output. If generated output needs inspection, enable or locate generator output rather than copying it into source.
- Prefer the existing types and runtime primitives over new dependencies. In particular, avoid adding a reflection-based helper to the runtime or generator for convenience.
- Preserve public diagnostics and line mapping back to `.arazor` files. Error diagnostics in the language server should carry the same IDs and messages as build diagnostics.
- A diagnostic may carry fixes (`ArzFix`: a title and edits of the file). The build ignores them; the language server offers them as code actions. Offer one only where the change is mechanical and the same whatever was meant, and test that applying it leaves nothing said (`GeneratorTests`, "taken away").

## Testing

- Behavior changes need tests. Parser/binder/emitter changes belong in generator or compiler tests; UI behavior changes need component tests and fixtures; language-server changes need language-server tests.
- `RandomizedTests` makes `.arazor` files from a seed. A file made of what the markup allows must pass the parser with nothing said, compile, and generate the same after formatting; a file broken at random must be read without throwing, with every diagnostic and every fix edit inside the file. `RandomListTests` walks a list page against a model, step by step from the same seed; `LeakTests` hold what a removed branch and a closed dialog leave behind. Whatever one of them finds becomes a test of its own, with the seed or the broken text in it. A leak test waits for the dispatcher before it collects: Avalonia's gesture timer holds a pressed control for about half a second, and that is not a leak. The unit tests gate every publish job in CI (`.github/workflows/native-aot.yml`): a failure there stops a version from being published, so a test that is not steady is a release blocked.
- End-to-end tests use `Avalonia.Headless` and real Skia rendering. They do not open a window. Run at least the affected test classes and, when practical, the full `tests/Arazor.Tests` project before finishing.
- With xUnit v3 the test process is the test executable itself (`tests/Arazor.Tests/bin/**/Arazor.Tests`); there is no `testhost`. A run that is stopped from outside leaves that process running until it is ended by that name, so end it whenever a run is cut short, and give a wait inside a test a time limit.
- Do not weaken assertions or skip regressions to make a change pass.
- A change to the VS Code extension (`ide/vscode/src`) is not verified by `node --check` alone. `node ide/vscode/scripts/check-extension.mjs` loads the extension with the real language server and a stand-in for the editor's API (`ide/vscode/scripts/vscode-stub.js`), and the CI job `vscode-extension` runs it on the packed `.vsix`. What the extension uses of the editor's API has to be in the stand-in, and a feature the extension gains gets a step in the check. To run it without writing into `ide/vscode/server/`, publish the server to a folder outside the repository and pass `--extension <folder>` that holds the extension's files with `server/` in it.
- Screenshots under `artifacts/` are only regenerated when `ARAZOR_SCREENSHOTS=1` is set. Do not update them unless the task requires it.
- The stand-in editor of `WireTests` writes to the server's pipe from two threads: the test, and the listener answering the server's questions. A message goes through its `Write` alone — whole, one writer at a time — and a test holds that. Two messages written half and half at the same moment reach the server interleaved, which is nothing it can frame: that took the server down on a slow runner once, and looked like a failure of whatever test was running.
- Docs-only changes do not need the .NET test suite, but check Markdown links, code fences, and code samples. The code samples are read by `DocumentationTests`: `dotnet test tests/Arazor.Tests --filter FullyQualifiedName~DocumentationTests` takes every `razor` block of `README.md`, the two guides and the Markdown pages under `docs-site/` through the generator and the C# compiler (a part of a view goes into a `StackPanel`, a part of a component's code under a root element; a component the guide has the reader write is a stub in the test), parses every `csharp` block, checks every `xml` one, and holds the two guides to the same code. A block that uses a component defined elsewhere needs its stub there; an excerpt must be code a reader could compile, with nothing elided.

## Documentation

- The primary reference is `docs-site/` (Chinese): the guide, Cookbook, templates and the pages under `reference/`. `README.md` is the short project introduction and quick start. Do not reorganize or translate either unless asked.
- Keep `getting_started.md` and `getting_started.en.md` equivalent. If the onboarding flow changes, update both and preserve the language links at the top.
- When user-visible syntax, runtime behavior, or constraints change, update the matching page under `docs-site/` (and the README quick start if it is affected) and `.agents/skills/arazor/SKILL.md` as well.
- Do not edit benchmark numbers or performance claims without re-running the stated benchmark.
- Demo components should compile and follow the same idioms as the documentation.

## Working agreements

- Keep changes scoped and preserve unrelated comments and formatting.
- Do not commit, amend, rebase, or push unless the user asks.
- Do not modify files under `dist/`, `ide/vscode/server/`, `ide/vs/Arazor.VisualStudio/server/`, or other generated artifact directories.
- Do not change package versions or target frameworks unless the task requires it.
- Verify with a build when code changes; if a build cannot be run, say so explicitly rather than claiming success.
