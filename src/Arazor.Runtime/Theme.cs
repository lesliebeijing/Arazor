using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Styling;

namespace Arazor.Runtime;

/// <summary>
/// The design variables of an application: what the <c>@theme</c> block of a style sheet file says, for the light theme
/// and for the dark one. A view reads one by name (<c>Background="var(Surface)"</c>) where an effect of its scope runs,
/// and reads it again when the theme being shown changes: the property is set anew, and the view is not built again.
/// </summary>
public static class ThemeVariables
{
    /// <summary>What the sheets say, in the order they said it: where two say the same name, the one made last is what it is.</summary>
    private static readonly List<(WeakReference Sheet, (string Name, string Light, string? Dark)[] Variables)> Sheets = new();

    /// <summary>The variables of every sheet in one place, made again whenever a sheet says what its variables are.</summary>
    private static Dictionary<string, (string Light, string? Dark)> Variables = new(StringComparer.Ordinal);

    /// <summary>Changes whenever a sheet says what the variables are: an effect that read one runs again (hot reload of a theme).</summary>
    private static readonly Signal<int> Defined = new(0);

    /// <summary>The theme being shown, as the application shows it: follows the theme the system asks for where the application does.</summary>
    private static readonly Signal<ThemeVariant> Variant = new(ThemeVariant.Light);

    /// <summary>What <see cref="Define"/> says is said by this one, so that its call too takes the place of the one before.</summary>
    private static readonly object ByHand = new();

    /// <summary>The application whose theme is followed: one per process, save where a test makes a new one for each of them.</summary>
    private static Application? _listeningTo;

    /// <summary>
    /// Says what the variables are, in the place of what this call said before (a theme written in code rather than in
    /// a <c>@theme</c> block). An effect that read a variable runs again.
    /// </summary>
    public static void Define(params (string Name, string Light, string? Dark)[] variables) => Say(ByHand, variables);

    /// <summary>
    /// Says what the variables are for one sheet, in the place of what that sheet said before: a sheet made again
    /// (hot reload) no longer says a variable it no longer writes. A sheet that is let go of takes its variables with it.
    /// </summary>
    internal static void Say(object sheet, params (string Name, string Light, string? Dark)[] variables) => Put(sheet, variables);

    /// <summary>Forgets what <paramref name="sheet"/> said: nothing is said for it from now on. An effect that read one of its variables runs again.</summary>
    internal static void Forget(object sheet) => Put(sheet, null);

    private static void Put(object sheet, (string Name, string Light, string? Dark)[]? variables)
    {
        lock (Variables)
        {
            var said = Sheets.FindIndex(other => ReferenceEquals(other.Sheet.Target, sheet));
            if (variables == null)
            {
                if (said < 0) return;
                Sheets.RemoveAt(said);
            }
            else
            {
                Sheets.RemoveAll(other => !other.Sheet.IsAlive);
                if (said >= 0) Sheets.RemoveAt(said);
                Sheets.Add((new WeakReference(sheet), variables));
            }
            var merged = new Dictionary<string, (string Light, string? Dark)>(StringComparer.Ordinal);
            foreach (var (_, written) in Sheets)
                foreach (var variable in written) merged[variable.Name] = (variable.Light, variable.Dark);
            Variables = merged;
        }
        Listen();
        Defined.Value++;
    }

    /// <summary>The theme being shown now.</summary>
    public static ThemeVariant Current
    {
        get
        {
            _ = Defined.Value;
            return Variant.Value;
        }
    }

    /// <summary>
    /// What a design variable is under the theme being shown, or null where no <c>@theme</c> defines it. A read an effect
    /// follows: the effect runs again when the theme changes, or when a sheet defines the variables anew.
    /// </summary>
    public static string? Text(string name)
    {
        // Read for the effect that runs to follow them: when either changes, it runs again.
        _ = Defined.Value;
        var variant = Variant.Value;
        lock (Variables)
        {
            if (!Variables.TryGetValue(name, out var variable)) return null;
            return variant == ThemeVariant.Dark && variable.Dark is { } dark ? dark : variable.Light;
        }
    }

    /// <summary>
    /// The value of a design variable as the property it is given to takes it: <paramref name="read"/> reads the literal
    /// form of that type (a color as a brush, a thickness…). Default where no <c>@theme</c> defines the variable.
    /// </summary>
    public static T? Value<T>(string name, Func<string, T> read)
    {
        var text = Text(name);
        return text == null ? default : read(text);
    }

    /// <summary>Forgets every variable, and goes back to the light theme: what the tests of the runtime start from.</summary>
    internal static void Reset()
    {
        lock (Variables)
        {
            Sheets.Clear();
            Variables = new(StringComparer.Ordinal);
        }
        Variant.Value = ThemeVariant.Light;
        Defined.Value++;
    }

    private static void Listen()
    {
        if (Application.Current is not { } application || ReferenceEquals(application, _listeningTo)) return;
        _listeningTo = application;
        Variant.Value = application.ActualThemeVariant;
        application.ActualThemeVariantChanged += (_, _) => Variant.Value = application.ActualThemeVariant;
    }
}
