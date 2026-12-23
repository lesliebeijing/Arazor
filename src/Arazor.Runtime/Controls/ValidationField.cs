using System;
using System.Collections.Generic;
using Arazor.Runtime;

namespace Arazor.Controls;

/// <summary>
/// One field of a form: its value and its current error, both tracked. Bind the value like any state
/// (<c>@bind-Text="_email.Value"</c>), read <see cref="Error"/> for the message, and call <see cref="Validate()"/> on
/// submit (or when the value changes) to run the rules in order and keep the first message.
/// </summary>
public sealed class ValidationField<T>
{
    private readonly Signal<T> _value;
    private readonly Signal<string?> _error = new(null, "ValidationField.Error");
    private readonly Func<T, string?>[] _rules;

    public ValidationField(T value, params Func<T, string?>[] rules)
    {
        _value = new Signal<T>(value, "ValidationField.Value");
        _rules = rules ?? Array.Empty<Func<T, string?>>();
    }

    /// <summary>The value of the field. A read an effect follows; writing it does not clear the error.</summary>
    public T Value
    {
        get => _value.Value;
        set => _value.Value = value;
    }

    /// <summary>The first message a rule gave on the last <see cref="Validate()"/>, or null when it passed (or was not checked).</summary>
    public string? Error => _error.Value;

    /// <summary>True while <see cref="Error"/> is a message.</summary>
    public bool HasError => _error.Value is not null;

    /// <summary>Runs the rules of the field, keeps their first message (null when all pass), and says whether it passed.</summary>
    public bool Validate()
    {
        foreach (var rule in _rules)
        {
            if (rule(Value) is not { } message) continue;
            _error.Value = message;
            return false;
        }
        _error.Value = null;
        return true;
    }

    /// <summary>Runs one rule of the caller's (not the field's own), keeps its message, and says whether it passed.</summary>
    public bool Validate(Func<T, string?> rule)
    {
        var message = rule(Value);
        _error.Value = message;
        return message is null;
    }

    /// <summary>Removes the error until the next <see cref="Validate()"/>.</summary>
    public void ClearError() => _error.Value = null;
}

/// <summary>Rules for a string field, each a rule to give to <see cref="ValidationField{T}"/>: it returns the message to show, or null when the value is fine.</summary>
public static class Validators
{
    /// <summary>Not empty (and not only whitespace).</summary>
    public static Func<string, string?> Required(string message = "此项必填") =>
        value => string.IsNullOrWhiteSpace(value) ? message : null;

    public static Func<string, string?> MinLength(int length, string? message = null) =>
        value => (value?.Length ?? 0) < length ? message ?? $"至少 {length} 个字" : null;

    public static Func<string, string?> MaxLength(int length, string? message = null) =>
        value => (value?.Length ?? 0) > length ? message ?? $"最多 {length} 个字" : null;

    /// <summary>Matches <paramref name="pattern"/> anywhere in the value.</summary>
    public static Func<string, string?> Pattern(System.Text.RegularExpressions.Regex pattern, string message = "格式不正确") =>
        value => value == null || pattern.IsMatch(value) ? null : message;
}
