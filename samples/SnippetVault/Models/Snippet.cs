using Arazor.Runtime;

namespace SnippetVault.Models;

public sealed class Snippet : ReactiveObject
{
    private string _title = "";
    private string _language = "";
    private string[] _tags = Array.Empty<string>();
    private string _content = "";
    private bool _isFavorite;
    private DateTimeOffset _updatedAtUtc = DateTimeOffset.UtcNow;

    public Guid Id { get; init; } = Guid.NewGuid();

    public DateTimeOffset CreatedAtUtc { get; init; } = DateTimeOffset.UtcNow;

    public string Title
    {
        get => _title;
        set => Set(ref _title, value);
    }

    public string Language
    {
        get => _language;
        set => Set(ref _language, value);
    }

    public string[] Tags
    {
        get => _tags;
        set
        {
            var next = value ?? Array.Empty<string>();
            if (_tags.SequenceEqual(next, StringComparer.OrdinalIgnoreCase)) return;
            _tags = next;
            Raise(nameof(Tags));
        }
    }

    public string Content
    {
        get => _content;
        set => Set(ref _content, value);
    }

    public bool IsFavorite
    {
        get => _isFavorite;
        set => Set(ref _isFavorite, value);
    }

    public DateTimeOffset UpdatedAtUtc
    {
        get => _updatedAtUtc;
        set => Set(ref _updatedAtUtc, value);
    }
}
