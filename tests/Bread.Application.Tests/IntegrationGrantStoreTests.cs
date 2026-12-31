namespace Bread.Application.Tests;

using Bread.Application.Integrations;
using Bread.Integrations.Protocol;

public sealed class IntegrationGrantStoreTests
{
    private static IntegrationGrantEntry Entry(
        string clientId = "aim-assist",
        string clientName = "Aim Assist",
        params string[]? capabilities)
    {
        var caps = capabilities is { Length: > 0 }
            ? capabilities
            : new[] { Capabilities.PadAnalogRight };
        var at = new DateTimeOffset(2025, 5, 1, 12, 0, 0, TimeSpan.Zero);
        return new IntegrationGrantEntry(clientId, clientName, caps, at, at);
    }

    [Fact]
    public void Load_MissingFile_ReturnsEmptyWithoutCreatingDirectory()
    {
        using var temp = new TempDirectory();
        var directory = Path.Combine(temp.Path, "nested");
        var path = Path.Combine(directory, IntegrationGrantStore.FileName);
        var store = new IntegrationGrantStore(path);

        var grants = store.Load();

        Assert.Empty(grants);
        Assert.True(store.IsLoaded);
        Assert.False(Directory.Exists(directory));
        Assert.Null(store.LastLoadError);
        Assert.False(store.LastLoadRecoveredFromBackup);
        Assert.Equal(path + ".bak", IntegrationGrantStore.GetBackupPath(path));
    }

    [Fact]
    public void TryUpsert_WritesCamelCaseDocument_AndRoundTrips()
    {
        using var temp = new TempDirectory();
        var path = temp.File(IntegrationGrantStore.FileName);
        var store = new IntegrationGrantStore(path);

        Assert.True(store.TryUpsert(Entry(capabilities: new[] { Capabilities.StateRead, Capabilities.PadAnalogRight }), out var error));
        Assert.Null(error);
        Assert.True(File.Exists(path));
        Assert.False(File.Exists(IntegrationGrantStore.GetBackupPath(path)));

        var json = File.ReadAllText(path);
        Assert.Contains("\"schemaVersion\": 1", json, StringComparison.Ordinal);
        Assert.Contains("\"grants\"", json, StringComparison.Ordinal);
        Assert.Contains("\"clientId\": \"aim-assist\"", json, StringComparison.Ordinal);
        Assert.Contains("\"capabilities\"", json, StringComparison.Ordinal);
        Assert.Contains("\"approvedAtUtc\"", json, StringComparison.Ordinal);
        Assert.Contains("\"lastSeenUtc\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\uFEFF", json, StringComparison.Ordinal);

        var reloaded = new IntegrationGrantStore(path);
        var grants = reloaded.Load();
        var grant = Assert.Single(grants);
        Assert.Equal("aim-assist", grant.ClientId);
        Assert.Equal("Aim Assist", grant.ClientName);
        Assert.Equal(new[] { Capabilities.PadAnalogRight, Capabilities.StateRead }, grant.Capabilities);
        Assert.Equal(Entry().ApprovedAtUtc, grant.ApprovedAtUtc);
    }

    [Fact]
    public void SecondSave_CopiesPreviousValidMainToBackup()
    {
        using var temp = new TempDirectory();
        var path = temp.File(IntegrationGrantStore.FileName);
        var store = new IntegrationGrantStore(path);
        Assert.True(store.TryUpsert(Entry("client-one", "One", Capabilities.StateRead), out _));
        var firstContent = File.ReadAllText(path);

        Assert.True(store.TryUpsert(Entry("client-two", "Two", Capabilities.PadFull), out _));

        var backup = IntegrationGrantStore.GetBackupPath(path);
        Assert.True(File.Exists(backup));
        Assert.Equal(firstContent, File.ReadAllText(backup));
        Assert.DoesNotContain("client-two", File.ReadAllText(backup), StringComparison.Ordinal);
        Assert.Contains("client-two", File.ReadAllText(path), StringComparison.Ordinal);
    }

    [Fact]
    public void Load_CorruptMain_RecoversFromValidBackup()
    {
        using var temp = new TempDirectory();
        var path = temp.File(IntegrationGrantStore.FileName);
        var store = new IntegrationGrantStore(path);
        Assert.True(store.TryUpsert(Entry("client-one", "One", Capabilities.StateRead), out _));
        Assert.True(store.TryUpsert(Entry("client-two", "Two", Capabilities.PadFull), out _));
        File.WriteAllText(path, "{ not json");

        var reloaded = new IntegrationGrantStore(path);
        var grants = reloaded.Load();

        var grant = Assert.Single(grants);
        Assert.Equal("client-one", grant.ClientId);
        Assert.True(reloaded.LastLoadRecoveredFromBackup);
        Assert.NotNull(reloaded.LastLoadError);
        Assert.Contains("recovered from backup", reloaded.LastLoadError, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Load_BothCorrupt_ReturnsEmptyWithError()
    {
        using var temp = new TempDirectory();
        var path = temp.File(IntegrationGrantStore.FileName);
        File.WriteAllText(path, "garbage");
        File.WriteAllText(IntegrationGrantStore.GetBackupPath(path), "also garbage");

        var store = new IntegrationGrantStore(path);
        var grants = store.Load();

        Assert.Empty(grants);
        Assert.False(store.LastLoadRecoveredFromBackup);
        Assert.NotNull(store.LastLoadError);
        Assert.Contains("unreadable", store.LastLoadError, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Load_FutureSchemaVersion_FailsClosed()
    {
        using var temp = new TempDirectory();
        var path = temp.File(IntegrationGrantStore.FileName);
        File.WriteAllText(
            path,
            "{\"schemaVersion\": 2, \"grants\": [{\"clientId\": \"future-client\", \"clientName\": \"Future\", "
            + "\"capabilities\": [\"pad.full\"], \"approvedAtUtc\": \"2025-01-01T00:00:00+00:00\", "
            + "\"lastSeenUtc\": \"2025-01-01T00:00:00+00:00\"}]}");

        var store = new IntegrationGrantStore(path);
        var grants = store.Load();

        Assert.Empty(grants);
        Assert.NotNull(store.LastLoadError);
        Assert.False(store.LastLoadRecoveredFromBackup);
    }

    [Fact]
    public void Load_SanitizesEntries_DropsUnknownCapabilitiesAndInvalidIds_FallsBackToClientIdForName()
    {
        using var temp = new TempDirectory();
        var path = temp.File(IntegrationGrantStore.FileName);
        File.WriteAllText(
            path,
            "{\"schemaVersion\": 1, \"grants\": ["
            + "null,"
            + "{\"clientId\": \"BAD ID\", \"clientName\": \"Bad\", \"capabilities\": [\"pad.full\"]},"
            + "{\"clientId\": \"no-caps\", \"clientName\": \"No Caps\", \"capabilities\": [\"nope.unknown\"]},"
            + "{\"clientId\": \"good-one\", \"clientName\": \"\", \"capabilities\": [\"nope.unknown\", \"pad.full\", \"pad.full\"]},"
            + "{\"clientId\": \"good-two\", \"clientName\": \"Two\", \"capabilities\": [\"state.read\", \"pad.analog.right\"]}"
            + "]}");

        var store = new IntegrationGrantStore(path);
        var grants = store.Load();

        Assert.Equal(2, grants.Count);
        var goodOne = grants.Single(grant => grant.ClientId == "good-one");
        Assert.Equal("good-one", goodOne.ClientName);
        Assert.Equal(new[] { Capabilities.PadFull }, goodOne.Capabilities);

        var goodTwo = grants.Single(grant => grant.ClientId == "good-two");
        Assert.Equal("Two", goodTwo.ClientName);
        Assert.Equal(new[] { Capabilities.PadAnalogRight, Capabilities.StateRead }, goodTwo.Capabilities);
    }

    [Fact]
    public void Load_DuplicateClientIds_TreatedAsCorrupt()
    {
        using var temp = new TempDirectory();
        var path = temp.File(IntegrationGrantStore.FileName);
        const string entry = "{\"clientId\": \"dupe-client\", \"clientName\": \"Dupe\", \"capabilities\": [\"pad.full\"]}";
        File.WriteAllText(path, "{\"schemaVersion\": 1, \"grants\": [" + entry + "," + entry + "]}");

        var store = new IntegrationGrantStore(path);
        var grants = store.Load();

        Assert.Empty(grants);
        Assert.NotNull(store.LastLoadError);
    }

    [Fact]
    public void TryRevoke_RemovesGrantAndPersists()
    {
        using var temp = new TempDirectory();
        var path = temp.File(IntegrationGrantStore.FileName);
        var store = new IntegrationGrantStore(path);
        Assert.True(store.TryUpsert(Entry("keep-me", "Keep", Capabilities.StateRead), out _));
        Assert.True(store.TryUpsert(Entry("drop-me", "Drop", Capabilities.PadFull), out _));

        Assert.True(store.TryRevoke("drop-me", out var error));
        Assert.Null(error);
        Assert.Single(store.Grants);
        Assert.Null(store.Find("drop-me"));

        var reloaded = new IntegrationGrantStore(path);
        Assert.Equal("keep-me", Assert.Single(reloaded.Load()).ClientId);

        Assert.False(store.TryRevoke("missing-client", out _));
    }

    [Fact]
    public void TouchLastSeen_UpdatesMemoryOnly_NotFile()
    {
        using var temp = new TempDirectory();
        var path = temp.File(IntegrationGrantStore.FileName);
        var store = new IntegrationGrantStore(path);
        Assert.True(store.TryUpsert(Entry("client-one", "One", Capabilities.StateRead), out _));
        var before = File.ReadAllText(path);
        var later = new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);

        Assert.True(store.TouchLastSeen("client-one", later));
        Assert.Equal(later, store.Find("client-one")!.LastSeenUtc);
        Assert.Equal(before, File.ReadAllText(path));
        Assert.False(store.TouchLastSeen("missing", later));
    }

    [Fact]
    public void TryUpsert_SaveFailure_RollsBackMemoryMutation()
    {
        using var temp = new TempDirectory();
        // Point the store at an existing directory so the final move fails with IOException.
        var store = new IntegrationGrantStore(temp.Path);

        var saved = store.TryUpsert(Entry("client-one", "One", Capabilities.StateRead), out var error);

        Assert.False(saved);
        Assert.NotNull(error);
        Assert.NotNull(store.LastSaveError);
        Assert.Empty(store.Grants);
    }

    [Fact]
    public void TryUpsert_SaveFailureOnExistingGrant_RestoresPreviousEntry()
    {
        using var temp = new TempDirectory();
        var path = temp.File(IntegrationGrantStore.FileName);
        var store = new IntegrationGrantStore(path);
        Assert.True(store.TryUpsert(Entry("client-one", "One", Capabilities.StateRead), out _));

        bool saved;
        string? error;
        // Holding the grants file open without delete sharing makes the atomic replace fail.
        using (var hold = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            saved = store.TryUpsert(Entry("client-one", "Changed", Capabilities.PadFull), out error);
        }

        Assert.False(saved);
        Assert.NotNull(error);
        Assert.NotNull(store.LastSaveError);
        var kept = Assert.Single(store.Grants);
        Assert.Equal("One", kept.ClientName);
        Assert.Equal(new[] { Capabilities.StateRead }, kept.Capabilities);
        Assert.Null(kept.ClientIdentity);
    }

    [Fact]
    public void TryUpsert_Identity_RoundTripsFlatSchemaOneFields()
    {
        using var temp = new TempDirectory();
        var path = temp.File(IntegrationGrantStore.FileName);
        var store = new IntegrationGrantStore(path);
        var identity = IntegrationClientIdentity.TryCreate(
            @"C:\Program Files\Aim Assist\aim-assist.exe",
            new string('B', IntegrationClientIdentity.Sha256HexLength),
            81920)!;

        Assert.True(
            store.TryUpsert(
                new IntegrationGrantEntry(
                    "aim-assist",
                    "Aim Assist",
                    new[] { Capabilities.PadAnalogRight },
                    new DateTimeOffset(2025, 5, 1, 12, 0, 0, TimeSpan.Zero),
                    new DateTimeOffset(2025, 5, 1, 12, 0, 0, TimeSpan.Zero),
                    identity),
                out var error),
            error);

        var json = File.ReadAllText(path);
        Assert.Contains("\"schemaVersion\": 1", json, StringComparison.Ordinal);
        Assert.Contains("\"executablePath\": \"C:\\\\Program Files\\\\Aim Assist\\\\aim-assist.exe\"", json, StringComparison.Ordinal);
        Assert.Contains("\"executableSha256\": \"" + new string('b', 64) + "\"", json, StringComparison.Ordinal);
        Assert.Contains("\"executableSizeBytes\": 81920", json, StringComparison.Ordinal);
        Assert.DoesNotContain("clientIdentity", json, StringComparison.OrdinalIgnoreCase);

        var reloaded = new IntegrationGrantStore(path);
        var grant = Assert.Single(reloaded.Load());
        Assert.NotNull(grant.ClientIdentity);
        Assert.Equal(@"C:\Program Files\Aim Assist\aim-assist.exe", grant.ClientIdentity!.ExecutablePath);
        Assert.Equal(new string('b', 64), grant.ClientIdentity.ExecutableSha256);
        Assert.Equal(81920, grant.ClientIdentity.ExecutableSizeBytes);
        Assert.True(identity.Matches(grant.ClientIdentity));
    }

    [Fact]
    public void Load_LegacyGrantWithoutIdentityFields_LoadsWithNullIdentity()
    {
        using var temp = new TempDirectory();
        var path = temp.File(IntegrationGrantStore.FileName);
        File.WriteAllText(
            path,
            "{\"schemaVersion\": 1, \"grants\": [{\"clientId\": \"legacy-client\", \"clientName\": \"Legacy\", "
            + "\"capabilities\": [\"pad.full\"], \"approvedAtUtc\": \"2025-01-01T00:00:00+00:00\", "
            + "\"lastSeenUtc\": \"2025-01-02T00:00:00+00:00\"}]}");

        var store = new IntegrationGrantStore(path);
        var grant = Assert.Single(store.Load());

        Assert.Equal("legacy-client", grant.ClientId);
        Assert.Equal(new[] { Capabilities.PadFull }, grant.Capabilities);
        Assert.Null(grant.ClientIdentity);
    }

    [Theory]
    [InlineData("\"executablePath\": \"C:\\\\apps\\\\client.exe\"")]
    [InlineData("\"executableSha256\": \"" + "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef" + "\"")]
    [InlineData("\"executablePath\": \"C:\\\\apps\\\\client.exe\", \"executableSha256\": \"not-hex\", \"executableSizeBytes\": 10")]
    [InlineData("\"executablePath\": \"C:\\\\apps\\\\client.exe\", \"executableSha256\": \"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef\", \"executableSizeBytes\": -5")]
    [InlineData("\"executablePath\": \"C:\\\\apps\\\\client.exe\", \"executableSha256\": \"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef\", \"executableSizeBytes\": 0")]
    public void Load_PartialOrInvalidIdentityFields_LoadsGrantWithNullIdentity(string identityFields)
    {
        using var temp = new TempDirectory();
        var path = temp.File(IntegrationGrantStore.FileName);
        File.WriteAllText(
            path,
            "{\"schemaVersion\": 1, \"grants\": [{\"clientId\": \"partial-client\", \"clientName\": \"Partial\", "
            + "\"capabilities\": [\"pad.full\"], \"approvedAtUtc\": \"2025-01-01T00:00:00+00:00\", "
            + "\"lastSeenUtc\": \"2025-01-02T00:00:00+00:00\", " + identityFields + "}]}");

        var store = new IntegrationGrantStore(path);
        var grant = Assert.Single(store.Load());

        Assert.Equal("partial-client", grant.ClientId);
        Assert.Null(grant.ClientIdentity);
        Assert.Null(store.LastLoadError);
    }

    [Fact]
    public void TrySave_BeforeLoad_ReturnsFalseWithoutWriting()
    {
        using var temp = new TempDirectory();
        var path = temp.File(IntegrationGrantStore.FileName);
        var store = new IntegrationGrantStore(path);

        Assert.False(store.TrySave(out var error));
        Assert.NotNull(error);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void TrySave_PersistsTouchedLastSeen()
    {
        using var temp = new TempDirectory();
        var path = temp.File(IntegrationGrantStore.FileName);
        var store = new IntegrationGrantStore(path);
        store.Load();
        Assert.True(store.TryUpsert(Entry("client-one", "One", Capabilities.StateRead), out _));
        var later = new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.True(store.TouchLastSeen("client-one", later));

        Assert.True(store.TrySave(out var error), error ?? store.LastSaveError);
        Assert.Null(error);

        var reloaded = new IntegrationGrantStore(path);
        Assert.Equal(later, Assert.Single(reloaded.Load()).LastSeenUtc);
    }

    [Fact]
    public void Grants_BeforeLoad_IsEmptyAndDoesNotTouchDisk()
    {
        using var temp = new TempDirectory();
        var path = temp.File(IntegrationGrantStore.FileName);
        File.WriteAllText(path, "corrupt");
        var store = new IntegrationGrantStore(path);

        Assert.Empty(store.Grants);
        Assert.False(store.IsLoaded);
        Assert.Null(store.LastLoadError);
    }
}
