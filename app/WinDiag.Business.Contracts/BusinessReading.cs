using System.Text.Json.Serialization;

namespace WinDiag.Business.Contracts;

/// <summary>Strict allowlist snapshot exported by the Windows collector to the business backend.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class BusinessReading
{
    /// <summary>Current supported contract schema version.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Contract schema version identifier.</summary>
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    /// <summary>Unique GUID identifying this reading.</summary>
    [JsonPropertyName("readingId")]
    public string ReadingId { get; init; } = "";

    /// <summary>UTC timestamp when the reading was captured.</summary>
    [JsonPropertyName("capturedAtUtc")]
    public DateTime CapturedAtUtc { get; init; }

    /// <summary>Version of the collector that produced this reading.</summary>
    [JsonPropertyName("collectorVersion")]
    public string CollectorVersion { get; init; } = "";

    /// <summary>Version of the diagnostic rule set applied.</summary>
    [JsonPropertyName("ruleVersion")]
    public string RuleVersion { get; init; } = "";

    /// <summary>Usage profile (<c>work</c> or <c>gaming</c>).</summary>
    [JsonPropertyName("profile")]
    public string Profile { get; init; } = "work";

    /// <summary>Capture mode (<c>point_in_time</c> or <c>session</c>).</summary>
    [JsonPropertyName("readingKind")]
    public string ReadingKind { get; init; } = "point_in_time";

    /// <summary>Total reading duration in seconds.</summary>
    [JsonPropertyName("durationSec")]
    public int DurationSec { get; init; }

    /// <summary>Sampling interval in seconds for session readings.</summary>
    [JsonPropertyName("samplePeriodSec")]
    public int? SamplePeriodSec { get; init; }

    /// <summary>Count of valid samples collected.</summary>
    [JsonPropertyName("validSamples")]
    public int ValidSamples { get; init; }

    /// <summary>Whether the reading is incomplete or degraded.</summary>
    [JsonPropertyName("isPartial")]
    public bool IsPartial { get; init; }

    /// <summary>Machine-readable reasons explaining partial collection.</summary>
    [JsonPropertyName("partialReasons")]
    public IReadOnlyList<string> PartialReasons { get; init; } = Array.Empty<string>();

    /// <summary>Minimal hardware and OS context.</summary>
    [JsonPropertyName("hardware")]
    public BusinessHardwareSummary? Hardware { get; init; }

    /// <summary>Memory capacity and pressure summary.</summary>
    [JsonPropertyName("memory")]
    public BusinessMemorySummary Memory { get; init; } = new();

    /// <summary>Per-drive health and capacity summaries.</summary>
    [JsonPropertyName("storage")]
    public IReadOnlyList<BusinessStorageItem> Storage { get; init; } = Array.Empty<BusinessStorageItem>();

    /// <summary>Print spooler and queue counts without document or printer names.</summary>
    [JsonPropertyName("printing")]
    public BusinessPrintingSummary? Printing { get; init; }

    /// <summary>Sanitized system stability event references without raw messages or paths.</summary>
    [JsonPropertyName("stabilityEvents")]
    public IReadOnlyList<BusinessStabilityEvent> StabilityEvents { get; init; } = Array.Empty<BusinessStabilityEvent>();
}

/// <summary>Minimal hardware and operating system summary for a reading.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class BusinessHardwareSummary
{
    /// <summary>Processor model name.</summary>
    [JsonPropertyName("cpuModel")]
    public string? CpuModel { get; init; }

    /// <summary>Operating system caption string.</summary>
    [JsonPropertyName("osCaption")]
    public string? OsCaption { get; init; }

    /// <summary>Operating system build number.</summary>
    [JsonPropertyName("osBuild")]
    public int? OsBuild { get; init; }

    /// <summary>Whether the device chassis is a laptop.</summary>
    [JsonPropertyName("isLaptop")]
    public bool IsLaptop { get; init; }

    /// <summary>Whether a system reboot is pending.</summary>
    [JsonPropertyName("rebootPending")]
    public bool? RebootPending { get; init; }
}

/// <summary>Memory topology and utilization pressure metrics.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class BusinessMemorySummary
{
    /// <summary>Total installed physical memory in MiB.</summary>
    [JsonPropertyName("installedMiB")]
    public long? InstalledMiB { get; init; }

    /// <summary>Number of populated memory slots.</summary>
    [JsonPropertyName("slotsUsed")]
    public int? SlotsUsed { get; init; }

    /// <summary>Total number of physical memory slots.</summary>
    [JsonPropertyName("slotsTotal")]
    public int? SlotsTotal { get; init; }

    /// <summary>Maximum supported memory capacity in GB.</summary>
    [JsonPropertyName("maxCapacityGB")]
    public int? MaxCapacityGB { get; init; }

    /// <summary>Physical memory module form factor.</summary>
    [JsonPropertyName("formFactor")]
    public string? FormFactor { get; init; }

    /// <summary>Current percentage of available memory.</summary>
    [JsonPropertyName("availablePct")]
    public double? AvailablePct { get; init; }

    /// <summary>Median percentage of available memory over a session.</summary>
    [JsonPropertyName("availableMedianPct")]
    public double? AvailableMedianPct { get; init; }

    /// <summary>Number of sampling windows observed in low-memory state.</summary>
    [JsonPropertyName("lowMemoryWindows")]
    public int? LowMemoryWindows { get; init; }

    /// <summary>Count of slowdown markers coinciding with low-memory windows.</summary>
    [JsonPropertyName("slowdownMarkersDuringLowMemory")]
    public int? SlowdownMarkersDuringLowMemory { get; init; }
}

/// <summary>Health and free-space metrics for a single storage device.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class BusinessStorageItem
{
    /// <summary>Anonymous component reference identifier for the drive.</summary>
    [JsonPropertyName("componentRef")]
    public string ComponentRef { get; init; } = "";

    /// <summary>Media classification (<c>nvme</c>, <c>ssd</c>, <c>hdd</c>, or <c>unknown</c>).</summary>
    [JsonPropertyName("mediaType")]
    public string MediaType { get; init; } = "unknown";

    /// <summary>Drive health status (<c>healthy</c>, <c>warning</c>, <c>unhealthy</c>, or <c>unknown</c>).</summary>
    [JsonPropertyName("health")]
    public string Health { get; init; } = "unknown";

    /// <summary>Reallocated sector count from SMART telemetry.</summary>
    [JsonPropertyName("reallocatedCount")]
    public long? ReallocatedCount { get; init; }

    /// <summary>Current pending sector count from SMART telemetry.</summary>
    [JsonPropertyName("pendingCount")]
    public long? PendingCount { get; init; }

    /// <summary>Uncorrectable error/sector count from SMART telemetry.</summary>
    [JsonPropertyName("uncorrectableCount")]
    public long? UncorrectableCount { get; init; }

    /// <summary>Percentage of free space remaining on the associated volume.</summary>
    [JsonPropertyName("freePct")]
    public double? FreePct { get; init; }
}

/// <summary>Aggregate print spooler and queue counters without sensitive names.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class BusinessPrintingSummary
{
    /// <summary>Whether the print spooler service is running.</summary>
    [JsonPropertyName("spoolerRunning")]
    public bool? SpoolerRunning { get; init; }

    /// <summary>Total number of configured printers.</summary>
    [JsonPropertyName("printerCount")]
    public int PrinterCount { get; init; }

    /// <summary>Number of printers currently offline.</summary>
    [JsonPropertyName("offlineCount")]
    public int OfflineCount { get; init; }

    /// <summary>Number of printers currently in an error state.</summary>
    [JsonPropertyName("errorCount")]
    public int ErrorCount { get; init; }

    /// <summary>Total queued print jobs across all printers.</summary>
    [JsonPropertyName("totalJobs")]
    public int TotalJobs { get; init; }

    /// <summary>Number of queued print jobs classified as stuck.</summary>
    [JsonPropertyName("stuckJobs")]
    public int StuckJobs { get; init; }
}

/// <summary>Sanitized Windows stability event metadata without raw messages or paths.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class BusinessStabilityEvent
{
    /// <summary>Event log provider name.</summary>
    [JsonPropertyName("provider")]
    public string Provider { get; init; } = "";

    /// <summary>Numeric Windows event identifier.</summary>
    [JsonPropertyName("eventId")]
    public int EventId { get; init; }

    /// <summary>UTC timestamp when the event was recorded.</summary>
    [JsonPropertyName("recordedAtUtc")]
    public DateTime RecordedAtUtc { get; init; }

    /// <summary>Bugcheck stop code when applicable.</summary>
    [JsonPropertyName("stopCode")]
    public string? StopCode { get; init; }
}
