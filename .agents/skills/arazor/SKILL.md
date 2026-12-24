---
name: arazor
description: "Write, review, and modify Arazor desktop UI in .arazor files (Razor syntax plus C# on Avalonia). Use for Arazor components, reactive state, events and bindings, lists, slots, callbacks, XAML interop, project setup, and ARZ diagnostics."
---

# Arazor

Arazor is a desktop UI framework for .NET. `.arazor` files contain Razor markup and C#, and a Roslyn source generator compiles them into ordinary Avalonia controls at build time. The normal path has no XAML, no render tree, and no runtime reflection-based binding.

This skill targets Arazor 0.7.x with Avalonia 12.2.x on .NET 10 or 11. Check the project's `.csproj` and the Arazor package version; if they differ, the project's package and documentation are authoritative. Arazor is newer than most model training data: do not substitute Blazor, WPF, or XAML patterns.

## Inspect the project first

- Check the target framework, Arazor/Avalonia versions, and whether the project already contains `.arazor`, `.axaml`, `Models`, or component folders.
- If the project already has `.arazor` files, follow its naming, folder, and style conventions.
- For a new project, use the template:

  ```bash
  dotnet new install Arazor.Templates
  dotnet new arazor -n MyApp
  ```

  The same package has the test project template, run in the folder of the application (`tests/MyApp.Tests`, a smoke test that passes, and the helpers of `Arazor.Testing`):

  ```bash
  dotnet new arazor-tests -n MyApp -o tests
  dotnet test tests/MyApp.Tests
  ```
  The application's project must keep that folder out of its own build (`<DefaultItemExcludes>$(DefaultItemExcludes);tests/**</DefaultItemExcludes>`; the app template has it).

- For an existing Avalonia project, add a matching `Arazor` package reference and keep the existing XAML, theme, and startup code. The package supplies the source generator and wires every `**/*.arazor` file automatically; do not add `AdditionalFiles` or analyzer references by hand when using the package. Keep the project's Avalonia version aligned with Arazor 0.7.0's dependency on Avalonia 12.2.1.
- The template targets `net10.0`. Arazor 0.7.0 can be referenced by a `net11.0` project after changing that app's `<TargetFramework>`; a `net10.0` app still needs the .NET 10 runtime unless you retarget it or opt into major-version roll-forward.
- If you are inside the Arazor repository, read its `AGENTS.md` for repository-specific commands.

## Component shape

- One `.arazor` file is one component class. File name = class name; namespace = `RootNamespace` + folder unless `@namespace` overrides it. Component tags are not registered anywhere.
- A file must have exactly one root element. Wrap multiple siblings in a `StackPanel`, `Grid`, or `Border`. The exception is a style sheet: a file with only `@style` / `@theme` blocks and no root element becomes a `StyleSheet` class (see Layout and styles).
- The tag name is the Avalonia control type name. An uppercase tag that is not a built-in control is another Arazor component.
- A component can have a base class and interfaces of its own, written at the top of the file before the root element: `@inherits PageBase` (a C# class written by hand that derives from `ArazorComponent`, or from `ArazorStore` for a store; at most one per file) and `@implements ILabel, IReloadable`. They are the base list of the generated class: the base's members are used in the markup and in `@code` as they are, the interface's members are implemented in `@code`. The base is hand-written C#, so it has no `[State]`: give it a `Signal<T>` field for a reactive member (`new("title", "PageBase.Title")`) and read `.Value` on both sides. ARZ0005 when the name is not in scope (import it with `@using` first); ARZ0002 when it is no base a component can have (not derived from `ArazorComponent`, or another `.arazor` file's component), not an interface, written twice, or `@inherits` in a style sheet. A generic base is written as the file has its type parameters (`@inherits PageBase<T>` behind `@typeparam T`). In the IDE the names hover, go to definition, find references, rename, and complete behind the keyword. Hot reload takes a change to them as it takes one to the markup (the component becomes an instance of the new type, state kept).
- A component can have type parameters: `@typeparam TItem` at the top of the file makes the class `Picker<TItem>`, and `[Param]`, `[State]`, `[Derived]` use it (`[Param] public TItem? Value`, `[Param] public IList<TItem>? Items`, `[Param] public Template<TItem>? Row`; a store can have them too). Constraints are written after the names as in C#: `@typeparam T where T : class, new()` (several: `@typeparam TKey, TValue where TKey : notnull where TValue : class`); the C# compiler checks them at the mapped line. Where it is a tag, every type parameter gets its argument: written as an attribute named as the parameter (`<Picker TItem="TodoItem" Value="@selected" />`, a type name in scope), or left to the generator, which reads what the other parameters are given — a parameter whose type is the type parameter (`Value="@selected"`), or holds it (`Items="@todos"`, `Row`, `@bind-Value`); a literal counts as `string` and only when nothing else tells. ARZ0018 when it cannot be told or two places tell different types (the element is not made), ARZ0005 for a type not found, ARZ0002 for `T="@expression"`. A generic component passes its own on (`<Cell T="T" />`). A `@style` rule cannot select a generic component (ARZ0002). In the IDE the tag hovers as the generic class, the attribute that gives the type hovers, goes to definition, finds references, renames, and completes with the types the file can name. Hot reload: a change to the generic component's own file asks for the app to be restarted (dotnet watch says `Restart is needed`); changing where or how it is used reloads as anything else.
- Markup expressions and `@code` are ordinary C#. `@* *@` is a Razor comment; write `@@` for a literal `@`.
- Markup holds only markup and expressions. A `//` or `/* */` comment written in markup is not a comment: it shows up as text (ARZ0014, a warning). `@{ … }` code blocks and `@while`, `@do`, `@try`, `@lock`, `@await`, `@return`, `@throw` are errors (ARZ0001): statements go in `@code` methods, loops are `@foreach`, a fallible call is wrapped in `try` / `catch` inside a method, async loading is an `[Effect] async Task` method that writes state shown with `@if`.
- Default namespaces include `System`, `Avalonia`, `Avalonia.Controls`, `Avalonia.Controls.Primitives`, `Avalonia.Layout`, `Avalonia.Media`, `Avalonia.Input`, `Avalonia.Interactivity`, `Arazor`, and `Arazor.Runtime`. Add `@using` for anything else, including a parent folder's components.
- `Avalonia.Input.Platform` is not a default namespace: add `@using Avalonia.Input.Platform` for clipboard extensions such as `IClipboard.SetTextAsync`. Add `@using Avalonia.Platform.Storage` for `StorageProvider` / file-picker types, and read/write files through `OpenReadAsync` / `OpenWriteAsync` streams rather than assuming a local path.
- Attributes are either literals (converted at compile time to the property's real type) or `@` expressions compiled into effects. Literal conversions include `"16,6"` for `Thickness`, `#RRGGBB` for brushes, `Auto`/`NaN` for doubles, and enum names. A `@` expression of type `string` given to a property of one of these types is read the same way at run time: `Foreground="@(failed ? "#EF4444" : "#22C55E")"` and `Padding="@(Pad)"` (a `string` state) work as they are; a color written wrong inside the expression is said at compile time (`ARZ0007`).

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
- State and logic that belong to no one view go in a **store**: a `.arazor` with a `@code` block and no markup (`Stores/TodoStore.arazor`). It is made into `partial class TodoStore : ArazorStore`; `[State]`, `[Derived]` and `[Effect]` work as in a component, with no view. A view holds one in a plain property (`public TodoStore Store { get; } = new();`) and reads it in markup (`@Store.Remaining`); reading it is tracked, so nothing has to be wired. A store's effects run on the thread that writes, before the write returns, so a test makes one and calls its methods with no window. Whoever makes a store disposes of it: a component hands the ones it made to its scope (`protected override void OnInit() => Scope.Own(Store);`); an application-wide store is never disposed of; nested ones in `OnDispose()`. A store is never a tag (ARZ0013) and takes no `[Param]` (ARZ0004).
- `[Derived]` is a lazily cached, dependency-tracked read-only property. `[Effect]` is a method that runs on mount and whenever state it read changes. It takes nothing or one `CancellationToken`, and returns nothing, an `IDisposable` (let go before the next run and when the component is released), or a `Task` / `ValueTask` (an asynchronous effect; see below).
- A value that many components need is not passed down level by level: an ancestor offers it with `[Provide]` on an instance field or property (`[Provide] public SessionStore Session { get; } = new();`, or with `[State]` on the same member to offer state), and a component anywhere below takes it with `[Context]` on a field or auto-property of that type (`[Context] private SessionStore _session = null!;`). It is matched by exact type and taken from the nearest ancestor. A nullable `[Context]` type is optional (stays null where nobody offers it); a non-nullable one throws when it is missing and the component shows "[Arazor] … could not be built". Not a DI container: `[Param]` stays right for values passed explicitly or different per instance. A `[Context]` member follows what is offered: where the offering member is `[State]` and is written with another instance, the member that took it changes with it (markup, `[Derived]` and `[Effect]` that read it run again); a value the taker wrote itself stays until then.
- Use `ReactiveList<T>`, not `List<T>`, for collections that change. Item property changes are observed when the item implements `INotifyPropertyChanged` (or derives from `ReactiveObject`) in a listening position.
- An object that reports changes (`INotifyPropertyChanged`, `ReactiveObject`) is followed wherever a `[State]`, `[Param]`, or `[Derived]` hands it out. With `[State] Person Person`, both `Person = new Person { ... }` and `Person.Name = "Bob"` update `Text="@Person.Name"`. An object that does not implement `INotifyPropertyChanged` is tracked by reference only: replace the whole object to update.
- Following reaches the object that is handed out, not objects reached through its properties. To follow `Order.Customer.Name`, replace `Order` or `Order.Customer`, or hand the nested object out with its own `[Derived]` (`[Derived] public Customer? Buyer => Order.Customer;`) and read `Buyer.Name`. Rows of a `@foreach` / `@template` listen to the row item itself, the same way.
- A `[Derived]` that reads a property of what another `[Derived]` hands out (`IsDirty => SelectedSnippet?.Title != saved`) is recomputed when a property of that object changes, even though the same instance is handed out again. Reading the item from the `ReactiveList<T>` directly is not needed to keep such a value fresh.
- To read an object without following it, use `Rx.Untracked(() => Person)`.
- An effect is not made to run again by a change it makes itself, while it runs, to an object it read; other effects reading that object are. A signal written during the run does make it run again.
- Several `[State]` writes that one effect must see together can be grouped with `Rx.Batch(() => { ... })`; the affected effects run once after the batch. Use `Rx.Untracked(...)` when a read should not register a dependency.
- To find out why an effect ran: `Effect.RunCount` is how many times it ran, and `Rx.OnEffectRun` (set it to a handler) is called after every run of every effect with which of what it had read had changed.
- Dependency tracking covers state reads in every synchronous helper the effect calls.
- An asynchronous effect is an `[Effect]` method that returns `Task` or `ValueTask`: `async Task Follow(CancellationToken token)`. It depends on what it reads before its first `await`; reads after it are not dependencies. Its token is cancelled when the effect has to run again and when the component is released, so pass it on (`Task.Delay(ms, token)`, `await foreach` over a cancellable source). Nothing the body writes makes the effect run again, before or after the `await`: another writer changing what it read is what runs it again. An exception after the first `await` goes to `Rx.OnError`; a cancellation is not an error. Other shapes are `ARZ0004`: a token parameter needs a `Task` / `ValueTask` return.
- An `[Effect]` method that returns `IDisposable` hands back what has to be let go before the next run and when the component is released: a timer, a subscription, a file.
- Work started in `OnMount` that belongs to no effect takes `Scope.CancellationToken`: it is cancelled when the scope is released (the component removed, a template row scrolled out, the window closed).
- Calling an `async` method from a plain `void` `[Effect]` without awaiting it (`_ = LoadAsync();`) still counts what it reads before its first `await` as dependencies, and a state it writes afterwards re-runs the effect. Write the effect as `async Task` instead when it can be; start it via `Dispatcher.UIThread.Post` to defer it, or wrap reads in `Rx.Untracked` when they must not count. `Signal<T>.Value` may be written from any thread; effects still run on the UI thread.
- For a diagnostic panel or a test that watches runs, `Arazor.Runtime.Diagnostics.EffectTrace.Start(200)` keeps the last 200 runs (EffectRun with `ElapsedMilliseconds`, `Rx.Explain`, time); `Snapshot()`, `Recorded`, `Stop()`, `Clear()` are its other half, and it costs nothing when not started. `Arazor.Runtime.Diagnostics.DevTools.Show(window)` opens the small window over it (newest first with each run's time, a text filter, pause, a count, a clear button; starts the trace and restores it on close). When an effect runs more often than expected, set `Rx.EffectLog = Console.Out;` once (in `App`): every run writes a line saying which effect ran and why — which state changed and from what to what, which object reported a change through what it read, a first run, or a run asked for by hand. The generator names what it makes, so a line reads `Counter.Watch#12 run 2: because count 0 → 1; reads count, show (newly: show)`. The commonest surprise is a list swapped for a new one: the same items, another number at the end. Nothing is written or kept while it is not set.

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

`[Param]` properties follow `[State]`: an object they hold that reports changes is followed the same way.

Signal-backed properties are for a model class. For state that views share and the logic that changes it, write a store file (an `.arazor` with `@code` and no markup) instead: it gets `[State]`, `[Derived]` and `[Effect]` without any of this by hand.

## Events and bindings

- Subscribe with `@onEventName`: `Click` -> `@onClick`, `KeyDown` -> `@onKeyDown`. Handlers may be method groups, lambdas, or single statements. Only events that exist on that control type are accepted; `Border` has no `Click`, so use pointer events.
- Two-way binding uses `@bind-PropertyName`, for example `@bind-Text="_draft"` or `@bind-IsChecked="item.Done"`. `@bind` without a property name uses the control's default property (for example `SelectedIndex` on `ListBox` / `TabControl`). `@bind:after="Recount()"` (a method name or statements) runs once the value was written back.
- The binding target must be a readable and writable member. When the two sides are different types the generator converts at compile time: text (`TextBox.Text`, a component's `string` parameter) to and from numbers, dates and times, `Guid`, `bool`, `char` and enums (`ToString()` and `TryParse` in `CultureInfo.CurrentCulture`; `@bind:format="N0"` or `yyyy-MM-dd` goes to `ToString` and `TryParseExact`; text that does not read writes nothing; empty text clears a nullable target), narrowing numeric casts, and `object` properties such as `ListBox.SelectedItem` by a type test (`null` clears a nullable target). For a type of your own write `@bind:converter="TypeName"`: a class with static `Convert(target) -> what the control takes` and `ConvertBack(what the control hands back) -> target`, throwing `FormatException` for text it cannot read. `@bind:format` and `@bind:converter` are exclusive, and a format needs a string side. While a text box has focus what was typed stays as typed; it is shown again in its format on lost focus.
- `@bind-Xxx` works on a component that has an `Xxx` parameter and an `XxxChanged` (or `OnXxxChanged`) callback whose last parameter is the new value; `@bind` alone binds the one parameter that has such a callback. The generated code is the value going in through an effect and the callback writing it back. An input component should hand a value back only when the user changed it (`if (text != Value) ValueChanged?.Invoke(text);`), or a value given from outside comes back and `@bind:after` runs once more.
- A shortcut of the window is a method of a component marked `[Shortcut("Ctrl+S")]` (no parameters; returns `void`, `Task` or `ValueTask`). Modifiers `Ctrl` `Shift` `Alt` `Meta`, then a `Key` name (`S`, `F5`, `Delete`), checked at compile time (`ARZ0007`). A method may carry several, one key per platform (`[Shortcut("Ctrl+Z"), Shortcut("Meta+Z")]`). It runs while the component is shown in a window; of two that want the same gesture the one the focus lies in runs. While the focus is in a `TextBox`, a key without modifiers and a key the platform binds to editing text (undo, redo, cut, copy, paste, select all, start/end) are left to the text box; `Ctrl+S`, `Ctrl+F` still run. There is no need for a hand-written `MainWindow.KeyDown`, nor for a "is the focus in a text box" check of your own.
- A `<ContextMenu>` written as a child of an element is that element's right-click menu, not its content: the generator builds it and assigns it to the parent's `ContextMenu` property, and it takes no place among `Content` / `Child` children. In a `@foreach` / `@template` row each row gets its own and its items close over the row item; a second `<ContextMenu>` in the same element is `ARZ0002`. `Flyout` still has no markup form: construct it in C# and pass it with an expression such as `Flyout="@Menu(...)"`.
- Literal vs expression: `Text="Count"` displays the word `Count`; use `Text="@Count"` for the state value. Wrap a complex expression as `IsEnabled="@(Items.Count > 0)"`.
- XAML binding syntax (`{Binding}`, `{StaticResource}`) and XAML `<Style>` elements are not valid in `.arazor` markup; styles go in an `@style` block (see Layout and styles).

## Inline text in TextBlock

- After `@using Avalonia.Controls.Documents`, a `TextBlock` can contain inline elements: `<Run Text="..." />`, `<Bold>`, `<Italic>`, `<Underline>`, `<Span>`, `<LineBreak>`. Inline containers nest; `Bold`/`Span` have no `Text` property, so put text in `Run` or as their text content. The simple `Text="..."`/text-only codegen is unchanged.

  ```razor
  @using Avalonia.Controls.Documents
  <TextBlock><Run Text="普通 " /><Bold><Run Text="@Name" /></Bold><Italic><Span><Run Text="斜体" /></Span></Italic><LineBreak /></TextBlock>
  ```

- Inline children support static text, `@` expressions and inline elements. `@if` / `@foreach` inline content and non-inline children (`Button`, etc.) are rejected with ARZ0002; this feature is build-time static. For runtime lists of runs (Markdown previews), build `InlineCollection` in C#.
- Do not set both `TextBlock.Text` and inline children (ARZ0002). Inline markup needs the `Avalonia.Controls.Documents` namespace imported.

## Control flow and lists

- Use `@if` / `@else` / `@switch`; only the selected branch exists. Switching a branch disposes the old controls and component state.
- Pattern variables introduced by `@if (block is HeadingBlock heading)` are not in scope inside nested markup expressions (CS0103 `heading`); use a helper method/derived property or a cast such as `((HeadingBlock)block).Level` in the binding expression.
- Use `@foreach` with a stable, unique `@key` on the row root. Keyed reconciliation also handles filtered and reordered sources. Arazor reuses a row only when both the key and the row item are equal (`Equals`). Replacing an outer item (for example an immutable record whose nested collection changed) rebuilds that row and the rows inside it; keep child data stable (`ReactiveList.Move`, in-place updates) when control reuse matters. Keep data you need across branch switches in the parent or model.
- Classic `@for` is not supported. Use `@foreach (var i in Enumerable.Range(0, count))`.
- For large lists use `@template` on an `ItemsControl`-derived control:

  ```razor
  <ListBox ItemsSource="@Items" @template="item" Height="320">
      <CheckBox Content="@item.Title" @bind-IsChecked="item.Done" />
  </ListBox>
  ```

  `@template="item"` requires `ItemsSource="@expression"`, exactly one template root element, and a height bounded by its layout (an explicit `Height` or a star-sized `Grid` row both work; the height does not have to be an explicit `Height`). Modify the source collection on the UI thread. Put `@key` (`@key="item.Id"`) on the template's row root to keep a row while its item is in the list: a keyed row scrolled out of view comes back as the same controls for the same key and an equal item, and is released when its item leaves the list; an unkeyed row is rebuilt every time it comes back. Keyed rows are kept with no bound by default; set `ArazorRuntime.MaxKeptRows="200"` on the items control to keep at most that many of the most recently left rows (older ones are released and rebuilt when they return; zero or less means no cap).
- The value of `@template` may instead name a `Template<T>` member of the view (`<ListBox ItemsSource="@Rows" @template="Row" />`, with `[Param] public Template<TodoItem>? Row { get; set; }`): the rows are built with it, show nothing while it is `null`, and are built again when it is replaced.
- For a list whose rows are picked with a click (open, rename, delete) and need no selection that stays, use `RowList` (`@using Arazor.Controls`): a left click on a row raises `RowSelected` (`Item`, `Index`) once and the native selection is cleared at once; with the focus in the list (as a click leaves it), `Up`, `Down`, `Home` and `End` raise it too, from `CursorIndex` (the row picked last, `-1` before any) and bringing the row into view. A page that declines a pick (unsaved changes) sets `CursorIndex` back to the row it still shows. The right button picks nothing. It is a `ListBox`, so `@template`, virtualization and a right-click menu in the row work as on any list:

  ```razor
  @using Arazor.Controls

  <RowList ItemsSource="@Files" @template="file" Height="120" @onRowSelected="Opened">
      <TextBlock Text="@file" Padding="8,4">
          <ContextMenu>
              <MenuItem Header="Rename…" @onClick="@(() => Rename(file))" />
              <Separator />
              <MenuItem Header="Delete" @onClick="@(() => Remove(file))" />
          </ContextMenu>
      </TextBlock>
  </RowList>

  @code {
      private void Opened(object? sender, RowSelectedEventArgs e) => Status = $"Opened {e.Item}";
  }
  ```

- A page that keeps a current item of its own (a highlight, a confirmation before switching away — an editor) uses `RowList` too: the page's state says which row is current (a class on its row), and a pick it declines puts `CursorIndex` back on that row. The hand-written recipe is only for rows that carry buttons of their own while the page still wants the keyboard: `ListBox` with `@template`, `Single`, `SelectedItem` cleared in a reentrancy-guarded `SelectionChanged` handler, and every way of picking routed through one method. See the documentation section [“自定义行按钮”](https://lesliebeijing.github.io/Arazor/reference/lists#自定义行按钮).
- A template's single root element can itself be an Arazor component; it mounts/unmounts with the visible row. `ListBox.SelectedItem` is typed `object`, so `@bind-SelectedItem` to a typed state such as `ImageEntry?` gives `CS0266`; use one-way `SelectedItem="@state"` plus `@onSelectionChanged`, or hold the state as `object`.

## Dialogs

- A confirmation, a prompt for one line, or a message is one awaited call (`@using Arazor.Controls`): `if (await Dialog.Confirm(this, "Delete this?", danger: true)) …`, `string? name = await Dialog.Prompt(this, "New folder", validate: text => text.Trim().Length == 0 ? "A name is needed" : null)`, `await Dialog.Message(this, "Done")`. `Prompt` returns the text as typed (null when cancelled); a `validate` that returns a string keeps the dialog open with that written in it. The first argument is the owning control, usually `this`.
- The dialog covers the whole window its owner is in (it lies in the window's adorner layer): the mouse and the keyboard reach it and nothing else, shortcuts included, until it closes. The focus goes into it (the text box, else the first button) and comes back to what had it; Enter confirms, Escape cancels; dialogs stack, the top one first. The owner must already be shown in a window.
- `Dialog.Show(owner, content)` shows any component or control and returns a `DialogSession` (`Result` is a `Task<object?>`, `Close(result)` ends it); inside such a component, `CloseDialog(result)` closes the dialog it is shown in. The component is released when the dialog closes (its `OnUnmount` runs); create a new one to show it again.
- The parts of the built-in dialogs carry classes (`dialog-backdrop`, `dialog-box`, `dialog-title`, `dialog-message`, `dialog-label`, `dialog-input`, `dialog-error`, `dialog-confirm`, `dialog-cancel`, and `danger` on a confirming button for what cannot be undone). Their default face is set below the styles, so a rule in a style sheet changes it (`<Border Classes="dialog-box" Background="#FFFFFF" />`); the template's `AppStyles.arazor` writes all of them with the `@theme` variables (`var(Face)`, `var(Ink)`…), so they follow the theme; the runtime's own default is dark. The words on the buttons are `Dialog.Text.Ok` / `Dialog.Text.Cancel`.
- A dialog of any other shape (a form, a slot for its body) is a component shown with `@if` as the last child of the root `Panel`, as before.

## Components

- Parent-to-child data uses `[Param]` on a readable and writable auto-property. The parent passes it with the same attribute name; parent expressions update the child automatically. Component files in other folders need `@using` in the parent.
- Avoid `[Param]` names that hide inherited `ContentControl`/`TemplatedControl` properties (`Content`, `FontSize`, `FontWeight`, `FontStyle`, `Foreground`, `FontFamily`, `Name`, ...); they produce CS0108 and can confuse builders. Rename with a domain-specific parameter name.
- A component can use its own tag inside its markup to render a recursive tree. Keyed recursive rows support `@key` just like ordinary rows: sibling insertion and `ReactiveList.Move` keep unchanged component instances, while collapsing/deleting a subtree disposes its descendant components. Keep expand/tree data in the model (signals), not in per-node `[State]`, so collapse/recreate does not lose it. See [Branch](https://github.com/lesliebeijing/Arazor/tree/main/samples/Branch).
- Parent supplies content through slots. Slot properties are `Func<Control>?`; the default slot property is `ChildContent`, and a named slot is filled by `@slot="PropertyName"` on a direct child. The child invokes `Header()` / `ChildContent()` where it should render. Multiple elements in one named slot need a wrapper with `@slot` on the wrapper.
- Child-to-parent notifications use a delegate-typed `[Param]` (for example `Action<string>? OnSend`) and the parent writes `@onSend="Receive"`. Callbacks are not CLR events and do not use `EventCallback<T>`; the child should null-check before invoking.
- Optional slot properties are often marked `[Param]` so the parent can assign or null them; the default slot uses the conventional `ChildContent` name.
- A slot cannot see which row it is for. A component that lists or picks items without deciding what a row looks like (a picker, a table, a tree) takes a template parameter: `[Param] public Template<TodoItem>? Row { get; set; }`, and shows it with `@Row(item)`. Write the call on its own, as content or as the value of a property that takes a control (`<Border Child="@Row(Selected)" />`); inside a larger expression it is `ARZ0002`. The parent writes the template on a child element: `@slot="Row"` names the parameter and `@template="item"` names the item of a row:

  ```razor
  <TemplateList Items="@Rows" Selected="@Picked">
      <Border @slot="Row" @template="item" Padding="8,2">
          <TextBlock Text="@item.Title" />
      </Border>
  </TemplateList>
  ```

  Inside a loop the row updates in place when its item reports a change (the controls stay, so focus and expanded state in the row stay too); `@Row(Selected)`, shown for one item at a time, is shown again when the item or the template is replaced, and what was shown before is released with its scope. Nothing is shown while the template or the item is `null`. `@template` on a child of a slot that is not a `Template<T>` is `ARZ0002`; a parameter named `ChildContent` of type `Template<T>` takes the content written without `@slot`.
- Lifecycle hooks are `OnInit`, `OnMount`, and `OnUnmount` overrides in `@code`. Use `OnUnmount` to release subscriptions and other resources. `OnUnmount` also runs when the window the component is in closes: the root and every descendant, deepest first, and `Scope.CancellationToken` is cancelled. A closing that is cancelled (`Window.Closing`) releases nothing. Components that are not in a window's visual tree (inside a `Flyout` or `ContextMenu`) are not released that way. Application-level work that outlives windows is still the application's to stop.

## Layout and styles

- Use Avalonia layout controls and properties directly, including attached properties such as `Grid.Row` and `Grid.ColumnSpan`.
- Simple styling uses inline properties. Reusable styling uses `Classes="..."` in markup and rules in an `@style` block. A rule is a tag with `Classes` (what it selects: names, and pseudo-classes such as `:pointerover`, alone or glued to a name as `primary:pointerover`), `Name` for template parts, and the properties it sets, checked at compile time like attributes. A nested rule selects the controls inside; `@child` on the outer rule narrows that to direct children, `@template` to the control's template parts. An `@style` block reaches its component's view only; an application-wide style sheet is an `.arazor` with only a `@style` block (`AppStyles.arazor`), added once with `Styles.Add(new AppStyles())` next to the theme. A rule value may be an `@(...)`: the block's rules are rebuilt when what it reads changes. A rule can narrow its selector by a property value with `@when="Property=value"` (value read as the property's literal type, e.g. `<Border Classes="field" @when="IsEnabled=false" Background="#112233" />`). Branch conditions with `|` (OR), put `!` before one to negate it, and write several `@when` attributes on one rule for AND. After the `=` the values of the property are completed (enum members, True / False, colours) and hovering @when explains the syntax. A rule selects by type and its subclasses: a `<ListBox Classes="x" … />` rule reaches a `RowList` or a third-party ListBox subclass too. C# `Styles.Add(new Style(...))` still works; Arazor has no CSS and no XAML `<Style>` element.
- Design variables that follow the light / dark theme are a `@theme` block in a style sheet file: one `Name: value;` per line, the dark theme's values in `@dark { ... }` inside it (names missing there keep the outer value). A property reads one with the whole value `var(Name)`, in markup or in a rule. The variable is a string read as the literal of the property's type (a brush, a `Thickness`, a `CornerRadius`, text, a number by the invariant culture, an enum by name), so `Radius: 8` serves `CornerRadius`, `Width` and `FontSize`, and `Weight: Bold` serves `FontWeight`; both values are checked against the property at compile time (ARZ0007). Properties with no literal form and `Classes` cannot read a variable: for a class that follows the theme, write a `[Derived]` that reads `Arazor.Runtime.ThemeVariables.Current` (an `Avalonia.Styling.ThemeVariant`, a tracked read). When the theme shown changes, the effects that read a variable run again and set those properties; the controls stay the same. `@theme` in a file with markup is ARZ0015; a name no `@theme` defines is a warning once the project has one. In the editor a `@theme` block is highlighted; a variable name hovers with its light and dark values and defining file, `var(` completes to `var(Name)`, and F12 on `var(Name)` goes to the light declaration.
- Shapes such as `Path` need `@using Avalonia.Controls.Shapes`.
- Literal conversions (including `#RRGGBB` colors) apply to literals and to `string` expressions alike, on controls, component parameters and rules: pick a color by state with `Foreground="@(failed ? "#EF4444" : "#22C55E")"`; brushes are cached by color, so no brush is made per change. An `@(...)` expression of any other type is compiled with its C# type.
- Prefer existing Avalonia controls and Arazor controls over custom drawing or hand-built visual trees.

## Mixing with XAML

- Keep existing `.axaml` files. Arazor 0.7.x and XAML can coexist in one Avalonia project; add the Arazor package and keep the existing startup.
- Use an Arazor component from XAML with `xmlns:views="using:MyApp.Views"` and `<views:HelloView Title="From XAML" />`. `[Param]` properties are settable as normal XAML attributes.
- Use a XAML `UserControl` or other custom control from `.arazor` by importing its namespace and using the bare type name:

  ```razor
  @using MyApp.XamlControls

  <StackPanel>
      <XamlBanner />
  </StackPanel>
  ```

- Each file uses its own language. Do not put Arazor `@onClick` markup in `.axaml`, and do not put XAML binding expressions or style elements in `.arazor`.
- A plain Avalonia `Control` subclass can be used as a tag after `@using` its namespace; `StyledProperty<T>` values can be bound from `@expressions`, and `@ref` lets code call its methods. [Lumen's ZoomableImage](https://github.com/lesliebeijing/Arazor/blob/main/samples/Lumen/Controls/ZoomableImage.cs) draws with `DrawingContext` and handles wheel/pointer input.
- `Image.Source="@stringExpression"` is supported: for an `IImage` target whose bound expression is statically `string`, the generator calls `ArazorRuntime.ToImageSource(expr, typeof(component).Assembly)` (file path, avares, or null→null). `IImage`/`Bitmap` expressions stay unchanged. This helper decodes synchronously and caches forever; for large, changing, cancellable images prefer a `Bitmap` state with async loading (as Inkstone's Markdown image block does).
- If a toolbar button acts on a `TextBox` selection, set `ClearSelectionOnLostFocus="False"` on the editor (losing focus to the button otherwise collapses the selection). After updating the text, post to the UI and set `Focus()` → `CaretIndex` → `SelectionStart`/`SelectionEnd` in that order.

## Testing and publishing an app

- Put headless tests in a separate project that references the app. Start it from the template: in the folder of the application, `dotnet new arazor-tests -n MyApp -o tests`. It references the package `Arazor.Testing`, which brings the headless platform and the helpers every test project needs (`TestUi` to find, click, type and wait; `TestApp` to start the application without a window; `TempDirectory` for files a test writes). Without the template: reference `Arazor.Testing`, `Avalonia.Headless.XUnit` (match the Avalonia version), `xunit.v3`, `xunit.runner.visualstudio`, and `Microsoft.NET.Test.Sdk`, and add `global using Arazor.Testing;`.
- The test application entry is one line:

  ```csharp
  using Avalonia;
  using Avalonia.Headless;
  using MyApp;

  [assembly: AvaloniaTestApplication(typeof(MyApp.Tests.HeadlessApp))]

  namespace MyApp.Tests;

  public static class HeadlessApp
  {
      public static AppBuilder BuildAvaloniaApp() => TestApp.Build<App>();
  }
  ```

- Use `[AvaloniaFact]`. Show a `Window`, call `TestUi.Settle(window)`, then interact through the helpers and assert: `TestUi.Click(window, TestUi.Button(window, "Save"))`, `TestUi.Key`, `TestUi.SetText(window, "placeholder", text)`, `TestUi.WaitUntil(window, () => condition)`. The finders (`TestUi.Find<T>`, `FindAll<T>`, `ByName<T>`, `Maybe<T>`) look in the visual tree. Keep file paths injectable or per-test (`TempDirectory`, `TestFiles.NewDirectory`); the template turns test parallelization off. What is left in a sample is only its own part: see `samples/SnippetVault/tests/SnippetVault.Tests` (`VaultUi.cs`).
- In that headless test driver, `DispatcherTimer` did not Tick from `RunJobs`/`ForceRenderTimerTick` alone (Branch uses a 600 ms `Task.Delay` debounce + `Dispatcher.UIThread.Post` and tests it that way). This is a test-driver limitation, not an app bug; avoid testing debounce via DispatcherTimer unless you also drive its clock.
- Pointer capture and drag can be tested headlessly: `TestUi.MouseDown` / `MouseMove` / `MouseUp` at points of the window, `TestUi.Center(window, control)` for where a control is. The `FlowDeck` sample covers pointer drag, keyboard moves, context menus, and undo/redo in its tests.
- A dialog of the service is a visual child of the window (its adorner layer), not a logical one: `TestUi.DialogBox(window)`, `TestUi.HasDialog(window)` and `TestUi.DialogText(window, "dialog-message")` find it, and clicking its buttons through `TestUi.Click` goes through real hit testing. A style sheet is added to a window or the application before anything is shown. Give a wait for a dialog's answer a time limit (`task.WaitAsync(TimeSpan.FromSeconds(10))`): a dialog that is never answered otherwise waits for good.
- Give a `<Button>` that holds only graphical markup (`<PathIcon>`, `<Image>`, a `Border` around one) an accessible name: `@using Avalonia.Automation` and `AutomationProperties.Name="Close"` (or `LabeledBy`); it is a warning ARZ0019 otherwise. A button with text content, a dynamic `Content="@..."` or an explicit name is left alone. For a button doing asynchronous work use `Arazor.Controls.AsyncCommand` (`ICommand`): `IsRunning` is a tracked boolean, one run at a time, `Cancel()`, and its `Error`. A form field with its validation is `Arazor.Controls.ValidationField<T>` (`Value` and `Error` are tracked; give it rules such as `Validators.Required()`, call `Validate()`); a non-modal message at the bottom of the window is `Arazor.Controls.Toast.Show(owner, message, ToastKind.Info)`, with classes `toast` and `toast-{kind}` and a live-region automation setting.
- Application text and formatting follow `Arazor.Runtime.Localization` (default using): give it `Localization.Lookup = (key, culture) => ...` (e.g. a resource manager), read `Localization.Text("save")` or `Localization.Format("hello", Name)` in markup/properties, and change the language at runtime with `Localization.SetCulture("en-US")` — reads are tracked, so bound controls update without rebuilding. It sets both `CultureInfo.CurrentCulture` and `CurrentUICulture`; there is no built-in catalogue. In tests, `TestUi.ByAccessibleName<T>(root, "Save")` and `TestUi.FindAllByAccessibleName<T>` match `AutomationProperties.Name`.
- Publish a NativeAOT build with `dotnet publish <App>.csproj -c Release -r osx-arm64 -p:PublishAot=true` (use `win-x64` on Windows). Arazor's runtime and generated code need no reflection; app-owned serialization must follow the normal .NET AOT rules, for example a source-generated `JsonSerializerContext`. `samples/SnippetVault` demonstrates this.

## Verify before finishing

- Run `dotnet build` on the affected project (and `dotnet test` where tests exist). Treat `ARZ` diagnostics as compile errors and fix the first one before the rest. C# errors in markup point back to `.arazor` lines.
- C# completion also has: after `override` in the class body, the overridable methods of the base type with a complete signature and `$0` body; in a call or constructor argument list, the parameter names not yet named (choosing one writes `name: $0`).
- Common diagnostics: `ARZ0001` a parse error or a C# statement in markup (`@while`, `@try`, `@await`, `@{ … }`), `ARZ0003` bad root/template structure, `ARZ0005` unknown tag or namespace, `ARZ0006` unknown property/event/callback/slot, `ARZ0007` invalid literal, `ARZ0008` invalid binding, `ARZ0018` a generic component's type argument that cannot be told or is told two ways, `ARZ0014` a C# comment in markup (a warning), `ARZ0015` `@theme` in a view or a variable that has a value in `@dark` alone (a warning when `var(...)` names a variable no `@theme` defines), `ARZ0016` a class on an element that no `@style` rule selects while a rule asks for a near name or the rules for it select other types, `ARZ0017` a rule whose class nothing writes while an element writes a near one (both warnings; a class that is only a mark for code to find a control by is not said of), `ARZ0019` a Button-like control whose content is only graphical markup and has no `AutomationProperties.Name` (a warning).
- In VS Code the light bulb offers the fix where it is mechanical: a `//` comment in markup as `@* … *@`, several roots wrapped in one `StackPanel`, a mismatched closing tag, an attribute written twice, a misspelt property name as the nearest one; in C# code a missing type (CS0246) or name of a type used in an expression (CS0103) can get the `@using` of the matching namespace. Formatting (Shift+Alt+F) indents markup by depth and lays out the `@code` block with Roslyn's C# formatter; it moves whitespace only.
- Inside the Arazor repository, run `dotnet test tests/Arazor.Tests` as described by `AGENTS.md`. Hot reload (`dotnet watch`, Debug only) is not a substitute for a successful build.
- If you cannot build, say so explicitly; do not claim the code compiles. When an API is not in the docs or local examples, inspect the package/source rather than inventing one.

## Avoid

- No `@page`, `@inject`, `@layout`, RenderTree, dependency injection, routing, or Blazor `ComponentBase` patterns.
- No `RenderFragment`, `EventCallback<T>`, or `@for`. No `@bind` on a component that has no `XxxChanged` callback to hand the value back, and no template call (`@Row(item)`) inside a larger expression.
- No assuming deep property observation from `[State]`, `ReactiveObject`, or `INotifyPropertyChanged` alone.
- No multiple roots in a component or template row; no editing generated files under `bin/` or `obj/`.

## References

- [Getting Started (English)](https://github.com/lesliebeijing/Arazor/blob/main/getting_started.en.md)
- [快速入门（中文）](https://github.com/lesliebeijing/Arazor/blob/main/getting_started.md)
- [Arazor reference](https://lesliebeijing.github.io/Arazor/reference/)
- [Demo components](https://github.com/lesliebeijing/Arazor/tree/main/demo/Arazor.Demo/Components)
- [Arazor.Testing, the test helpers](https://github.com/lesliebeijing/Arazor/tree/main/src/Arazor.Testing)
- [SnippetVault sample](https://github.com/lesliebeijing/Arazor/tree/main/samples/SnippetVault)
- [SnippetVault test project](https://github.com/lesliebeijing/Arazor/tree/main/samples/SnippetVault/tests/SnippetVault.Tests)
- [FlowDeck sample](https://github.com/lesliebeijing/Arazor/tree/main/samples/FlowDeck)
- [FlowDeck test project](https://github.com/lesliebeijing/Arazor/tree/main/samples/FlowDeck/tests/FlowDeck.Tests)
- [LogLens sample](https://github.com/lesliebeijing/Arazor/tree/main/samples/LogLens)
- [LogLens test project](https://github.com/lesliebeijing/Arazor/tree/main/samples/LogLens/tests/LogLens.Tests)
- [Branch sample](https://github.com/lesliebeijing/Arazor/tree/main/samples/Branch)
- [Branch test project](https://github.com/lesliebeijing/Arazor/tree/main/samples/Branch/tests/Branch.Tests)
- [Lumen sample](https://github.com/lesliebeijing/Arazor/tree/main/samples/Lumen)
- [Lumen test project](https://github.com/lesliebeijing/Arazor/tree/main/samples/Lumen/tests/Lumen.Tests)
- [Inkstone sample](https://github.com/lesliebeijing/Arazor/tree/main/samples/Inkstone)
- [Inkstone test project](https://github.com/lesliebeijing/Arazor/tree/main/samples/Inkstone/tests/Inkstone.Tests)
- [WebViewDemo — embedded NativeWebView](https://github.com/lesliebeijing/Arazor/tree/main/samples/WebViewDemo)
- [VideoDemo — TKCode.Arc.Video VideoPlayer](https://github.com/lesliebeijing/Arazor/tree/main/samples/VideoDemo)
- [GitClient — desktop Git client over the git CLI](https://github.com/lesliebeijing/Arazor/tree/main/samples/GitClient)
- [Zipster — WinRAR-style archive manager (ZIP/TAR/GZ/7Z/RAR read, ZIP/TAR/TAR.GZ write)](https://github.com/lesliebeijing/Arazor/tree/main/samples/Zipster)
