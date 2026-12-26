using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WinDiag.Business.Contracts;

/// <summary>Exception thrown when a business reading contract payload fails parsing or validation.</summary>
public sealed class BusinessContractException : Exception
{
    /// <summary>Machine-readable contract error code.</summary>
    public string ErrorCode { get; }

    /// <summary>Initializes a contract exception with an error code and message.</summary>
    /// <param name="errorCode">Machine-readable error code.</param>
    /// <param name="message">Human-readable failure description.</param>
    public BusinessContractException(string errorCode, string message)
        : base(message)
    {
        ErrorCode = errorCode;
    }

    /// <summary>Initializes a contract exception with an error code, message, and inner exception.</summary>
    /// <param name="errorCode">Machine-readable error code.</param>
    /// <param name="message">Human-readable failure description.</param>
    /// <param name="inner">Underlying exception cause.</param>
    public BusinessContractException(string errorCode, string message, Exception? inner)
        : base(message, inner)
    {
        ErrorCode = errorCode;
    }
}

/// <summary>Strict serializer and validator for <see cref="BusinessReading"/> contract payloads.</summary>
public static class BusinessReadingSerializer
{
    /// <summary>Allowed storage health values defined by the contract.</summary>
    private static readonly HashSet<string> ValidHealthValues = new(StringComparer.Ordinal)
    {
        "healthy", "warning", "unhealthy", "unknown",
    };

    /// <summary>Allowed storage media type values defined by the contract.</summary>
    private static readonly HashSet<string> ValidMediaTypes = new(StringComparer.Ordinal)
    {
        "nvme", "ssd", "hdd", "unknown",
    };

    /// <summary>Shared strict JSON serializer options.</summary>
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new UtcDateTimeConverter() },
    };

    /// <summary>Serializes a <see cref="BusinessReading"/> using strict indented JSON with UTC timestamps.</summary>
    /// <param name="reading">Reading instance to serialize.</param>
    /// <returns>Indented JSON string representation.</returns>
    public static string Serialize(BusinessReading reading)
    {
        ArgumentNullException.ThrowIfNull(reading);
        return JsonSerializer.Serialize(reading, SerializerOptions);
    }

    /// <summary>Deserializes and strictly validates a <see cref="BusinessReading"/> JSON payload.</summary>
    /// <param name="json">Raw JSON payload string.</param>
    /// <returns>Validated <see cref="BusinessReading"/> instance.</returns>
    public static BusinessReading DeserializeAndValidate(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new BusinessContractException("invalid_json", "Payload JSON is null or empty.");

        ValidateSchemaVersion(json);

        BusinessReading? reading;
        try
        {
            reading = JsonSerializer.Deserialize<BusinessReading>(json, SerializerOptions);
        }
        catch (JsonException ex)
        {
            var code = IsUnmappedFieldError(ex) ? "unknown_field" : "invalid_json";
            throw new BusinessContractException(code, ex.Message, ex);
        }

        if (reading is null)
            throw new BusinessContractException("invalid_field", "Reading payload deserialized to null.");

        ValidateInvariants(reading);
        return reading;
    }

    /// <summary>Pre-checks root object structure and schema version before strict deserialization.</summary>
    /// <param name="json">Raw JSON payload string.</param>
    private static void ValidateSchemaVersion(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                throw new BusinessContractException("invalid_json", "Root JSON element must be an object.");

            if (!doc.RootElement.TryGetProperty("schemaVersion", out var versionProp)
                || versionProp.ValueKind != JsonValueKind.Number
                || !versionProp.TryGetInt32(out var version)
                || version != BusinessReading.CurrentSchemaVersion)
            {
                throw new BusinessContractException(
                    "unsupported_schema_version",
                    $"Unsupported or missing schemaVersion; expected {BusinessReading.CurrentSchemaVersion}.");
            }
        }
        catch (JsonException ex)
        {
            throw new BusinessContractException("invalid_json", ex.Message, ex);
        }
    }

    /// <summary>Checks whether a <see cref="JsonException"/> represents an unmapped JSON property error.</summary>
    /// <param name="ex">Exception raised by <see cref="JsonSerializer"/>.</param>
    /// <returns><c>true</c> if the error was caused by an unknown/unmapped field.</returns>
    private static bool IsUnmappedFieldError(JsonException ex) =>
        ex.Message.Contains("could not be mapped", StringComparison.OrdinalIgnoreCase)
        || ex.Message.Contains("unmapped", StringComparison.OrdinalIgnoreCase);

    /// <summary>Validates required fields, ranges, and allowlisted enum values on a reading.</summary>
    /// <param name="reading">Deserialized reading instance.</param>
    private static void ValidateInvariants(BusinessReading reading)
    {
        if (!Guid.TryParse(reading.ReadingId, out _))
            throw new BusinessContractException("invalid_field", "readingId must be a valid GUID.");

        if (reading.CapturedAtUtc == default)
            throw new BusinessContractException("invalid_field", "capturedAtUtc must be a non-default UTC timestamp.");

        if (reading.Profile is not ("work" or "gaming"))
            throw new BusinessContractException("invalid_field", $"Invalid profile '{reading.Profile}'; expected 'work' or 'gaming'.");

        if (reading.ReadingKind is not ("point_in_time" or "session"))
            throw new BusinessContractException("invalid_field", $"Invalid readingKind '{reading.ReadingKind}'; expected 'point_in_time' or 'session'.");

        if (reading.DurationSec < 0)
            throw new BusinessContractException("invalid_field", "durationSec must be non-negative.");

        if (reading.ValidSamples < 0)
            throw new BusinessContractException("invalid_field", "validSamples must be non-negative.");

        if (reading.Memory is null)
            throw new BusinessContractException("invalid_field", "memory summary must not be null.");

        if (reading.Storage is null)
            throw new BusinessContractException("invalid_field", "storage list must not be null.");

        foreach (var item in reading.Storage)
        {
            if (item is null)
                throw new BusinessContractException("invalid_field", "storage entries must not be null.");

            if (!ValidHealthValues.Contains(item.Health))
                throw new BusinessContractException("invalid_field", $"Invalid storage health '{item.Health}'.");

            if (!ValidMediaTypes.Contains(item.MediaType))
                throw new BusinessContractException("invalid_field", $"Invalid storage mediaType '{item.MediaType}'.");
        }
    }

    /// <summary>Serializes and parses <see cref="DateTime"/> values as invariant ISO-8601 UTC timestamps.</summary>
    private sealed class UtcDateTimeConverter : JsonConverter<DateTime>
    {
        /// <summary>Reads an ISO-8601 timestamp normalized to UTC.</summary>
        /// <param name="reader">JSON reader positioned at the timestamp string.</param>
        /// <param name="typeToConvert">Target type being converted.</param>
        /// <param name="options">Serializer options.</param>
        /// <returns>Parsed UTC <see cref="DateTime"/> value.</returns>
        public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.String)
                throw new JsonException("Timestamp must be an ISO-8601 string.");

            var raw = reader.GetString();
            if (!DateTime.TryParse(
                    raw,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
                    out var parsed))
            {
                throw new JsonException($"Invalid ISO-8601 timestamp '{raw}'.");
            }

            return parsed;
        }

        /// <summary>Writes a <see cref="DateTime"/> value as an invariant ISO-8601 UTC string ending in <c>Z</c>.</summary>
        /// <param name="writer">JSON writer target.</param>
        /// <param name="value">Timestamp value to write.</param>
        /// <param name="options">Serializer options.</param>
        public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
        {
            var utc = value.Kind switch
            {
                DateTimeKind.Utc => value,
                DateTimeKind.Local => value.ToUniversalTime(),
                _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
            };
            writer.WriteStringValue(utc.ToString("O", CultureInfo.InvariantCulture));
        }
    }
}
