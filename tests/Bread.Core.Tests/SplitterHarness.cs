namespace Bread.Core.Tests;

using System.Collections.ObjectModel;
using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Input;
using Bread.Core.Preset;
using Bread.Core.Translation;

internal sealed class SplitterHarness : IDisposable
{
    public SplitterHarness(
        SplitterOptions? options = null,
        TimeProvider? timeProvider = null,
        bool withMouse = true)
    {
        Monitor.KeyboardsList.Add(Keyboard1);
        if (withMouse)
        {
            Monitor.MiceList.Add(Mouse1);
        }

        Time = timeProvider ?? new FakeTimeProvider();
        Input = new InputManager(Monitor);
        Emulation = new EmulationManager(
            Slots,
            userIndex =>
            {
                var gamepad = new FakeVirtualGamepad(userIndex);
                CreatedGamepads.Add(gamepad);
                return gamepad;
            },
            Input,
            xinputBus: null,
            options: new EmulationManagerOptions { SuggestInputDevicesForNewSlots = true },
            timeProvider: Time);
        Options = options ?? new SplitterOptions { Mode = ProcessingMode.Synchronous };
        Splitter = new Splitter(Input, Emulation, options: Options, timeProvider: Time);
    }

    public FakeInputMonitor Monitor { get; } = new();

    public InputManager Input { get; }

    public TimeProvider Time { get; }

    public SplitterOptions Options { get; }

    public ObservableCollection<IEmulationSlot> Slots { get; } = new();

    public EmulationManager Emulation { get; }

    public Splitter Splitter { get; }

    public List<FakeVirtualGamepad> CreatedGamepads { get; } = new();

    public Keyboard Keyboard1 { get; } = TestDevices.CreateKeyboard(1);

    public Keyboard Keyboard2 { get; } = TestDevices.CreateKeyboard(2);

    public Mouse Mouse1 { get; } = TestDevices.CreateMouse(11);

    public Mouse Mouse2 { get; } = TestDevices.CreateMouse(12);

    public FakeVirtualGamepad AddSlotAndStart(Preset preset)
    {
        Emulation.ChangeSlotsCountBy(1);
        Slots[^1].Preset = preset;
        Emulation.Start(forced: true);
        return (FakeVirtualGamepad)Slots[^1].Gamepad;
    }

    public FakeVirtualGamepad Gamepad(int slotIndex) => Assert.IsType<FakeVirtualGamepad>(Slots[slotIndex].Gamepad);

    public static Preset NewPreset(string name = "test") => new() { Name = name };

    public static void WaitUntil(Func<bool> condition, string? because = null, int timeoutMilliseconds = 3000)
    {
        var start = Environment.TickCount64;
        while (!condition())
        {
            if (Environment.TickCount64 - start > timeoutMilliseconds)
            {
                throw new TimeoutException("Timed out waiting for condition. " + because);
            }

            Thread.Sleep(5);
        }
    }

    public void Dispose()
    {
        Splitter.Dispose();
        Emulation.Dispose();
        Input.Dispose();
    }
}
