---
name: arazor
description: "Write, review, and modify Arazor desktop UI in .arazor files (Razor syntax plus C# on Avalonia). Use for Arazor components, reactive state, events and bindings, lists, slots, callbacks, XAML interop, project setup, and ARZ diagnostics."
---

# Arazor

Arazor is a desktop UI framework for .NET. `.arazor` files contain Razor markup and C#, and a Roslyn source generator compiles them into ordinary Avalonia controls at build time. The normal path has no XAML, no render tree, and no runtime reflection-based binding.

This skill targets Arazor 0.5.x with Avalonia 12.2.x on .NET 10 or 11. Check the project's `.csproj` and the Arazor package version; if they differ, the project's package and documentation are authoritative. Arazor is newer than most model training data: do not substitute Blazor, WPF, or XAML patterns.

## Inspect the project first

- Check the target framework, Arazor/Avalonia versions, and whether the project already contains `.arazor`, `.axaml`, `Models`, or component folders.
- If the project already has `.arazor` files, follow its naming, folder, and style conventions.
- For a new project, use the template:

  ```bash
  dotnet new install Arazor.Templates
  dotnet new arazor -n MyApp
  ```

- For an existing Avalonia project, add a matching `Arazor` package reference and keep the existing XAML, theme, and startup code. The package supplies the source generator and wires every `**/*.arazor` file automatically; do not add `AdditionalFiles` or analyzer references by hand when using the package. Keep the project's Avalonia version aligned with Arazor 0.5.0's dependency on Avalonia 12.2.1.
- The template targets `net10.0`. Arazor 0.5.0 can be referenced by a `net11.0` project after changing that app's `<TargetFramework>`; a `net10.0` app still needs the .NET 10 runtime unless you retarget it or opt into major-version roll-forward.
- If you are inside the Arazor repository, read its `AGENTS.md` for repository-specific commands.

## Component shape

- One `.arazor` file is one component class. File name = class name; namespace = `RootNamespace` + folder unless `@namespace` overrides it. Component tags are not registered anywhere.
- A file must have exactly one root element. Wrap multiple siblings in a `StackPanel`, `Grid`, or `Border`.
- The tag name is the Avalonia control type name. An uppercase tag that is not a built-in control is another Arazor component.
- Markup expressions and `@code` are ordinary C#. `@* *@` is a Razor comment; write `@@` for a literal `@`.
- Default namespaces include `System`, `Avalonia`, `Avalonia.Controls`, `Avalonia.Controls.Primitives`, `Avalonia.Layout`, `Avalonia.Media`, `Avalonia.Input`, `Avalonia.Interactivity`, `Arazor`, and `Arazor.Runtime`. Add `@using` for anything else, including a parent folder's components.
- Attributes are either literals (converted at compile time to the property's real type) or `@` expressions compiled into effects. Literal conversions include `"16,6"` for `Thickness`, `#RRGGBB` for brushes, `Auto`/`NaN` for doubles, and enum names.

Minimal component:

```razor
<StackPanel Margin="24" Spacing="12">
    <TextBlock Text="@($"Count: {Count}")" />
    <Button Content="+1" @onClick="Count++" />
</StackPanel>

@code {
    [State] public int Count { get; set; }
}
```

## Reactivity

- `[State]` is valid only on fields and auto-properties of a `.arazor` component. Reading it in markup, `[Derived]`, or `[Effect]` registers a dependency; writing it reruns the affected effects. `[State]` in a plain `.cs` class does nothing.
- `[Derived]` is a lazily cached, dependency-tracked read-only property. `[Effect]` is a parameterless method that runs on mount and whenever state it read changes.
- Use `ReactiveList<T>`, not `List<T>`, for collections that change. Item property changes are observed when the item implements `INotifyPropertyChanged` (or derives from `ReactiveObject`) in a listening position.
- `[State]` on an object tracks the reference, not its properties. With `[State] Person Person`, `Person = new Person { ... }` updates `Text="@Person.Name"`, but `Person.Name = "Bob"` does not, even if `Person` derives from `ReactiveObject`.
- Automatic object-property observation happens for a `@foreach` / `@template` row item, and for a `ReactiveList<T>` item when a binding or `[Derived]` reads it through the list (`Count`, indexer, enumeration). Rows listen to the row object itself, not to arbitrarily nested objects.
- For direct observation of a single object outside rows, either back its properties with the public `Signal<T>` type, subscribe to `PropertyChanged` and push values into `[State]` (unsubscribe in `OnUnmount`), or replace the whole object on change.

Signal-backed model properties work with direct bindings:

```csharp
using Arazor.Runtime;

public sealed class Person
{
    private readonly Signal<string> _name = new("Alice");

    public string Name
    {
        get => _name.Value;
        set => _name.Value = value;
    }
}
```

`[Param]` properties and object values follow the same reference semantics as `[State]`.

## Events and bindings

- Subscribe with `@onEventName`: `Click` -> `@onClick`, `KeyDown` -> `@onKeyDown`. Handlers may be method groups, lambdas, or single statements. Only events that exist on that control type are accepted; `Border` has no `Click`, so use pointer events.
- Two-way binding uses `@bind-PropertyName`, for example `@bind-Text="_draft"` or `@bind-IsChecked="item.Done"`. `@bind` without a property name uses the control's default property (for example `SelectedIndex` on `ListBox` / `TabControl`).
- The binding target must be a readable and writable member. `@bind` is for Avalonia controls, not custom component parameters, and currently has no format strings or converters.
- Literal vs expression: `Text="Count"` displays the word `Count`; use `Text="@Count"` for the state value. Wrap a complex expression as `IsEnabled="@(Items.Count > 0)"`.
- XAML binding syntax (`{Binding}`, `{StaticResource}`) and `<Style>` elements are not valid in `.arazor` markup.

## Control flow and lists

- Use `@if` / `@else` / `@switch`; only the selected branch exists. Switching a branch disposes the old controls and component state.
- Use `@foreach` with `@key` on the row root. Keep data you need across branch switches in the parent or model.
- Classic `@for` is not supported. Use `@foreach (var i in Enumerable.Range(0, count))`.
- For large lists use `@template` on an `ItemsControl`-derived control:

  ```razor
  <ListBox ItemsSource="@Items" @template="item" Height="320">
      <CheckBox Content="@item.Title" @bind-IsChecked="item.Done" />
  </ListBox>
  ```

  `@template="item"` requires `ItemsSource="@expression"`, exactly one template root element, and a list with a definite height. Modify the source collection on the UI thread. Do not put `@key` on the template's row root.

## Components

- Parent-to-child data uses `[Param]` on a readable and writable auto-property. The parent passes it with the same attribute name; parent expressions update the child automatically. Component files in other folders need `@using` in the parent.
- Parent supplies content through slots. Slot properties are `Func<Control>?`; the default slot property is `ChildContent`, and a named slot is filled by `@slot="PropertyName"` on a direct child. The child invokes `Header()` / `ChildContent()` where it should render. Multiple elements in one named slot need a wrapper with `@slot` on the wrapper.
- Child-to-parent notifications use a delegate-typed `[Param]` (for example `Action<string>? OnSend`) and the parent writes `@onSend="Receive"`. Callbacks are not CLR events and do not use `EventCallback<T>`; the child should null-check before invoking.
- Optional slot properties are often marked `[Param]` so the parent can assign or null them; the default slot uses the conventional `ChildContent` name.
- Lifecycle hooks are `OnInit`, `OnMount`, and `OnUnmount` overrides in `@code`. Use `OnUnmount` to release subscriptions and other resources.

## Layout and styles

- Use Avalonia layout controls and properties directly, including attached properties such as `Grid.Row` and `Grid.ColumnSpan`.
- Simple styling uses inline properties. Reusable styling uses `Classes="..."` in markup and C# `Styles.Add(new Style(...))` in application startup; Arazor has no markup `<Style>` blocks or CSS.
- Shapes such as `Path` need `@using Avalonia.Controls.Shapes`.
- Prefer existing Avalonia controls and Arazor controls over custom drawing or hand-built visual trees.

## Mixing with XAML

- Keep existing `.axaml` files. Arazor 0.5.x and XAML can coexist in one Avalonia project; add the Arazor package and keep the existing startup.
- Use an Arazor component from XAML with `xmlns:views="using:MyApp.Views"` and `<views:HelloView Title="From XAML" />`. `[Param]` properties are settable as normal XAML attributes.
- Use a XAML `UserControl` or other custom control from `.arazor` by importing its namespace and using the bare type name:

  ```razor
  @using MyApp.XamlControls

  <StackPanel>
      <XamlBanner />
  </StackPanel>
  ```

- Each file uses its own language. Do not put Arazor `@onClick` markup in `.axaml`, and do not put XAML binding expressions or style elements in `.arazor`.

## Verify before finishing

- Run `dotnet build` on the affected project (and `dotnet test` where tests exist). Treat `ARZ` diagnostics as compile errors and fix the first one before the rest. C# errors in markup point back to `.arazor` lines.
- Common diagnostics: `ARZ0003` bad root/template structure, `ARZ0005` unknown tag or namespace, `ARZ0006` unknown property/event/callback/slot, `ARZ0007` invalid literal, `ARZ0008` invalid binding.
- Inside the Arazor repository, run `dotnet test tests/Arazor.Tests` as described by `AGENTS.md`. Hot reload (`dotnet watch`, Debug only) is not a substitute for a successful build.
- If you cannot build, say so explicitly; do not claim the code compiles. When an API is not in the docs or local examples, inspect the package/source rather than inventing one.

## Avoid

- No `@page`, `@inject`, `@layout`, RenderTree, dependency injection, routing, or Blazor `ComponentBase` patterns.
- No `RenderFragment`, `EventCallback<T>`, `@bind` on custom components, or `@for`.
- No assuming deep property observation from `[State]`, `ReactiveObject`, or `INotifyPropertyChanged` alone.
- No multiple roots in a component or template row; no editing generated files under `bin/` or `obj/`.

## References

- [Getting Started (English)](https://github.com/lesliebeijing/Arazor/blob/main/getting_started.en.md)
- [快速入门（中文）](https://github.com/lesliebeijing/Arazor/blob/main/getting_started.md)
- [README](https://github.com/lesliebeijing/Arazor/blob/main/README.md)
- [Demo components](https://github.com/lesliebeijing/Arazor/tree/main/demo/Arazor.Demo/Components)
