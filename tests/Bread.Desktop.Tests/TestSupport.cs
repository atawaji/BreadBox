namespace Bread.Desktop.Tests;

using System.ComponentModel;
using Bread.Application.Tests;
using Bread.Core.Domain;
using Bread.Core.Preset;

internal sealed class StatusRecorder
{
    public List<(string Message, bool IsError)> Entries { get; } = new();

    public (string Message, bool IsError) Last => Entries[^1];

    public void Report(string message, bool isError = false) => Entries.Add((message, isError));
}

internal static class ViewModelTestHelpers
{
    public static void AddDefaultDevices(HostFixture fixture)
    {
        fixture.Monitor.KeyboardsList.Add(TestDevices.CreateKeyboard(1));
        fixture.Monitor.MiceList.Add(TestDevices.CreateMouse(11));
    }

    public static Preset CreatePreset(string name, InputKey key = InputKey.S, XboxButton button = XboxButton.A)
    {
        var preset = new Preset { Name = name };
        preset.Buttons.Add(new PresetButton((uint)button, key));
        return preset;
    }

    public static List<string?> RecordPropertyChanged(INotifyPropertyChanged source)
    {
        var changes = new List<string?>();
        source.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        return changes;
    }
}
