using System.Globalization;
using WinDiag.Business.Contracts;
using WinDiag.Core.Live;
using WinDiag.Core.Model;

namespace WinDiag.Core.Report;

/// <summary>Builds strict-allowlist, PII-free <see cref="BusinessReading"/> summaries from scan facts and optional sessions.</summary>
public static class BusinessSummaryBuilder
{
    /// <summary>Minimum valid samples required before a session reading is considered complete.</summary>
    private const int MinCompleteSessionSamples = 24;

    /// <summary>Builds a <see cref="BusinessReading"/> without mutating <paramref name="facts"/> or writing files.</summary>
    /// <param name="facts">Collected system facts.</param>
    /// <param name="session">Optional capture session for session-based readings.</param>
    /// <param name="readingId">Optional fixed reading identifier; a new GUID is generated when null.</param>
    /// <param name="capturedAtUtc">Optional capture timestamp; converted to UTC, defaulting to <see cref="DateTime.UtcNow"/>.</param>
    /// <returns>Allowlisted business reading summary.</returns>
    public static BusinessReading Build(
        SystemFacts facts,
        CaptureSession? session = null,
        Guid? readingId = null,
        DateTime? capturedAtUtc = null)
    {
        ArgumentNullException.ThrowIfNull(facts);

        var id = (readingId ?? Guid.NewGuid()).ToString("D");
        var timestamp = (capturedAtUtc ?? DateTime.UtcNow).ToUniversalTime();
        var isWork = facts.Profile == UsageProfile.Work;
        var profile = isWork ? "work" : "gaming";
        if (session is not null)
        {
            if (string.Equals(session.Profile, "work", StringComparison.OrdinalIgnoreCase)) profile = "work";
            else if (string.Equals(session.Profile, "gaming", StringComparison.OrdinalIgnoreCase)) profile = "gaming";
        }
        var ruleVersion = profile == "work" ? "work-1" : "gaming-1";

        var reasons = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        lock (facts.PartialReasons)
        {
            foreach (var reason in facts.PartialReasons)
            {
                if (!string.IsNullOrWhiteSpace(reason))
                    reasons.Add(reason.Trim());
            }
        }
        if (!facts.IsAdmin) reasons.Add("not_admin");
        if (facts.RamGB <= 0 && facts.RamInstalledMiB is null) reasons.Add("memory_unavailable");

        var installedMiB = facts.RamInstalledMiB
            ?? (facts.RamInstalledGB > 0 ? (long)Math.Round(facts.RamInstalledGB * 1024d) : null);

        string readingKind;
        int durationSec;
        int? samplePeriodSec;
        int validSamples;
        double? availablePct;
        double? availableMedianPct;
        int? lowMemoryWindows;
        int? slowdownMarkersDuringLowMemory;

        if (session is null)
        {
            readingKind = "point_in_time";
            durationSec = 0;
            samplePeriodSec = null;
            validSamples = 1;
            availablePct = facts.RamGB > 0 ? Math.Round(facts.AvailPct, 1) : null;
            availableMedianPct = null;
            lowMemoryWindows = null;
            slowdownMarkersDuringLowMemory = null;
        }
        else
        {
            var rep = WorkSessionAnalyzer.Analyze(session);
            readingKind = "session";
            durationSec = Math.Max(0, (int)Math.Round(session.DurationMs / 1000d));
            samplePeriodSec = session.IntervalMs > 0 ? Math.Max(1, (int)Math.Round(session.IntervalMs / 1000d)) : null;
            validSamples = Math.Max(0, rep.ValidSamples);
            availablePct = null;
            availableMedianPct = rep.MedianAvailableMemoryPct is { } median ? Math.Round(median, 1) : null;
            var lowMarkerCount = rep.MarkerReports.Count(x => x.LowMemoryAlert);
            lowMemoryWindows = lowMarkerCount + (rep.MarkerReports.Count == 0 && rep.UniqueSecondsBelowLowMemory >= 20 ? 1 : 0);
            slowdownMarkersDuringLowMemory = lowMarkerCount;

            if (rep.ValidSamples < MinCompleteSessionSamples)
                reasons.Add("session_incomplete");
        }

        var partialReasons = reasons.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();

        var hardware = new BusinessHardwareSummary
        {
            CpuModel = NullIfBlank(facts.CpuName),
            OsCaption = NullIfBlank(facts.OsCaption),
            OsBuild = facts.OsBuild > 0 ? facts.OsBuild : null,
            IsLaptop = facts.IsLaptop,
            RebootPending = facts.RebootPending,
        };

        var memory = new BusinessMemorySummary
        {
            InstalledMiB = installedMiB,
            SlotsUsed = facts.RamModules > 0 ? facts.RamModules : null,
            SlotsTotal = facts.RamSlotsTotal,
            MaxCapacityGB = facts.RamMaxCapacityGB,
            FormFactor = NullIfBlank(facts.RamFormFactor),
            AvailablePct = availablePct,
            AvailableMedianPct = availableMedianPct,
            LowMemoryWindows = lowMemoryWindows,
            SlowdownMarkersDuringLowMemory = slowdownMarkersDuringLowMemory,
        };

        var storage = facts.Disks
            .Select(d => new BusinessStorageItem
            {
                ComponentRef = d.ComponentRef,
                MediaType = d.MediaType,
                Health = d.Health,
                ReallocatedCount = d.ReallocatedCount,
                PendingCount = d.PendingCount,
                UncorrectableCount = d.UncorrectableCount,
                FreePct = d.FreePct is { } freePct ? Math.Round(freePct, 1) : null,
            })
            .ToList();

        BusinessPrintingSummary? printing = facts.SpoolerRunning is not null || facts.Printers.Count > 0
            ? new BusinessPrintingSummary
            {
                SpoolerRunning = facts.SpoolerRunning,
                PrinterCount = facts.Printers.Count,
                OfflineCount = facts.Printers.Count(p => p.Offline),
                ErrorCount = facts.Printers.Count(p => p.HasError),
                TotalJobs = facts.Printers.Sum(p => p.JobCount),
                StuckJobs = facts.Printers.Sum(p => p.StuckJobs),
            }
            : null;

        var stabilityEvents = facts.ReviewedStabilityEvents
            .Select(e => new BusinessStabilityEvent
            {
                Provider = e.Provider,
                EventId = e.EventId,
                RecordedAtUtc = e.RecordedAtUtc.ToUniversalTime(),
                StopCode = NullIfBlank(e.StopCode),
            })
            .ToList();

        return new BusinessReading
        {
            SchemaVersion = BusinessReading.CurrentSchemaVersion,
            ReadingId = id,
            CapturedAtUtc = timestamp,
            CollectorVersion = AppInfo.Version,
            RuleVersion = ruleVersion,
            Profile = profile,
            ReadingKind = readingKind,
            DurationSec = durationSec,
            SamplePeriodSec = samplePeriodSec,
            ValidSamples = validSamples,
            IsPartial = partialReasons.Count > 0,
            PartialReasons = partialReasons,
            Hardware = hardware,
            Memory = memory,
            Storage = storage,
            Printing = printing,
            StabilityEvents = stabilityEvents,
        };
    }

    /// <summary>Builds and serializes a <see cref="BusinessReading"/> as strict indented JSON.</summary>
    /// <param name="facts">Collected system facts.</param>
    /// <param name="session">Optional capture session for session-based readings.</param>
    /// <param name="readingId">Optional fixed reading identifier; a new GUID is generated when null.</param>
    /// <param name="capturedAtUtc">Optional capture timestamp; converted to UTC, defaulting to <see cref="DateTime.UtcNow"/>.</param>
    /// <returns>Validated strict JSON string.</returns>
    public static string BuildJson(
        SystemFacts facts,
        CaptureSession? session = null,
        Guid? readingId = null,
        DateTime? capturedAtUtc = null)
        => BusinessReadingSerializer.Serialize(Build(facts, session, readingId, capturedAtUtc));

    /// <summary>Returns the default filename for an exported business JSON summary.</summary>
    /// <param name="now">Optional local timestamp; defaults to <see cref="DateTime.Now"/>.</param>
    /// <returns>Filename formatted as <c>WinDiag-Business-yyyyMMdd-HHmm.json</c>.</returns>
    public static string DefaultFileName(DateTime? now = null)
        => $"WinDiag-Business-{(now ?? DateTime.Now).ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture)}.json";

    /// <summary>Returns localized descriptions of field groups included in the business summary.</summary>
    /// <returns>Read-only list of included field group labels.</returns>
    public static IReadOnlyList<string> IncludedFieldGroups() =>
    [
        Loc.T("Hardware básico (modelo da CPU, Windows/build, notebook, reinício pendente)", "Basic hardware (CPU model, Windows/build, laptop flag, pending reboot)"),
        Loc.T("Memória RAM (capacidade, slots, limite da placa, formato e pressão)", "RAM memory (capacity, slots, board limit, form factor, and pressure)"),
        Loc.T("Discos por referência opaca (tipo, saúde, contagens S.M.A.R.T. e espaço livre %)", "Disks by opaque ref (media type, health, S.M.A.R.T. counts, and free space %)"),
        Loc.T("Impressão apenas em contagens/estados (spooler, offline, erro, fila)", "Printing counts/states only (spooler, offline, error, queue)"),
        Loc.T("Eventos revisados de estabilidade (provedor, ID, data UTC e stop code)", "Reviewed stability events (provider, ID, UTC timestamp, and stop code)"),
    ];

    /// <summary>Returns localized descriptions of sensitive field groups excluded from the business summary.</summary>
    /// <returns>Read-only list of excluded field group labels.</returns>
    public static IReadOnlyList<string> ExcludedFieldGroups() =>
    [
        Loc.T("Nome de usuário do Windows", "Windows username"),
        Loc.T("Números de série brutos", "Raw serial numbers"),
        Loc.T("Endereços MAC e IP", "MAC and IP addresses"),
        Loc.T("Nomes de impressoras, documentos ou pacientes", "Printer, document, or patient names"),
        Loc.T("URLs e títulos de janela", "URLs and window titles"),
        Loc.T("Mensagens brutas de eventos", "Raw event messages"),
        Loc.T("Caminhos de arquivo e dumps de memória", "File paths and memory dumps"),
    ];

    /// <summary>Trims <paramref name="value"/> or returns null when it is empty or whitespace.</summary>
    /// <param name="value">Input string value.</param>
    /// <returns>Trimmed string or null.</returns>
    private static string? NullIfBlank(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
