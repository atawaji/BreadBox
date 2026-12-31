namespace Bread.Application.Integrations;

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Bread.Integrations.Protocol;

/// <summary>One approved integration client grant.</summary>
/// <param name="ClientId">Validated client identifier.</param>
/// <param name="ClientName">Display name shown to the user.</param>
/// <param name="Capabilities">Canonical granted capability set; never empty.</param>
/// <param name="ApprovedAtUtc">When the grant was approved (UTC).</param>
/// <param name="LastSeenUtc">When the client was last seen (UTC).</param>
/// <param name="ClientIdentity">
/// Executable identity the grant is bound to. Null for legacy grants written before identity
/// binding existed (or entries whose identity fields were invalid); such a grant still loads
/// but never auto-approves a connection until the client is approved again.
/// </param>
public sealed record IntegrationGrantEntry(
    string ClientId,
    string ClientName,
    IReadOnlyList<string> Capabilities,
    DateTimeOffset ApprovedAtUtc,
    DateTimeOffset LastSeenUtc,
    IntegrationClientIdentity? ClientIdentity = null);

/// <summary>
/// Persists approved integration grants as versioned JSON with the same atomic temp-file
/// replace and <c>.bak</c> recovery contract as <see cref="Bread.Core.Settings.SettingsStore"/>.
/// Invalid documents fail closed, recover from <c>.bak</c> when it is valid, and never
/// overwrite the main file on load. Methods are not internally locked: the bridge serialises
/// every call under its own lock.
/// </summary>
public sealed class IntegrationGrantStore
{
    /// <summary>Default grants file name under the settings directory.</summary>
    public const string FileName = "integration-grants.json";

    /// <summary>Schema version written to and accepted from disk.</summary>
    public const int CurrentSchemaVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    private readonly List<IntegrationGrantEntry> _entries = new();
    private bool _loaded;

    /// <summary>Creates a store for <paramref name="filePath"/> without touching disk.</summary>
    public IntegrationGrantStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        FilePath = filePath;
    }

    /// <summary>Gets the grants file path.</summary>
    public string FilePath { get; }

    /// <summary>Gets whether <see cref="Load"/> has run.</summary>
    public bool IsLoaded => _loaded;

    /// <summary>Gets the grants loaded so far; empty before the first load.</summary>
    public IReadOnlyList<IntegrationGrantEntry> Grants =>
        _entries.Select(Clone).ToArray();

    /// <summary>Gets whether the last load recovered from <c>.bak</c>.</summary>
    public bool LastLoadRecoveredFromBackup { get; private set; }

    /// <summary>Gets the load error, if the last load fell back to backup or empty.</summary>
    public string? LastLoadError { get; private set; }

    /// <summary>Gets the save error of the last failed write, if any.</summary>
    public string? LastSaveError { get; private set; }

    /// <summary>Gets the backup path used for a given main path.</summary>
    public static string GetBackupPath(string path) => path + ".bak";

    /// <summary>
    /// Loads grants once. Later calls are no-ops unless the store has not loaded yet.
    /// Missing file means empty grants and no error; the directory is never created here.
    /// </summary>
    public IReadOnlyList<IntegrationGrantEntry> Load()
    {
        if (_loaded)
        {
            return Grants;
        }

        LastLoadRecoveredFromBackup = false;
        LastLoadError = null;
        _entries.Clear();

        if (!File.Exists(FilePath))
        {
            _loaded = true;
            return Grants;
        }

        try
        {
            _entries.AddRange(ParseStored(File.ReadAllText(FilePath)));
        }
        catch (Exception mainError) when (IsStoreError(mainError))
        {
            var backupPath = GetBackupPath(FilePath);
            if (File.Exists(backupPath))
            {
                try
                {
                    var recovered = ParseStored(File.ReadAllText(backupPath));
                    _entries.Clear();
                    _entries.AddRange(recovered);
                    LastLoadRecoveredFromBackup = true;
                    LastLoadError = $"Integration grants recovered from backup: {mainError.Message}";
                }
                catch (Exception backupError) when (IsStoreError(backupError))
                {
                    _entries.Clear();
                    LastLoadError = $"Integration grants and backup are unreadable; no grants loaded. {backupError.Message}";
                }
            }
            else
            {
                _entries.Clear();
                LastLoadError = $"Integration grants are unreadable; no grants loaded. {mainError.Message}";
            }
        }

        _loaded = true;
        return Grants;
    }

    /// <summary>Finds a loaded grant by client id (ordinal).</summary>
    public IntegrationGrantEntry? Find(string clientId)
    {
        if (clientId is null)
        {
            return null;
        }

        foreach (var entry in _entries)
        {
            if (string.Equals(entry.ClientId, clientId, StringComparison.Ordinal))
            {
                return Clone(entry);
            }
        }

        return null;
    }

    /// <summary>
    /// Inserts or replaces a grant and saves atomically. On a write failure the in-memory
    /// mutation is rolled back (the previous entry is restored, or a new entry is removed),
    /// <see cref="LastSaveError"/> is set and false is returned, so memory never reports a
    /// grant that is not on disk.
    /// </summary>
    public bool TryUpsert(IntegrationGrantEntry entry, out string? error)
    {
        ArgumentNullException.ThrowIfNull(entry);
        error = null;

        var normalized = Normalize(entry);
        if (normalized is null)
        {
            error = "grant entry is invalid.";
            return false;
        }

        var index = _entries.FindIndex(item =>
            string.Equals(item.ClientId, normalized.ClientId, StringComparison.Ordinal));
        var previous = index >= 0 ? _entries[index] : null;
        if (index >= 0)
        {
            _entries[index] = normalized;
        }
        else
        {
            _entries.Add(normalized);
            _entries.Sort((left, right) => string.CompareOrdinal(left.ClientId, right.ClientId));
        }

        if (Save(out error))
        {
            return true;
        }

        // Roll back so a failed write never leaves an unsaved grant visible in memory.
        var added = _entries.FindIndex(item =>
            string.Equals(item.ClientId, normalized.ClientId, StringComparison.Ordinal));
        if (previous is not null)
        {
            if (added >= 0)
            {
                _entries[added] = previous;
            }
        }
        else if (added >= 0)
        {
            _entries.RemoveAt(added);
        }

        return false;
    }

    /// <summary>
    /// Persists the current in-memory grants without changing them (used to flush throttled
    /// <see cref="IntegrationGrantEntry.LastSeenUtc"/> updates). Returns false without writing
    /// when the store has not loaded yet. Updates <see cref="LastSaveError"/> on failure.
    /// </summary>
    public bool TrySave(out string? error)
    {
        if (!_loaded)
        {
            error = "grants are not loaded.";
            return false;
        }

        return Save(out error);
    }

    /// <summary>
    /// Removes a grant by client id and saves atomically. Returns true only when an entry was
    /// removed and the save succeeded; the in-memory removal is kept even when the save fails.
    /// </summary>
    public bool TryRevoke(string clientId, out string? error)
    {
        error = null;
        var index = _entries.FindIndex(item =>
            string.Equals(item.ClientId, clientId, StringComparison.Ordinal));
        if (index < 0)
        {
            error = "grant not found.";
            return false;
        }

        _entries.RemoveAt(index);
        return Save(out error);
    }

    /// <summary>Updates <see cref="IntegrationGrantEntry.LastSeenUtc"/> in memory only; never saved.</summary>
    public bool TouchLastSeen(string clientId, DateTimeOffset seenAtUtc)
    {
        var index = _entries.FindIndex(item =>
            string.Equals(item.ClientId, clientId, StringComparison.Ordinal));
        if (index < 0)
        {
            return false;
        }

        var existing = _entries[index];
        var seen = seenAtUtc.ToUniversalTime();
        if (existing.LastSeenUtc >= seen)
        {
            return false;
        }

        _entries[index] = existing with { LastSeenUtc = seen };
        return true;
    }

    private bool Save(out string? error)
    {
        error = null;
        var tempPath = FilePath + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(FilePath));
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var document = new GrantDocument
            {
                SchemaVersion = CurrentSchemaVersion,
                Grants = _entries.Select(entry => (GrantDto?)ToDto(entry)).ToList(),
            };
            var json = JsonSerializer.Serialize(document, JsonOptions);

            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
            {
                writer.Write(json);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            var backupPath = GetBackupPath(FilePath);
            if (File.Exists(FilePath) && ExistingMainIsValid())
            {
                File.Copy(FilePath, backupPath, overwrite: true);
            }

            File.Move(tempPath, FilePath, overwrite: true);
            LastSaveError = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
            LastSaveError = ex.Message;
            TryDelete(tempPath);
            return false;
        }
    }

    private bool ExistingMainIsValid()
    {
        try
        {
            _ = ParseStored(File.ReadAllText(FilePath));
            return true;
        }
        catch (Exception ex) when (IsStoreError(ex))
        {
            return false;
        }
    }

    private static List<IntegrationGrantEntry> ParseStored(string json)
    {
        var document = JsonSerializer.Deserialize<GrantDocument>(json, JsonOptions)
            ?? throw new InvalidDataException("Integration grants document is empty.");
        if (document.SchemaVersion != CurrentSchemaVersion)
        {
            throw new InvalidDataException(
                $"Unsupported integration grants schema version {document.SchemaVersion}; expected {CurrentSchemaVersion}.");
        }

        var entries = new List<IntegrationGrantEntry>();
        if (document.Grants is null)
        {
            return entries;
        }

        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var dto in document.Grants)
        {
            if (dto is null)
            {
                continue;
            }

            if (!IntegrationProtocol.IsValidClientId(dto.ClientId))
            {
                continue;
            }

            if (!seenIds.Add(dto.ClientId!))
            {
                throw new InvalidDataException($"Duplicate integration grant for client '{dto.ClientId}'.");
            }

            var capabilities = IntegrationCapabilities.Canonicalize(dto.Capabilities);
            if (capabilities.Count == 0)
            {
                continue;
            }

            var clientName = IntegrationProtocol.IsValidClientName(dto.ClientName)
                ? dto.ClientName!
                : dto.ClientId!;
            var approvedAt = (dto.ApprovedAtUtc ?? dto.LastSeenUtc ?? DateTimeOffset.UnixEpoch).ToUniversalTime();
            var lastSeen = (dto.LastSeenUtc ?? approvedAt).ToUniversalTime();
            if (lastSeen < approvedAt)
            {
                lastSeen = approvedAt;
            }

            entries.Add(new IntegrationGrantEntry(
                dto.ClientId!,
                clientName,
                capabilities,
                approvedAt,
                lastSeen,
                ParseIdentity(dto)));
        }

        entries.Sort((left, right) => string.CompareOrdinal(left.ClientId, right.ClientId));
        return entries;
    }

    private static IntegrationClientIdentity? ParseIdentity(GrantDto dto)
    {
        // Legacy documents carry no identity fields: the grant still loads (so the user can see
        // and revoke it) but never auto-approves until the client is approved again. Partial or
        // invalid identity fields are treated the same way, never as a reason to fail the load.
        if (dto.ExecutablePath is null && dto.ExecutableSha256 is null && dto.ExecutableSizeBytes is null)
        {
            return null;
        }

        if (dto.ExecutableSizeBytes is null)
        {
            return null;
        }

        return IntegrationClientIdentity.TryCreate(dto.ExecutablePath, dto.ExecutableSha256, dto.ExecutableSizeBytes.Value);
    }

    private static IntegrationGrantEntry? Normalize(IntegrationGrantEntry entry)
    {
        if (!IntegrationProtocol.IsValidClientId(entry.ClientId))
        {
            return null;
        }

        var capabilities = IntegrationCapabilities.Canonicalize(entry.Capabilities);
        if (capabilities.Count == 0)
        {
            return null;
        }

        var clientName = IntegrationProtocol.IsValidClientName(entry.ClientName)
            ? entry.ClientName
            : entry.ClientId;
        var approvedAt = entry.ApprovedAtUtc.ToUniversalTime();
        var lastSeen = entry.LastSeenUtc.ToUniversalTime();
        if (lastSeen < approvedAt)
        {
            lastSeen = approvedAt;
        }

        return new IntegrationGrantEntry(
            entry.ClientId,
            clientName,
            capabilities,
            approvedAt,
            lastSeen,
            entry.ClientIdentity);
    }

    private static GrantDto ToDto(IntegrationGrantEntry entry) => new()
    {
        ClientId = entry.ClientId,
        ClientName = entry.ClientName,
        Capabilities = entry.Capabilities.ToList(),
        ApprovedAtUtc = entry.ApprovedAtUtc,
        LastSeenUtc = entry.LastSeenUtc,
        ExecutablePath = entry.ClientIdentity?.ExecutablePath,
        ExecutableSha256 = entry.ClientIdentity?.ExecutableSha256,
        ExecutableSizeBytes = entry.ClientIdentity?.ExecutableSizeBytes,
    };

    private static IntegrationGrantEntry Clone(IntegrationGrantEntry entry) =>
        new(
            entry.ClientId,
            entry.ClientName,
            entry.Capabilities.ToArray(),
            entry.ApprovedAtUtc,
            entry.LastSeenUtc,
            entry.ClientIdentity);

    private static bool IsStoreError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException;

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        return new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };
    }

    private sealed class GrantDocument
    {
        public int SchemaVersion { get; set; }

        public List<GrantDto?>? Grants { get; set; }
    }

    private sealed class GrantDto
    {
        public string? ClientId { get; set; }

        public string? ClientName { get; set; }

        public List<string>? Capabilities { get; set; }

        public DateTimeOffset? ApprovedAtUtc { get; set; }

        public DateTimeOffset? LastSeenUtc { get; set; }

        public string? ExecutablePath { get; set; }

        public string? ExecutableSha256 { get; set; }

        public long? ExecutableSizeBytes { get; set; }
    }
}
