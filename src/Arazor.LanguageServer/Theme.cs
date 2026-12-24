using System;
using System.Collections.Generic;
using System.Linq;
using Arazor.Generator;
using Arazor.LanguageServer.Projects;

namespace Arazor.LanguageServer;

/// <summary>A design variable the cursor is on: its name in a <c>@theme</c> block, or a <c>var(Name)</c> read.</summary>
internal sealed record ThemeVariableUse(string Name, bool Declaration, int Start, int End, ArzFile File, ArzThemeVariable? Variable)
{
    public int Length => End - Start;
}

/// <summary>One variable as a <c>@theme</c> block declares it, and the file it is written in.</summary>
internal sealed record ThemeVariableDefinition(ArzFile File, ArzThemeVariable Variable);

/// <summary>
/// The design variables of <c>@theme</c> blocks: where a name is declared and where a literal attribute value reads
/// one as <c>var(Name)</c>. The compiler's binder knows their values; this knows where the user wrote them.
/// </summary>
internal static class Theme
{
    /// <summary>
    /// The variable a position in a view or style sheet is on: the name of a declaration in the file's <c>@theme</c>
    /// block, or anywhere in a <c>var(Name)</c> read in one of its attributes (a view's or a rule's).
    /// </summary>
    public static ThemeVariableUse? At(ArzFile file, string text, int offset)
    {
        if (file.Document is not { } document) return null;
        if (document.Theme is { } theme)
        {
            foreach (var variable in theme.Variables)
            {
                if (offset >= variable.Offset && offset <= variable.Offset + variable.Name.Length)
                    return new ThemeVariableUse(variable.Name, true, variable.Offset, variable.Offset + variable.Name.Length, file, variable);
            }
        }
        foreach (var element in Naming.Under(document).OfType<ArzElement>())
        {
            foreach (var attribute in element.Attributes)
            {
                if (attribute is not ArzLiteralAttribute { ValueOffset: >= 0 } literal) continue;
                if (ArzBinder.ThemeName(literal.Value) is not { } name) continue;
                if (!TryRead(text, literal.ValueOffset, name, out var start, out var end)) continue;
                if (offset >= start && offset <= end)
                    return new ThemeVariableUse(name, false, start, end, file, null);
            }
        }
        return null;
    }

    /// <summary>Every declaration of a variable in the project: its light value and its dark one, where they are written.</summary>
    public static IReadOnlyList<ThemeVariableDefinition> Declarations(MarkupSnapshot markup, string name)
    {
        var found = new List<ThemeVariableDefinition>();
        foreach (var file in markup.Files)
        {
            if (file.Document?.Theme is not { } theme) continue;
            foreach (var variable in theme.Variables)
                if (variable.Name == name) found.Add(new ThemeVariableDefinition(file, variable));
        }
        return found;
    }

    /// <summary>The declaration F12 goes to: the light-theme one, since it is the name's definition; the dark one when there is no light one.</summary>
    public static ThemeVariableDefinition? Primary(IReadOnlyList<ThemeVariableDefinition> declarations)
        => declarations.FirstOrDefault(declaration => !declaration.Variable.Dark) ?? declarations.FirstOrDefault();

    /// <summary>The values the compiler's binder gathered for a name: the light one and the dark one, where written.</summary>
    public static (string? Light, string? Dark) Values(IReadOnlyList<ThemeVariableDefinition> declarations)
    {
        string? light = null, dark = null;
        foreach (var declaration in declarations)
        {
            if (declaration.Variable.Dark) dark = declaration.Variable.Value;
            else light = declaration.Variable.Value;
        }
        return (light, dark);
    }

    /// <summary>
    /// Where the whole value of a single literal attribute is a <c>var(Name)</c> read: the characters from "v" through
    /// ")", and only when they say the name <see cref="ArzBinder.ThemeName"/> read from the value. Null otherwise.
    /// </summary>
    private static bool TryRead(string text, int valueOffset, string name, out int start, out int end)
    {
        start = end = -1;
        var i = valueOffset;
        while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
        if (i + 4 > text.Length || string.CompareOrdinal(text, i, "var(", 0, 4) != 0) return false;
        start = i;
        i += 4;
        while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
        var nameStart = i;
        while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_')) i++;
        if (i - nameStart != name.Length || string.CompareOrdinal(text, nameStart, name, 0, name.Length) != 0) return false;
        while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
        if (i >= text.Length || text[i] != ')') return false;
        end = i + 1;
        return true;
    }
}
