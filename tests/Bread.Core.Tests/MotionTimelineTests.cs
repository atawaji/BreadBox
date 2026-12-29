namespace Bread.Core.Tests;

using System.Diagnostics;
using System.Text.Json;
using Bread.Core.Diagnostics;

public class MotionTimelineTests
{
    private static TimelineEvent Event(
        long timestamp,
        TimelineCategory category = TimelineCategory.Input,
        string device = "Keyboard A [1]",
        string input = "Key.A",
        string virtualControl = "",
        string profile = "default",
        string detail = "Pressed") =>
        new(0, timestamp, category, device, input, virtualControl, profile, detail);

    private static long Seconds(double seconds) => (long)(seconds * Stopwatch.Frequency);

    [Fact]
    public void Recorder_DoesNothingUntilStartedAndKeepsEventsAfterStop()
    {
        var recorder = new MotionTimelineRecorder();
        Assert.False(recorder.IsRecording);
        Assert.False(recorder.TryRecord(Event(Seconds(1))));
        Assert.Equal(0, recorder.Count);

        recorder.Start(Seconds(1));
        Assert.True(recorder.TryRecord(Event(Seconds(2))));
        recorder.Stop();
        Assert.False(recorder.IsRecording);
        Assert.False(recorder.TryRecord(Event(Seconds(3))));

        var snapshot = recorder.GetSnapshot();
        Assert.False(snapshot.IsRecording);
        Assert.True(snapshot.HasData);
        Assert.Equal(1, snapshot.TotalRecorded);
        Assert.Equal(1, snapshot.ReturnedCount);
        Assert.Single(snapshot.Events);
        Assert.Equal(0, snapshot.Events[0].Sequence);
    }

    [Fact]
    public void Start_WhileRecordingIsNoOpAndRestartCreatesFreshRecording()
    {
        var recorder = new MotionTimelineRecorder();
        recorder.Start(Seconds(1));
        recorder.TryRecord(Event(Seconds(2)));
        recorder.Start(Seconds(10));
        Assert.Equal(1, recorder.Count);

        recorder.Stop();
        recorder.Start(Seconds(20));
        Assert.True(recorder.IsRecording);
        Assert.Equal(0, recorder.Count);
        Assert.Empty(recorder.GetSnapshot().Events);
    }

    [Fact]
    public void Snapshot_FiltersByCategoryDeviceInputVirtualControlProfileAndSearch()
    {
        var recorder = new MotionTimelineRecorder();
        recorder.Start(0);
        recorder.TryRecord(Event(Seconds(1), TimelineCategory.Input, "Keyboard A [1]", "Key.W", "", "default", "Pressed"));
        recorder.TryRecord(Event(Seconds(2), TimelineCategory.ControllerOutput, "Virtual controller", "Mapping", "Button.A", "default", "Button A pressed"));
        recorder.TryRecord(Event(Seconds(3), TimelineCategory.AnalogPosition, "Trajectory", "Right stick command", "Right stick", "sniper", "Requested 0.5 -> emitted 0.4"));
        recorder.TryRecord(Event(Seconds(4), TimelineCategory.MouseMovement, "Mouse 1 [mouse-1]", "Relative movement", "", "sniper", "dx=12 dy=-3"));

        Assert.Equal(4, recorder.GetSnapshot().ReturnedCount);
        Assert.Equal(1, recorder.GetSnapshot(new TimelineFilter(Category: TimelineCategory.Input)).ReturnedCount);
        Assert.Equal(1, recorder.GetSnapshot(new TimelineFilter(Category: TimelineCategory.MouseMovement)).ReturnedCount);
        Assert.Single(recorder.GetSnapshot(new TimelineFilter(Device: "keyboard a")).Events);
        Assert.Single(recorder.GetSnapshot(new TimelineFilter(Input: "Mapping")).Events);
        Assert.Single(recorder.GetSnapshot(new TimelineFilter(VirtualControl: "button.a")).Events);
        Assert.Equal(2, recorder.GetSnapshot(new TimelineFilter(Profile: "SNIPER")).ReturnedCount);
        Assert.Single(recorder.GetSnapshot(new TimelineFilter(Search: "dx=12")).Events);
        Assert.Single(recorder.GetSnapshot(new TimelineFilter(Category: TimelineCategory.ControllerOutput, Profile: "default", Search: "pressed")).Events);
        Assert.Empty(recorder.GetSnapshot(new TimelineFilter(Search: "no such thing")).Events);
    }

    [Fact]
    public void Recorder_EvictsOldestEventsPastEventCapAndCountsEvictions()
    {
        var recorder = new MotionTimelineRecorder(maxEvents: 16);
        recorder.Start(0);
        for (var index = 0; index < 40; index++)
        {
            Assert.True(recorder.TryRecord(Event(Seconds(index + 1), detail: $"event {index}")));
        }

        var snapshot = recorder.GetSnapshot();
        Assert.Equal(16, snapshot.TotalRecorded);
        Assert.Equal(16, snapshot.ReturnedCount);
        Assert.Equal(24, snapshot.EvictedEvents);
        Assert.Equal(0, snapshot.DroppedEvents);
        Assert.Equal(24, snapshot.Events[0].Sequence);
        Assert.Equal("event 24", snapshot.Events[0].Detail);
        Assert.Equal(39, snapshot.Events[^1].Sequence);
    }

    [Fact]
    public void Recorder_EvictsEventsOlderThanMaxDuration()
    {
        var recorder = new MotionTimelineRecorder(maxEvents: 512, maxDuration: TimeSpan.FromSeconds(1));
        recorder.Start(Seconds(0));
        recorder.TryRecord(Event(Seconds(0)));
        recorder.TryRecord(Event(Seconds(0.5)));
        recorder.TryRecord(Event(Seconds(1.2)));
        recorder.TryRecord(Event(Seconds(2.5)));

        var snapshot = recorder.GetSnapshot();
        Assert.Equal(1, snapshot.ReturnedCount);
        Assert.Equal(3, snapshot.EvictedEvents);
        Assert.Equal(Seconds(2.5), snapshot.Events[0].TimestampTicks);
        Assert.Equal(TimeSpan.FromSeconds(2.5), snapshot.Duration);
    }

    [Fact]
    public void TryRecord_WhenGateIsHeldByAnotherThread_ReturnsImmediatelyAndCountsDrop()
    {
        var recorder = new MotionTimelineRecorder();
        recorder.Start(0);
        var gate = typeof(MotionTimelineRecorder)
            .GetField("_sync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(recorder)!;
        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var holder = new Thread(() =>
        {
            Monitor.Enter(gate);
            held.Set();
            release.Wait();
            Monitor.Exit(gate);
        });
        holder.Start();
        Assert.True(held.Wait(TimeSpan.FromSeconds(2)));
        try
        {
            var stopwatch = Stopwatch.StartNew();
            var accepted = recorder.TryRecord(Event(Seconds(1)));
            stopwatch.Stop();
            Assert.False(accepted);
            Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(1), $"TryRecord blocked for {stopwatch.Elapsed}");
        }
        finally
        {
            release.Set();
            Assert.True(holder.Join(TimeSpan.FromSeconds(2)));
        }

        var snapshot = recorder.GetSnapshot();
        Assert.Equal(1, snapshot.DroppedEvents);
        Assert.Equal(0, snapshot.ReturnedCount);
        Assert.True(recorder.TryRecord(Event(Seconds(2))));
    }

    [Fact]
    public void TryRecord_TruncatesLongDetail()
    {
        var recorder = new MotionTimelineRecorder();
        recorder.Start(0);
        var longDetail = new string('x', MotionTimelineRecorder.MaxDetailLength * 3);
        recorder.TryRecord(Event(Seconds(1), detail: longDetail));

        var detail = recorder.GetSnapshot().Events.Single().Detail;
        Assert.Equal(MotionTimelineRecorder.MaxDetailLength, detail.Length);
        Assert.EndsWith("...", detail);
    }

    [Fact]
    public void Clear_RemovesEventsAndCountersButLeavesRecordingFlag()
    {
        var recorder = new MotionTimelineRecorder(maxEvents: 16);
        recorder.Start(0);
        for (var index = 0; index < 20; index++)
        {
            recorder.TryRecord(Event(Seconds(index)));
        }

        recorder.Clear();
        var snapshot = recorder.GetSnapshot();
        Assert.True(snapshot.IsRecording);
        Assert.False(snapshot.HasData);
        Assert.Equal(0, snapshot.TotalRecorded);
        Assert.Equal(0, snapshot.ReturnedCount);
        Assert.Equal(0, snapshot.DroppedEvents);
        Assert.Equal(0, snapshot.EvictedEvents);
        Assert.Empty(snapshot.Events);
    }

    [Fact]
    public void ExportJson_RedactsDeviceIdentifiersByDefaultAndUsesRelativeTimes()
    {
        var recorder = new MotionTimelineRecorder();
        recorder.Start(Seconds(10));
        recorder.TryRecord(Event(Seconds(11), TimelineCategory.Input, "Raw HID Keyboard 7788", "Key.W", "", "default", "Pressed"));
        recorder.TryRecord(Event(Seconds(12), TimelineCategory.AnalogPosition, "Trajectory", "Right stick command", "Right stick", "default", "Requested -> emitted"));
        recorder.TryRecord(Event(Seconds(13.5), TimelineCategory.Input, "Raw HID Keyboard 7788", "Key.W", "", "default", "Released"));

        var json = recorder.ExportJson();
        Assert.DoesNotContain("7788", json);
        Assert.DoesNotContain("Trajectory", json);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
        Assert.True(root.GetProperty("redactedDeviceIdentifiers").GetBoolean());
        Assert.Equal(3, root.GetProperty("eventCount").GetInt32());
        var events = root.GetProperty("events");
        Assert.Equal(3, events.GetArrayLength());
        Assert.Equal("device-1", events[0].GetProperty("device").GetString());
        Assert.Equal("device-2", events[1].GetProperty("device").GetString());
        Assert.Equal("device-1", events[2].GetProperty("device").GetString());
        Assert.Equal(0, events[0].GetProperty("timeSeconds").GetDouble(), 6);
        Assert.Equal(1, events[1].GetProperty("timeSeconds").GetDouble(), 6);
        Assert.Equal(2.5, events[2].GetProperty("timeSeconds").GetDouble(), 6);
        Assert.Equal("Input", events[0].GetProperty("category").GetString());
        Assert.Equal("AnalogPosition", events[1].GetProperty("category").GetString());
    }

    [Fact]
    public void ExportJson_ExplicitRawExportKeepsIdentifiersAndAppliesFilter()
    {
        var recorder = new MotionTimelineRecorder();
        recorder.Start(0);
        recorder.TryRecord(Event(Seconds(1), TimelineCategory.Input, "Raw Keyboard 42", "Key.W"));
        recorder.TryRecord(Event(Seconds(2), TimelineCategory.Input, "Raw Keyboard 42", "Key.A"));
        recorder.TryRecord(Event(Seconds(3), TimelineCategory.ControllerOutput, "Virtual controller", "Mapping", "Button.A"));

        var filtered = recorder.ExportJson(new TimelineFilter(Input: "Key.A"));
        using (var document = JsonDocument.Parse(filtered))
        {
            Assert.True(document.RootElement.GetProperty("redactedDeviceIdentifiers").GetBoolean());
            Assert.Equal(1, document.RootElement.GetProperty("eventCount").GetInt32());
            Assert.Equal(0, document.RootElement.GetProperty("events")[0].GetProperty("timeSeconds").GetDouble(), 6);
            Assert.Equal("device-1", document.RootElement.GetProperty("events")[0].GetProperty("device").GetString());
        }

        var raw = recorder.ExportJson(filter: null, includeDeviceIdentifiers: true);
        Assert.Contains("Raw Keyboard 42", raw);
        using var rawDocument = JsonDocument.Parse(raw);
        Assert.False(rawDocument.RootElement.GetProperty("redactedDeviceIdentifiers").GetBoolean());
        Assert.Equal(3, rawDocument.RootElement.GetProperty("eventCount").GetInt32());
    }

    [Fact]
    public void Constructor_ValidatesBounds()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new MotionTimelineRecorder(maxEvents: 15));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MotionTimelineRecorder(maxEvents: MotionTimelineRecorder.MaxExportEvents + 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MotionTimelineRecorder(maxEvents: 64, maxDuration: TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MotionTimelineRecorder(maxEvents: 64, maxDuration: TimeSpan.FromHours(2)));

        var recorder = new MotionTimelineRecorder();
        Assert.Equal(MotionTimelineRecorder.DefaultMaxEvents, recorder.MaxEvents);
        Assert.Equal(TimeSpan.FromSeconds(300), recorder.MaxDuration);
    }
}
