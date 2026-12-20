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
theme and the style sheet `AppStyles.arazor` (styles written as markup), `MainWindow.cs` puts the component into
the window.

The project references the Arazor package in the version of this template package, so the two cannot be a version
apart. The name you give becomes the name of the project file; the namespace is the same name made safe for an
identifier (`my-app` becomes `my_app`).

To update the templates later, install again:

```bash
dotnet new install Arazor.Templates
```

## More

The syntax (state, derived values, control flow, slots, callbacks, binding), the example application and what is
not supported yet are in the [README of the repository](https://github.com/lesliebeijing/Arazor).
The same syntax for the web is [Jazor](https://github.com/lesliebeijing/Jazor).

License: Apache 2.0.
