namespace Bread.Desktop.Tests;

using System.Diagnostics;
using Bread.Application;
using Bread.Application.Tests;
using Bread.Core.Analog;
using Bread.Core.Domain;
using Bread.Core.Input;
using Bread.Core.Profiles;
using Bread.Desktop.ViewModels;

public class AnalogLabViewModelTests
{
    private sealed class TestContext : IDisposable
    {
        public TestContext()
        {
            Fixture = new HostFixture();
            ViewModelTestHelpers.AddDefaultDevices(Fixture);
            Host = Fixture.CreateHost();
            Status = new StatusRecorder();
            Vm = new AnalogLabViewModel(Host, Status.Report);
        }

        public HostFixture Fixture { get; }

        public BreadHost Host { get; }

        public StatusRecorder Status { get; }

        public AnalogLabViewModel Vm { get; }

        public void Dispose()
        {
            Vm.Dispose();
            Host.Dispose();
            Fixture.Dispose();
        }
    }

    [Fact]
    public void Constructor_InitializesScopesDefaultsAndSoftwareOnlyNote()
    {
        using var context = new TestContext();
        var vm = context.Vm;

        Assert.Equal(context.Host.ActiveMappingProfile.Name, vm.ProfileName);
        Assert.Equal(AnalogLabViewModel.DefaultBackendLabel, vm.SelectedBackend);
        Assert.Contains(AnalogLabViewModel.DefaultBackendLabel, vm.AvailableBackends);
        Assert.Contains(AnalogLabViewModel.HidMaestroBackendId, vm.AvailableBackends);
        Assert.Equal(AnalogCalibrationTarget.LeftStickX, vm.SelectedTarget);
        Assert.True(vm.IsStickTarget);
        Assert.False(vm.IsTriggerTarget);
        Assert.Contains("Software calibration", vm.CalibrationScopeNote);
        Assert.Contains("firmware", vm.CalibrationScopeNote);
        Assert.Equal(0.05, vm.StickRadialDeadzone);
        Assert.Equal(StickBoundaryMode.Circular, vm.StickBoundaryMode);
        Assert.False(vm.HasUnsavedChanges);
        Assert.Equal("Ready.", vm.StatusMessage);
        Assert.False(vm.ClearBackendOverrideCommand.CanExecute(null));
        Assert.False(vm.ClearMouseOverrideCommand.CanExecute(null));

        Assert.Equal(300, vm.TrajectoryPriority);
        Assert.Equal(200, vm.KeyboardPriority);
        Assert.Equal(100, vm.MousePriority);
        Assert.Equal(150, vm.ExternalPriority);
        Assert.Equal(AnalogArbitrationMode.Priority, vm.ArbitrationMode);
        Assert.Contains("Out X", vm.LabCircularOutput);
        Assert.Contains("Out X", vm.LabSquareOutput);
        Assert.NotEmpty(vm.CurvePreviewText);
        Assert.NotEmpty(vm.MouseCurvePreviewText);
    }

    [Fact]
    public void CalibrationEdits_ReplaceProfileObjectsAndUpdateLaboratoryComparison()
    {
        using var context = new TestContext();
        var vm = context.Vm;
        var original = context.Host.ActiveMappingProfile.AnalogCalibration;

        vm.AxisDeadzone = 0.1;
        vm.StickRadialDeadzone = 0;
        vm.LabRawX = 1;
        vm.LabRawY = 1;

        var updated = context.Host.ActiveMappingProfile.AnalogCalibration;
        Assert.NotSame(original, updated);
        Assert.Equal(0.1, updated.LeftStick.X.Deadzone);
        Assert.Equal(0, updated.LeftStick.RadialDeadzone);
        Assert.Equal(0.05, updated.RightStick.RadialDeadzone);
        Assert.True(vm.HasUnsavedChanges);
        Assert.Equal(1, vm.LabNormalizedX);
        Assert.Equal(1, vm.LabNormalizedY);
        // Circular boundary shrinks diagonals; square boundary keeps both axes at full scale.
        Assert.NotEqual(vm.LabCircularOutput, vm.LabSquareOutput);
        Assert.Equal(vm.LabCircularOutput, vm.LabSelectedOutput);

        vm.StickBoundaryMode = StickBoundaryMode.Square;
        Assert.Equal(vm.LabSquareOutput, vm.LabSelectedOutput);
        Assert.Equal(StickBoundaryMode.Square, context.Host.ActiveMappingProfile.AnalogCalibration.LeftStick.BoundaryMode);

        // Editing the Y axis leaves the X axis object and values intact.
        vm.SelectedTarget = AnalogCalibrationTarget.RightStickY;
        Assert.True(vm.IsStickTarget);
        Assert.Equal("Right stick - Y axis", vm.TargetDisplayName);
        vm.AxisInvert = true;
        var rightStick = context.Host.ActiveMappingProfile.AnalogCalibration.RightStick;
        Assert.True(rightStick.Y.Invert);
        Assert.False(rightStick.X.Invert);
        Assert.Equal(0, rightStick.X.Deadzone);
    }

    [Fact]
    public void TriggerTarget_UsesTriggerCalibrationAndLabOutput()
    {
        using var context = new TestContext();
        var vm = context.Vm;

        vm.SelectedTarget = AnalogCalibrationTarget.LeftTrigger;
        Assert.True(vm.IsTriggerTarget);
        Assert.False(vm.IsStickTarget);
        Assert.Equal("Left trigger", vm.TargetDisplayName);

        vm.AxisRangeMax = 2.0;
        vm.LabRawX = 1.0;

        var calibration = context.Host.ActiveMappingProfile.AnalogCalibration;
        Assert.Equal(2.0, calibration.LeftTrigger.RangeMax);
        Assert.Equal(1.0, calibration.RightTrigger.RangeMax);
        Assert.Equal(0.5, vm.LabNormalizedX, 6);
        Assert.Contains("125/255", vm.LabTriggerOutput);
        Assert.Equal(string.Empty, vm.LabCircularOutput);
        Assert.Equal(string.Empty, vm.LabSquareOutput);
    }

    [Fact]
    public void ResponseCurve_ValidatesCustomPointsAndPublishesPreview()
    {
        using var context = new TestContext();
        var vm = context.Vm;
        var changed = ViewModelTestHelpers.RecordPropertyChanged(vm);
        var previousCurve = context.Host.ActiveMappingProfile.AnalogCalibration.LeftStick.X.ResponseCurve;

        vm.CurveKind = ResponseCurveKind.Smooth;
        Assert.False(vm.IsCustomCurve);
        Assert.Equal(ResponseCurveKind.Smooth, context.Host.ActiveMappingProfile.AnalogCalibration.LeftStick.X.ResponseCurve.Kind);
        Assert.Contains(nameof(AnalogLabViewModel.IsCustomCurve), changed);

        vm.CurveKind = ResponseCurveKind.Custom;
        Assert.True(vm.IsCustomCurve);
        Assert.Equal(AnalogLabViewModel.DefaultCurvePointsText, vm.CustomCurvePointsText);

        // Invalid text reports an error and keeps the last valid curve on the profile.
        var validCustom = context.Host.ActiveMappingProfile.AnalogCalibration.LeftStick.X.ResponseCurve;
        vm.CustomCurvePointsText = "0,0; nope";
        Assert.False(string.IsNullOrWhiteSpace(vm.CurveValidationMessage));
        Assert.Same(validCustom, context.Host.ActiveMappingProfile.AnalogCalibration.LeftStick.X.ResponseCurve);
        Assert.Equal(ResponseCurveKind.Custom, validCustom.Kind);

        vm.CustomCurvePointsText = "0,0; 0.5,0.8; 1,1";
        Assert.Equal(string.Empty, vm.CurveValidationMessage);
        var curve = context.Host.ActiveMappingProfile.AnalogCalibration.LeftStick.X.ResponseCurve;
        Assert.Equal(ResponseCurveKind.Custom, curve.Kind);
        Assert.Equal(3, curve.Points.Count);
        Assert.Equal(0.8, curve.Points[1].Y);
        Assert.Contains("f(0.00)=0.000", vm.CurvePreviewText);
        Assert.NotEqual(previousCurve, curve);
    }

    [Fact]
    public void BackendSelection_EditsOverrideAndCanClearIt()
    {
        using var context = new TestContext();
        var vm = context.Vm;
        var defaultCalibration = context.Host.ActiveMappingProfile.AnalogCalibration;

        vm.SelectedBackend = AnalogLabViewModel.HidMaestroBackendId;
        Assert.Contains("hidmaestro", vm.CalibrationScopeNote);
        vm.AxisDeadzone = 0.2;

        var profile = context.Host.ActiveMappingProfile;
        Assert.True(profile.BackendAnalogCalibrations.ContainsKey(AnalogLabViewModel.HidMaestroBackendId));
        Assert.Equal(0.2, profile.GetAnalogCalibration(AnalogLabViewModel.HidMaestroBackendId).LeftStick.X.Deadzone);
        Assert.Equal(0, profile.GetAnalogCalibration(null).LeftStick.X.Deadzone);
        Assert.Same(defaultCalibration, profile.AnalogCalibration);
        Assert.True(vm.ClearBackendOverrideCommand.CanExecute(null));

        vm.ClearBackendOverrideCommand.Execute(null);

        Assert.False(profile.BackendAnalogCalibrations.ContainsKey(AnalogLabViewModel.HidMaestroBackendId));
        Assert.Equal(AnalogLabViewModel.HidMaestroBackendId, vm.SelectedBackend);
        Assert.Equal(0, vm.AxisDeadzone);
        Assert.False(vm.ClearBackendOverrideCommand.CanExecute(null));
        Assert.Contains("Removed calibration override", vm.StatusMessage);
    }

    [Fact]
    public void ResetCalibrationCommand_RestoresDefaultsForScope()
    {
        using var context = new TestContext();
        var vm = context.Vm;
        vm.AxisDeadzone = 0.4;
        vm.StickRadialDeadzone = 0.3;
        vm.StickBoundaryMode = StickBoundaryMode.Square;

        vm.ResetCalibrationCommand.Execute(null);

        var calibration = context.Host.ActiveMappingProfile.AnalogCalibration;
        Assert.Equal(0, calibration.LeftStick.X.Deadzone);
        Assert.Equal(0.05, calibration.LeftStick.RadialDeadzone);
        Assert.Equal(StickBoundaryMode.Circular, calibration.LeftStick.BoundaryMode);
        Assert.Equal(0, vm.AxisDeadzone);
        Assert.Contains("Reset", vm.StatusMessage);
    }

    [Fact]
    public void MouseSettings_UpdateProfileAndPerGameOverrideLifecycle()
    {
        using var context = new TestContext();
        var vm = context.Vm;
        var profile = context.Host.ActiveMappingProfile;

        vm.MouseMode = MouseStickMode.Raw;
        vm.MouseTargetStick = AnalogStickId.Left;
        vm.MouseSensitivityX = 2.5;
        vm.MouseDeadzone = 4;
        vm.MouseCurveKind = ResponseCurveKind.Exponential;
        vm.MouseAccelerationEnabled = true;
        vm.MouseAccelerationRate = 1.5;

        Assert.Equal(MouseStickMode.Raw, profile.MouseStick.Mode);
        Assert.Equal(AnalogStickId.Left, profile.MouseStick.TargetStick);
        Assert.Equal(2.5, profile.MouseStick.SensitivityX);
        Assert.Equal(4, profile.MouseStick.Deadzone);
        Assert.Equal(ResponseCurveKind.Exponential, profile.MouseStick.ResponseCurveDefinition.Kind);
        Assert.True(profile.MouseStick.AccelerationEnabled);
        Assert.Equal(1.5, profile.MouseStick.AccelerationRate);

        // Register a game profile and reload so it appears in the override selector.
        context.Host.GameProfiles.Profiles.Add(new GameProfile { Name = "Aim Trainer" });
        context.Host.SaveProfiles();
        context.Host.ReloadProfiles();
        Assert.Contains("Aim Trainer", vm.MouseProfileOptions);
        Assert.False(vm.IsMouseOverride);

        vm.SelectedMouseProfile = "Aim Trainer";
        Assert.Contains("first change creates", vm.MouseProfileDescription);
        vm.MouseDeadzone = 12;
        Assert.True(vm.IsMouseOverride);
        Assert.True(profile.GameMouseStickProfiles.ContainsKey("Aim Trainer"));
        Assert.Equal(12, profile.ResolveMouseStick("Aim Trainer").Deadzone);
        Assert.Equal(4, profile.ResolveMouseStick(null).Deadzone);
        Assert.True(vm.ClearMouseOverrideCommand.CanExecute(null));

        vm.ClearMouseOverrideCommand.Execute(null);
        Assert.False(profile.GameMouseStickProfiles.ContainsKey("Aim Trainer"));
        Assert.Equal(AnalogLabViewModel.DefaultMouseProfileLabel, vm.SelectedMouseProfile);
        Assert.Equal(4, vm.MouseDeadzone);
        Assert.False(vm.IsMouseOverride);

        vm.ResetMouseProfileCommand.Execute(null);
        Assert.Equal(1, profile.MouseStick.Deadzone);
        Assert.Equal(MouseStickMode.Processed, profile.MouseStick.Mode);
    }

    [Fact]
    public void MouseCustomCurveAndAccelerationValidation_KeepPreviousValidValues()
    {
        using var context = new TestContext();
        var vm = context.Vm;

        vm.MouseCurveKind = ResponseCurveKind.Custom;
        Assert.True(vm.IsMouseCustomCurve);
        vm.MouseCurvePointsText = "0,0; bad";
        Assert.False(string.IsNullOrWhiteSpace(vm.MouseCurveValidationMessage));

        vm.MouseCurvePointsText = "0,0; 0.25,0.5; 1,1";
        Assert.Equal(string.Empty, vm.MouseCurveValidationMessage);
        Assert.Equal(3, context.Host.ActiveMappingProfile.MouseStick.ResponseCurveDefinition.Points.Count);

        vm.MouseAccelerationCurveKind = ResponseCurveKind.Custom;
        Assert.True(vm.IsMouseAccelerationCustomCurve);
        vm.MouseAccelerationPointsText = "only";
        Assert.False(string.IsNullOrWhiteSpace(vm.MouseAccelerationValidationMessage));

        vm.MouseAccelerationPointsText = "0,0; 1,0.5";
        Assert.Equal(string.Empty, vm.MouseAccelerationValidationMessage);
        Assert.Equal(2, context.Host.ActiveMappingProfile.MouseStick.AccelerationCurve.Points.Count);
        Assert.Contains("f(0.00)=0.000", vm.MouseAccelerationCurvePreviewText);
    }

    [Fact]
    public void ArbitrationEdits_ArePerStickAndResetRestoresDefaults()
    {
        using var context = new TestContext();
        var vm = context.Vm;
        var profile = context.Host.ActiveMappingProfile;

        vm.ArbitrationMode = AnalogArbitrationMode.Blend;
        vm.MousePriority = 250;
        vm.MouseWeight = 0.25;

        var left = profile.AnalogArbitration!.LeftStick!;
        Assert.Equal(AnalogArbitrationMode.Blend, left.Mode);
        Assert.Equal(250, left.GetPriority(AnalogSourceKind.Mouse));
        Assert.Equal(0.25, left.GetWeight(AnalogSourceKind.Mouse));
        Assert.Equal(AnalogArbitrationMode.Priority, profile.AnalogArbitration.RightStick!.Mode);

        vm.SelectedArbitrationStick = AnalogStickId.Right;
        Assert.Equal(100, vm.MousePriority);
        vm.ExternalPriority = 500;
        Assert.Equal(500, profile.AnalogArbitration.RightStick!.GetPriority(AnalogSourceKind.External));
        Assert.Equal(150, profile.AnalogArbitration.LeftStick!.GetPriority(AnalogSourceKind.External));

        vm.ResetArbitrationCommand.Execute(null);
        Assert.Equal(150, vm.ExternalPriority);
        Assert.Equal(150, profile.AnalogArbitration.RightStick!.GetPriority(AnalogSourceKind.External));
        Assert.Equal(250, profile.AnalogArbitration.LeftStick!.GetPriority(AnalogSourceKind.Mouse));
    }

    [Fact]
    public void LiveRefresh_ReportsMouseOutputOwnerAndAdsState()
    {
        using var context = new TestContext();
        var vm = context.Vm;
        context.Host.ActiveMappingProfile.MouseStick = new MouseStickOptions
        {
            TargetStick = AnalogStickId.Right,
            Deadzone = 0,
            CenterDecay = 0,
        };
        context.Host.ActiveMappingProfile.AnalogCalibration = new AnalogCalibrationProfile
        {
            LeftStick = new AnalogStickCalibration { RadialDeadzone = 0 },
            RightStick = new AnalogStickCalibration { RadialDeadzone = 0 },
        };
        context.Host.StartEmulation();
        try
        {
            var mouse = context.Fixture.Monitor.MiceList[0];
            context.Fixture.Monitor.RaiseMouseMovement(mouse, 10000, 5000, Stopwatch.GetTimestamp());
            vm.RefreshLive();

            Assert.True(vm.RightVisualX > 0);
            Assert.True(vm.RightVisualY > 0);
            Assert.True(vm.RightThumbX > 50);
            Assert.True(vm.RightThumbY < 50);
            Assert.Equal(0, vm.LeftVisualX);
            Assert.Contains("Mouse", vm.RightOwnerText);
            Assert.Equal("Neutral | Priority", vm.LeftOwnerText);
            Assert.Contains("Emulation running", vm.LiveStatusText);
            Assert.True(vm.LiveFrameTimestamp > 0);
            Assert.Equal("Hip-fire", vm.LiveAdsText);

            vm.AdsSimulationActive = true;
            Assert.True(context.Host.AnalogRuntime.AdsActive);
            vm.RefreshLive();
            Assert.Equal("ADS", vm.LiveAdsText);

            vm.TemporarySensitivity = 0.25;
            vm.TemporarySensitivitySeconds = 30;
            vm.ApplyTemporarySensitivityCommand.Execute(null);
            Assert.Contains("0.25", vm.StatusMessage);
            Assert.Contains("30", vm.StatusMessage);
            vm.ClearTemporarySensitivityCommand.Execute(null);
            Assert.Contains("Cleared temporary sensitivity", vm.StatusMessage);
        }
        finally
        {
            context.Host.StopEmulation();
        }
    }

    [Fact]
    public void SaveProfile_PersistsChangesAndReportsValidationErrors()
    {
        using var context = new TestContext();
        var vm = context.Vm;
        vm.AxisDeadzone = 0.12;
        vm.MouseDeadzone = 7;

        vm.SaveProfileCommand.Execute(null);

        Assert.False(vm.HasUnsavedChanges);
        Assert.Contains("saved", vm.StatusMessage);
        Assert.Equal("Mapping profile '" + context.Host.ActiveMappingProfile.Name + "' saved.", context.Status.Last.Message);
        Assert.False(context.Status.Last.IsError);
        var saved = context.Host.MappingProfileStore.Load().Single(profile => profile.ProfileId == context.Host.ActiveMappingProfile.ProfileId);
        Assert.Equal(0.12, saved.AnalogCalibration.LeftStick.X.Deadzone);
        Assert.Equal(7, saved.MouseStick.Deadzone);

        // Introduce an invalid override directly on the profile to exercise validation.
        context.Host.ActiveMappingProfile.MouseStick = new MouseStickOptions { Deadzone = -5 };
        vm.SaveProfileCommand.Execute(null);
        Assert.StartsWith("Save failed:", vm.StatusMessage);
        Assert.True(context.Status.Last.IsError);
        Assert.Contains("deadzone", vm.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MouseProfileOptions_FollowHostProfileChanges()
    {
        using var context = new TestContext();
        var vm = context.Vm;

        context.Host.GameProfiles.Profiles.Add(new GameProfile { Name = "Racing" });
        context.Host.SaveProfiles();
        context.Host.ReloadProfiles();

        Assert.Equal(
            new[] { AnalogLabViewModel.DefaultMouseProfileLabel, "Racing" },
            vm.MouseProfileOptions.ToArray());
    }
}
