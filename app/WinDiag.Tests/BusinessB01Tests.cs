using System.Text.Json;
using System.Text.Json.Nodes;
using WinDiag.Business.Contracts;
using WinDiag.Core;
using WinDiag.Core.Live;
using WinDiag.Core.Model;
using WinDiag.Core.Report;

namespace WinDiag.Tests;

/// <summary>Testes dos critérios de aceitação Business B01: contrato estrito, privacidade, invariância de idioma e sessões.</summary>
[Collection("Loc")]
public class BusinessB01Tests
{
    private static readonly Guid FixedReadingId = new("11111111-2222-3333-4444-555555555555");
    private static readonly DateTime FixedCapturedUtc = new(2026, 12, 25, 14, 30, 45, DateTimeKind.Utc);
    private static readonly DateTime FixedEventUtc = new(2026, 12, 24, 9, 15, 0, DateTimeKind.Utc);

    private static readonly string[] ForbiddenTokens =
    {
        "maria.silva",
        "FARMACIA",
        "12345678900",
        "Receita",
        "HP_Balcao",
        "WD-WCC4N1234567",
    };

    private static SystemFacts CreateCompleteAdminFacts() => new()
    {
        IsAdmin = true,
        Profile = UsageProfile.Work,
        CpuName = "Intel Core i5-12400",
        OsCaption = "Microsoft Windows 11 Pro",
        OsBuild = 26100,
        IsLaptop = false,
        RebootPending = false,
        RamGB = 15.8,
        RamInstalledGB = 16.0,
        RamInstalledMiB = 16384,
        RamModules = 2,
        RamSlotsTotal = 4,
        RamMaxCapacityGB = 128,
        RamFormFactor = "DIMM",
        AvailPct = 13.7,
        SpoolerRunning = true,
        Printers =
        {
            new PrinterInfo { Name = "Office Printer", Offline = false, HasError = false, JobCount = 1, StuckJobs = 0 },
            new PrinterInfo { Name = "Backup Printer", Offline = true, HasError = true, JobCount = 3, StuckJobs = 2 },
        },
        Disks =
        {
            new DiskFact(0, "disk-0123456789ab", "nvme", "healthy", 0, 0, 0, 55.4),
            new DiskFact(1, "disk-fedcba987654", "hdd", "warning", 7, 2, 1, 18.2),
        },
        ReviewedStabilityEvents =
        {
            new StabilityEventFact("Microsoft-Windows-WER-SystemErrorReporting", 1001, FixedEventUtc, "0x000001CA"),
        },
    };

    private static CaptureSession CreateWorkSession(int totalSeconds, Func<int, double?> ramPctAt, params long[] markerOffsetsMs)
    {
        var session = new CaptureSession
        {
            Profile = "work",
            StartedAtUtc = new DateTime(2026, 12, 25, 13, 0, 0, DateTimeKind.Utc),
            IntervalMs = 1000,
            DurationMs = totalSeconds * 1000L,
            LogicalProcessors = 12,
            TotalVisibleMemoryMiB = 16180,
            HardwareFingerprint = "hw-b01-test",
        };

        foreach (var offset in markerOffsetsMs)
            session.Markers.Add(new CaptureMarker { OffsetMs = offset, Kind = "slowdown" });

        for (int sec = 0; sec < totalSeconds; sec++)
        {
            var pct = ramPctAt(sec);
            session.Samples.Add(new CaptureSample
            {
                Second = sec + 1,
                OffsetMs = sec * 1000L,
                CpuPct = 30.0,
                HardFaultsPerSec = 25.0,
                PageFileUsagePct = 15.0,
                AvailableMemoryPct = pct,
                RamAvailGB = pct.HasValue ? Math.Round(16.0 * pct.Value / 100.0, 2) : null,
                DiskReadLatencyMs = 8.0,
            });
        }

        return session;
    }

    private static string MutateJson(string json, Action<JsonObject> mutate)
    {
        var root = JsonNode.Parse(json)!.AsObject();
        mutate(root);
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    [Fact]
    public void StandardUser_MissingRamAndSmart_SetsPartialAndNotAdminWithNulls()
    {
        var facts = new SystemFacts
        {
            IsAdmin = false,
            Profile = UsageProfile.Work,
            OsCaption = "Microsoft Windows 11 Pro",
            OsBuild = 26100,
            RamGB = 0,
            RamInstalledGB = 0,
            RamInstalledMiB = null,
            RamModules = 0,
            RamSlotsTotal = null,
            RamMaxCapacityGB = null,
            RamFormFactor = null,
            Disks =
            {
                new DiskFact(0, "disk-0", "ssd", "unknown", null, null, null, 42.5),
            },
        };
        facts.AddPartialReason("smart_unavailable");

        var reading = BusinessSummaryBuilder.Build(facts, readingId: FixedReadingId, capturedAtUtc: FixedCapturedUtc);

        Assert.True(reading.IsPartial);
        Assert.Contains("not_admin", reading.PartialReasons);
        Assert.Contains("memory_unavailable", reading.PartialReasons);
        Assert.Contains("smart_unavailable", reading.PartialReasons);

        Assert.Null(reading.Memory.InstalledMiB);
        Assert.Null(reading.Memory.SlotsUsed);
        Assert.Null(reading.Memory.SlotsTotal);
        Assert.Null(reading.Memory.MaxCapacityGB);
        Assert.Null(reading.Memory.FormFactor);
        Assert.Null(reading.Memory.AvailablePct);
        Assert.Null(reading.Memory.AvailableMedianPct);
        Assert.Null(reading.Memory.LowMemoryWindows);
        Assert.Null(reading.Memory.SlowdownMarkersDuringLowMemory);

        var disk = Assert.Single(reading.Storage);
        Assert.Null(disk.ReallocatedCount);
        Assert.Null(disk.PendingCount);
        Assert.Null(disk.UncorrectableCount);
        Assert.Equal(42.5, disk.FreePct);
    }

    [Fact]
    public void Admin_CompleteFacts_IsNotPartialWithPopulatedFields()
    {
        var facts = CreateCompleteAdminFacts();

        var reading = BusinessSummaryBuilder.Build(facts, readingId: FixedReadingId, capturedAtUtc: FixedCapturedUtc);

        Assert.False(reading.IsPartial);
        Assert.Empty(reading.PartialReasons);
        Assert.NotNull(reading.Hardware);
        Assert.Equal("Intel Core i5-12400", reading.Hardware.CpuModel);
        Assert.Equal("Microsoft Windows 11 Pro", reading.Hardware.OsCaption);
        Assert.Equal(26100, reading.Hardware.OsBuild);
        Assert.Equal(16384, reading.Memory.InstalledMiB);
        Assert.Equal(2, reading.Memory.SlotsUsed);
        Assert.Equal(4, reading.Memory.SlotsTotal);
        Assert.Equal(128, reading.Memory.MaxCapacityGB);
        Assert.Equal("DIMM", reading.Memory.FormFactor);
        Assert.Equal(13.7, reading.Memory.AvailablePct);
        Assert.Equal(2, reading.Storage.Count);
        Assert.NotNull(reading.Printing);
        Assert.Single(reading.StabilityEvents);
    }

    [Fact]
    public void BuildJson_AndFieldGroups_NeverLeakPiiOrPatientData()
    {
        var facts = CreateCompleteAdminFacts();
        facts.SessionUserName = @"FARMACIA\maria.silva";
        facts.Printers.Clear();
        facts.Printers.Add(new PrinterInfo
        {
            Name = "HP_Balcao_Joao_CPF_12345678900_Receita.pdf",
            Offline = true,
            HasError = false,
            JobCount = 2,
            StuckJobs = 1,
        });
        facts.Disks.Clear();
        facts.Disks.Add(new DiskFact(0, "disk-0123456789ab", "nvme", "healthy", 0, 0, 0, 55.4));
        facts.StartupItems.Add(new StartupItem
        {
            Name = "Scanner",
            Command = @"C:\Users\maria.silva\AppData\Local\WD-WCC4N1234567\Receita.exe",
            Location = "HKCU Run",
            Enabled = true,
        });
        facts.Bloat.Add(new BloatItem
        {
            Name = "HP_Balcao_Helper_12345678900",
            Publisher = "FARMACIA",
            Reason = "Synthetic sentinel",
            Verdict = BloatVerdict.Optional,
        });

        var json = BusinessSummaryBuilder.BuildJson(facts, readingId: FixedReadingId, capturedAtUtc: FixedCapturedUtc);
        foreach (var token in ForbiddenTokens)
            Assert.DoesNotContain(token, json, StringComparison.OrdinalIgnoreCase);

        Assert.Contains("\"componentRef\": \"disk-0123456789ab\"", json, StringComparison.Ordinal);
        Assert.Contains("\"printerCount\": 1", json, StringComparison.Ordinal);
        Assert.Contains("\"stuckJobs\": 1", json, StringComparison.Ordinal);

        var prevLang = Loc.Language;
        try
        {
            Loc.Set("pt-BR");
            var ptIncluded = BusinessSummaryBuilder.IncludedFieldGroups();
            var ptExcluded = BusinessSummaryBuilder.ExcludedFieldGroups();
            Assert.NotEmpty(ptIncluded);
            Assert.NotEmpty(ptExcluded);
            foreach (var token in ForbiddenTokens)
            {
                Assert.DoesNotContain(ptIncluded, x => x.Contains(token, StringComparison.OrdinalIgnoreCase));
                Assert.DoesNotContain(ptExcluded, x => x.Contains(token, StringComparison.OrdinalIgnoreCase));
            }

            Loc.Set("en");
            var enIncluded = BusinessSummaryBuilder.IncludedFieldGroups();
            var enExcluded = BusinessSummaryBuilder.ExcludedFieldGroups();
            Assert.NotEmpty(enIncluded);
            Assert.NotEmpty(enExcluded);
            Assert.NotEqual(ptIncluded, enIncluded);
            Assert.NotEqual(ptExcluded, enExcluded);
            foreach (var token in ForbiddenTokens)
            {
                Assert.DoesNotContain(enIncluded, x => x.Contains(token, StringComparison.OrdinalIgnoreCase));
                Assert.DoesNotContain(enExcluded, x => x.Contains(token, StringComparison.OrdinalIgnoreCase));
            }
        }
        finally
        {
            Loc.Set(prevLang);
        }
    }

    [Fact]
    public void BuildJson_PtBrAndEn_AreByteIdenticalWithInvariantDecimalAndUtcZ()
    {
        var facts = CreateCompleteAdminFacts();
        var prevLang = Loc.Language;
        string ptJson;
        string enJson;
        try
        {
            Loc.Set("pt-BR");
            ptJson = BusinessSummaryBuilder.BuildJson(facts, readingId: FixedReadingId, capturedAtUtc: FixedCapturedUtc);

            Loc.Set("en");
            enJson = BusinessSummaryBuilder.BuildJson(facts, readingId: FixedReadingId, capturedAtUtc: FixedCapturedUtc);
        }
        finally
        {
            Loc.Set(prevLang);
        }

        Assert.Equal(ptJson, enJson);
        Assert.Contains("\"availablePct\": 13.7", ptJson, StringComparison.Ordinal);
        Assert.Contains("\"capturedAtUtc\": \"2026-12-25T14:30:45.0000000Z\"", ptJson, StringComparison.Ordinal);

        var localTime = DateTime.SpecifyKind(new DateTime(2026, 12, 25, 11, 30, 45), DateTimeKind.Local);
        var localJson = BusinessSummaryBuilder.BuildJson(facts, readingId: FixedReadingId, capturedAtUtc: localTime);
        using var doc = JsonDocument.Parse(localJson);
        var stamp = doc.RootElement.GetProperty("capturedAtUtc").GetString();
        Assert.NotNull(stamp);
        Assert.EndsWith("Z", stamp, StringComparison.Ordinal);
    }

    [Fact]
    public void PointInTime_WhenSessionIsNull_SetsExpectedFields()
    {
        var facts = CreateCompleteAdminFacts();
        var reading = BusinessSummaryBuilder.Build(facts, session: null, readingId: FixedReadingId, capturedAtUtc: FixedCapturedUtc);

        Assert.Equal("point_in_time", reading.ReadingKind);
        Assert.Equal(0, reading.DurationSec);
        Assert.Null(reading.SamplePeriodSec);
        Assert.Equal(1, reading.ValidSamples);
        Assert.Equal(13.7, reading.Memory.AvailablePct);
        Assert.Null(reading.Memory.AvailableMedianPct);
        Assert.Null(reading.Memory.LowMemoryWindows);
        Assert.Null(reading.Memory.SlowdownMarkersDuringLowMemory);
    }

    [Fact]
    public void WorkSession_ValidWithSlowdownMarker_MatchesAnalyzerMetrics()
    {
        var facts = CreateCompleteAdminFacts();
        var session = CreateWorkSession(60, sec => sec >= 20 && sec < 42 ? 6.5 : 35.0, 30_000L);
        var expected = WorkSessionAnalyzer.Analyze(session);

        var reading = BusinessSummaryBuilder.Build(facts, session: session, readingId: FixedReadingId, capturedAtUtc: FixedCapturedUtc);

        Assert.Equal("session", reading.ReadingKind);
        Assert.Equal(60, reading.DurationSec);
        Assert.Equal(1, reading.SamplePeriodSec);
        Assert.Equal(expected.ValidSamples, reading.ValidSamples);
        Assert.Null(reading.Memory.AvailablePct);
        Assert.NotNull(expected.MedianAvailableMemoryPct);
        Assert.Equal(Math.Round(expected.MedianAvailableMemoryPct.Value, 1), reading.Memory.AvailableMedianPct);
        Assert.Equal(1, reading.Memory.LowMemoryWindows);
        Assert.Equal(1, reading.Memory.SlowdownMarkersDuringLowMemory);
        Assert.False(reading.IsPartial);
    }

    [Fact]
    public void WorkSession_Incomplete_AddsSessionIncompleteAndSetsPartial()
    {
        var facts = CreateCompleteAdminFacts();
        var shortSession = CreateWorkSession(15, _ => 28.0);

        var reading = BusinessSummaryBuilder.Build(facts, session: shortSession, readingId: FixedReadingId, capturedAtUtc: FixedCapturedUtc);

        Assert.Equal("session", reading.ReadingKind);
        Assert.Equal(15, reading.ValidSamples);
        Assert.True(reading.IsPartial);
        Assert.Contains("session_incomplete", reading.PartialReasons);
    }

    [Fact]
    public void WorkSession_WithGamingFacts_UsesSessionProfileAndRuleVersion()
    {
        var facts = CreateCompleteAdminFacts();
        facts.Profile = UsageProfile.Gaming;
        var session = CreateWorkSession(30, _ => 38.6);

        var json = BusinessSummaryBuilder.BuildJson(facts, session: session, readingId: FixedReadingId, capturedAtUtc: FixedCapturedUtc);
        var parsed = BusinessReadingSerializer.DeserializeAndValidate(json);

        Assert.Equal("session", parsed.ReadingKind);
        Assert.Equal("work", parsed.Profile);
        Assert.Equal("work-1", parsed.RuleVersion);
    }

    [Fact]
    public void ValuesAndUnits_MatchSourceFacts_AndReportWriterStillBuildsHtmlAndTxt()
    {
        var engine = new ScanEngine();
        var facts = engine.Facts;
        facts.IsAdmin = true;
        facts.Profile = UsageProfile.Work;
        facts.CpuName = "AMD Ryzen 5 5600";
        facts.OsCaption = "Microsoft Windows 11 Pro";
        facts.OsBuild = 26100;
        facts.RamGB = 31.8;
        facts.RamInstalledGB = 32.0;
        facts.RamInstalledMiB = 32768;
        facts.RamModules = 2;
        facts.RamSlotsTotal = 4;
        facts.RamMaxCapacityGB = 128;
        facts.RamFormFactor = "SODIMM";
        facts.AvailPct = 24.6;
        facts.SpoolerRunning = true;
        facts.Printers.Add(new PrinterInfo { Name = "DeskJet", Offline = false, HasError = false, JobCount = 2, StuckJobs = 0 });
        facts.Printers.Add(new PrinterInfo { Name = "Laser", Offline = true, HasError = true, JobCount = 5, StuckJobs = 3 });
        facts.Disks.Add(new DiskFact(0, "disk-112233445566", "nvme", "healthy", 4, 1, 0, 61.3));
        facts.ReviewedStabilityEvents.Add(new StabilityEventFact("Microsoft-Windows-Kernel-Power", 41, FixedEventUtc, null));

        var section = new SectionResult { Key = "sys", Title = "System" };
        section.Group("Summary").Add("RAM", "32 GB");
        section.Find(Severity.Ok, "Memory", "OK");
        engine.Results.Add(section);

        var reading = BusinessSummaryBuilder.Build(facts, readingId: FixedReadingId, capturedAtUtc: FixedCapturedUtc);
        Assert.Equal(32768, reading.Memory.InstalledMiB);
        Assert.Equal(2, reading.Memory.SlotsUsed);
        Assert.Equal(4, reading.Memory.SlotsTotal);
        Assert.Equal(128, reading.Memory.MaxCapacityGB);
        Assert.Equal("SODIMM", reading.Memory.FormFactor);
        Assert.Equal(24.6, reading.Memory.AvailablePct);

        var disk = Assert.Single(reading.Storage);
        Assert.Equal(4, disk.ReallocatedCount);
        Assert.Equal(1, disk.PendingCount);
        Assert.Equal(0, disk.UncorrectableCount);
        Assert.Equal(61.3, disk.FreePct);

        Assert.NotNull(reading.Printing);
        Assert.True(reading.Printing.SpoolerRunning);
        Assert.Equal(2, reading.Printing.PrinterCount);
        Assert.Equal(1, reading.Printing.OfflineCount);
        Assert.Equal(1, reading.Printing.ErrorCount);
        Assert.Equal(7, reading.Printing.TotalJobs);
        Assert.Equal(3, reading.Printing.StuckJobs);

        var html = ReportWriter.BuildHtml(engine);
        var txt = ReportWriter.BuildTxt(engine);
        Assert.Contains("<!DOCTYPE html>", html, StringComparison.Ordinal);
        Assert.Contains("</html>", html, StringComparison.Ordinal);
        Assert.Contains("32 GB", html, StringComparison.Ordinal);
        Assert.Contains("32 GB", txt, StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(txt));
    }

    [Fact]
    public void DeserializeAndValidate_RoundTripsPointInTimeAndSession()
    {
        var facts = CreateCompleteAdminFacts();

        var pitJson = BusinessSummaryBuilder.BuildJson(facts, session: null, readingId: FixedReadingId, capturedAtUtc: FixedCapturedUtc);
        var pit = BusinessReadingSerializer.DeserializeAndValidate(pitJson);
        Assert.Equal(BusinessReading.CurrentSchemaVersion, pit.SchemaVersion);
        Assert.Equal(FixedReadingId.ToString("D"), pit.ReadingId);
        Assert.Equal("point_in_time", pit.ReadingKind);
        Assert.Equal("work", pit.Profile);
        Assert.Equal(13.7, pit.Memory.AvailablePct);
        Assert.Equal(DateTimeKind.Utc, pit.CapturedAtUtc.Kind);

        var session = CreateWorkSession(60, sec => sec >= 20 && sec < 42 ? 6.5 : 35.0, 30_000L);
        var sessJson = BusinessSummaryBuilder.BuildJson(facts, session: session, readingId: FixedReadingId, capturedAtUtc: FixedCapturedUtc);
        var sess = BusinessReadingSerializer.DeserializeAndValidate(sessJson);
        Assert.Equal("session", sess.ReadingKind);
        Assert.Null(sess.Memory.AvailablePct);
        Assert.Equal(1, sess.Memory.LowMemoryWindows);
        Assert.Equal(1, sess.Memory.SlowdownMarkersDuringLowMemory);
    }

    [Fact]
    public void DeserializeAndValidate_RejectsUnsupportedSchemaVersion()
    {
        var baseJson = BusinessSummaryBuilder.BuildJson(CreateCompleteAdminFacts(), readingId: FixedReadingId, capturedAtUtc: FixedCapturedUtc);

        var v2WithUnknown = MutateJson(baseJson, root =>
        {
            root["schemaVersion"] = 2;
            root["futureUnknownField"] = "from-v2";
        });
        var exV2 = Assert.Throws<BusinessContractException>(() => BusinessReadingSerializer.DeserializeAndValidate(v2WithUnknown));
        Assert.Equal("unsupported_schema_version", exV2.ErrorCode);

        var v0 = MutateJson(baseJson, root => root["schemaVersion"] = 0);
        var exV0 = Assert.Throws<BusinessContractException>(() => BusinessReadingSerializer.DeserializeAndValidate(v0));
        Assert.Equal("unsupported_schema_version", exV0.ErrorCode);

        var missing = MutateJson(baseJson, root => root.Remove("schemaVersion"));
        var exMissing = Assert.Throws<BusinessContractException>(() => BusinessReadingSerializer.DeserializeAndValidate(missing));
        Assert.Equal("unsupported_schema_version", exMissing.ErrorCode);
    }

    [Fact]
    public void DeserializeAndValidate_RejectsUnknownFields()
    {
        var baseJson = BusinessSummaryBuilder.BuildJson(CreateCompleteAdminFacts(), readingId: FixedReadingId, capturedAtUtc: FixedCapturedUtc);

        var rootExtra = MutateJson(baseJson, root => root["exec"] = "calc.exe");
        var exRoot = Assert.Throws<BusinessContractException>(() => BusinessReadingSerializer.DeserializeAndValidate(rootExtra));
        Assert.Equal("unknown_field", exRoot.ErrorCode);

        var memoryExtra = MutateJson(baseJson, root => root["memory"]!.AsObject()["dimmSerial"] = "ABC123");
        var exMem = Assert.Throws<BusinessContractException>(() => BusinessReadingSerializer.DeserializeAndValidate(memoryExtra));
        Assert.Equal("unknown_field", exMem.ErrorCode);

        var storageExtra = MutateJson(baseJson, root => root["storage"]!.AsArray()[0]!.AsObject()["serialNumber"] = "WD-123");
        var exStorage = Assert.Throws<BusinessContractException>(() => BusinessReadingSerializer.DeserializeAndValidate(storageExtra));
        Assert.Equal("unknown_field", exStorage.ErrorCode);
    }

    [Theory]
    [InlineData("{invalid json")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("[]")]
    public void DeserializeAndValidate_RejectsInvalidJson(string payload)
    {
        var ex = Assert.Throws<BusinessContractException>(() => BusinessReadingSerializer.DeserializeAndValidate(payload));
        Assert.Equal("invalid_json", ex.ErrorCode);
    }

    [Fact]
    public void DeserializeAndValidate_RejectsInvalidFieldValues()
    {
        var baseJson = BusinessSummaryBuilder.BuildJson(CreateCompleteAdminFacts(), readingId: FixedReadingId, capturedAtUtc: FixedCapturedUtc);

        var badKind = MutateJson(baseJson, root => root["readingKind"] = "continuous");
        Assert.Equal("invalid_field", Assert.Throws<BusinessContractException>(() => BusinessReadingSerializer.DeserializeAndValidate(badKind)).ErrorCode);

        var badProfile = MutateJson(baseJson, root => root["profile"] = "server");
        Assert.Equal("invalid_field", Assert.Throws<BusinessContractException>(() => BusinessReadingSerializer.DeserializeAndValidate(badProfile)).ErrorCode);

        var badGuid = MutateJson(baseJson, root => root["readingId"] = "not-a-guid");
        Assert.Equal("invalid_field", Assert.Throws<BusinessContractException>(() => BusinessReadingSerializer.DeserializeAndValidate(badGuid)).ErrorCode);

        var badHealth = MutateJson(baseJson, root => root["storage"]!.AsArray()[0]!.AsObject()["health"] = "failing");
        Assert.Equal("invalid_field", Assert.Throws<BusinessContractException>(() => BusinessReadingSerializer.DeserializeAndValidate(badHealth)).ErrorCode);

        var badMedia = MutateJson(baseJson, root => root["storage"]!.AsArray()[0]!.AsObject()["mediaType"] = "tape");
        Assert.Equal("invalid_field", Assert.Throws<BusinessContractException>(() => BusinessReadingSerializer.DeserializeAndValidate(badMedia)).ErrorCode);
    }

    [Fact]
    public void BuildJson_DoesNotMutateFactsOrThrowWithoutAdmin()
    {
        var facts = new SystemFacts
        {
            IsAdmin = false,
            Profile = UsageProfile.Work,
            RamGB = 0,
            RamInstalledMiB = null,
            Disks = { new DiskFact(0, "disk-0", "ssd", "healthy", 0, 0, 0, 50.0) },
            Printers = { new PrinterInfo { Name = "P1", JobCount = 1, StuckJobs = 0 } },
            ReviewedStabilityEvents = { new StabilityEventFact("Kernel-Power", 41, FixedEventUtc, null) },
        };
        facts.AddPartialReason("smart_unavailable");

        var reasonSnapshot = facts.PartialReasons.ToList();
        var diskCount = facts.Disks.Count;
        var printerCount = facts.Printers.Count;
        var eventCount = facts.ReviewedStabilityEvents.Count;

        var json = BusinessSummaryBuilder.BuildJson(facts, readingId: FixedReadingId, capturedAtUtc: FixedCapturedUtc);
        Assert.False(string.IsNullOrWhiteSpace(json));

        Assert.False(facts.IsAdmin);
        Assert.Equal(reasonSnapshot, facts.PartialReasons);
        Assert.Equal(diskCount, facts.Disks.Count);
        Assert.Equal(printerCount, facts.Printers.Count);
        Assert.Equal(eventCount, facts.ReviewedStabilityEvents.Count);
        Assert.Equal("P1", facts.Printers[0].Name);
    }
}
