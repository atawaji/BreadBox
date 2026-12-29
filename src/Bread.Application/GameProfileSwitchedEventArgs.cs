namespace Bread.Application;

/// <summary>
/// Describes one game-profile transition so diagnostics can retain a profile-switching
/// history without polling. A null <see cref="SlotNumber"/> means a manual whole-host switch.
/// </summary>
public sealed class GameProfileSwitchedEventArgs : EventArgs
{
    public GameProfileSwitchedEventArgs(
        uint? slotNumber,
        string fromProfileId,
        string fromProfileName,
        string toProfileId,
        string toProfileName,
        string source,
        long timestampTicks)
    {
        SlotNumber = slotNumber;
        FromProfileId = fromProfileId;
        FromProfileName = fromProfileName;
        ToProfileId = toProfileId;
        ToProfileName = toProfileName;
        Source = source;
        TimestampTicks = timestampTicks;
    }

    public uint? SlotNumber { get; }

    public string FromProfileId { get; }

    public string FromProfileName { get; }

    public string ToProfileId { get; }

    public string ToProfileName { get; }

    public string Source { get; }

    public long TimestampTicks { get; }
}
