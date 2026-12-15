using SnippetVault.Models;

namespace SnippetVault.Services;

public static class SnippetQuery
{
    public static List<Snippet> Filter(
        IEnumerable<Snippet> snippets,
        string query,
        string? activeTag,
        bool favoritesOnly)
        => snippets.Where(snippet => Matches(snippet, query, activeTag, favoritesOnly)).ToList();

    public static bool Matches(Snippet snippet, string query, string? activeTag, bool favoritesOnly)
    {
        if (favoritesOnly && !snippet.IsFavorite) return false;

        if (!string.IsNullOrWhiteSpace(activeTag)
            && !snippet.Tags.Contains(activeTag, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        var text = query.Trim();
        if (text.Length == 0) return true;

        return snippet.Title.Contains(text, StringComparison.OrdinalIgnoreCase)
            || snippet.Language.Contains(text, StringComparison.OrdinalIgnoreCase)
            || snippet.Content.Contains(text, StringComparison.OrdinalIgnoreCase)
            || snippet.Tags.Any(tag => tag.Contains(text, StringComparison.OrdinalIgnoreCase));
    }

    public static List<TagItem> Tags(IEnumerable<Snippet> snippets)
        => snippets
            .SelectMany(snippet => snippet.Tags)
            .GroupBy(tag => tag, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
            .Select(group => new TagItem(group.Key, group.Count()))
            .ToList();
}
