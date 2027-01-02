namespace Bread.Integrations.Protocol;

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Structural decode failure: protocol error code plus a short description.</summary>
/// <param name="Code">One of the <see cref="ErrorCodes"/> constants.</param>
/// <param name="Message">Human-readable description, capped for the wire.</param>
public sealed record IntegrationWireError(string Code, string Message);

/// <summary>
/// Encodes and decodes protocol v1 wire lines. One line is one compact JSON object in strict
/// UTF-8 without a BOM; the caller owns framing (newline delimiter) and size accounting.
/// Decoding fails closed: anything that is not a single well-formed envelope object with
/// <c>v == 1</c> and a known <c>type</c> is rejected with an <see cref="IntegrationWireError"/>.
/// </summary>
public static class IntegrationWireCodec
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
        MaxDepth = 16,
    };

    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    /// <summary>
    /// Serialises <paramref name="message"/> to one compact JSON line. Returns false when the
    /// message cannot be serialised (for example a non-finite control value) or when the
    /// encoded line would exceed <see cref="IntegrationProtocol.MaxLineBytes"/> UTF-8 bytes or
    /// contain a raw line break.
    /// </summary>
    public static bool TryEncode(IntegrationWireMessage message, out string line)
    {
        ArgumentNullException.ThrowIfNull(message);
        line = string.Empty;

        string json;
        try
        {
            json = JsonSerializer.Serialize(message, JsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException)
        {
            return false;
        }

        if (json.Contains('\n', StringComparison.Ordinal) || json.Contains('\r', StringComparison.Ordinal))
        {
            return false;
        }

        if (Encoding.UTF8.GetByteCount(json) > IntegrationProtocol.MaxLineBytes)
        {
            return false;
        }

        line = json;
        return true;
    }

    /// <summary>
    /// Decodes one wire line (terminator excluded) into <paramref name="message"/>.
    /// </summary>
    /// <returns>
    /// True when the line is a valid v1 envelope with a known message type. False otherwise,
    /// with <paramref name="error"/> describing the failure. For <c>unsupported-type</c> the
    /// decoded envelope is still returned in <paramref name="message"/> (with <c>Type</c> set)
    /// so the caller can answer with an <c>error</c> that echoes the request type.
    /// </returns>
    public static bool TryDecode(
        ReadOnlySpan<byte> lineBytes,
        out IntegrationWireMessage? message,
        out IntegrationWireError? error)
    {
        message = null;
        error = null;

        if (lineBytes.Length > IntegrationProtocol.MaxLineBytes)
        {
            error = new IntegrationWireError(
                ErrorCodes.FrameTooLarge,
                "line exceeds " + IntegrationProtocol.MaxLineBytes + " bytes.");
            return false;
        }

        if (lineBytes.Length == 0)
        {
            error = Invalid("empty line.");
            return false;
        }

        if (HasBom(lineBytes))
        {
            error = Invalid("UTF-8 BOM is not allowed.");
            return false;
        }

        string text;
        try
        {
            text = StrictUtf8.GetString(lineBytes);
        }
        catch (DecoderFallbackException)
        {
            error = Invalid("line is not valid UTF-8.");
            return false;
        }

        if (text.Contains('\n', StringComparison.Ordinal) || text.Contains('\r', StringComparison.Ordinal))
        {
            error = Invalid("line contains a line break.");
            return false;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text, DocumentOptions);
        }
        catch (JsonException)
        {
            error = Invalid("line is not a single JSON value.");
            return false;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                error = Invalid("envelope must be a JSON object.");
                return false;
            }

            // Duplicate names anywhere in the document (envelope, controls map, nested
            // objects or objects inside arrays) are rejected instead of letting the last win.
            if (TryFindDuplicateProperty(root, out var duplicateName))
            {
                error = Invalid("duplicate property '" + IntegrationProtocol.BoundErrorMessage(duplicateName) + "'.");
                return false;
            }

            int? version = null;
            string? type = null;

            foreach (var property in root.EnumerateObject())
            {
                if (string.Equals(property.Name, "v", StringComparison.Ordinal))
                {
                    if (property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt32(out var parsedVersion))
                    {
                        error = Invalid("field 'v' must be an integer.");
                        return false;
                    }

                    version = parsedVersion;
                }
                else if (string.Equals(property.Name, "type", StringComparison.Ordinal))
                {
                    if (property.Value.ValueKind != JsonValueKind.String)
                    {
                        error = Invalid("field 'type' must be a string.");
                        return false;
                    }

                    type = property.Value.GetString();
                }
            }

            if (version is null)
            {
                error = Invalid("field 'v' is required.");
                return false;
            }

            if (!IntegrationProtocol.IsValidProtocolVersion(version))
            {
                error = new IntegrationWireError(
                    ErrorCodes.ProtocolVersion,
                    "unsupported protocol version " + version.Value + "; expected " + IntegrationProtocol.ProtocolVersion + ".");
                return false;
            }

            if (string.IsNullOrEmpty(type))
            {
                error = Invalid("field 'type' is required.");
                return false;
            }

            IntegrationWireMessage? decoded;
            try
            {
                decoded = JsonSerializer.Deserialize<IntegrationWireMessage>(text, JsonOptions);
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException)
            {
                error = Invalid("field types do not match the envelope.");
                return false;
            }

            if (decoded is null)
            {
                error = Invalid("envelope is empty.");
                return false;
            }

            decoded.V = version;
            decoded.Type = type;

            if (!MessageTypes.IsKnown(type))
            {
                message = decoded;
                error = new IntegrationWireError(
                    ErrorCodes.UnsupportedType,
                    "unsupported message type '" + IntegrationProtocol.BoundErrorMessage(type) + "'.");
                return false;
            }

            message = decoded;
            return true;
        }
    }

    private static IntegrationWireError Invalid(string message) =>
        new(ErrorCodes.InvalidMessage, message);

    /// <summary>
    /// Walks every object in the parsed document (including objects nested in other objects
    /// and in arrays) and reports the first duplicate property name. Recursion is bounded by
    /// the document's <see cref="JsonDocumentOptions.MaxDepth"/> of 16.
    /// </summary>
    private static bool TryFindDuplicateProperty(JsonElement element, out string? duplicateName)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!seen.Add(property.Name))
                {
                    duplicateName = property.Name;
                    return true;
                }

                if (TryFindDuplicateProperty(property.Value, out duplicateName))
                {
                    return true;
                }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                if (TryFindDuplicateProperty(item, out duplicateName))
                {
                    return true;
                }
            }
        }

        duplicateName = null;
        return false;
    }

    private static bool HasBom(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return true;
        }

        if (bytes.Length >= 2 && ((bytes[0] == 0xFF && bytes[1] == 0xFE) || (bytes[0] == 0xFE && bytes[1] == 0xFF)))
        {
            return true;
        }

        return false;
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        return new JsonSerializerOptions
        {
            WriteIndented = false,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = false,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            AllowTrailingCommas = false,
            ReadCommentHandling = JsonCommentHandling.Disallow,
            MaxDepth = 16,
            NumberHandling = JsonNumberHandling.Strict,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip,
        };
    }
}
