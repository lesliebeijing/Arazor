using System;
using System.Collections.Generic;
using Arazor.Generator;
using Microsoft.CodeAnalysis.Text;

namespace Arazor.LanguageServer;

/// <summary>
/// Between the C# that is made of a .arazor file and the file itself. The compiler says where in the generated text
/// something is wrong; the map the emitter leaves with it (<see cref="ArzFragment"/>) says which characters of the
/// file those are.
/// </summary>
internal static class SourceMap
{
    /// <summary>
    /// Where in the file a span of the generated text belongs: the first of the user's pieces of C# that it touches,
    /// cut to that piece. Null for what lies in the wrapping code only, and for what was made here from what the
    /// user wrote otherwise (the condition of a branch of <c>@switch</c>): the compiler is talking about the
    /// translation then, not about the file. What covers a whole call is said of the name in it: that an event
    /// handler does not fit is said of the handler, not of the line around it.
    /// </summary>
    public static (int Offset, int Length)? Translate(TextSpan span, IReadOnlyList<ArzFragment> fragments)
    {
        // A span of nothing (a character that is missing) belongs to the piece it is looked for in, and at the end
        // of a piece to the last of that piece.
        (int Offset, int Length)? after = null;
        foreach (var fragment in fragments)
        {
            var from = fragment.Start;
            var to = from + fragment.Length;
            if (fragment.Length == 0) continue;
            if (span.Length == 0)
            {
                if (from <= span.Start && span.Start < to) return (fragment.Source + span.Start - from, 1);
                if (to == span.Start) after = (fragment.Source + fragment.Length - 1, 1);
                continue;
            }
            if (to <= span.Start || from >= span.End) continue;
            var offset = Math.Max(from, span.Start);
            var end = Math.Min(to, span.End);
            return (fragment.Source + offset - from, end - offset);
        }
        return after;
    }

    /// <summary>
    /// Where in the file a span of the generated text is when all of it is one piece of the user's C#: null for a span that
    /// reaches into the wrapping code, and for one no piece holds whole. A name that is to be written anew has to be
    /// the user's from its first character to its last; what is said to be wrong is said well enough of the part of it
    /// that is.
    /// </summary>
    public static (int Offset, int Length)? Within(TextSpan span, IReadOnlyList<ArzFragment> fragments)
    {
        if (span.Length == 0) return null;
        foreach (var fragment in fragments)
        {
            if (fragment.Length == 0 || span.Start < fragment.Start || span.End > fragment.Start + fragment.Length) continue;
            return (fragment.Source + span.Start - fragment.Start, span.Length);
        }
        return null;
    }
}
