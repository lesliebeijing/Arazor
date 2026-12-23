using System.Globalization;

namespace Arazor.Tests.Fixtures.Bound;

/// <summary>A thing made of text by a converter: no literal form of its own.</summary>
public readonly record struct Money(decimal Amount);

/// <summary>
/// A <c>@bind:converter</c>: a class with a static <c>Convert</c> (the target to what the control takes) and a static
/// <c>ConvertBack</c> (what the control hands back to the target). Text that is no number throws <see cref="FormatException"/>.
/// </summary>
public static class MoneyConverter
{
    public static string Convert(Money value) => value.Amount.ToString("0.00", CultureInfo.CurrentCulture);

    public static Money ConvertBack(string? text) => new(decimal.Parse(text ?? string.Empty, NumberStyles.Any, CultureInfo.CurrentCulture));
}

/// <summary>A converter whose <c>ConvertBack</c> does not throw for text it cannot read: it says so by returning false.</summary>
public static class BrokenConverter
{
    public static string Convert(Money value) => value.Amount.ToString(CultureInfo.InvariantCulture);
}
