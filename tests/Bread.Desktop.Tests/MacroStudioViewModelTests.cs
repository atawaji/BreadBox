namespace Bread.Desktop.Tests;

using System.IO;
using Bread.Application;
using Bread.Application.Logging;
using Bread.Application.Tests;
using Bread.Core.Domain;
using Bread.Core.Macros;
using Bread.Desktop.ViewModels;

public class MacroStudioViewModelTests
{
    private sealed class TestContext : IDisposable
    {
        public TestContext(Func<string, bool>? confirmDiscard = null, Action<Action>? dispatch = null)
        {
            Fixture = new HostFixture();
            ViewModelTestHelpers.AddDefaultDevices(Fixture);
            Host = Fixture.CreateHost();
            Status = new StatusRecorder();
            Confirm = confirmDiscard ?? (_ => true);
            Vm = new MacroStudioViewModel(Host, Status.Report, prompt =>
            {
                Prompts.Add(prompt);
                return Confirm(prompt);
            }, dispatch);
            Keyboard = Fixture.Monitor.KeyboardsList[0];
            Mouse = Fixture.Monitor.MiceList[0];
        }

        public HostFixture Fixture { get; }

        public BreadHost Host { get; }

        public StatusRecorder Status { get; }

        public Func<string, bool> Confirm { get; set; }

        public List<string> Prompts { get; } = new();

        public MacroStudioViewModel Vm { get; }

        public Keyboard Keyboard { get; }

        public Mouse Mouse { get; }

        public void Dispose()
        {
            Vm.Dispose();
            Host.Dispose();
            Fixture.Dispose();
        }
    }

    private static MacroDefinition Macro(
        string id = "macro-a",
        string name = "Macro A",
        InputKey trigger = InputKey.None,
        MacroTriggerMode mode = MacroTriggerMode.Press,
        string? profileId = null,
        uint slotNumber = MacroDefinition.AnySlot,
        int repeatCount = 1,
        int maxRepetitions = 10,
        double durationMs = 50)
    {
        return new MacroDefinition
        {
            Id = id,
            Name = name,
            TriggerKey = trigger,
            TriggerMode = mode,
            ProfileId = profileId,
            SlotNumber = slotNumber,
            RepeatCount = repeatCount,
            MaxRepetitions = maxRepetitions,
            Steps = new List<MacroStep>
            {
                new()
                {
                    Kind = MacroStepKind.KeyPress,
                    Key = InputKey.A,
                    DurationMs = durationMs,
                },
            },
        };
    }

    private static string ExportFile(HostFixture fixture, string name = "macro-export.json") =>
        Path.Combine(fixture.Temp.Path, name);

    [Fact]
    public void Constructor_EmptyLibrary_StartsValidDraftAndCommandsWired()
    {
        using var context = new TestContext();
        var vm = context.Vm;

        Assert.Empty(vm.SavedMacros);
        Assert.Null(vm.SelectedSaved);
        Assert.Equal("No saved macros yet.", vm.LibraryStatusText);
        Assert.Equal("New macro", vm.DraftName);
        Assert.StartsWith("macro-", vm.DraftId, StringComparison.Ordinal);
        Assert.Single(vm.Steps);
        Assert.Equal(MacroStepKind.KeyPress, vm.Steps[0].Kind);
        Assert.Equal(InputKey.A, vm.Steps[0].Key);
        Assert.Equal("Step 1", vm.Steps[0].Header);
        Assert.True(vm.IsDraftValid);
        Assert.Equal("Macro is valid.", vm.ValidationSummary);
        Assert.Equal("50 ms", vm.DraftDurationText);
        Assert.False(vm.HasUnsavedChanges);
        Assert.False(vm.IsStatusError);
        Assert.Equal("Ready.", vm.StatusMessage);

        Assert.NotEmpty(vm.KeyOptions);
        Assert.Contains(vm.KeyOptions, option => option.Value == InputKey.MouseLeftButton);
        Assert.Equal(InputKey.None, vm.TriggerKeyOptions[0].Value);
        Assert.Contains(vm.TriggerKeyOptions, option => option.Value == InputKey.F5);
        Assert.DoesNotContain(vm.TriggerKeyOptions, option => option.Value == InputKey.MouseLeftButton);
        Assert.Equal(5, vm.SlotOptions.Count);
        Assert.Equal(0U, vm.SlotOptions[0].Value);
        Assert.Equal("Any slot", vm.SlotOptions[0].Label);
        Assert.Equal(3, vm.TriggerModeOptions.Count);
        Assert.Equal(4, vm.StepKindOptions.Count);

        Assert.Contains("512 steps", vm.LimitsText);
        Assert.Contains("2 concurrent macros", vm.LimitsText);
        Assert.Contains("30 s recording cap", vm.LimitsText);
        Assert.Equal(context.Host.Options.MacrosFilePath, vm.LibraryPathText);
        Assert.Contains("slot 1", vm.ScopeText);
        Assert.StartsWith("Current scope: profile '", vm.ScopeText, StringComparison.Ordinal);
        Assert.EndsWith("bread-macros.json", vm.ExportPath, StringComparison.Ordinal);
        Assert.EndsWith("bread-macros.json", vm.ImportPath, StringComparison.Ordinal);

        Assert.False(vm.IsRecording);
        Assert.Equal("IDLE", vm.RecordingBadgeText);
        Assert.Equal("Recording idle", vm.RecordingStateText);
        Assert.False(vm.HasActiveMacros);
        Assert.Empty(vm.ActiveMacros);
        Assert.Contains("No macros running", vm.ActiveMacrosSummary);

        Assert.True(vm.NewCommand.CanExecute(null));
        Assert.True(vm.DuplicateCommand.CanExecute(null));
        Assert.True(vm.SaveCommand.CanExecute(null));
        Assert.True(vm.DeleteCommand.CanExecute(null));
        Assert.True(vm.AddStepCommand.CanExecute(null));
        Assert.True(vm.ExportCommand.CanExecute(null));
        Assert.True(vm.ImportCommand.CanExecute(null));
        Assert.False(vm.RunCommand.CanExecute(null));
        Assert.False(vm.CancelAllMacrosCommand.CanExecute(null));
        Assert.True(vm.StartRecordingCommand.CanExecute(null));
        Assert.False(vm.StopRecordingCommand.CanExecute(null));
        Assert.False(vm.CancelRecordingCommand.CanExecute(null));
    }

    [Fact]
    public void Constructor_WithSavedMacros_SelectsAndLoadsFirst()
    {
        using var fixture = new HostFixture();
        ViewModelTestHelpers.AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        Assert.True(host.TrySaveMacro(Macro("macro-a", "First", InputKey.F5, MacroTriggerMode.Toggle), out var error), error);
        Assert.True(host.TrySaveMacro(Macro("macro-b", "Second"), out error), error);

        var status = new StatusRecorder();
        using var vm = new MacroStudioViewModel(host, status.Report);

        Assert.Equal(2, vm.SavedMacros.Count);
        Assert.NotNull(vm.SelectedSaved);
        Assert.Equal("macro-a", vm.SelectedSaved!.DefinitionId);
        Assert.Equal("First", vm.DraftName);
        Assert.Equal("macro-a", vm.DraftId);
        Assert.Equal(InputKey.F5, vm.SelectedTriggerKey);
        Assert.Equal(MacroTriggerMode.Toggle, vm.SelectedTriggerMode);
        Assert.False(vm.HasUnsavedChanges);
        Assert.Contains("First", vm.StatusMessage);
        Assert.True(vm.RunCommand.CanExecute(null));
        Assert.Equal("2 saved macros", vm.LibraryStatusText);
    }

    [Fact]
    public void DraftFieldsAndSteps_EditMarksDirtyAndValidates()
    {
        using var context = new TestContext();
        var vm = context.Vm;

        vm.DraftName = string.Empty;
        Assert.True(vm.HasUnsavedChanges);
        Assert.False(vm.IsDraftValid);
        Assert.Contains("Macro name must not be empty.", vm.ValidationErrors);
        Assert.Contains("1 validation issue", vm.ValidationSummary);

        vm.DraftName = "Valid";
        Assert.True(vm.IsDraftValid);
        Assert.Empty(vm.ValidationErrors);

        vm.RepeatCount = 5;
        vm.MaxRepetitions = 3;
        Assert.False(vm.IsDraftValid);
        Assert.Contains(vm.ValidationErrors, error => error.Contains("exceeds the macro's maximum repetitions"));

        vm.MaxRepetitions = 10;
        vm.RepeatCount = 1;
        vm.ProfileBindingText = new string('p', MacroDefinition.MaxProfileIdLength + 1);
        Assert.False(vm.IsDraftValid);
        Assert.Contains(vm.ValidationErrors, error => error.Contains("Profile binding must be at most"));
        vm.ProfileBindingText = "  profile-x  ";

        vm.SelectedSlotNumber = 5;
        Assert.False(vm.IsDraftValid);
        Assert.Contains(vm.ValidationErrors, error => error.Contains("Slot binding must be"));
        vm.SelectedSlotNumber = 2;

        var row = vm.Steps[0];
        row.DurationMs = -1;
        Assert.False(vm.IsDraftValid);
        Assert.Contains(vm.ValidationErrors, error => error.Contains("Step 1 duration must be between"));

        row.Kind = MacroStepKind.MouseButtonClick;
        Assert.Equal(InputKey.MouseLeftButton, row.Key);
        row.DurationMs = 40;
        row.DelayMs = 25;
        Assert.True(vm.IsDraftValid);
        Assert.Equal("65 ms", vm.DraftDurationText);

        row.Kind = MacroStepKind.KeyPress;
        Assert.Equal(InputKey.A, row.Key);

        row.Kind = MacroStepKind.MouseMove;
        row.DeltaX = MacroStep.MaxMoveDelta + 1;
        Assert.False(vm.IsDraftValid);
        Assert.Contains(vm.ValidationErrors, error => error.Contains("horizontal movement"));
        row.DeltaX = 0;
        row.DeltaY = 0;
        Assert.False(vm.IsDraftValid);
        Assert.Contains(vm.ValidationErrors, error => error.Contains("must not be zero"));
        row.DeltaX = 12;
        row.DeltaY = -4;
        Assert.True(vm.IsDraftValid);

        row.Kind = MacroStepKind.Delay;
        row.DurationMs = 30;
        Assert.True(vm.IsDraftValid);
        Assert.Equal("55 ms", vm.DraftDurationText);

        var definition = vm.BuildDraftDefinition();
        Assert.Equal("Valid", definition.Name);
        Assert.Equal(1, definition.RepeatCount);
        Assert.Equal(10, definition.MaxRepetitions);
        Assert.Equal("profile-x", definition.ProfileId);
        Assert.Equal(2U, definition.SlotNumber);
        Assert.Equal(MacroStepKind.Delay, definition.Steps[0].Kind);
    }

    [Fact]
    public void Save_ValidatesPersistsAndReloadsClean()
    {
        using var context = new TestContext();
        var vm = context.Vm;

        vm.DraftName = "Combo";
        vm.RepeatCount = 2;
        vm.MaxRepetitions = 8;
        vm.ProfileBindingText = " profile-x ";
        vm.SelectedSlotNumber = 2;
        vm.SelectedTriggerKey = InputKey.F7;
        vm.SelectedTriggerMode = MacroTriggerMode.Hold;
        vm.Steps[0].Key = InputKey.W;
        vm.Steps[0].DurationMs = 80;
        vm.Steps[0].DelayMs = 20;

        vm.SaveCommand.Execute(null);

        Assert.False(vm.IsStatusError);
        Assert.Equal("Saved macro 'Combo'.", vm.StatusMessage);
        Assert.False(vm.HasUnsavedChanges);
        var saved = Assert.Single(context.Host.Macros);
        Assert.Equal("Combo", saved.Name);
        Assert.Equal(2, saved.RepeatCount);
        Assert.Equal(8, saved.MaxRepetitions);
        Assert.Equal("profile-x", saved.ProfileId);
        Assert.Equal(2U, saved.SlotNumber);
        Assert.Equal(InputKey.F7, saved.TriggerKey);
        Assert.Equal(MacroTriggerMode.Hold, saved.TriggerMode);
        Assert.Equal(InputKey.W, saved.Steps[0].Key);
        Assert.Equal(80, saved.Steps[0].DurationMs);
        Assert.Equal(20, saved.Steps[0].DelayMs);
        Assert.True(File.Exists(context.Fixture.Options.MacrosFilePath));

        var item = Assert.Single(vm.SavedMacros);
        Assert.Same(item, vm.SelectedSaved);
        Assert.Equal("Combo", item.Name);
        Assert.Contains("2x (max 8)", item.Summary);
        Assert.Contains("F7 Hold", item.Summary);
        Assert.Contains("slot 2", item.Summary);
        Assert.Contains("profile profile-x", item.Summary);
        Assert.True(vm.RunCommand.CanExecute(null));

        vm.DraftName = "Combo v2";
        Assert.True(vm.HasUnsavedChanges);
        vm.SaveCommand.Execute(null);
        var updated = Assert.Single(context.Host.Macros);
        Assert.Equal(saved.Id, updated.Id);
        Assert.Equal("Combo v2", updated.Name);
        Assert.Single(vm.SavedMacros);
    }

    [Fact]
    public void Save_InvalidDraftReportsErrorAndDoesNotPersist()
    {
        using var context = new TestContext();
        var vm = context.Vm;

        vm.DraftName = "  ";
        vm.SaveCommand.Execute(null);

        Assert.True(vm.IsStatusError);
        Assert.StartsWith("Cannot save:", vm.StatusMessage);
        Assert.Empty(context.Host.Macros);
        Assert.False(File.Exists(context.Fixture.Options.MacrosFilePath));
        Assert.True(context.Status.Last.IsError);
    }

    [Fact]
    public void Delete_RemovesSavedMacroAfterConfirmationAndFallsBack()
    {
        using var context = new TestContext();
        var vm = context.Vm;
        vm.DraftName = "One";
        vm.SaveCommand.Execute(null);
        vm.DraftName = "Two";
        vm.NewCommand.Execute(null);
        vm.DraftName = "Two";
        vm.SaveCommand.Execute(null);
        Assert.Equal(2, context.Host.Macros.Count);
        Assert.Equal("Two", vm.SelectedSaved!.Name);
        Assert.Equal("Two", vm.DraftName);

        // Select the first macro again so deletion starts from a predictable selection.
        vm.SelectedSaved = vm.SavedMacros[0];
        Assert.Equal("One", vm.SelectedSaved!.Name);
        Assert.Equal("One", vm.DraftName);
        context.Prompts.Clear();

        context.Confirm = _ => false;
        vm.DeleteCommand.Execute(null);
        Assert.Equal(2, context.Host.Macros.Count);
        Assert.Single(context.Prompts);
        Assert.Contains("Delete macro 'One'", context.Prompts[0]);
        Assert.Equal(2, vm.SavedMacros.Count);
        Assert.Equal("One", vm.DraftName);

        context.Confirm = _ => true;
        vm.DeleteCommand.Execute(null);
        var remaining = Assert.Single(context.Host.Macros);
        Assert.Equal("Two", remaining.Name);
        Assert.Equal(remaining.Id, vm.SelectedSaved!.DefinitionId);
        Assert.Equal("Two", vm.DraftName);
        Assert.False(vm.HasUnsavedChanges);
        Assert.Equal("Deleted macro 'One'.", vm.StatusMessage);
        Assert.Single(vm.SavedMacros);

        vm.DeleteCommand.Execute(null);
        Assert.Empty(context.Host.Macros);
        Assert.Empty(vm.SavedMacros);
        Assert.Null(vm.SelectedSaved);
        Assert.Equal("New macro", vm.DraftName);
        Assert.False(vm.HasUnsavedChanges);
        Assert.False(vm.RunCommand.CanExecute(null));
        Assert.Equal("Deleted macro 'Two'.", vm.StatusMessage);

        vm.DeleteCommand.Execute(null);
        Assert.True(vm.IsStatusError);
        Assert.Contains("not been saved yet", vm.StatusMessage);
    }

    [Fact]
    public void NewAndDuplicate_RespectDiscardConfirmationAndDirtyFlag()
    {
        using var context = new TestContext();
        var vm = context.Vm;
        vm.DraftName = "Saved";
        vm.SaveCommand.Execute(null);
        var savedId = vm.DraftId;

        vm.DraftName = "Edited";
        context.Confirm = _ => false;
        vm.NewCommand.Execute(null);
        Assert.Equal("Edited", vm.DraftName);
        Assert.Same(vm.SavedMacros[0], vm.SelectedSaved);
        Assert.True(vm.HasUnsavedChanges);
        Assert.Single(context.Prompts);
        Assert.Contains("Discard the current draft", context.Prompts[0]);

        context.Confirm = _ => true;
        vm.NewCommand.Execute(null);
        Assert.Equal("New macro", vm.DraftName);
        Assert.NotEqual(savedId, vm.DraftId);
        Assert.Null(vm.SelectedSaved);
        Assert.True(vm.HasUnsavedChanges);
        Assert.Single(vm.Steps);
        Assert.False(vm.RunCommand.CanExecute(null));
        Assert.Equal("New unsaved macro draft.", vm.StatusMessage);

        vm.DraftName = "Copy me";
        vm.SelectedSlotNumber = 3;
        vm.SelectedTriggerKey = InputKey.F6;
        vm.DuplicateCommand.Execute(null);
        Assert.Equal("Copy me copy", vm.DraftName);
        Assert.NotEqual(savedId, vm.DraftId);
        Assert.Equal(3U, vm.SelectedSlotNumber);
        Assert.Equal(InputKey.F6, vm.SelectedTriggerKey);
        Assert.True(vm.HasUnsavedChanges);
        Assert.Equal("Duplicated as unsaved draft 'Copy me copy'.", vm.StatusMessage);

        var dupId = vm.DraftId;
        vm.DraftName = "Changed copy";
        vm.DuplicateCommand.Execute(null);
        Assert.Equal("Changed copy copy", vm.DraftName);
        Assert.NotEqual(dupId, vm.DraftId);

        // Selecting a saved macro while dirty asks first; declining restores previous selection.
        vm.DraftName = "Dirty draft";
        context.Confirm = _ => false;
        vm.SelectedSaved = vm.SavedMacros[0];
        Assert.Equal("Dirty draft", vm.DraftName);
        Assert.Null(vm.SelectedSaved);
        Assert.Contains("Discard unsaved changes to macro 'Dirty draft'", context.Prompts[^1]);

        context.Confirm = _ => true;
        vm.SelectedSaved = vm.SavedMacros[0];
        Assert.Equal("Saved", vm.DraftName);
        Assert.Same(vm.SavedMacros[0], vm.SelectedSaved);
        Assert.False(vm.HasUnsavedChanges);
        Assert.True(vm.RunCommand.CanExecute(null));

        vm.SelectedSaved = null;
        Assert.Null(vm.SelectedSaved);
        Assert.False(vm.RunCommand.CanExecute(null));
    }

    [Fact]
    public void StepCommands_AddReorderDuplicateRemoveAndBounds()
    {
        using var context = new TestContext();
        var vm = context.Vm;

        vm.Steps[0].Key = InputKey.A;
        vm.AddStepCommand.Execute(null);
        vm.Steps[1].Key = InputKey.B;
        vm.AddStepCommand.Execute(null);
        vm.Steps[2].Key = InputKey.C;
        Assert.Equal(3, vm.Steps.Count);
        Assert.Equal(new[] { "Step 1", "Step 2", "Step 3" }, vm.Steps.Select(row => row.Header));
        Assert.Equal("Added step 3.", vm.StatusMessage);

        var step1 = vm.Steps[0];
        vm.MoveStepUpCommand.Execute(step1);
        Assert.Equal(InputKey.A, vm.Steps[0].Key);
        Assert.Equal("Added step 3.", vm.StatusMessage);

        vm.MoveStepDownCommand.Execute(vm.Steps[0]);
        Assert.Equal(InputKey.B, vm.Steps[0].Key);
        Assert.Equal(InputKey.A, vm.Steps[1].Key);
        Assert.Equal(InputKey.C, vm.Steps[2].Key);
        Assert.Equal("Moved step to position 2.", vm.StatusMessage);

        vm.MoveStepDownCommand.Execute(vm.Steps[2]);
        Assert.Equal(InputKey.C, vm.Steps[2].Key);

        var duplicateSource = vm.Steps[1];
        vm.DuplicateStepCommand.Execute(duplicateSource);
        Assert.Equal(4, vm.Steps.Count);
        Assert.Equal(InputKey.A, vm.Steps[1].Key);
        Assert.Equal(InputKey.A, vm.Steps[2].Key);
        Assert.NotEqual(duplicateSource.Id, vm.Steps[2].Id);
        Assert.Equal(new[] { "Step 1", "Step 2", "Step 3", "Step 4" }, vm.Steps.Select(row => row.Header));
        Assert.Equal("Duplicated step 2; 4 steps total.", vm.StatusMessage);

        vm.RemoveStepCommand.Execute(vm.Steps[2]);
        Assert.Equal(3, vm.Steps.Count);
        Assert.Equal(new[] { "Step 1", "Step 2", "Step 3" }, vm.Steps.Select(row => row.Header));
        Assert.Equal("Removed step; 3 remaining.", vm.StatusMessage);

        vm.RemoveStepCommand.Execute(vm.Steps[2]);
        vm.RemoveStepCommand.Execute(vm.Steps[1]);
        Assert.Single(vm.Steps);
        vm.RemoveStepCommand.Execute(vm.Steps[0]);
        Assert.Single(vm.Steps);
        Assert.True(vm.IsStatusError);
        Assert.Contains("at least one step", vm.StatusMessage);

        vm.RemoveStepCommand.Execute(null);
        vm.MoveStepUpCommand.Execute(null);
        vm.DuplicateStepCommand.Execute(null);
        Assert.Single(vm.Steps);

        while (vm.Steps.Count < MacroDefinition.MaxSteps)
        {
            vm.AddStepCommand.Execute(null);
        }

        Assert.Equal(MacroDefinition.MaxSteps, vm.Steps.Count);
        // Filling the timeline with 512 x 50 ms steps exceeds the 600 s total duration; trim to valid.
        Assert.True(vm.IsDraftValid);
        vm.AddStepCommand.Execute(null);
        Assert.Equal(MacroDefinition.MaxSteps, vm.Steps.Count);
        Assert.True(vm.IsStatusError);
        Assert.Contains("at most 512 steps", vm.StatusMessage);

        vm.DuplicateStepCommand.Execute(vm.Steps[0]);
        Assert.Equal(MacroDefinition.MaxSteps, vm.Steps.Count);
        Assert.Contains("at most 512 steps", vm.StatusMessage);
    }

    [Fact]
    public void Recording_StartStopLoadsDraftAndCancelDiscards()
    {
        using var context = new TestContext();
        var vm = context.Vm;
        vm.DraftName = "Existing";
        vm.SaveCommand.Execute(null);

        vm.StartRecordingCommand.Execute(null);
        Assert.True(vm.IsRecording);
        Assert.Equal("REC", vm.RecordingBadgeText);
        Assert.True(context.Host.IsMacroRecording);
        Assert.False(vm.StartRecordingCommand.CanExecute(null));
        Assert.True(vm.StopRecordingCommand.CanExecute(null));
        Assert.True(vm.CancelRecordingCommand.CanExecute(null));
        Assert.Contains("Started macro recording", vm.StatusMessage);

        context.Fixture.Monitor.RaiseInput(context.Keyboard, InputKey.A, true);
        context.Fixture.Time.Advance(TimeSpan.FromMilliseconds(40));
        context.Fixture.Monitor.RaiseInput(context.Keyboard, InputKey.A, false);
        context.Fixture.Time.Advance(TimeSpan.FromMilliseconds(10));
        vm.RefreshNow();
        Assert.True(vm.RecordingStepCount >= 1);
        Assert.Contains("Recording:", vm.RecordingStateText);
        Assert.DoesNotContain("idle", vm.RecordingBadgeText, StringComparison.OrdinalIgnoreCase);

        vm.StopRecordingCommand.Execute(null);
        Assert.False(vm.IsRecording);
        Assert.False(context.Host.IsMacroRecording);
        Assert.Null(vm.SelectedSaved);
        Assert.StartsWith("Recorded ", vm.StatusMessage);
        Assert.Contains("step(s) into the draft", vm.StatusMessage);
        Assert.StartsWith("Recorded macro", vm.DraftName, StringComparison.Ordinal);
        Assert.True(vm.HasUnsavedChanges);
        Assert.NotEmpty(vm.Steps);
        Assert.Contains(vm.Steps, row => row.Kind == MacroStepKind.KeyPress && row.Key == InputKey.A);
        Assert.Single(context.Host.Macros);
        Assert.Equal("Existing", context.Host.Macros[0].Name);

        // Captured draft can be edited and saved as a new macro without touching the existing one.
        vm.DraftName = "Recorded combo";
        vm.SaveCommand.Execute(null);
        Assert.Equal(2, context.Host.Macros.Count);
        Assert.Contains(context.Host.Macros, macro => macro.Name == "Recorded combo");

        // Cancel discards everything captured.
        var draftIdBefore = vm.DraftId;
        vm.StartRecordingCommand.Execute(null);
        context.Fixture.Monitor.RaiseInput(context.Keyboard, InputKey.B, true);
        context.Fixture.Time.Advance(TimeSpan.FromMilliseconds(20));
        context.Fixture.Monitor.RaiseInput(context.Keyboard, InputKey.B, false);
        vm.RefreshNow();
        vm.CancelRecordingCommand.Execute(null);
        Assert.False(vm.IsRecording);
        Assert.False(context.Host.IsMacroRecording);
        Assert.Equal(draftIdBefore, vm.DraftId);
        Assert.Equal("Recorded combo", vm.DraftName);
        Assert.Contains("Cancelled macro recording", vm.StatusMessage);
        Assert.False(vm.CancelRecordingCommand.CanExecute(null));
        Assert.False(vm.StopRecordingCommand.CanExecute(null));

        // Stop with no captured input reports that nothing was recorded.
        vm.StartRecordingCommand.Execute(null);
        vm.StopRecordingCommand.Execute(null);
        Assert.False(vm.IsRecording);
        Assert.Contains("without capturing any input steps", vm.StatusMessage);
        Assert.Equal("Recorded combo", vm.DraftName);

        // Emulation running blocks recording and surfaces the host error.
        context.Host.StartEmulation();
        vm.RefreshNow();
        Assert.True(vm.IsEmulationStarted);
        Assert.Contains("Stop emulation before recording", vm.RecordingHintText);
        Assert.False(vm.StartRecordingCommand.CanExecute(null));
        vm.StartRecordingCommand.Execute(null);
        Assert.False(vm.IsRecording);
        Assert.False(context.Host.IsMacroRecording);
        Assert.False(context.Host.TryStartMacroRecording(out var hostError));
        Assert.Equal("Stop emulation before recording a macro.", hostError);
        Assert.False(vm.IsStatusError);
    }

    [Fact]
    public void RunPauseResumeCancel_UpdatesActiveRowsAndScopeErrors()
    {
        using var context = new TestContext();
        var vm = context.Vm;
        vm.DraftName = "Holdable";
        vm.Steps[0].DurationMs = 5_000;
        vm.SaveCommand.Execute(null);
        var id = vm.DraftId;

        // Manual run requires emulation.
        vm.RunCommand.Execute(null);
        Assert.True(vm.IsStatusError);
        Assert.Equal("Start emulation before running a macro.", vm.StatusMessage);
        Assert.False(vm.HasActiveMacros);

        context.Host.StartEmulation();
        vm.RefreshNow();
        vm.RunCommand.Execute(null);

        Assert.False(vm.IsStatusError);
        Assert.Equal("Started macro 'Holdable'.", vm.StatusMessage);
        Assert.True(vm.HasActiveMacros);
        Assert.True(vm.CancelAllMacrosCommand.CanExecute(null));
        var running = Assert.Single(vm.ActiveMacros);
        Assert.Equal(id, running.MacroId);
        Assert.Equal("Holdable", running.Name);
        Assert.Equal("RUNNING", running.StateBadge);
        Assert.True(running.CanPause);
        Assert.False(running.CanResume);
        Assert.True(running.IsManual);
        Assert.Equal(MacroTriggerMode.Press, running.TriggerMode);
        Assert.Equal(MacroStepKind.KeyPress, running.StepKind);
        Assert.Equal(1, running.StepCount);
        Assert.Contains("manual", running.Summary);
        Assert.Contains("step 1/1 (KeyPress)", running.Summary);
        Assert.Contains("repeat 1/1", running.Summary);
        Assert.Contains("1 running of", vm.ActiveMacrosSummary);

        vm.PauseMacroCommand.Execute(running);
        Assert.False(vm.IsStatusError);
        Assert.Equal("Paused macro 'Holdable'.", vm.StatusMessage);
        var paused = Assert.Single(vm.ActiveMacros);
        Assert.True(paused.IsPaused);
        Assert.Equal("PAUSED", paused.StateBadge);
        Assert.False(paused.CanPause);
        Assert.True(paused.CanResume);

        // Pausing an already paused row is rejected by the host.
        vm.PauseMacroCommand.Execute(paused);
        Assert.True(vm.IsStatusError);
        Assert.Contains("already paused", vm.StatusMessage, StringComparison.OrdinalIgnoreCase);

        vm.ResumeMacroCommand.Execute(paused);
        Assert.False(vm.IsStatusError);
        Assert.Equal("Resumed macro 'Holdable'.", vm.StatusMessage);
        var resumed = Assert.Single(vm.ActiveMacros);
        Assert.False(resumed.IsPaused);
        Assert.Equal("RUNNING", resumed.StateBadge);

        // Resuming a running row is rejected by the host.
        vm.ResumeMacroCommand.Execute(resumed);
        Assert.True(vm.IsStatusError);
        Assert.Contains("not paused", vm.StatusMessage, StringComparison.OrdinalIgnoreCase);

        vm.CancelMacroCommand.Execute(resumed);
        Assert.False(vm.IsStatusError);
        Assert.Equal("Cancelled macro 'Holdable'.", vm.StatusMessage);
        Assert.False(vm.HasActiveMacros);
        Assert.Empty(vm.ActiveMacros);
        Assert.False(vm.CancelAllMacrosCommand.CanExecute(null));
        Assert.Contains("No macros running", vm.ActiveMacrosSummary);

        // Cancelling the stale row again reports it is no longer running.
        vm.CancelMacroCommand.Execute(resumed);
        Assert.Equal("Macro 'Holdable' is no longer running.", vm.StatusMessage);
        Assert.False(vm.CancelAllMacrosCommand.CanExecute(null));

        // Run once and cancel all.
        vm.RunCommand.Execute(null);
        Assert.Single(vm.ActiveMacros);
        vm.CancelAllMacrosCommand.Execute(null);
        Assert.False(vm.HasActiveMacros);
        Assert.Equal("Cancelled all running macros.", vm.StatusMessage);
        Assert.Empty(vm.ActiveMacros);

        // Out-of-scope profile binding blocks a manual run.
        vm.DraftName = "Other profile";
        vm.ProfileBindingText = "other-profile";
        vm.SaveCommand.Execute(null);
        vm.RunCommand.Execute(null);
        Assert.True(vm.IsStatusError);
        Assert.Contains("not bound to the current profile or slot", vm.StatusMessage);
        Assert.False(vm.HasActiveMacros);

        // Null row actions are ignored.
        var statusBeforeNull = vm.StatusMessage;
        vm.PauseMacroCommand.Execute(null);
        vm.ResumeMacroCommand.Execute(null);
        vm.CancelMacroCommand.Execute(null);
        Assert.Equal(statusBeforeNull, vm.StatusMessage);

        // With no selection the run command is unavailable.
        vm.NewCommand.Execute(null);
        Assert.Null(vm.SelectedSaved);
        Assert.False(vm.RunCommand.CanExecute(null));
        context.Host.StopEmulation();
    }

    [Fact]
    public void ExportImport_RoundTripBadInputAndReplaceModes()
    {
        using var context = new TestContext();
        var vm = context.Vm;
        vm.DraftName = "Alpha";
        vm.Steps[0].DurationMs = 60;
        vm.SaveCommand.Execute(null);
        vm.NewCommand.Execute(null);
        vm.DraftName = "Beta";
        vm.SelectedSlotNumber = 1;
        vm.SaveCommand.Execute(null);
        Assert.Equal(2, context.Host.Macros.Count);

        vm.ExportPath = "   ";
        vm.ExportCommand.Execute(null);
        Assert.True(vm.IsStatusError);
        Assert.Contains("export path", vm.StatusMessage, StringComparison.OrdinalIgnoreCase);

        vm.ExportPath = context.Fixture.Temp.Path;
        vm.ExportCommand.Execute(null);
        Assert.True(vm.IsStatusError);
        Assert.StartsWith("The macro library could not be exported: ", vm.StatusMessage);

        var exportFile = ExportFile(context.Fixture);
        vm.ExportPath = exportFile;
        vm.ExportCommand.Execute(null);
        Assert.False(vm.IsStatusError);
        Assert.True(File.Exists(exportFile));
        Assert.Equal("Exported 2 macro(s) to '" + exportFile + "'.", vm.StatusMessage);
        var json = File.ReadAllText(exportFile);
        Assert.Contains("\"schemaVersion\": 1", json);
        Assert.Contains("\"Alpha\"", json);
        Assert.Contains("\"Beta\"", json);

        Assert.True(context.Host.TryDeleteMacro("macro-unused", out _) == false);

        // Upsert mode: importing into the same library leaves two macros.
        vm.ImportPath = "   ";
        vm.ImportCommand.Execute(null);
        Assert.True(vm.IsStatusError);
        Assert.Contains("import path", vm.StatusMessage, StringComparison.OrdinalIgnoreCase);

        var missing = Path.Combine(context.Fixture.Temp.Path, "missing.json");
        vm.ImportPath = missing;
        vm.ImportCommand.Execute(null);
        Assert.True(vm.IsStatusError);
        Assert.Contains("does not exist", vm.StatusMessage);

        vm.ReplaceExistingOnImport = false;
        vm.ImportPath = exportFile;
        vm.ImportCommand.Execute(null);
        Assert.False(vm.IsStatusError);
        Assert.Equal(2, context.Host.Macros.Count);
        Assert.Equal("Imported 2 macro(s) from '" + exportFile + "' (upserted by id).", vm.StatusMessage);

        // Modify the saved library so replace mode is observable.
        foreach (var macro in context.Host.Macros.ToList())
        {
            context.Host.TryDeleteMacro(macro.Id, out _);
        }

        Assert.Empty(context.Host.Macros);
        vm.RefreshNow();
        vm.NewCommand.Execute(null);
        vm.DraftName = "Unsaved edit";
        context.Confirm = _ => false;
        vm.ReplaceExistingOnImport = true;
        vm.ImportPath = exportFile;
        vm.ImportCommand.Execute(null);
        Assert.Equal("Unsaved edit", vm.DraftName);
        Assert.Equal(1, context.Prompts.Count(prompt => prompt.Contains("Replace the macro library")));
        Assert.Empty(context.Host.Macros);
        Assert.False(vm.IsStatusError);

        context.Confirm = _ => true;
        vm.ImportCommand.Execute(null);
        Assert.False(vm.IsStatusError);
        Assert.Equal(2, context.Host.Macros.Count);
        Assert.Contains("replaced the library", vm.StatusMessage);
        Assert.Equal(2, vm.SavedMacros.Count);
        Assert.NotNull(vm.SelectedSaved);
        Assert.Equal(context.Host.Macros[0].Id, vm.SelectedSaved!.DefinitionId);
        Assert.Equal("Alpha", vm.DraftName);
        Assert.False(vm.HasUnsavedChanges);

        // Bad JSON fails with a host error and leaves the library unchanged.
        var badFile = ExportFile(context.Fixture, "bad.json");
        File.WriteAllText(badFile, "{ this is not json");
        vm.ImportPath = badFile;
        vm.ImportCommand.Execute(null);
        Assert.True(vm.IsStatusError);
        Assert.Equal(2, context.Host.Macros.Count);
        Assert.True(context.Status.Last.IsError);

        // A directory path is not a file and fails cleanly.
        vm.ImportPath = context.Fixture.Temp.Path;
        vm.ImportCommand.Execute(null);
        Assert.True(vm.IsStatusError);
        Assert.Contains("does not exist", vm.StatusMessage);
    }

    [Fact]
    public void HostEvents_MarshalThroughDispatcherAndStopAfterDispose()
    {
        using var fixture = new HostFixture();
        ViewModelTestHelpers.AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var status = new StatusRecorder();
        var queued = new Queue<Action>();
        using var vm = new MacroStudioViewModel(host, status.Report, dispatch: action => queued.Enqueue(action));

        Assert.True(host.TrySaveMacro(Macro("macro-a", "Queued"), out _));
        Assert.Single(queued);
        Assert.Empty(vm.SavedMacros);
        while (queued.Count > 0)
        {
            queued.Dequeue()();
        }

        Assert.Single(vm.SavedMacros);
        Assert.Equal("Queued", vm.SavedMacros[0].Name);

        Assert.True(host.TryStartMacroRecording(out _));
        Assert.Single(queued);
        while (queued.Count > 0)
        {
            queued.Dequeue()();
        }

        Assert.True(vm.IsRecording);
        Assert.True(host.CancelMacroRecording());
        while (queued.Count > 0)
        {
            queued.Dequeue()();
        }

        Assert.False(vm.IsRecording);

        host.StartEmulation();
        Assert.True(host.TryStartMacro("macro-a", out var error), error);
        while (queued.Count > 0)
        {
            queued.Dequeue()();
        }

        Assert.True(vm.HasActiveMacros);
        Assert.True(host.CancelActiveMacro());
        while (queued.Count > 0)
        {
            queued.Dequeue()();
        }

        Assert.False(vm.HasActiveMacros);
        host.StopEmulation();

        vm.Dispose();
        Assert.True(host.TrySaveMacro(Macro("macro-b", "Ignored"), out _));
        Assert.Empty(queued);
        Assert.Single(vm.SavedMacros);
    }

    [Fact]
    public void Dispose_DisablesCommandsAndRefreshIsSafe()
    {
        using var context = new TestContext();
        var vm = context.Vm;
        vm.Dispose();
        vm.Dispose();
        vm.RefreshNow();

        Assert.False(vm.NewCommand.CanExecute(null));
        Assert.False(vm.DuplicateCommand.CanExecute(null));
        Assert.False(vm.SaveCommand.CanExecute(null));
        Assert.False(vm.DeleteCommand.CanExecute(null));
        Assert.False(vm.AddStepCommand.CanExecute(null));
        Assert.False(vm.RemoveStepCommand.CanExecute(null));
        Assert.False(vm.MoveStepUpCommand.CanExecute(null));
        Assert.False(vm.MoveStepDownCommand.CanExecute(null));
        Assert.False(vm.DuplicateStepCommand.CanExecute(null));
        Assert.False(vm.StartRecordingCommand.CanExecute(null));
        Assert.False(vm.StopRecordingCommand.CanExecute(null));
        Assert.False(vm.CancelRecordingCommand.CanExecute(null));
        Assert.False(vm.RunCommand.CanExecute(null));
        Assert.False(vm.PauseMacroCommand.CanExecute(null));
        Assert.False(vm.ResumeMacroCommand.CanExecute(null));
        Assert.False(vm.CancelMacroCommand.CanExecute(null));
        Assert.False(vm.CancelAllMacrosCommand.CanExecute(null));
        Assert.False(vm.ExportCommand.CanExecute(null));
        Assert.False(vm.ImportCommand.CanExecute(null));

        Assert.True(context.Host.TrySaveMacro(Macro("macro-x", "After dispose"), out _));
        Assert.Empty(vm.SavedMacros);
    }

    [Fact]
    public void MainViewModel_OwnsAndDisposesMacroStudioViewModel()
    {
        using var fixture = new HostFixture();
        ViewModelTestHelpers.AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var logHub = new LogHub(capacity: 20);
        using var main = new MainViewModel(host, logHub);
        var macros = main.Macros;
        Assert.NotNull(macros);
        Assert.True(macros.SaveCommand.CanExecute(null));
        macros.DraftName = "From main";
        macros.SaveCommand.Execute(null);
        Assert.Single(host.Macros);
        main.Dispose();
        Assert.False(macros.SaveCommand.CanExecute(null));
        Assert.False(macros.RunCommand.CanExecute(null));
    }
}
