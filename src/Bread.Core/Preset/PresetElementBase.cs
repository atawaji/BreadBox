namespace Bread.Core.Preset;

using System.Collections.ObjectModel;
using System.Collections.Specialized;

/// <summary>
/// Base class for mutable preset element models. Built-in preset elements are locked after
/// construction so the shared canonical instances can never be mutated by an editor.
/// </summary>
public abstract class PresetElementBase
{
    private bool _isLocked;

    protected void EnsureMutable()
    {
        if (_isLocked)
        {
            throw new InvalidOperationException("Built-in preset elements are read-only.");
        }
    }

    internal void Lock() => _isLocked = true;
}

internal interface ILockableCollection
{
    void Lock();
}

/// <summary>
/// Observable collection that can be frozen once it belongs to a built-in preset.
/// </summary>
internal sealed class LockableObservableCollection<T> : ObservableCollection<T>, ILockableCollection
{
    private bool _isLocked;

    public LockableObservableCollection()
    {
    }

    public LockableObservableCollection(IEnumerable<T> items)
        : base(items)
    {
    }

    public void Lock() => _isLocked = true;

    private void EnsureMutable()
    {
        if (_isLocked)
        {
            throw new InvalidOperationException("Built-in presets are read-only.");
        }
    }

    protected override void InsertItem(int index, T item)
    {
        EnsureMutable();
        base.InsertItem(index, item);
    }

    protected override void SetItem(int index, T item)
    {
        EnsureMutable();
        base.SetItem(index, item);
    }

    protected override void RemoveItem(int index)
    {
        EnsureMutable();
        base.RemoveItem(index);
    }

    protected override void ClearItems()
    {
        EnsureMutable();
        base.ClearItems();
    }

    protected override void MoveItem(int oldIndex, int newIndex)
    {
        EnsureMutable();
        base.MoveItem(oldIndex, newIndex);
    }
}
