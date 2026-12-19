using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Arazor.Generator;

/// <summary>
/// C# code for text: the string literal of a text, and the expression for text with holes in it. It is what the
/// parser, the binder and the emitter all write code with, and knows nothing else of any of them.
/// </summary>
internal static class ArzCode
{
    /// <summary>C# regular string literal.</summary>
    public static string Str(string text)
    {
        var builder = new StringBuilder(text.Length + 2).Append('"');
        foreach (var c in text)
        {
            switch (c)
            {
                case '\\': builder.Append("\\\\"); break;
                case '"': builder.Append("\\\""); break;
                case '\n': builder.Append("\\n"); break;
                case '\r': builder.Append("\\r"); break;
                case '\t': builder.Append("\\t"); break;
                default:
                    if (char.IsControl(c)) builder.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                    else builder.Append(c);
                    break;
            }
        }
        return builder.Append('"').ToString();
    }

    /// <summary>Builds a string expression from alternating literal / expression parts (XAML-like text interpolation).</summary>
    public static string Concat(IReadOnlyList<ArzPart> parts)
    {
        if (parts.Count == 0) return "\"\"";
        if (parts.Count == 1) return parts[0].IsExpr ? "(" + parts[0].Text + ")" : Str(parts[0].Text);
        var builder = new StringBuilder();
        for (var i = 0; i < parts.Count; i++)
        {
            if (i == 0 && parts[0].IsExpr) builder.Append("\"\" + ");
            if (i > 0) builder.Append(" + ");
            builder.Append(parts[i].IsExpr ? "(" + parts[i].Text + ")" : Str(parts[i].Text));
        }
        return builder.ToString();
    }
}
