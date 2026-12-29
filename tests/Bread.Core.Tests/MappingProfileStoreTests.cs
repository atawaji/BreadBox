namespace Bread.Core.Tests;

using System.Text.Json;
using Bread.Core.Analog;
using Bread.Core.Domain;
using Bread.Core.Input;

public class MappingProfileStoreTests
{
    private static MappingProfile CreateProfile()
    {
        var profile = new MappingProfile(
            "test-profile",
            "Test Profile",
            IsoKeyboardLayout.LayoutId,
            DualSenseControllerLayout.LayoutId,
            schemaVersion: 3,
            selectedPhysicalDeviceId: "keyboard-1");

        profile.AddOrUpdate(new InputMapping(
            "mapping-1",
            new PhysicalInputId("keyboard", InputKind.Key, 0x1F, "Key.S"),
            new TargetAction(TargetActionType.VirtualGamepadButton, 123456u, "A")
            {
                SemanticId = "Pad.FaceSouth",
            },
            MappingDirection.KeyboardToGamepad));

        profile.AddOrUpdate(new InputMapping(
            "mapping-2",
            new PhysicalInputId("controller", InputKind.Button, 987654, "Pad.FaceEast"),
            new TargetAction(TargetActionType.KeyboardKey, (uint)InputKey.K, "K"),
            MappingDirection.GamepadToKeyboard,
            enabled: false));

        return profile;
    }

    [Fact]
    public void SaveAndLoad_RoundTripsProfilesAndSemanticIds()
    {
        using var temp = new TempDirectory();
        var filePath = temp.File("mapping_profiles.json");
        var store = new MappingProfileStore(filePath);
        var profile = CreateProfile();

        store.Save(new[] { profile });

        Assert.True(File.Exists(filePath));
        Assert.False(File.Exists(filePath + ".tmp"));
        var json = File.ReadAllText(filePath);
        Assert.Contains($"\"schemaVersion\": {MappingProfileStore.CurrentSchemaVersion}", json);
        Assert.Contains("\"profileId\": \"test-profile\"", json);
        Assert.Contains("\"keyboardLayoutId\": \"iso-105\"", json);
        Assert.Contains("\"controllerVisualLayoutId\": \"dualsense\"", json);
        Assert.Contains("\"direction\": \"KeyboardToGamepad\"", json);
        Assert.Contains("\"targetType\": \"VirtualGamepadButton\"", json);
        Assert.Contains("\"sourceSemanticId\": \"Key.S\"", json);
        Assert.Contains("\"targetSemanticId\": \"Pad.FaceSouth\"", json);

        var loaded = store.Load();
        var loadedProfile = Assert.Single(loaded);
        Assert.Equal(profile.ProfileId, loadedProfile.ProfileId);
        Assert.Equal(profile.Name, loadedProfile.Name);
        Assert.Equal(profile.KeyboardLayoutId, loadedProfile.KeyboardLayoutId);
        Assert.Equal(profile.ControllerVisualLayoutId, loadedProfile.ControllerVisualLayoutId);
        Assert.Equal(MappingProfileStore.CurrentSchemaVersion, loadedProfile.SchemaVersion);
        Assert.Equal(profile.SelectedPhysicalDeviceId, loadedProfile.SelectedPhysicalDeviceId);
        Assert.Empty(loadedProfile.Validate());

        var mappings = loadedProfile.Mappings;
        Assert.Equal(2, mappings.Count);

        var keyboardToGamepad = mappings.Single(mapping => mapping.MappingId == "mapping-1");
        Assert.Equal(MappingDirection.KeyboardToGamepad, keyboardToGamepad.Direction);
        Assert.True(keyboardToGamepad.Enabled);
        Assert.Equal(new PhysicalInputId("keyboard", InputKind.Key, 0x1F, "Key.S"), keyboardToGamepad.SourceInputId);
        Assert.Equal(TargetActionType.VirtualGamepadButton, keyboardToGamepad.TargetAction.Type);
        Assert.Equal(123456u, keyboardToGamepad.TargetAction.ControlId);
        Assert.Equal("A", keyboardToGamepad.TargetAction.Label);
        Assert.Equal("Pad.FaceSouth", keyboardToGamepad.TargetAction.SemanticId);

        var gamepadToKeyboard = mappings.Single(mapping => mapping.MappingId == "mapping-2");
        Assert.Equal(MappingDirection.GamepadToKeyboard, gamepadToKeyboard.Direction);
        Assert.False(gamepadToKeyboard.Enabled);
        Assert.Equal(new PhysicalInputId("controller", InputKind.Button, 987654, "Pad.FaceEast"), gamepadToKeyboard.SourceInputId);
        Assert.Equal(TargetActionType.KeyboardKey, gamepadToKeyboard.TargetAction.Type);
        Assert.Equal((uint)InputKey.K, gamepadToKeyboard.TargetAction.ControlId);
        Assert.Null(gamepadToKeyboard.TargetAction.SemanticId);
    }

    [Fact]
    public void Save_MultipleProfiles_OverwritesAtomically()
    {
        using var temp = new TempDirectory();
        var filePath = temp.File("mapping_profiles.json");
        var store = new MappingProfileStore(filePath);
        var first = CreateProfile();
        var second = new MappingProfile("second", "Second", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId);

        store.Save(new[] { first, second });
        store.Save(new[] { second });

        var loaded = store.Load();
        var only = Assert.Single(loaded);
        Assert.Equal("second", only.ProfileId);
        Assert.Empty(only.Mappings);
        Assert.False(File.Exists(filePath + ".tmp"));
    }

    [Fact]
    public void Load_MissingFile_ReturnsEmpty()
    {
        using var temp = new TempDirectory();
        var store = new MappingProfileStore(temp.File("missing.json"));

        Assert.Empty(store.Load());
    }

    [Fact]
    public void FromJson_HandlesBlankAndMalformedInput()
    {
        Assert.Empty(MappingProfileStore.FromJson("   "));
        Assert.Throws<JsonException>(() => MappingProfileStore.FromJson("{ not json"));
    }

    [Fact]
    public void Save_CreatesMissingDirectory()
    {
        using var temp = new TempDirectory();
        var filePath = Path.Combine(temp.Path, "nested", "folder", "mapping_profiles.json");
        var store = new MappingProfileStore(filePath);

        store.Save(new[] { CreateProfile() });

        Assert.True(File.Exists(filePath));
        Assert.Single(store.Load());
    }

    [Fact]
    public void Load_LegacySchemaOne_MigratesToVersionTwoAndFillsSemanticIdsFromLabels()
    {
        const string legacyJson = """
            {
              "schemaVersion": 1,
              "profiles": [
                {
                  "profileId": "legacy",
                  "name": "Legacy Profile",
                  "keyboardLayoutId": "ansi-104",
                  "controllerVisualLayoutId": "xbox-360",
                  "mappings": [
                    {
                      "mappingId": "m-button",
                      "direction": "KeyboardToGamepad",
                      "enabled": true,
                      "sourceDeviceId": "keyboard",
                      "sourceInputKind": "Key",
                      "sourceNativeCode": 31,
                      "sourceSemanticId": "Key.S",
                      "targetType": "VirtualGamepadButton",
                      "targetControlId": 4096,
                      "targetLabel": "A"
                    },
                    {
                      "mappingId": "m-axis",
                      "direction": "KeyboardToGamepad",
                      "enabled": true,
                      "sourceDeviceId": "keyboard",
                      "sourceInputKind": "Key",
                      "sourceNativeCode": 30,
                      "sourceSemanticId": "Key.A",
                      "targetType": "VirtualGamepadAxis",
                      "targetControlId": 1,
                      "targetLabel": "Left Stick X"
                    },
                    {
                      "mappingId": "m-keyboard",
                      "direction": "GamepadToKeyboard",
                      "enabled": false,
                      "sourceDeviceId": "controller",
                      "sourceInputKind": "Button",
                      "sourceNativeCode": 2,
                      "sourceSemanticId": "Pad.FaceEast",
                      "targetType": "KeyboardKey",
                      "targetControlId": 37,
                      "targetLabel": "K"
                    }
                  ]
                }
              ]
            }
            """;

        var profiles = MappingProfileStore.FromJson(legacyJson);
        var profile = Assert.Single(profiles);
        Assert.Equal(MappingProfileStore.CurrentSchemaVersion, profile.SchemaVersion);
        Assert.Equal("legacy", profile.ProfileId);
        Assert.Equal("Legacy Profile", profile.Name);
        Assert.Equal("ansi-104", profile.KeyboardLayoutId);
        Assert.Empty(profile.Validate());

        var button = profile.Find("m-button")!;
        Assert.Equal(0, button.Priority);
        Assert.Equal("Pad.FaceSouth", button.TargetAction.SemanticId);

        var axis = profile.Find("m-axis")!;
        Assert.Equal(0, axis.Priority);
        Assert.Equal("Pad.LeftStickX", axis.TargetAction.SemanticId);

        var keyboard = profile.Find("m-keyboard")!;
        Assert.False(keyboard.Enabled);
        Assert.Null(keyboard.TargetAction.SemanticId);
        Assert.Equal((uint)InputKey.K, keyboard.TargetAction.ControlId);
    }

    [Fact]
    public void SaveAndLoad_RoundTripsMappingPriority()
    {
        using var temp = new TempDirectory();
        var filePath = temp.File("mapping_profiles.json");
        var store = new MappingProfileStore(filePath);
        var profile = new MappingProfile("priority", "Priority", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId);
        profile.AddOrUpdate(new InputMapping(
            "m-priority",
            new PhysicalInputId("keyboard", InputKind.Key, 0x1F, "Key.S"),
            new TargetAction(TargetActionType.VirtualGamepadTrigger, 65536u, "LT")
            {
                SemanticId = "Pad.LeftTrigger",
            },
            MappingDirection.KeyboardToGamepad,
            priority: 42));

        store.Save(new[] { profile });
        Assert.Contains("\"priority\": 42", File.ReadAllText(filePath));

        var loaded = Assert.Single(store.Load());
        var mapping = Assert.Single(loaded.Mappings);
        Assert.Equal(42, mapping.Priority);
        Assert.Equal("Pad.LeftTrigger", mapping.TargetAction.SemanticId);
        Assert.Empty(loaded.Validate());
    }

    [Fact]
    public void Load_FutureDocumentSchema_ThrowsInvalidDataException()
    {
        var futureSchema = MappingProfileStore.CurrentSchemaVersion + 1;
        var futureJson = $$"""
            {
              "schemaVersion": {{futureSchema}},
              "profiles": []
            }
            """;

        var exception = Assert.Throws<InvalidDataException>(() => MappingProfileStore.FromJson(futureJson));
        Assert.Contains($"schema version {futureSchema}", exception.Message);
    }

    [Fact]
    public void SaveAndLoad_RoundTripsPhase2AnalogConfiguration()
    {
        using var temp = new TempDirectory();
        var store = new MappingProfileStore(temp.File("mapping_profiles.json"));
        var profile = new MappingProfile(
            "analog",
            "Analog Profile",
            IsoKeyboardLayout.LayoutId,
            XboxControllerLayout.LayoutId);
        profile.AddOrUpdate(new InputMapping(
            "inverted-stick",
            new PhysicalInputId("keyboard", InputKind.Key, (int)InputKey.S, "Key.S"),
            new TargetAction(TargetActionType.VirtualGamepadAxis, 1, "Left Stick Y")
            {
                SemanticId = "Pad.LeftStickY",
                AxisInversion = true,
            },
            MappingDirection.KeyboardToGamepad));

        profile.AnalogCalibration = new AnalogCalibrationProfile
        {
            LeftStick = new AnalogStickCalibration
            {
                X = new AnalogAxisCalibration
                {
                    Center = 0.05,
                    RangeMin = -0.9,
                    RangeMax = 0.95,
                    Invert = true,
                    Deadzone = 0.1,
                    AntiDeadzone = 0.08,
                    Saturation = 0.9,
                    Sensitivity = 1.25,
                    ResponseCurve = ResponseCurveDefinition.Custom(
                        new ResponseCurvePoint(0, 0),
                        new ResponseCurvePoint(0.5, 0.25),
                        new ResponseCurvePoint(1, 1)),
                },
                Y = new AnalogAxisCalibration { Deadzone = 0.04, ResponseCurve = ResponseCurveDefinition.Sqrt() },
                RadialDeadzone = 0.12,
                RadialAntiDeadzone = 0.06,
                BoundaryMode = StickBoundaryMode.Square,
            },
            RightTrigger = new TriggerCalibration
            {
                Center = 0.01,
                RangeMin = 0.02,
                RangeMax = 0.98,
                Invert = true,
                Threshold = 0.05,
                Deadzone = 0.07,
                AntiDeadzone = 0.04,
                Sensitivity = 0.8,
                Saturation = 0.95,
                ResponseCurve = ResponseCurveDefinition.Smooth(),
            },
        };
        profile.AnalogArbitration = new AnalogArbitrationProfile
        {
            RightStick = new StickArbitrationSettings
            {
                Mode = AnalogArbitrationMode.Blend,
                Priorities = new Dictionary<AnalogSourceKind, int>
                {
                    [AnalogSourceKind.Mouse] = 50,
                    [AnalogSourceKind.Keyboard] = 40,
                },
                BlendWeights = new Dictionary<AnalogSourceKind, double>
                {
                    [AnalogSourceKind.Mouse] = 1.5,
                    [AnalogSourceKind.Keyboard] = 0.5,
                },
            },
        };
        profile.MouseStick = new MouseStickOptions
        {
            Enabled = true,
            Mode = MouseStickMode.Raw,
            TargetStick = AnalogStickId.Left,
            SensitivityX = 1.5,
            SensitivityY = 2.0,
            MultiplierX = 1.1,
            MultiplierY = 0.9,
            InvertX = true,
            InvertY = true,
            ResponseCurve = MouseStickResponseCurve.Linear,
            ResponseCurveDefinition = ResponseCurveDefinition.Custom(
                new ResponseCurvePoint(0, 0),
                new ResponseCurvePoint(1, 0.8)),
            Deadzone = 3,
            AntiDeadzone = 0.1,
            Saturation = 0.85,
            AccelerationEnabled = true,
            AccelerationRate = 2.5,
            AccelerationExponent = 1.2,
            MaxAccelerationMultiplier = 3,
            AccelerationCurve = ResponseCurveDefinition.Exponential(),
            Smoothing = 0.25,
            MaxSpeedX = 400,
            MaxSpeedY = 300,
            CenterDecay = 0.75,
            HipFireSensitivity = 1.2,
            AdsSensitivity = 0.6,
        };
        profile.SetGameMouseStick("Game.exe", new MouseStickOptions
        {
            Mode = MouseStickMode.Processed,
            TargetStick = AnalogStickId.Right,
            SensitivityX = 0.65,
            AdsSensitivity = 0.35,
        });
        profile.SetBackendCalibration("hidmaestro", new AnalogCalibrationProfile
        {
            LeftStick = new AnalogStickCalibration
            {
                RadialDeadzone = 0.02,
                BoundaryMode = StickBoundaryMode.Square,
            },
        });

        store.Save(new[] { profile });
        var json = File.ReadAllText(store.FilePath);
        Assert.Contains($"\"schemaVersion\": {MappingProfileStore.CurrentSchemaVersion}", json);
        Assert.Contains("\"targetAxisInversion\": true", json);
        Assert.Contains("\"gameMouseStickProfiles\"", json);
        Assert.Contains("\"backendAnalogCalibrations\"", json);

        var loaded = Assert.Single(store.Load());
        Assert.Equal(MappingProfileStore.CurrentSchemaVersion, loaded.SchemaVersion);
        Assert.Empty(loaded.Validate());

        var mapping = Assert.Single(loaded.Mappings);
        Assert.True(mapping.TargetAction.AxisInversion);
        Assert.Equal("Pad.LeftStickY", mapping.TargetAction.SemanticId);

        var left = loaded.AnalogCalibration.LeftStick;
        Assert.Equal(0.05, left.X.Center);
        Assert.Equal(-0.9, left.X.RangeMin);
        Assert.Equal(0.95, left.X.RangeMax);
        Assert.True(left.X.Invert);
        Assert.Equal(0.1, left.X.Deadzone);
        Assert.Equal(0.08, left.X.AntiDeadzone);
        Assert.Equal(0.9, left.X.Saturation);
        Assert.Equal(1.25, left.X.Sensitivity);
        Assert.Equal(ResponseCurveKind.Custom, left.X.ResponseCurve.Kind);
        Assert.Equal(3, left.X.ResponseCurve.Points.Count);
        Assert.Equal(new ResponseCurvePoint(0.5, 0.25), left.X.ResponseCurve.Points[1]);
        Assert.Equal(ResponseCurveKind.Sqrt, left.Y.ResponseCurve.Kind);
        Assert.Equal(0.12, left.RadialDeadzone);
        Assert.Equal(0.06, left.RadialAntiDeadzone);
        Assert.Equal(StickBoundaryMode.Square, left.BoundaryMode);

        var rightTrigger = loaded.AnalogCalibration.RightTrigger;
        Assert.True(rightTrigger.Invert);
        Assert.Equal(0.05, rightTrigger.Threshold);
        Assert.Equal(0.07, rightTrigger.Deadzone);
        Assert.Equal(0.04, rightTrigger.AntiDeadzone);
        Assert.Equal(0.8, rightTrigger.Sensitivity);
        Assert.Equal(0.95, rightTrigger.Saturation);
        Assert.Equal(ResponseCurveKind.Smooth, rightTrigger.ResponseCurve.Kind);

        var rightArbitration = loaded.AnalogArbitration.RightStick;
        Assert.Equal(AnalogArbitrationMode.Blend, rightArbitration.Mode);
        Assert.Equal(50, rightArbitration.GetPriority(AnalogSourceKind.Mouse));
        Assert.Equal(1.5, rightArbitration.GetWeight(AnalogSourceKind.Mouse));
        Assert.Equal(AnalogArbitrationMode.Priority, loaded.AnalogArbitration.LeftStick.Mode);

        var mouse = loaded.MouseStick;
        Assert.Equal(MouseStickMode.Raw, mouse.Mode);
        Assert.Equal(AnalogStickId.Left, mouse.TargetStick);
        Assert.Equal(1.5, mouse.SensitivityX);
        Assert.Equal(2.0, mouse.SensitivityY);
        Assert.Equal(1.1, mouse.MultiplierX);
        Assert.Equal(0.9, mouse.MultiplierY);
        Assert.True(mouse.InvertX);
        Assert.True(mouse.InvertY);
        Assert.Equal(ResponseCurveKind.Custom, mouse.ResponseCurveDefinition.Kind);
        Assert.Equal(2, mouse.ResponseCurveDefinition.Points.Count);
        Assert.Equal(3, mouse.Deadzone);
        Assert.Equal(0.1, mouse.AntiDeadzone);
        Assert.Equal(0.85, mouse.Saturation);
        Assert.True(mouse.AccelerationEnabled);
        Assert.Equal(2.5, mouse.AccelerationRate);
        Assert.Equal(1.2, mouse.AccelerationExponent);
        Assert.Equal(3, mouse.MaxAccelerationMultiplier);
        Assert.Equal(ResponseCurveKind.Exponential, mouse.AccelerationCurve.Kind);
        Assert.Equal(0.25, mouse.Smoothing);
        Assert.Equal(400, mouse.MaxSpeedX);
        Assert.Equal(300, mouse.MaxSpeedY);
        Assert.Equal(0.75, mouse.CenterDecay);
        Assert.Equal(1.2, mouse.HipFireSensitivity);
        Assert.Equal(0.6, mouse.AdsSensitivity);

        var game = loaded.ResolveMouseStick("game.exe");
        Assert.Equal(AnalogStickId.Right, game.TargetStick);
        Assert.Equal(0.65, game.SensitivityX);
        Assert.Equal(0.35, game.AdsSensitivity);
        Assert.Same(loaded.MouseStick, loaded.ResolveMouseStick("unknown-game"));
        Assert.Same(loaded.MouseStick, loaded.ResolveMouseStick(null));

        var backend = loaded.GetAnalogCalibration("hidmaestro");
        Assert.Equal(0.02, backend.LeftStick.RadialDeadzone);
        Assert.Equal(StickBoundaryMode.Square, backend.LeftStick.BoundaryMode);
        Assert.Same(loaded.AnalogCalibration, loaded.GetAnalogCalibration("other"));
    }

    [Fact]
    public void Load_SchemaTwo_MigratesToVersionThreeWithDefaultAnalogConfiguration()
    {
        const string v2Json = """
            {
              "schemaVersion": 2,
              "profiles": [
                {
                  "profileId": "v2",
                  "name": "Version Two",
                  "keyboardLayoutId": "ansi-104",
                  "controllerVisualLayoutId": "xbox-360",
                  "mappings": [
                    {
                      "mappingId": "m-button",
                      "direction": "KeyboardToGamepad",
                      "enabled": true,
                      "priority": 15,
                      "sourceDeviceId": "keyboard",
                      "sourceInputKind": "Key",
                      "sourceNativeCode": 31,
                      "sourceSemanticId": "Key.S",
                      "targetType": "VirtualGamepadButton",
                      "targetControlId": 4096,
                      "targetLabel": "A"
                    }
                  ]
                }
              ]
            }
            """;

        var profile = Assert.Single(MappingProfileStore.FromJson(v2Json));
        Assert.Equal(MappingProfileStore.CurrentSchemaVersion, profile.SchemaVersion);
        Assert.Equal(MappingProfileStore.CurrentSchemaVersion, profile.SchemaVersion);
        Assert.Equal(15, profile.Find("m-button")!.Priority);
        Assert.Equal("Pad.FaceSouth", profile.Find("m-button")!.TargetAction.SemanticId);
        Assert.False(profile.Find("m-button")!.TargetAction.AxisInversion);

        Assert.NotNull(profile.AnalogCalibration);
        Assert.Equal(0.05, profile.AnalogCalibration.LeftStick.RadialDeadzone);
        Assert.Equal(StickBoundaryMode.Circular, profile.AnalogCalibration.RightStick.BoundaryMode);
        Assert.NotNull(profile.AnalogArbitration);
        Assert.Equal(AnalogArbitrationMode.Priority, profile.AnalogArbitration.LeftStick.Mode);
        Assert.Equal(300, profile.AnalogArbitration.LeftStick.GetPriority(AnalogSourceKind.Trajectory));
        Assert.NotNull(profile.MouseStick);
        Assert.True(profile.MouseStick.Enabled);
        Assert.Equal(MouseStickMode.Processed, profile.MouseStick.Mode);
        Assert.Equal(AnalogStickId.Right, profile.MouseStick.TargetStick);
        Assert.Equal(1.0, profile.MouseStick.SensitivityX);
        Assert.Empty(profile.GameMouseStickProfiles);
        Assert.Empty(profile.BackendAnalogCalibrations);
        Assert.Empty(profile.Validate());
    }

    [Fact]
    public void Validate_ReportsInvalidAnalogArbitrationAndMouseConfiguration()
    {
        var profile = new MappingProfile(
            "invalid-analog",
            "Invalid Analog",
            AnsiKeyboardLayout.LayoutId,
            XboxControllerLayout.LayoutId);
        profile.AnalogCalibration = new AnalogCalibrationProfile
        {
            LeftStick = new AnalogStickCalibration
            {
                RadialDeadzone = 1.5,
                X = new AnalogAxisCalibration { Center = 0, RangeMin = 0, RangeMax = 0 },
            },
            RightStick = new AnalogStickCalibration
            {
                BoundaryMode = (StickBoundaryMode)99,
                X = new AnalogAxisCalibration
                {
                    Saturation = 2,
                    Sensitivity = -1,
                    ResponseCurve = ResponseCurveDefinition.Custom(new ResponseCurvePoint(0.5, 0.5)),
                },
            },
            LeftTrigger = new TriggerCalibration { Threshold = 1.0, Deadzone = 2 },
        };
        profile.AnalogArbitration = new AnalogArbitrationProfile
        {
            LeftStick = new StickArbitrationSettings
            {
                Mode = (AnalogArbitrationMode)42,
                BlendWeights = new Dictionary<AnalogSourceKind, double>
                {
                    [(AnalogSourceKind)99] = 1,
                    [AnalogSourceKind.Mouse] = -5,
                    [AnalogSourceKind.Keyboard] = double.NaN,
                },
            },
        };
        profile.MouseStick = new MouseStickOptions
        {
            Mode = (MouseStickMode)77,
            TargetStick = (AnalogStickId)12,
            SensitivityX = -1,
            SensitivityY = double.PositiveInfinity,
            Deadzone = -2,
            AntiDeadzone = 4,
            Saturation = 0,
            Smoothing = 2,
            CenterDecay = -1,
            HipFireSensitivity = 25,
            AdsSensitivity = double.NaN,
            ResponseCurveDefinition = ResponseCurveDefinition.Custom(
                new ResponseCurvePoint(0.5, 0.2),
                new ResponseCurvePoint(0.5, 0.8)),
            AccelerationCurve = null!,
        };
        profile.SetGameMouseStick("Game.exe", new MouseStickOptions { Saturation = 5 });
        profile.SetBackendCalibration("hidmaestro", new AnalogCalibrationProfile
        {
            LeftStick = new AnalogStickCalibration
            {
                X = new AnalogAxisCalibration { RangeMin = 1, RangeMax = -1 },
            },
        });

        var errors = profile.Validate();

        Assert.Contains(errors, error => error.Contains("Left stick: radial deadzone", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("Left stick X: range", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("Right stick: unknown boundary mode", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("Right stick X: saturation", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("Right stick X: sensitivity", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("Right stick X", StringComparison.Ordinal)
            && error.Contains("custom response curve", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("Left trigger: threshold", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("Left trigger: deadzone", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("Left stick: unknown arbitration mode", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("Left stick: unknown blend source", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("Left stick: blend weight for Mouse", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("Left stick: blend weight for Keyboard", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("Mouse-to-stick: unknown processing mode", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("Mouse-to-stick: unknown target stick", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("Mouse-to-stick: X sensitivity", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("Mouse-to-stick: Y sensitivity", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("Mouse-to-stick: deadzone", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("Mouse-to-stick: anti-deadzone", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("Mouse-to-stick: saturation", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("Mouse-to-stick: smoothing", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("Mouse-to-stick: center decay", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("Mouse-to-stick: hip-fire sensitivity", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("Mouse-to-stick: ADS sensitivity", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("Mouse-to-stick: acceleration curve must not be null", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("Mouse-to-stick 'Game.exe': saturation", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("Backend calibration 'hidmaestro'", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("needs at least two points", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Save_RejectsNoConfigurationButRoundTripsPerGameAndBackendOverrides()
    {
        using var temp = new TempDirectory();
        var store = new MappingProfileStore(temp.File("mapping_profiles.json"));
        var profile = CreateProfile();
        profile.SetGameMouseStick("GameOne.exe", new MouseStickOptions { AdsSensitivity = 0.4 });
        profile.SetGameMouseStick("GameTwo.exe", new MouseStickOptions { AdsSensitivity = 0.7 });
        profile.SetBackendCalibration("xinput", new AnalogCalibrationProfile
        {
            RightStick = new AnalogStickCalibration { RadialDeadzone = 0.08 },
        });

        store.Save(new[] { profile });
        var loaded = Assert.Single(store.Load());

        Assert.Equal(0.4, loaded.ResolveMouseStick("gameone.exe").AdsSensitivity);
        Assert.Equal(0.7, loaded.ResolveMouseStick("GameTwo.exe").AdsSensitivity);
        Assert.Equal(1.0, loaded.ResolveMouseStick("other.exe").AdsSensitivity);
        Assert.Equal(0.08, loaded.GetAnalogCalibration("xinput").RightStick.RadialDeadzone);
        Assert.Equal(0.05, loaded.GetAnalogCalibration("hidmaestro").RightStick.RadialDeadzone);
    }

    [Fact]
    public void SaveAndLoadDocument_RoundTripsSelectedSlotSlotProfilesAndMouseLayout()
    {
        using var temp = new TempDirectory();
        var store = new MappingProfileStore(temp.File("mapping_profiles.json"));
        var profile = CreateProfile();
        profile.MouseLayout.PartOverrides["Mouse.Left"] = "left_click.obj";
        profile.MouseLayout.HiddenControls.Add(MouseControls.WheelLeft);
        profile.MouseLayout.HiddenControls.Add(MouseControls.WheelRight);

        var document = new MappingProfileStoreDocument
        {
            SelectedSlot = 3,
            SlotProfiles = new Dictionary<uint, string>
            {
                [1] = "test-profile",
                [3] = "secondary",
            },
            Profiles = new List<MappingProfile>
            {
                profile,
                new MappingProfile("secondary", "Secondary", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId),
            },
        };

        store.SaveDocument(document);
        var json = File.ReadAllText(store.FilePath);
        Assert.Contains($"\"schemaVersion\": {MappingProfileStore.CurrentSchemaVersion}", json);
        Assert.Contains("\"selectedSlot\": 3", json);
        Assert.Contains("\"slotProfiles\"", json);
        Assert.Contains("\"mouseLayout\"", json);

        var loaded = store.LoadDocument();
        Assert.Equal(MappingProfileStore.CurrentSchemaVersion, loaded.SchemaVersion);
        Assert.Equal(3u, loaded.SelectedSlot);
        Assert.Equal("test-profile", loaded.SlotProfiles[1]);
        Assert.Equal("secondary", loaded.SlotProfiles[3]);
        Assert.Equal(2, loaded.Profiles.Count);

        var roundTripped = loaded.Profiles.Single(p => p.ProfileId == "test-profile");
        Assert.Equal("left_click.obj", roundTripped.MouseLayout.PartOverrides["Mouse.Left"]);
        Assert.Contains(MouseControls.WheelLeft, roundTripped.MouseLayout.HiddenControls);
        Assert.Contains(MouseControls.WheelRight, roundTripped.MouseLayout.HiddenControls);
        Assert.Empty(roundTripped.MouseLayout.Validate());
    }

    [Fact]
    public void Load_SchemaThree_MigratesToVersionFourWithoutSelectionAndAssignments()
    {
        const string v3Json = """
            {
              "schemaVersion": 3,
              "profiles": [
                {
                  "profileId": "legacy-v3",
                  "name": "Legacy V3",
                  "keyboardLayoutId": "ansi-104",
                  "controllerVisualLayoutId": "xbox-360",
                  "mappings": []
                }
              ]
            }
            """;

        var document = MappingProfileStore.FromJsonDocument(v3Json);
        Assert.Equal(MappingProfileStore.CurrentSchemaVersion, document.SchemaVersion);
        Assert.Null(document.SelectedSlot);
        Assert.Empty(document.SlotProfiles);
        var profile = Assert.Single(document.Profiles);
        Assert.Equal(MappingProfileStore.CurrentSchemaVersion, profile.SchemaVersion);
        Assert.Empty(profile.MouseLayout.PartOverrides);
        Assert.Empty(profile.MouseLayout.HiddenControls);
    }

    [Fact]
    public void LoadDocument_InvalidSlotValuesInSchemaFourAreIgnored()
    {
        const string json = """
            {
              "schemaVersion": 4,
              "selectedSlot": 9,
              "slotProfiles": {
                "0": "a",
                "2": "b",
                "5": "c"
              },
              "profiles": []
            }
            """;

        var document = MappingProfileStore.FromJsonDocument(json);
        Assert.Null(document.SelectedSlot);
        Assert.Equal("b", Assert.Single(document.SlotProfiles).Value);
        Assert.Equal(2u, document.SlotProfiles.Keys.Single());
    }
}
