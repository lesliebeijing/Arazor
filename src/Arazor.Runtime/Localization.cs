using System;
using System.Globalization;

namespace Arazor.Runtime;

/// <summary>
/// What the application's text is read in: one <see cref="CultureInfo"/> that the UI follows. Change it with
/// <see cref="SetCulture(CultureInfo)"/>; effects and bindings that read <see cref="Text"/> or <see cref="Current"/> run
/// again at once on the thread they belong to. The lookup is the application's own (a resource manager, a dictionary):
/// Arazor does not ship a string catalogue.
/// </summary>
public static class Localization
{
    private static readonly Signal<CultureInfo> Culture = new(CultureInfo.CurrentUICulture ?? CultureInfo.InvariantCulture, "Localization.Culture");

    /// <summary>The culture the application shows now. A read an effect follows.</summary>
    public static CultureInfo Current => Culture.Value;

    /// <summary>
    /// Where a key and a culture are looked up for <see cref="Text"/>. Null leaves every key as its own text. Set it once
    /// at startup, e.g. <c>(key, culture) =&gt; Strings.ResourceManager.GetString(key, culture)</c>.
    /// </summary>
    public static Func<string, CultureInfo, string?>? Lookup { get; set; }

    /// <summary>
    /// Makes <paramref name="culture"/> the culture the application shows and formats in: both
    /// <see cref="CultureInfo.CurrentCulture"/> and <see cref="CultureInfo.CurrentUICulture"/> take it, and every
    /// binding or effect that read a text or the culture runs again.
    /// </summary>
    public static void SetCulture(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
        Culture.Value = culture;
    }

    /// <summary>The same by a culture name ("en-US", "zh-CN"): a name CultureInfo knows already, not a new one made each time.</summary>
    public static void SetCulture(string name) => SetCulture(CultureInfo.GetCultureInfo(name));

    /// <summary>
    /// The text of <paramref name="key"/> in the culture shown, from <see cref="Lookup"/>. Where it gives none, the
    /// fallback (or the key itself) is shown. Reading it follows the culture: an effect that called this runs again
    /// when <see cref="SetCulture(CultureInfo)"/> changes it.
    /// </summary>
    public static string Text(string key, string? fallback = null)
    {
        var culture = Culture.Value;
        return Lookup?.Invoke(key, culture) ?? fallback ?? key;
    }

    /// <summary>
    /// <see cref="Text"/> with <see cref="string.Format(IFormatProvider, string, object?)"/> in the culture shown:
    /// <c>Localization.Format("hello", Name)</c> for "Hello, {0}".
    /// </summary>
    public static string Format(string key, params object?[] args)
        => string.Format(Culture.Value, Text(key), args);
}
