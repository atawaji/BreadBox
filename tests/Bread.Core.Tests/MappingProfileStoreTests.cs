namespace Bread.Core.Tests;

using System.Text.Json;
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
        Assert.Contains("\"schemaVersion\": 1", json);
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
        Assert.Equal(profile.SchemaVersion, loadedProfile.SchemaVersion);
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
}
