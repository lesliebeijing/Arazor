# Arazor Getting Started

[中文](getting_started.md) | **English**

Arazor lets you write native desktop UIs with Razor syntax and C#, built on [Avalonia](https://avaloniaui.net/). The UI lives in `.arazor` files, which a Roslyn source generator translates directly into Avalonia control code at build time: no XAML, no render tree, and no runtime reflection-based binding. The output is ordinary C# code, so it is also suitable for NativeAOT publishing.

This guide is for developers who are new to Arazor but know basic C#. After reading and following along, you should be able to:

- create and run an Arazor project;
- build a UI that updates as data changes, using `[State]`, `[Derived]`, and `ReactiveList<T>`;
- handle click and keyboard events and use two-way binding;
- render content with `@if` and `@foreach`;
- split a UI into components and pass data with `[Param]`, slots, and callbacks.

> This guide is based on Arazor 0.7.x, Avalonia 12.2.x, and .NET 10. It can also be built and run on .NET 11; see Section 2. The examples assume the project is named `Hello`. If you use a different name, replace `Hello` with your project's `RootNamespace`.

## 1. What is Arazor?

An `.arazor` file is a component and an ordinary Avalonia control class. This table is the key to understanding Arazor:

| What you write | What it really is |
|---|---|
| `MainView.arazor` | A class named `MainView`; use it as `new MainView()` |
| `<Button Content="Save" />` | Creates an Avalonia `Button` and sets its `Content` property |
| An uppercase tag that is not a built-in control, such as `<GreetingCard />` | Another Arazor component |
| `@code { ... }` | The C# members of this component class |
| `[State]` | A reactive member that notifies the UI when it changes |
| `@onClick`, `@bind-Text` | Event subscriptions and two-way binding code generated at compile time |

In Razor markup, `@` enters a C# context. Content inside `@code` is ordinary C# class members, and expressions in markup are ordinary C# expressions.

Arazor is not Blazor for desktop: it has no `@page`, `@inject`, or `@layout`, no render tree, no dependency injection container, and no router. Most of what you need is Avalonia controls, C#, and the state and binding support that Arazor provides.

## 2. Create and run a template project

You need the **.NET 10 SDK**. The template targets `net10.0` by default; if you want to use .NET 11, see the note below. Check your SDK first:

```bash
dotnet --version
```

The output should be `10.x` (or `11.x` if you are using .NET 11; see the note below). Then install the project template, create a project, and run it:

```bash
dotnet new install Arazor.Templates
dotnet new arazor -n Hello
cd Hello
dotnet run
```

A window appears, showing the counter included with the template. You only need to install the template once; after that you can use `dotnet new arazor` directly.

The same package has the template of the test project: in the `Hello` folder run `dotnet new arazor-tests -n Hello -o tests`, then `dotnet test tests/Hello.Tests`
to run the one smoke test it comes with (the application's window opens on the headless platform, `+1` counts, the greeting follows what is typed). New tests go into that project.

> **Running on .NET 11**: Install the .NET 11 SDK, change `<TargetFramework>` in the generated project from `net10.0` to `net11.0`, then run `dotnet run`. The Arazor 0.7.0 package targets `net10.0`, but a `net11.0` project can reference it. If you have only the .NET 11 runtime and keep the default `net10.0` target, the application will still look for the .NET 10 runtime at startup; install the .NET 10 runtime or change the target framework to `net11.0`.

If you have an older version of the template installed, update it by specifying a version (this guide uses 0.7.0):

```bash
dotnet new install Arazor.Templates@0.7.0
```

The generated project looks roughly like this:

```text
Hello/
├── Hello.csproj
├── Program.cs
├── App.cs
├── MainWindow.cs
├── MainView.arazor
├── AppStyles.arazor
└── app.manifest
```

| File | Purpose |
|---|---|
| `Hello.csproj` | References `Arazor`, `Avalonia.Desktop`, `Avalonia.Themes.Fluent`, and `Avalonia.Fonts.Inter` |
| `Program.cs` | Configures and starts Avalonia |
| `App.cs` | Adds the Fluent theme and the application's own style sheet, and creates the main window |
| `MainWindow.cs` | The window itself; sets the UI with `Content = new MainView();` |
| `MainView.arazor` | The UI shown in the window |
| `AppStyles.arazor` | The application's style sheet: style rules written in markup (see section 10) |
| `app.manifest` | Windows application manifest |

The `Arazor` NuGet package contains both the runtime and the source generator, so there is no need to add `AdditionalFiles` or analyzer references by hand. Projects generated from the template automatically reference the same version of `Arazor` as the template package.

Why is there no `.xaml` file for the UI? Because `MainView.arazor` is compiled into a real Avalonia control class, and `MainWindow.cs` can simply use `new MainView()`. You can switch to another page the same way later:

```csharp
Content = new TodoPage();
```

Run `dotnet watch` in the project directory. After you edit an `.arazor` file and save it, the window updates through hot reload without closing and reopening:

```bash
dotnet watch
```

### Mixing Arazor into an existing Avalonia project

Yes. The templates and examples do not use XAML, but that is a choice of the template, not a limitation of Arazor. An existing Avalonia project can keep its `App.axaml`, `MainWindow.axaml`, and existing startup code; you only add an `Arazor` package reference. All `*.arazor` files in the project are handed to the generator automatically (see [Adding Arazor to an existing project](https://lesliebeijing.github.io/Arazor/guide/existing-project) in the documentation).

Arazor components are Avalonia controls themselves, so mixing works in both directions. In an existing XAML window, declare the namespace containing the component (`YourApp` is your project namespace), then use the component like any other control:

```xml
<Window xmlns="https://github.com/avaloniaui"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        xmlns:views="using:YourApp.Views"
        x:Class="YourApp.MainWindow">
    <views:HelloView Title="From XAML" />
</Window>
```

`Title` is a `[Param]` property of `HelloView` and can be set directly from XAML. Conversely, `.arazor` files can use `UserControl`s and other custom controls defined in XAML:

```razor
@using YourApp.XamlControls

<StackPanel>
    <XamlBanner />
</StackPanel>
```

Each side keeps its own syntax: `.axaml` remains Avalonia XAML, and `.arazor` remains Arazor. When referencing a XAML type from `.arazor`, import its namespace with `@using` and use the bare type name as the tag, without a `views:` prefix. Arazor 0.7.0 depends on Avalonia 12.2.1, and its runtime library targets `net10.0` (both `net10.0` and `net11.0` projects can reference it). When mixing, align the existing project's Avalonia version and keep its target framework at .NET 10 or higher.

## 3. Your first `.arazor` component

Replace the contents of `MainView.arazor` with:

```razor
@* This is a Razor comment *@
<StackPanel Margin="24" Spacing="12">
    <TextBlock Text="Hello, Arazor" FontSize="26" FontWeight="Bold" />
    <TextBlock Text="@($"You clicked {Count} times")" />
    <Button Content="+1" @onClick="Count++" />
</StackPanel>

@code {
    [State] public int Count { get; set; }
}
```

Run `dotnet run` again. You will see two text blocks and a button; clicking the button updates the number. There are several rules in this file that you need to know:

- **A `.arazor` file can have only one root element.** Here it is the `StackPanel`. If you write multiple sibling root elements, you get a template structure error such as `ARZ0003`; wrap them in a container.
- `StackPanel`, `TextBlock`, and `Button` are all Avalonia controls. The tag name is the control type name, and the attribute name is the control property name.
- `Text="Hello, Arazor"` is a literal; `Text="@(...)"` is a C# expression. An attribute value containing `@` is compiled into an effect; when a `[State]` that it reads changes, the property updates.
- `@onClick="Count++"` subscribes to the button's `Click` event. Here the handler is a single C# statement.
- `@code { ... }` contains the component's members. `Count` is marked `[State]`, so reading or writing it triggers UI updates.
- `@* ... *@` is a Razor comment. To display a literal `@` in the UI, write `@@`.

This `MainView` is already placed in the window by `MainWindow.cs`; there is no registration or binding to add.

## 4. Reactive state

If an ordinary C# field or property changes, the UI does not know. Arazor uses `[State]` to tell the generator which UI bindings, derived values, and side effects need to be recalculated when the member's value changes.

`[State]` can be applied to fields or auto-properties. Its name and accessibility stay the same, and you use it exactly like a normal member:

```csharp
[State] private string _name = "";
[State] public int Count { get; set; }
```

### 4.1 State, derived values, and side effects

```razor
<StackPanel Margin="24" Spacing="8">
    <TextBlock Text="@($"Count: {Count}")" />
    <TextBlock Text="@($"Doubled: {Doubled}")" />
    <Button Content="+1" @onClick="Count++" HorizontalAlignment="Left" />
</StackPanel>

@code {
    [State] public int Count { get; set; }

    [Derived] public int Doubled => Count * 2;

    [Effect] private void PrintCount() => Console.WriteLine($"Count = {Count}");
}
```

| Syntax | Meaning |
|---|---|
| `[State]` | Reactive state. UI bindings, `[Derived]` values, and `[Effect]` methods that read it update when it changes. |
| `[Derived]` | Derived value. Evaluated lazily and cached; recomputed only when state it read actually changed. Do not store a second copy of something you can compute. |
| `[Effect]` | Side effect. Runs once when the component mounts, then again whenever state it read changes. In the example, it prints once whenever `Count` changes. |

On each state change, Arazor reruns only the effects that are actually affected; it does not rebuild the entire UI.

### 4.2 Lists and objects also need to be reactive

To store a group of items, use `ReactiveList<T>`, not plain `List<T>`:

```csharp
public ReactiveList<TodoItem> Items { get; } = new();
```

`ReactiveList<T>` notifies the UI when the list changes: adding, removing, replacing, or moving an item. It can also observe property changes on objects in the list, provided those objects implement `INotifyPropertyChanged` or derive from Arazor's `ReactiveObject`. If you modify only `item.Done` and `TodoItem` does not raise property-change notifications, the UI will not follow.

`[State]` is only effective on component members in `.arazor` files. A plain C# data model in a `.cs` file can be written like this:

```csharp
using Arazor.Runtime;

public sealed class TodoItem : ReactiveObject
{
    private string _title = "";

    public string Title
    {
        get => _title;
        set => Set(ref _title, value);
    }
}
```

The complete `TodoItem` example appears in Section 11.

In `.arazor` files, `[State]` and `ReactiveList<T>` do not need an extra `@using`: the generator imports `Arazor` and `Arazor.Runtime` by default. You need to write `using Arazor.Runtime;` yourself only when you use types such as `ReactiveObject` or `ReactiveList<T>` in a plain `.cs` file.

### 4.3 Object references and object properties

`[State]` tracks the member it is applied to. For an object-valued `[State]`, what happens depends on whether the object reports its changes:

```razor
<TextBlock Text="@Person.Name" />

@code {
    [State] public Person Person { get; set; } = new();

    private void Rename() => Person.Name = "Bob";                 // Updates the UI when Person derives from ReactiveObject; not for a plain class
    private void Replace() => Person = new Person { Name = "Bob" }; // Updates the UI either way
}
```

- **An object that reports changes** (derives from `ReactiveObject`, or implements `INotifyPropertyChanged`): the bindings, `[Derived]` values, and `[Effect]` methods that read it depend on it as well, and run again when one of its properties changes. Nothing else is needed.
- **An object that does not** (a plain class, a record): only replacing the whole object updates the UI.

`[State]` applies only to members of the classes made from `.arazor` files (components, and the stores of section 4.4). Putting `[State]` on a property in a plain `.cs` class does not generate any reactive code.

Following reaches the object that is handed out, and stops there:

- **A row of `@foreach` / `@template`**: the row listens to its row item. Bindings inside the row such as `Text="@person.Name"` update when `person` reports a change; objects reached through a property of `person` are not followed.
- **An item of `ReactiveList<T>`**: the list listens to property changes on each item; effects and `[Derived]` values that read the list through `Count`, its indexer, enumeration, and so on, re-read.
- **An object reached through a property of another**: not followed. To follow it, hand it out with a `[Derived]` (`[Derived] public Customer? Buyer => Order.Customer;`); bindings that read `Buyer` follow `Buyer`'s properties.

To read without following, use `Rx.Untracked(() => Person)`.

### 4.4 Moving state out of the view: a store

When state and logic belong to no one view, write them into a **store**: an `.arazor` file with a `@code` block and no markup. It is not a component. `[State]`, `[Derived]` and `[Effect]` are written exactly as in a component; there is just no view. A view holds one in a plain property and reads it in markup:

```razor
@* Stores/CounterStore.arazor *@
@code {
    [State] public int Count { get; set; }
    [Derived] public int Doubled => Count * 2;
    public void Add() => Count++;
}
```

```razor
<StackPanel>
    <TextBlock Text="@Counter.Count" />
    <Button Content="+" @onClick="@(() => Counter.Add())" />
</StackPanel>

@code {
    public CounterStore Counter { get; } = new();
    protected override void OnInit() => Scope.Own(Counter);
}
```

A binding that reads `Counter.Count` is tracked as ever; nothing has to be wired. A store's effect runs on the thread that writes, before the write returns, so it is tested with no window: `new CounterStore()`, call its methods, assert. Whoever makes a store disposes of it: a component hands the ones it made to its scope (`Scope.Own` above); an application-wide one is never disposed of. A store is never written as a tag (`ARZ0013`), and takes no `[Param]` (`ARZ0004`).

## 5. Event binding and two-way binding

### 5.1 Event binding

Use `@onEventName` to subscribe to a control's own C# event. Use the actual event name declared on that control: `Click` becomes `@onClick`, and `KeyDown` becomes `@onKeyDown`.

```razor
<Button Content="+1" @onClick="Count++" />
<Button Content="Add" @onClick="Add" />
<Button Content="Delete" @onClick="(_, e) => Items.RemoveAt(0)" />
<TextBox @onKeyDown="(_, e) => { if (e.Key == Key.Return) Add(); }" />
```

There are three common handler forms:

| Form | When to use |
|---|---|
| `@onClick="Add"` | Calls a method. The method can take no parameters or accept the event arguments. |
| `@onClick="(_, e) => ..."` | A lambda. Use it when you need the event arguments or a bit of inline logic. |
| `@onClick="Count++"` | A single statement. Only valid when the event arguments are not used. |

Lambdas can use `async`. Event handlers subscribe to control events in generated code; when a button, text box, or other control is released, its subscriptions disappear with it, so there is no manual unsubscription to manage.

Note that `@onXxx` only recognizes events declared on that control type. `Border` has no `Click` event, so you cannot use `@onClick` there; for interactions such as clicking a backdrop, use `@onPointerPressed` or `@onPointerReleased`.

### 5.2 Two-way binding

Use `@bind-PropertyName` to write an input control's value back to state:

```razor
<TextBox @bind-Text="_draft" PlaceholderText="Enter a todo" />
<CheckBox @bind-IsChecked="item.Done" Content="@item.Title" />
```

| Syntax | Property bound |
|---|---|
| `@bind-Text="_draft"` | `TextBox.Text` |
| `@bind-IsChecked="item.Done"` | `CheckBox.IsChecked` |
| `@bind="ThemeIndex"` | The control type's default property, such as `ListBox` or `TabControl`'s `SelectedIndex` |

The binding target must be a readable and writable member, such as a `[State]` member or a model property. Text and numbers or dates convert to each other by themselves; `@bind:format` says how the text is written (for example `@bind:format="N0"`), and `@bind:converter` names a converter type of your own (see the documentation's [format and conversion in bindings](https://lesliebeijing.github.io/Arazor/reference/components#绑定的格式与转换)). `@bind-...` can be written on a custom component too, when the component has an `Xxx` parameter and an `XxxChanged` callback (see Section 9.2). To pass values between components, use `[Param]` in the next section and callbacks after that.

The difference between `@bind` and `@onXxx` is that `@bind` handles both directions, control → state and state → control, whereas `@onXxx` handles only calls when a control event fires.

### 5.3 Literals vs. expressions

| Syntax | Meaning |
|---|---|
| `Text="Hello"` | A static string |
| `Text="@_name"` | An expression binding |
| `Text="@($"Total: {Items.Count}")"` | Text generated with C# string interpolation |
| `IsEnabled="@(Items.Count > 0)"` | A complex expression, wrapped in `@(...)` |

`Text="Count"` displays the word `Count`, not the state value; to show the value, write `Text="@Count"`.

### 5.4 Keyboard shortcuts

A shortcut of the window is declared in the `@code` of a component; the window class is left alone:

```razor
@code {
    [State] public string Draft { get; set; } = "";
    [Shortcut("Ctrl+S")] void Save() => File.WriteAllText("note.txt", Draft);
    [Shortcut("Delete")] void Clear() => Draft = "";
}
```

While the component is shown in a window, pressing the key runs the method; of two components that want the same gesture, the one the focus lies in runs first. A key without a modifier (`Delete`) does not run while the focus is in a text box. The gesture is checked at compile time; a wrong one is `ARZ0007`. While a dialog is open (section 9.1) the keys are the dialog's; shortcuts wait for it to close.

## 6. Conditional rendering and lists

### 6.1 Conditional rendering

```razor
@if (Count < 0) {
    <TextBlock Text="Negative" />
} else if (Count == 0) {
    <TextBlock Text="Zero" />
} else {
    <TextBlock Text="Positive" />
}

@switch (Count) {
    case 0:
        <TextBlock Text="Not clicked yet" />
        break;
    default:
        <TextBlock Text="Clicked at least once" />
        break;
}
```

`@if` creates only the branch that is currently selected. When the branch changes, controls and components in the old branch are disposed; if a component kept its own `[State]`, that state is not preserved when you switch away and back. Keep data that must survive branch changes in the parent's state or in a data model.

### 6.2 Lists

```razor
@foreach (var item in Items) {
    <CheckBox @key="item.Id" Content="@item.Title" @bind-IsChecked="item.Done" />
}
```

- Use `ReactiveList<T>` as the data source so adding and removing items updates the UI.
- `@key` goes on the root element of the loop body (or of a `@template` row, see [Virtual lists](https://lesliebeijing.github.io/Arazor/reference/lists#虚拟列表) in the documentation). It lets Arazor reuse existing rows by data when the collection changes instead of rebuilding all controls. Use a stable business ID.
- Bindings inside a row follow the row's data object. For the UI to update when its properties change, the object must implement `INotifyPropertyChanged` or derive from `ReactiveObject` (see Section 4.3).
- For a numeric loop, write `@foreach (var i in Enumerable.Range(0, count))`; classic `@for (…)` is not supported yet.

Each `@foreach` row is a real Avalonia control. Dozens of rows are fine, but when the count reaches hundreds or thousands, switch to a virtualized list:

```razor
<ListBox ItemsSource="@Items" @template="item" Height="320">
    <CheckBox Content="@item.Title" @bind-IsChecked="item.Done" />
</ListBox>
```

`@template="item"` means controls are created only for rows in the viewport; `item` is the variable name for the row data. It requires `ItemsSource="@expression"` on the element, a template with exactly one root element, and a list with a definite height. For getting started, `@foreach` is enough; return to this form when the dataset grows. See [Virtual lists](https://lesliebeijing.github.io/Arazor/reference/lists#虚拟列表) in the documentation for the complete constraints.

When the rows of a list are things to open with a click and to rename or delete from a right-click menu, use `RowList`: a click on a row raises `RowSelected` and leaves nothing selected, and a `<ContextMenu>` written as a child is that row's right-click menu:

```razor
@using Arazor.Controls

<RowList ItemsSource="@Files" @template="file" Height="160" @onRowSelected="Opened">
    <TextBlock Text="@file" Padding="8,4">
        <ContextMenu>
            <MenuItem Header="Rename…" @onClick="@(() => Rename(file))" />
            <Separator />
            <MenuItem Header="Delete" @onClick="@(() => Remove(file))" />
        </ContextMenu>
    </TextBlock>
</RowList>

@code {
    public ReactiveList<string> Files { get; } = new() { "notes.txt", "list.md" };
    [State] public string Status { get; set; } = "";

    private void Opened(object? sender, RowSelectedEventArgs e) => Status = $"Opened {e.Item}";
    private void Remove(string file) => Files.Remove(file);
}
```

`RowList` is a `ListBox`, and `@template` works as on any list; a left click on a row, or `Up`, `Down`, `Home` and `End` while the focus is in the list (as a click leaves it), raises the event, and the right button raises nothing. The rule of the right-click menu is a single one: a `<ContextMenu>` is the menu of the element it is written in, not its content; inside `@template` each row has its own, and `file` in an `@onClick` is that row's item. `Rename` can be a dialog from the next section.

## 7. Passing values to components

As the UI grows, split pieces of it into components. Create `Components/GreetingCard.arazor`:

```razor
<Border Background="#1E293B" CornerRadius="10" Padding="16">
    <StackPanel Spacing="6">
        <TextBlock Text="@Title" FontSize="18" FontWeight="Bold" Foreground="#F8FAFC" />
        <TextBlock Text="@($"Clicked {Count} times")" Foreground="#CBD5E1" />
    </StackPanel>
</Border>

@code {
    [Param] public string Title { get; set; } = "Greeting card";
    [Param] public int Count { get; set; }
}
```

Because the file is in the `Components` folder, its generated class is in the `Hello.Components` namespace. The naming rule is `RootNamespace` plus the folder containing the file; `@namespace` can override it. Because the parent component is in the root `Hello` namespace, you need to import the component's namespace before using it. Replace `MainView.arazor` with:

```razor
@using Hello.Components

<StackPanel Margin="24" Spacing="12">
    <GreetingCard Title="Clicks today" Count="@_clicks" />
    <Button Content="+1" @onClick="_clicks++" HorizontalAlignment="Left" />
</StackPanel>

@code {
    [State] private int _clicks;
}
```

A few points about passing values to components:

- `[Param]` goes on a **readable and writable auto-property**. The parent passes a value with the same attribute name: if the child has `Title`, the parent writes `Title="..."`; for `Count`, it writes `Count="@_clicks"`.
- Parameters accept literals or expressions. Integers, booleans, enums, and other types are converted according to the property's real type; both `Count="3"` and `Count="@_clicks"` work.
- When `_clicks` changes in the parent, the child's `Count` updates automatically; you do not need to refresh the whole child component.
- Treat `[Param]` as input from the parent: read it in the child and use callbacks from Section 9 to report results back to the parent.
- Components need no registration. The file is `GreetingCard.arazor`, so the tag is `<GreetingCard />`; name component files in PascalCase.
- If the component and parent are in the same namespace (for example, both in the root folder), you do not need the `@using` line. A common symptom of forgetting to import the child's namespace is that the tag cannot be found.

A component is itself an Avalonia control, so it can also be used directly from C# (remember to add `using Hello.Components;` at the top of the `.cs` file):

```csharp
Content = new GreetingCard { Title = "Clicks today", Count = 3 };
```

To give a component a base class and interfaces of its own, write `@inherits PageBase` (a C# class written by hand that derives from `ArazorComponent`) and `@implements ILabeled` at the top of the file; the base's members are used in the markup and in `@code` as they are. The documentation's “基类和接口” section has the details.

A component can have type parameters: write `@typeparam T` at the top of the file and `[Param] public T? Value` works in `@code`; where it is used, write `<Cell T="int" Value="@Count" />`, or give only `Value` and let the generator infer `T`. The documentation's “泛型组件” section has the details.

### 7.1 Without passing it down every level: `[Provide]` and `[Context]`

To reach a component far down, a value need not be a `[Param]` on every level in between. An ancestor offers it, a descendant takes it, and the components between know nothing of it:

```razor
@* The page *@
@code {
    [Provide] public Session Session { get; } = new();     // offered to everything inside
}

@* A component any depth down *@
@code {
    [Context] public Session Session { get; set; } = null!;  // taken from the nearest one that offers it
}
```

Offered by type, taken by type. A `[Context]` whose type is nullable (`Session?`) is optional and stays `null` where nobody offers it; one that is not has to be offered by an ancestor, or the component cannot build its view (`[Arazor] … could not be built`). Where the offered member is `[State]` too and is replaced later, what took it follows. This is not a dependency-injection container: to pass a value explicitly, or one that differs per instance, keep using `[Param]`.

## 8. Default and named slots

Some components need to receive not only data but also a piece of UI. A card component, for example, owns the border and padding while the parent supplies the content. Slots serve this purpose.

First create `Components/Card.arazor`:

```razor
<Border Background="#1E293B" CornerRadius="10" BorderBrush="#334155" BorderThickness="1">
    <StackPanel>
        @if (Header != null) {
            <Border Padding="12,10" BorderBrush="#334155" BorderThickness="0,0,0,1"
                    Child="@Header()" />
        }
        <Border Padding="16" Child="@ChildContent()" />
    </StackPanel>
</Border>

@code {
    // Optional slot: null when the parent provides no content
    [Param] public Func<Control>? Header { get; set; }

    // Default slot: content between <Card> and </Card> without @slot
    public Func<Control>? ChildContent { get; set; }
}
```

Use it from a parent:

```razor
@using Hello.Components

<Card>
    <TextBlock Text="Todo list" @slot="Header" FontWeight="Bold" Foreground="#F8FAFC" />
    <TextBlock Text="This paragraph goes into the default slot." TextWrapping="Wrap" />
</Card>
```

Notes:

- A slot property is a `Func<Control>?`, not Blazor's `RenderFragment`. The child calls `Header()` or `ChildContent()` where it needs the content, and the returned control is placed in the UI.
- `@slot="Header"` on a direct child of the component passes that content to the property named `Header`; direct children without `@slot` go into the default slot `ChildContent`.
- `@slot` applies only to direct children of the component; on an element deeper in the tree, it does not become a named slot of that component. To put multiple elements into a single named slot, wrap them in a `StackPanel` and put `@slot` on that `StackPanel`.
- Bindings inside a slot still belong to the parent's state scope. When the parent's state changes, bindings in the slot, such as text, keep updating.
- In the example above, `Header` is marked `[Param]`, so as an optional slot it can be assigned and can also be set to `null` by the parent to hide it; `ChildContent` uses the conventional name for the default slot.

### 8.1 Template parameters: handing a component what a row looks like

A slot does not know which row it is. A component that lists or picks items without deciding what a row looks like (a picker, a table, a tree) declares the parameter as a `Template<T>`, and the parent writes the row. Create `Components/TemplateList.arazor`:

```razor
<StackPanel Spacing="2">
    @foreach (var item in Items)
    {
        @Row(item)
    }
</StackPanel>

@code {
    [Param] public ReactiveList<TodoItem> Items { get; set; } = new();

    // What a row looks like: called once for each item, item is that row
    [Param] public Template<TodoItem>? Row { get; set; }
}
```

The parent writes the template on a child element: `@slot` names the parameter, `@template` names the row's item:

```razor
@using Hello.Components

<StackPanel>
    <TemplateList Items="@Items">
        <Border @slot="Row" @template="item" Padding="8,2">
            <TextBlock Text="@item.Title" />
        </Border>
    </TemplateList>
</StackPanel>

@code {
    public ReactiveList<TodoItem> Items { get; } = new();
}
```

- Write `@Row(item)` on its own: as content, or as the value of a property that takes a control. It builds the controls of that row, so it cannot be used inside an expression.
- When the item reports a change, the bindings inside that row update in place: the controls stay, and so do focus and expanded state inside the row.
- While `Row` is `null` (the parent gave none), nothing is shown; when the template is replaced, what is shown follows.
- As with slots, `@slot` goes only on a direct child of the component; content without `@slot` goes to the parameter named `ChildContent`.

## 9. Component callbacks

When a child needs to hand a message, input, or result back to its parent, use a callback. The child declares a delegate-typed `[Param]` property, and the parent subscribes with `@onPropertyName`.

Create `Components/Echo.arazor`:

```razor
<StackPanel Orientation="Horizontal" Spacing="8">
    <TextBox Width="220" PlaceholderText="Type a message and send" @bind-Text="_text" />
    <Button Content="Send" @onClick="Send" />
</StackPanel>

@code {
    [State] private string _text = "";

    [Param] public Action<string>? OnSend { get; set; }

    private void Send()
    {
        var text = _text.Trim();
        if (text.Length == 0) return;

        OnSend?.Invoke(text);
        _text = "";
    }
}
```

The parent connects it like this:

```razor
@using Hello.Components

<StackPanel Margin="24" Spacing="8">
    <Echo @onSend="Receive" />

    @foreach (var message in Messages) {
        <TextBlock Text="@($"• {message}")" />
    }
</StackPanel>

@code {
    public ReactiveList<string> Messages { get; } = new();

    private void Receive(string text) => Messages.Add(text);
}
```

Key points:

- `@onSend` corresponds to the `OnSend` property on the child. That property is `Action<string>?`, not a CLR event, and does not need to be an `EventCallback<T>`.
- The parent can supply the handler as a method group (`Receive`) or a lambda (`text => Messages.Add(text)`). A single statement is allowed only when the delegate has no parameters.
- The child must check whether the callback is null before invoking it; the example uses `OnSend?.Invoke(text)`.
- `Messages` in the example is a `ReactiveList<string>`, so the parent's `@foreach` automatically adds a new row after a message is added.

At this point, the three ways components communicate can be summarized as:

| Need | How |
|---|---|
| Parent passes data to child | A `[Param]` property |
| Parent hands UI content to the child to place | A default or named slot |
| Child reports a message or result to parent | A delegate-typed `[Param]` plus `@onXxx` |
| Parent hands the child what a row looks like, and the row needs its item | A `Template<T>` parameter plus `@slot` / `@template` (Section 8.1) |
| Parent and child keep one value in step, both ways | An `Xxx` parameter plus an `XxxChanged` callback; the parent writes `@bind-Xxx` (Section 9.2) |

### 9.1 Dialogs: confirm, prompt, message

A confirmation, a prompt for one line, or a message is one call each, awaiting its answer (`@using Arazor.Controls`):

```razor
@using Arazor.Controls

<StackPanel Spacing="8">
    <TextBlock Text="@Current" />
    <StackPanel Orientation="Horizontal" Spacing="8">
        <Button Content="Rename…" @onClick="@(() => Rename())" />
        <Button Content="Delete…" @onClick="@(() => Delete())" />
    </StackPanel>
    <TextBlock Text="@Status" />
</StackPanel>

@code {
    [State] public string Current { get; set; } = "notes.txt";
    [State] public string Status { get; set; } = "";

    private async Task Rename()
    {
        var name = await Dialog.Prompt(this, "Rename", initialText: Current,
            validate: text => text.Trim().Length == 0 ? "A name is needed" : null);
        if (name == null) return;               // cancelled: the button, Escape, or a click outside the box
        Current = name.Trim();                  // what comes back is the text as typed, not trimmed
        Status = $"Renamed to {Current}";
    }

    private async Task Delete()
    {
        if (await Dialog.Confirm(this, "Delete this?", "It cannot be taken back.", confirmText: "Delete", danger: true))
            Status = $"Deleted {Current}";
    }
}
```

The points:

- The first argument is the control the dialog belongs to; inside a component, write `this`. The dialog covers the whole window that control is in: the mouse and the keyboard reach the dialog only, the page's shortcuts wait too, and when it closes the focus comes back to where it was.
- `Dialog.Confirm` returns a `bool`: `true` for confirm; the cancel button, `Escape`, and a click on the dimming area are all `false`. `Dialog.Prompt` returns the text that was typed, `null` when cancelled. `Dialog.Message(this, "Title", "Text")` has one button.
- `validate` receives the typed text: a string it returns is written in the dialog, which stays open; `null` closes it. Enter is the confirm button.
- `Dialog.Show(this, new MyDialog())` shows a component of your own; inside it, `CloseDialog(result)` closes the dialog and `Result` hands over the result. Stacking, restyling and dialogs written by hand are in [Dialogs](https://lesliebeijing.github.io/Arazor/reference/builtin#弹窗-dialog) in the documentation.

### 9.2 Input components: `@bind-Xxx`

When the callback is named `XxxChanged` (or `OnXxxChanged`) and its last parameter is the new value, the parent can `@bind` to the component as to a control. Wrap the text box of Section 5.2 in a component; create `Components/NameBox.arazor`:

```razor
<Border BorderBrush="Gray" BorderThickness="1" Padding="6,2">
    <TextBox Text="@Value" @onTextChanged="Changed" />
</Border>

@code {
    [Param] public string? Value { get; set; }

    // The last parameter is the new value
    [Param] public Action<string?>? ValueChanged { get; set; }

    private void Changed(object? sender, RoutedEventArgs args)
    {
        var text = ((TextBox)sender!).Text;
        if (text != Value) ValueChanged?.Invoke(text);    // a value given from outside is not handed back
    }
}
```

The parent writes `@bind-Value`; `@bind:after` says what runs once the value was written back (a method's name, or statements):

```razor
@using Hello.Components

<StackPanel>
    <NameBox @bind-Value="_name" @bind:after="Recount()" />
    <TextBlock Text="@_count" />
</StackPanel>

@code {
    [State] private string _name = "";
    [State] private int _count;

    private void Recount() { _count++; }
}
```

- `@bind` without a parameter name binds the one parameter that has such a callback.
- The callback may return `Task` / `ValueTask`; the handler written for it is `async` then.
- Text and other types (numbers, dates and so on) are converted by the generator itself; `@bind:format` and `@bind:converter` work on controls and components alike, as described in the documentation's [format and conversion in bindings](https://lesliebeijing.github.io/Arazor/reference/components#绑定的格式与转换).

## 10. Layout and styles

Layout is regular Avalonia: use controls such as `Grid`, `StackPanel`, and `Border`, and set their properties to control position and size. Example:

```razor
<Grid ColumnDefinitions="*,Auto" RowDefinitions="Auto,*" Margin="16">
    <TextBlock Text="Title" VerticalAlignment="Center" />
    <Button Grid.Column="1" Content="Save" HorizontalAlignment="Right" />
    <TextBox Grid.Row="1" Grid.ColumnSpan="2" Margin="0,8,0,0" Text="Content" />
</Grid>
```

- Attached properties such as `Grid.Row`, `Grid.Column`, and `Grid.ColumnSpan` can be written directly on the tag.
- Attribute values are converted at compile time according to the property's real type. For example: `Margin="16,6"`, `Foreground="#94A3B8"`, `Width="Auto"`, and `Grid.Row="1"`.
- Arazor imports these namespaces by default: `Avalonia.Controls`, `Avalonia.Controls.Primitives`, `Avalonia.Layout`, `Avalonia.Media`, `Avalonia.Input`, `Avalonia.Interactivity`, plus Arazor's own namespaces. For types from other namespaces, add `@using` at the top of the file, for example `@using Avalonia.Controls.Shapes`.

Simple visuals can be set directly with properties:

```razor
<Border Background="#1E293B" CornerRadius="10" Padding="16">
    <TextBlock Text="Content" Foreground="#F8FAFC" />
</Border>
```

For reusable visuals, write the style rules in an `@style` block. A rule is a tag with the classes it selects by, followed by the properties it sets; names and values are checked at compile time exactly as a control's attributes are:

```razor
<Button Classes="primary" Content="Save" />

@style {
    <Button Classes="primary" Background="#2563EB" Foreground="White" CornerRadius="6" />
    <Border Classes="card" Background="#1E293B">
        <TextBlock Classes="title" FontWeight="Bold" />      @* a nested rule selects the controls inside the card *@
    </Border>
}
```

An `@style` block in a component file reaches that component's view only. For styles the whole application shares, use a **style sheet file**: an `.arazor` with a `@style` block and no root element (`AppStyles.arazor` in the template project). Add it once in `App.cs`; it applies wherever it is added:

```csharp
Styles.Add(new FluentTheme());
Styles.Add(new AppStyles());          // AppStyles.arazor
```

A control joins a rule through `Classes`:

```razor
<Button Classes="primary" Content="Save" />
```

For colors that follow the light / dark theme, use design variables: in the style sheet, `@theme { ... }` holds each variable's value under the light theme and `@dark { ... }` its value under the dark one; a property reads one with `Background="var(Surface)"`. The template project's `AppStyles.arazor` is written this way (`Accent`, `Face`, `Ink`, `Muted`, `Line`). The syntax, the properties that can read a variable, and what happens when the theme changes are in the [documentation](https://lesliebeijing.github.io/Arazor/reference/styles#设计变量与亮-暗主题-theme).

Styles can still be written in C# (`Styles.Add(new Style(...))`). Arazor has no XAML markup extensions such as `{StaticResource}` or `{Binding}`: construct resources, converters, popups, and similar objects in C# and pass them in. What else a rule can say (pseudo-classes, `@child` / `@template`, values from expressions) and hot reload are described in the documentation's [section on styles](https://lesliebeijing.github.io/Arazor/reference/styles#样式); dynamic `Classes` syntax (for example, `Classes="tab @(...)"`) in its [section on attributes](https://lesliebeijing.github.io/Arazor/reference/syntax#属性).

## 11. Complete exercise: a todo list

Now let's put all the pieces together into a small app that can add items, check them off, and automatically count what is left.

### 11.1 Data model

Create `Models/TodoItem.cs`:

```csharp
using Arazor.Runtime;

namespace Hello.Models;

public sealed class TodoItem : ReactiveObject
{
    private string _title;
    private bool _done;

    public TodoItem(int id, string title, bool done = false)
    {
        Id = id;
        _title = title;
        _done = done;
    }

    public int Id { get; }

    public string Title
    {
        get => _title;
        set => Set(ref _title, value);
    }

    public bool Done
    {
        get => _done;
        set => Set(ref _done, value);
    }
}
```

Inheriting from `ReactiveObject` sends property-change notifications when `Done` or `Title` changes. That is what lets the remaining count update when you check a box.

### 11.2 Page component

Replace the contents of `MainView.arazor` with:

```razor
@using Hello.Models

<StackPanel Margin="24" Spacing="12" MaxWidth="460">
    <TextBlock Text="Todo list" FontSize="24" FontWeight="Bold" />

    <StackPanel Orientation="Horizontal" Spacing="8">
        <TextBox Width="280"
                 PlaceholderText="Enter a todo and press Enter"
                 @bind-Text="_draft"
                 @onKeyDown="(_, e) => { if (e.Key == Key.Return) Add(); }" />
        <Button Content="Add" @onClick="Add" IsEnabled="@(_draft.Trim().Length > 0)" />
    </StackPanel>

    <TextBlock Text="@($"Remaining {Remaining} / total {Items.Count}")" />

    @if (Items.Count == 0) {
        <TextBlock Text="No todos yet" />
    } else {
        <StackPanel Spacing="6">
            @foreach (var item in Items) {
                <CheckBox @key="item.Id" Content="@item.Title" @bind-IsChecked="item.Done" />
            }
        </StackPanel>
    }
</StackPanel>

@code {
    [State] private string _draft = "";

    public ReactiveList<TodoItem> Items { get; } = new()
    {
        new(1, "Read the Arazor Getting Started guide", true),
        new(2, "Write a component of your own", false),
    };

    [Derived] public int Remaining => Items.Count(item => !item.Done);

    private void Add()
    {
        var title = _draft.Trim();
        if (title.Length == 0) return;

        var nextId = Items.Count == 0 ? 1 : Items.Max(item => item.Id) + 1;
        Items.Add(new TodoItem(nextId, title));
        _draft = "";
    }
}
```

`MainWindow.cs` does not need to change; it already places `MainView` in the window. Run:

```bash
dotnet run
```

In this example:

- The `TextBox`'s `Text` is two-way bound to `_draft`; as you type, the Add button's enabled state updates too.
- Pressing Enter or clicking Add calls `Add()`, which adds the new item to the `ReactiveList`; the list, total count, and remaining count update automatically.
- Each checkbox maps to a stable item through `@key="item.Id"` and updates the model through `@bind-IsChecked="item.Done"`. The notification from `Done` makes `Remaining` recompute.
- `@if` controls the empty-list message; `[Derived]` computes the remaining count from `Items` without storing a second copy of state.

Next, try adding a delete button to each item, adding an All / Open filter, or extracting the checkbox row into a `TodoItemRow` component with `[Param]` and a callback.

## 12. Frequently asked questions and limitations

| Symptom or issue | Cause and fix |
|---|---|
| `ARZ0003`, or a complaint about the root element | The `.arazor` file and `@template` row template must have exactly one root element. Wrap the content in a `StackPanel`, `Grid`, or `Border`. |
| `ARZ0005`, tag not found | The tag refers to a component; check the component's file name, the namespace of its folder, and whether the parent file has `@using Hello.Components`. |
| `ARZ0013`, the tag is not a control | It is a store or a plain class: a store is made with `new` in `@code` and read in markup (see section 4.4) |
| `ARZ0016` / `ARZ0017` (warnings): no rule selects a class, or nothing writes the class a rule selects | One of the two sides is mistyped; the warning carries the near name (`primry` → is it `primary`?), or the rules asking for that class select other types. Fix the class name or the rule; a class that is only a mark for the code to find a control by is not said of |
| An effect runs more often than expected, and you want to know why | Set `Rx.EffectLog = Console.Out;`: every run writes a line — which state changed, from what to what, or which object reported a change. The commonest cause is a list swapped for a new one: the same items, but another object (see "Reactive state" in the documentation) |
| `ARZ0015`, a problem with `@theme` | `@theme` is written in a style sheet file only (an `.arazor` with no root element); a view reads its variables with `var(Name)`. A variable that has a value in `@dark` alone needs one outside too: the value under the light theme |
| `ARZ0014` (a warning): a comment shows up as text | Markup has no `//` or `/* */` comments; they are shown as they stand. Comment with `@* … *@`; to really show text that begins with `//`, write the slashes as `&#47;` |
| `ARZ0001`, saying `@while` / `@try` / `@await` / `@{ … }` cannot be written in markup | Markup holds only markup and expressions: statements go in `@code` methods, loops are `@foreach`, conditional display is `@if`, and async loading is an `[Effect] async Task` method that writes state |
| You want a right-click menu, or a confirmation box | A `<ContextMenu>` written as a child of an element is its right-click menu (see Section 6.2); a confirmation, a prompt or a message is `Dialog.Confirm` / `Prompt` / `Message` (see Section 9.1). |
| A field changes but the UI does not | The field or property is not marked `[State]`, or it is just an ordinary C# member; the collection uses `List<T>` instead of `ReactiveList<T>`; list items do not raise property-change notifications. |
| Clicking a button does nothing | The event is missing or misspelled, such as `@onClick`; the control does not have that event (for example, `Border` has no `Click`, so use pointer events). |
| `@bind` does not work | The target is not a readable and writable member, or the two types do not convert to each other (`ARZ0007` is reported: text, numbers and dates convert; for other types write `@bind:converter`). |
| You want to write `@for (int i = 0; ...)` | Classic `@for` is not supported yet. Use `@foreach (var i in Enumerable.Range(0, n))`. |
| You wrote `@page`, `@inject`, or `@layout` | These are Blazor-specific directives. Arazor has no render tree, dependency injection container, or router, and reports them explicitly. |
| You want to write `{Binding}`, `{StaticResource}`, or `{OnPlatform}` in markup | Not supported. Write styles in an `@style` block (see section 10); construct resources and converters in C# and pass them in. |
| C# errors inside `.arazor` | C# in markup is checked by the C# compiler too, and errors point back to the original line and column in the `.arazor` file. Fix the first error; later errors are often cascading. |

When looking at build errors, prioritize diagnostics starting with `ARZ` (they come from Arazor's own parsing and binding) and the line and column information from the C# compiler. If a tag or attribute name is wrong, first check the spelling, namespace imports, and whether the control actually declares that event.

Two more boundaries are worth noting:

- `@foreach` is not a virtualized list; switch to `@template` when the data reaches thousands of rows (see Section 6.2).
- Components are disposed when removed from the control tree, and the same component instance cannot be reattached to the tree. Keep data you need to preserve in a parent component or in the model.

For more limitations of the current version, see [Known limitations](https://lesliebeijing.github.io/Arazor/reference/limitations#已知限制) in the documentation. GitHub Actions opens a real window on each of macOS, Windows and Linux to check the demo (`--check-window`; on Linux, on a virtual display). Verified by hand on a real desktop are macOS arm64 and Windows x64; a real Linux desktop is not yet, so if you plan to use one, run the examples in your environment first.

## 13. Next steps

- Open the syntax section of the [Syntax and markup](https://lesliebeijing.github.io/Arazor/reference/syntax) for a systematic look at attribute conversion, control support, control flow, virtual lists, dialogs, and diagnostics. Right-click menus and the dialog service are covered there too.
- Run the demo project in this repository to see complete usage:

  ```bash
  dotnet run --project demo/Arazor.Demo
  ```

- See the [demo main view](demo/Arazor.Demo/Components/MainView.arazor) and [demo components](demo/Arazor.Demo/Components) for how multiple components compose.
- Use `dotnet watch` for hot reload while editing `.arazor` files.
- Install IDE support: search for **Arazor** in the VS Code Marketplace ([lesliebeijing.arazor](https://marketplace.visualstudio.com/items?itemName=lesliebeijing.arazor)); for the Visual Studio 2026 extension, see [ide/vs/README.md](ide/vs/README.md).
  Diagnostics while you type, completion, hover (names in `@code` too), signature help, the outline, go to definition, find references, rename; all of it works on a file that is still being written.
- Extend the todo app from Section 11: add delete, filtering, and component extraction, and keep practicing `[State]`, `[Param]`, slots, and callbacks.
