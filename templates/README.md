# Arazor templates

`dotnet new` templates for [Arazor](https://www.nuget.org/packages/Arazor): native desktop UI written in Razor
syntax and C#. An `.arazor` file is compiled into Avalonia controls when the project is built: no XAML, no
reflection, NativeAOT friendly.

## Start a project

```bash
dotnet new install Arazor.Templates
dotnet new arazor -n Hello
cd Hello
dotnet run
```

A window appears. It shows the component written in `MainView.arazor`: Razor markup, C# state, Avalonia controls.
The rest of the project is a plain Avalonia application in C#: `Program.cs` starts it, `App.cs` adds the Fluent
theme and the style sheet `AppStyles.arazor` (styles written as markup: a `@theme` block with the design variables
of the light and the dark theme, read with `var(Name)` in the rules), `MainWindow.cs` puts the component into
the window.

The project references the Arazor package in the version of this template package, so the two cannot be a version
apart. The name you give becomes the name of the project file; the namespace is the same name made safe for an
identifier (`my-app` becomes `my_app`).

## More starting points

Two fuller applications come with their own headless test project:

```bash
dotnet new arazor-app -n MyApp        # sidebar shell: a store offered down the tree, two pages, theme switch, dialog, toast, shortcuts
dotnet new arazor-form -n MyApp       # editable contact list: validation, AsyncCommand, toast, dialog confirmation
```

`arazor-app` gives you `AppStore.arazor` (a store offered with `[Provide]` and taken with `[Context]`), `MainView.arazor`
with a sidebar and page switch, `HomeView.arazor`, `SettingsView.arazor` with light / dark / system theme buttons,
`[Shortcut]` handlers and `Dialog.Message` / `Toast.Show`. `arazor-form` gives you `MainView.arazor` with `ValidationField<string>`
rules, an `AsyncCommand` busy state, a keyed `ReactiveList<Contact>` row list, an edit form and `Dialog.Confirm`.
Both include a `tests/` project that opens the window on Avalonia.Headless.

## Test it

The same package has the tests of an Arazor application: a project that opens the window on the headless platform
of Avalonia (laid out and drawn as it is for the user, never shown) and the helpers to drive it. Run it in the
folder of the application, naming the application:

```bash
dotnet new arazor-tests -n Hello -o tests
dotnet test tests/Hello.Tests
```

One test passes: the window shows the view, `+1` counts, the greeting follows what is typed. Write the next one
next to it:

```csharp
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Hello;
using Xunit;

namespace Hello.Tests;

public sealed class CounterTests
{
    // The helpers are Arazor.Testing: TestUi finds, clicks, types, waits; TestApp starts the application headless.
    [AvaloniaFact]
    public void Plus_one_counts()
    {
        var window = new MainWindow();
        window.Show();
        TestUi.Settle(window);

        TestUi.Click(window, TestUi.Button(window, "+1"));
        Assert.Contains(TestUi.FindAll<TextBlock>(window), block => block.Text == "Count: 1");
        window.Close();
    }
}
```

`TestUi` looks in the visual tree, so it finds what a dialog of the `Dialog` service shows too (`TestUi.DialogBox`,
`TestUi.HasDialog`, `TestUi.DialogText`); `TestUi.WaitUntil` pumps the dispatcher until a condition holds;
`TempDirectory` is a folder that is deleted when the test ends. The name you give is the name of the application
(`-n Hello` makes `Hello.Tests`); the project is put where `-o` says.

To update the templates later, install again:

```bash
dotnet new install Arazor.Templates
```

## More

The syntax (state, derived values, control flow, slots, callbacks, binding), the example application and what is
not supported yet are in the [Arazor documentation](https://lesliebeijing.github.io/Arazor/reference/).
The same syntax for the web is [Jazor](https://github.com/lesliebeijing/Jazor).

License: Apache 2.0.
