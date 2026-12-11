using System;
using System.ComponentModel;

namespace Arazor.Runtime;

/// <summary>
/// Makes a row read its item again when the item reports a change. The item is a plain object, so reading its
/// properties tracks nothing: the row listens to the item itself. Nothing else makes the row read it again, and
/// other rows are never involved. An item that does not notify is never read again.
/// </summary>
internal sealed class ItemListener : IDisposable
{
    /// <summary>Read first by every effect of the row that looks at the item; changed when it has to look again.</summary>
    public readonly Signal<int> Version = new(0);

    private INotifyPropertyChanged? _item;

    public void Watch(object? item)
    {
        if (item is not INotifyPropertyChanged notify) return;
        _item = notify;
        notify.PropertyChanged += OnItemChanged;
    }

    public void Unwatch()
    {
        if (_item == null) return;
        _item.PropertyChanged -= OnItemChanged;
        _item = null;
    }

    public void Dispose() => Unwatch();

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e) => Version.Set(Version.Peek() + 1);
}
