using System.Text.RegularExpressions;
using Forge.Lsp;

namespace Forge.Services;

public sealed record WorkspaceSearchMatch(string FilePath, LspRange Range, string LineText);

public static class WorkspaceSearchService
{
    private static readonly HashSet<string> BinaryExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".ico", ".bmp", ".dll", ".exe", ".pdb", ".nupkg",
        ".zip", ".gz", ".tar", ".7z", ".woff", ".woff2", ".ttf", ".otf", ".mp3", ".mp4", ".pdf",
    };

    public static Task<IReadOnlyList<WorkspaceSearchMatch>> SearchAsync(
        string workspacePath,
        IReadOnlyList<string> files,
        string query,
        bool caseSensitive,
        bool wholeWord,
        bool regularExpression,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(query)) return Task.FromResult<IReadOnlyList<WorkspaceSearchMatch>>(Array.Empty<WorkspaceSearchMatch>());
        return Task.Run(() => SearchCore(files, query, caseSensitive, wholeWord, regularExpression, cancellationToken), cancellationToken);
    }

    private static IReadOnlyList<WorkspaceSearchMatch> SearchCore(
        IReadOnlyList<string> files,
        string query,
        bool caseSensitive,
        bool wholeWord,
        bool regularExpression,
        CancellationToken cancellationToken)
    {
        var options = RegexOptions.CultureInvariant;
        if (!caseSensitive) options |= RegexOptions.IgnoreCase;
        var pattern = regularExpression ? query : Regex.Escape(query);
        if (wholeWord) pattern = $@"(?<!\w)(?:{pattern})(?!\w)";
        var expression = new Regex(pattern, options, TimeSpan.FromSeconds(2));
        var matches = new List<WorkspaceSearchMatch>(64);

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (BinaryExtensions.Contains(Path.GetExtension(file))) continue;
            try
            {
                var lineNumber = 0;
                foreach (var line in File.ReadLines(file))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (line.Length == 0 || line.Contains('\0')) { lineNumber++; continue; }
                    foreach (Match match in expression.Matches(line))
                    {
                        matches.Add(new WorkspaceSearchMatch(file,
                            new LspRange(new LspPosition(lineNumber, match.Index), new LspPosition(lineNumber, match.Index + match.Length)),
                            line));
                        if (matches.Count >= 500) return matches;
                        if (!match.Success) break;
                    }
                    lineNumber++;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // Unreadable or changing files are skipped; the next explicit search can try again.
            }
        }
        return matches;
    }
}
