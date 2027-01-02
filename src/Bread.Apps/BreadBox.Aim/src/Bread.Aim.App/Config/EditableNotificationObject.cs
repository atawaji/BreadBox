using System.ComponentModel;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Bread.Aim.Config;

/// <summary>An object that can be edited in place with a begin/end/cancel lifecycle (profile/trigger editors).</summary>
public interface IEdit
{
    void BeginEdit();
    void EndEdit();
    void CancelEdit();
}

/// <summary>
///     Notification base for editable config items (<see cref="AimProfile"/>, <see cref="AntiRecoilProfile"/>,
///     <see cref="ActionTrigger"/>). <see cref="BeginEdit"/> takes a deep snapshot; <see cref="CancelEdit"/>
///     restores it (deep-copied values, so in-place collection edits are reverted too) and raises
///     <see cref="PropertyChanged"/> for everything that changed. <see cref="EndEdit"/> commits by
///     discarding the snapshot.
/// </summary>
public abstract class EditableNotificationObject : INotifyPropertyChanged, IEdit
{
    private object? _editSnapshot;

    public event PropertyChangedEventHandler? PropertyChanged;

    protected virtual void RaisePropertyChanged(string propertyName)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        RaisePropertyChanged(propertyName ?? string.Empty);
        return true;
    }

    public virtual void BeginEdit()
    {
        if (_editSnapshot != null) return;
        try
        {
            var clone = typeof(ConfigCopy).GetMethod(nameof(ConfigCopy.Clone))!.MakeGenericMethod(GetType());
            _editSnapshot = clone.Invoke(null, [this]);
        }
        catch
        {
            _editSnapshot = null;
        }
    }

    public virtual void EndEdit()
    {
        _editSnapshot = null;
    }

    public virtual void CancelEdit()
    {
        var snapshot = _editSnapshot;
        _editSnapshot = null;
        if (snapshot == null) return;

        foreach (var p in GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!p.CanRead || !p.CanWrite || p.GetIndexParameters().Length > 0) continue;
            try
            {
                var current = p.GetValue(this);
                var original = p.GetValue(snapshot);
                if (Equals(current, original)) continue;
                p.SetValue(this, original);
                RaisePropertyChanged(p.Name);
            }
            catch
            {
                // A computed / non-serializable property simply stays as it is.
            }
        }
    }
}
