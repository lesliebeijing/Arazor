using System;
using Arazor.Runtime;

namespace Arazor.Demo.Models;

/// <summary>Plain model object; raises INotifyPropertyChanged so ReactiveList &amp; rows stay in sync.</summary>
public sealed class TodoItem : ReactiveObject
{
    public TodoItem(int id, string title, bool done)
    {
        Id = id;
        _title = title;
        _done = done;
    }

    public int Id { get; }

    private string _title;
    public string Title
    {
        get => _title;
        set => Set(ref _title, value);
    }

    private bool _done;
    public bool Done
    {
        get => _done;
        set => Set(ref _done, value);
    }

    public override string ToString() => $"#{Id} {(Done ? "✓" : "○")} {Title}";
}
