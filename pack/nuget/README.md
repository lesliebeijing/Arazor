# Arazor

Write native desktop UI with Razor syntax and C#. An `.arazor` file is turned into Avalonia control code when the
project is compiled: no XAML, no reflection (outside of hot reload) and no code generated at run time, so it works with NativeAOT.

```razor
@* Components/Counter.arazor *@
<StackPanel Spacing="8">
    <TextBlock Text="@($"Count: {Count}")" FontSize="20" />
    <Button Content="+1" @onClick="Count++" />
    @if (Count > 5) {
        <TextBlock Text="More than five!" />
    }
</StackPanel>

@code {
    [State] public int Count { get; set; }
}
```

## Getting started

Start a project from the templates:

```bash
dotnet new install Arazor.Templates
dotnet new arazor -n Hello
dotnet run --project Hello
```

Or reference the package in a project of your own. That is all the wiring there is:

```xml
<PackageReference Include="Arazor" Version="…" />
```

It brings the runtime and the source generator, and hands every `**/*.arazor` file of the project to the generator.
The class of a component is named after `RootNamespace` and the folder the file is in, like any other type:

```csharp
new My.App.Components.Counter();
```

Arazor targets .NET 10 with Avalonia 12 and depends on Avalonia itself, the core. The platform backend and the
theme are the ones of any Avalonia application (`Avalonia.Desktop`, `Avalonia.Themes.Fluent`), which is started the
Avalonia way (`AppBuilder.Configure<App>().UsePlatformDetect()`), with a theme added in C# or XAML.

## Hot reload

Run the app with `dotnet watch` instead of `dotnet run`, and a change to an `.arazor` file is in the window as soon
as it is saved: the view is built again, the state stays where it was, and so do the components inside it.

```bash
dotnet watch --project Hello
```

Nothing to wire up: the package already tells `dotnet watch` to look at `.arazor` files. It is for Debug builds run
under `dotnet watch` (or a debugger applying changes); a published app, NativeAOT included, is not affected.

The syntax (state, derived values, control flow, slots, callbacks, binding), the example application and what is
not supported yet are in the [README of the repository](https://github.com/lesliebeijing/Arazor).
The same syntax for the web is [Jazor](https://github.com/lesliebeijing/Jazor).

License: Apache 2.0.
