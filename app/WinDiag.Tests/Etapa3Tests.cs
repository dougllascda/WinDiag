using System.Text;
using System.Text.Json;
using WinDiag.Core;
using WinDiag.Core.Collectors;
using WinDiag.Core.Fixes;
using WinDiag.Core.Model;
using WinDiag.Core.Rules;
using WinDiag.Core.Tools;
using WinDiag.Core.Util;

namespace WinDiag.Tests;

[Collection("Loc")]
public sealed class Etapa3Tests
{
    private static readonly string[] ExpectedPrintUnstickCommands =
    {
        "net stop spooler",
        "del /q %SystemRoot%\\System32\\spool\\PRINTERS\\*"
    };

    private static readonly string[] PlaceholderSerialSamples =
    {
        "", "   ", "00000000", "12345678", "NA", "NONE", "UNKNOWN",
        "DEFAULT", "GENERIC", "ToBeFilledByOEM", "SERIAL", "AB"
    };

    private static readonly string[] LegacyToolHistoryFields =
    {
        "When", "ToolId", "Ok", "Summary"
    };

    private static void WithLang(string lang, Action body)
    {
        var prev = Loc.Language;
        try
        {
            Loc.Set(lang);
            body();
        }
        finally
        {
            Loc.Set(prev);
        }
    }

    private static string NewTempFile(string prefix)
        => Path.Combine(Path.GetTempPath(), $"{prefix}_{Guid.NewGuid():N}.json");

    private static string NewTempDir(string prefix)
        => Path.Combine(Path.GetTempPath(), $"{prefix}_{Guid.NewGuid():N}");

    // ------------------------------------------------------------------ 1. CrashTimeline

    [Fact]
    public void CrashTimelineCorrelatesSingleBootCycleAndSeparatesCrashFromRecordTime()
    {
        WithLang("pt-BR", () =>
        {
            var boot = new DateTime(2026, 12, 20, 10, 0, 0);
            var recorded = new DateTime(2026, 12, 20, 10, 0, 25);
            var events = new List<CrashRawEvent>
            {
                new("Microsoft-Windows-Kernel-General", 12, 4, boot, "The operating system started."),
                new("EventLog", 6005, 4, boot.AddSeconds(12), "The Event log service was started."),
                new("EventLog", 6008, 2, boot.AddSeconds(14), "O desligamento anterior do sistema em 09:58:10 no dia 20/12/2026 não era esperado."),
                new("Microsoft-Windows-Kernel-Power", 41, 1, boot.AddSeconds(15), "The system has rebooted without cleanly shutting down first."),
                new("Microsoft-Windows-WER-SystemErrorReporting", 1001, 2, recorded, "The computer has rebooted from a bugcheck. The bugcheck was: 0x000001ca (0x0, 0x0, 0x0, 0x0)."),
                new("volmgr", 162, 2, boot.AddSeconds(16), @"Dump file generation succeeded: C:\Windows\Minidump\122026-10000-01.dmp")
            };

            var incidents = CrashTimeline.Correlate(
                events,
                fileExists: p => p.EndsWith("122026-10000-01.dmp", StringComparison.OrdinalIgnoreCase),
                dirExists: p => p.Equals(@"C:\Windows\Minidump", StringComparison.OrdinalIgnoreCase));

            var inc = Assert.Single(incidents);
            Assert.Equal(boot, inc.BootTime);
            Assert.Equal(new DateTime(2026, 12, 20, 9, 58, 10), inc.CrashTime);
            Assert.Equal(recorded, inc.RecordedTime);
            Assert.NotEqual(inc.CrashTime, inc.RecordedTime);
            Assert.Equal("0x000001CA", inc.StopCode);
            Assert.Equal("SYNTHETIC_WATCHDOG_TIMEOUT", inc.StopCodeName);
            Assert.Equal(@"C:\Windows\Minidump", inc.DumpFolderPath);
            Assert.True(inc.DumpFolderExists);

            Assert.Equal(4, inc.Sources.Count);
            Assert.Contains(inc.Sources, s => s.Provider == "EventLog" && s.Id == 6008);
            Assert.Contains(inc.Sources, s => s.Provider == "Microsoft-Windows-Kernel-Power" && s.Id == 41);
            Assert.Contains(inc.Sources, s => s.Provider == "Microsoft-Windows-WER-SystemErrorReporting" && s.Id == 1001);
            Assert.Contains(inc.Sources, s => s.Provider == "volmgr" && s.Id == 162);
        });
    }

    [Fact]
    public void CrashTimelineKeepsTwoBootCyclesThreeMinutesApartSeparate()
    {
        var boot1 = new DateTime(2026, 12, 20, 14, 0, 0);
        var boot2 = boot1.AddMinutes(3);
        var events = new List<CrashRawEvent>
        {
            new("Microsoft-Windows-Kernel-General", 12, 4, boot1, "Boot 1"),
            new("Microsoft-Windows-Kernel-Power", 41, 1, boot1.AddSeconds(10), "KP41 #1"),
            new("Microsoft-Windows-Kernel-General", 12, 4, boot2, "Boot 2"),
            new("Microsoft-Windows-Kernel-Power", 41, 1, boot2.AddSeconds(10), "KP41 #2")
        };

        var incidents = CrashTimeline.Correlate(events, _ => false, _ => false);

        Assert.Equal(2, incidents.Count);
        Assert.Equal(boot2, incidents[0].BootTime);
        Assert.Equal(boot1, incidents[1].BootTime);
        Assert.All(incidents, inc => Assert.Single(inc.Sources));
    }

    [Fact]
    public void CrashTimelineKeepsUncorrelatedEventsWithoutBootMarkerSeparate()
    {
        var t0 = new DateTime(2026, 12, 20, 16, 0, 0);
        var events = new List<CrashRawEvent>
        {
            new("Microsoft-Windows-Kernel-Power", 41, 1, t0, "KP41 orphan"),
            new("EventLog", 6008, 2, t0.AddSeconds(5), "Unexpected shutdown"),
            new("Microsoft-Windows-WER-SystemErrorReporting", 1001, 2, t0.AddSeconds(10), "Bugcheck 0x000001CA")
        };

        var incidents = CrashTimeline.Correlate(events, _ => false, _ => false);

        Assert.Equal(3, incidents.Count);
        Assert.All(incidents, inc =>
        {
            Assert.Null(inc.BootTime);
            Assert.Single(inc.Sources);
        });
    }

    [Theory]
    [InlineData("pt-BR", "Não atribua a falha a Hyper-V, SSD ou RAM sem evidências adicionais.")]
    [InlineData("en", "Do not attribute the fault to Hyper-V, SSD, or RAM without additional evidence.")]
    public void DecodeStopCode0x1CaReturnsSyntheticWatchdogTimeoutWithoutFalseAttribution(string lang, string expectedCaveat)
    {
        WithLang(lang, () =>
        {
            var decoded = CrashTimeline.DecodeStopCode("The bugcheck was: 0x000001CA (0x00000001, 0x00000002)");
            Assert.NotNull(decoded);
            Assert.Equal("0x000001CA", decoded!.Value.Code);
            Assert.Equal("SYNTHETIC_WATCHDOG_TIMEOUT", decoded.Value.Name);
            Assert.Contains(expectedCaveat, decoded.Value.Meaning);
            Assert.DoesNotContain("causado por", decoded.Value.Meaning, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("caused by", decoded.Value.Meaning, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Theory]
    [InlineData("pt-BR", "causa desconhecida")]
    [InlineData("en", "unknown cause")]
    public void CrashTimelineKernelPower41AlonePreservesUnknownCause(string lang, string expectedText)
    {
        WithLang(lang, () =>
        {
            var t = new DateTime(2026, 12, 20, 18, 0, 0);
            var events = new List<CrashRawEvent>
            {
                new("Microsoft-Windows-Kernel-General", 12, 4, t, "Boot"),
                new("Microsoft-Windows-Kernel-Power", 41, 1, t.AddSeconds(10), "Unexpected restart")
            };

            var inc = Assert.Single(CrashTimeline.Correlate(events, _ => false, _ => false));
            Assert.Null(inc.StopCode);
            Assert.Contains(expectedText, inc.Summary, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public void Volmgr162ChecksDumpExistenceWithoutReadingContentsAndEvaluateStabilityEmitsInfoOnly()
    {
        WithLang("pt-BR", () =>
        {
            var sentinelDir = Path.Combine(Path.GetTempPath(), "windiag-nonexistent-dump-" + Guid.NewGuid().ToString("N"));
            var sentinelDump = Path.Combine(sentinelDir, "122026-9999-01.dmp");
            var checkedFiles = new List<string>();
            var checkedDirs = new List<string>();

            var events = new List<CrashRawEvent>
            {
                new("volmgr", 162, 2, new DateTime(2026, 12, 20, 20, 0, 0), $"Dump file generation succeeded: {sentinelDump}")
            };

            var incExists = Assert.Single(CrashTimeline.Correlate(
                events,
                fileExists: p => { checkedFiles.Add(p); return true; },
                dirExists: p => { checkedDirs.Add(p); return true; }));

            Assert.Equal(sentinelDir, incExists.DumpFolderPath);
            Assert.True(incExists.DumpFolderExists);
            Assert.Contains(sentinelDump, checkedFiles);

            var incMissing = Assert.Single(CrashTimeline.Correlate(
                events,
                fileExists: _ => false,
                dirExists: _ => false));
            Assert.Equal(sentinelDir, incMissing.DumpFolderPath);
            Assert.False(incMissing.DumpFolderExists);

            // EvaluateStability must treat volmgr 162 as Info (eventos.dump_generated) with zero disk alerts.
            var sec = new SectionResult { Key = "eventos", Title = "Eventos" };
            EventsCollector.EvaluateStability(
                sec,
                new[] { ("volmgr", 162, 2, new DateTime(2026, 12, 20, 20, 0, 0), "Dump file generation succeeded.") },
                capped: false);

            var f = Assert.Single(sec.Findings);
            Assert.Equal(Severity.Info, f.Sev);
            Assert.Equal("eventos.dump_generated", f.Id);
            Assert.DoesNotContain(sec.Findings, x => x.Id == "eventos.stability" || x.Sev >= Severity.Aviso);
        });

        WithLang("en", () =>
        {
            var sec = new SectionResult { Key = "eventos", Title = "Events" };
            EventsCollector.EvaluateStability(
                sec,
                new[] { ("volmgr", 162, 2, new DateTime(2026, 12, 20, 20, 0, 0), "Dump file generation succeeded.") },
                capped: false);

            var f = Assert.Single(sec.Findings);
            Assert.Equal(Severity.Info, f.Sev);
            Assert.Equal("eventos.dump_generated", f.Id);
            Assert.DoesNotContain(sec.Findings, x => x.Id == "eventos.stability" || x.Sev >= Severity.Aviso);
        });
    }

    // ------------------------------------------------------------------ 2. Smart History Series

    [Theory]
    [InlineData("pt-BR", "Sem aumento entre as leituras")]
    [InlineData("en", "No increase between readings")]
    public void SmartReallocationTrendStableContainsExpectedTextAndBothDates(string lang, string expectedPhrase)
    {
        WithLang(lang, () =>
        {
            var series = new SmartHistorySeries
            {
                Model = "SSD-A",
                Entries = new List<SmartHistoryEntry>
                {
                    new() { Date = "01/12/2026", A5 = 4 }
                }
            };

            var trend = Smart.EvaluateReallocationTrend("hash-a", 4, "25/12/2026", series);
            Assert.Equal(SmartReallocTrendKind.Stable, trend.Kind);
            Assert.Equal(0, trend.Delta);
            Assert.Contains(expectedPhrase, trend.Summary);
            Assert.Contains("01/12/2026", trend.Summary);
            Assert.Contains("25/12/2026", trend.Summary);
        });
    }

    [Theory]
    [InlineData("pt-BR", "backup", "utilitário do fabricante")]
    [InlineData("en", "back up", "manufacturer's utility")]
    public void SmartReallocationTrendIncreasedReportsDeltaAndGuidance(string lang, string backupTerm, string utilityTerm)
    {
        WithLang(lang, () =>
        {
            var series = new SmartHistorySeries
            {
                Model = "SSD-A",
                Entries = new List<SmartHistoryEntry>
                {
                    new() { Date = "01/12/2026", A5 = 4 }
                }
            };

            var trend = Smart.EvaluateReallocationTrend("hash-a", 9, "25/12/2026", series);
            Assert.Equal(SmartReallocTrendKind.Increased, trend.Kind);
            Assert.Equal(5, trend.Delta);
            Assert.Equal(4, trend.PreviousValue);
            Assert.Equal(9, trend.CurrentValue);
            Assert.Contains(backupTerm, trend.Summary, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(utilityTerm, trend.Summary, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public void SmartDiskSwapStartsNewSeriesWithoutComparingPreviousDisk()
    {
        var hashOld = Smart.SerialHash("SERIAL-OLD-DISK-001")!;
        var hashNew = Smart.SerialHash("SERIAL-NEW-DISK-002")!;
        var map = new Dictionary<string, SmartHistorySeries>
        {
            [hashOld] = new()
            {
                Model = "OLD SSD",
                Entries = new List<SmartHistoryEntry> { new() { Date = "01/12/2026", A5 = 4 } }
            }
        };

        var newDiskSeries = map.GetValueOrDefault(hashNew);
        Assert.Null(newDiskSeries);

        var trend = Smart.EvaluateReallocationTrend(hashNew, 9, "25/12/2026", newDiskSeries);
        Assert.Equal(SmartReallocTrendKind.NoHistory, trend.Kind);
        Assert.Null(trend.PreviousValue);
        Assert.Equal(0, trend.Delta);
    }

    [Fact]
    public void SmartUncertainOrPlaceholderSerialOmitsComparison()
    {
        Assert.False(Smart.IsReliableDiskSerial(null));
        foreach (var sample in PlaceholderSerialSamples)
            Assert.False(Smart.IsReliableDiskSerial(sample), $"Expected placeholder '{sample}' to be rejected.");
        Assert.True(Smart.IsReliableDiskSerial("WD-WCC6Y4123456"));

        var series = new SmartHistorySeries
        {
            Model = "SSD",
            Entries = new List<SmartHistoryEntry> { new() { Date = "01/12/2026", A5 = 4 } }
        };

        WithLang("pt-BR", () =>
        {
            var trend = Smart.EvaluateReallocationTrend(null, 9, "25/12/2026", series);
            Assert.Equal(SmartReallocTrendKind.UncertainIdentity, trend.Kind);
            Assert.Contains("omitida", trend.Summary, StringComparison.OrdinalIgnoreCase);
        });
        WithLang("en", () =>
        {
            var trend = Smart.EvaluateReallocationTrend("", 9, "25/12/2026", series);
            Assert.Equal(SmartReallocTrendKind.UncertainIdentity, trend.Kind);
            Assert.Contains("omitted", trend.Summary, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public void SmartLoadHistorySeriesReadsLegacyV1WithBomAndV2RoundTripsWith60EntryCap()
    {
        var fileV1 = NewTempFile("wd_smart_v1");
        var fileV2 = NewTempFile("wd_smart_v2");
        try
        {
            var v1Json = """{"diskhash":{"Date":"08/11/2026","A5":4,"A197":0,"A198":0,"A199":1}}""";
            File.WriteAllText(fileV1, v1Json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

            var loadedV1 = Smart.LoadHistorySeries(out var err1, fileV1);
            Assert.Null(err1);
            Assert.True(loadedV1.ContainsKey("diskhash"));
            var entry = Assert.Single(loadedV1["diskhash"].Entries);
            Assert.Equal("08/11/2026", entry.Date);
            Assert.Equal(4, entry.A5);
            Assert.Equal(1, entry.A199);

            var entries = Enumerable.Range(1, 75)
                .Select(i => new SmartHistoryEntry { Date = $"{i:D2}/12/2026", A5 = i })
                .ToList();
            var v2 = new Dictionary<string, SmartHistorySeries>
            {
                ["hash2"] = new() { Model = "NVMe Test", Entries = entries }
            };

            Assert.Null(Smart.SaveHistorySeries(v2, fileV2));
            var loadedV2 = Smart.LoadHistorySeries(out var err2, fileV2);
            Assert.Null(err2);
            Assert.Equal("NVMe Test", loadedV2["hash2"].Model);
            Assert.Equal(60, loadedV2["hash2"].Entries.Count);
            Assert.Equal(16, loadedV2["hash2"].Entries[0].A5);
            Assert.Equal(75, loadedV2["hash2"].Entries[^1].A5);
        }
        finally
        {
            if (File.Exists(fileV1)) File.Delete(fileV1);
            if (File.Exists(fileV2)) File.Delete(fileV2);
        }
    }

    // ------------------------------------------------------------------ 3. UsbDiagnostics

    [Theory]
    [InlineData("pt-BR")]
    [InlineData("en")]
    public void UsbDiagnosticsInaccessibleDriveNeverSuggestsFormatting(string lang)
    {
        WithLang(lang, () =>
        {
            var drives = new[]
            {
                new RawRemovableDrive("D:", "Generic Flash Disk", 0, false, true, "I/O device error"),
                new RawRemovableDrive("E:", "Card Reader", null, false, false, null)
            };
            var sec = new SectionResult { Key = "armazenamento", Title = "Storage" };

            UsbDiagnostics.AnalyzeRemovableDrives(drives, sec);

            Assert.Equal(2, sec.Findings.Count);
            foreach (var f in sec.Findings)
            {
                Assert.Equal(Severity.Aviso, f.Sev);
                Assert.StartsWith("storage.usb_io.", f.Id, StringComparison.Ordinal);

                var allText = $"{f.Title} | {f.Evidence} | {f.Explain} | {f.Action} | {f.Simple}";
                Assert.DoesNotContain("formatar", allText, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("format", allText, StringComparison.OrdinalIgnoreCase);
            }

            var dFinding = sec.Findings.Single(f => f.Id == "storage.usb_io.D");
            if (lang == "pt-BR")
                Assert.Contains("reconheceu o dispositivo", dFinding.Explain, StringComparison.OrdinalIgnoreCase);
            else
                Assert.Contains("recognized the device", dFinding.Explain, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Theory]
    [InlineData("pt-BR", "Falha na solicitação do descritor de dispositivo", "não atribua")]
    [InlineData("en", "Device Descriptor Request Failed", "do not attribute")]
    public void UsbDiagnosticsCode43ExtractsStageAndWarnsAgainstBlamingSpecificPeripheral(
        string lang, string expectedStage, string expectedCaveat)
    {
        WithLang(lang, () =>
        {
            var devices = new[]
            {
                new RawUsbDevice(
                    "Unknown USB Device (Device Descriptor Request Failed)",
                    @"USB\VID_0000&PID_0002\5&1234&0&2",
                    43,
                    "Windows has stopped this device because it has reported problems. (Code 43)")
            };
            var sec = new SectionResult { Key = "armazenamento", Title = "Storage" };

            var stage = UsbDiagnostics.ExtractCode43Stage(devices[0].Name, devices[0].Description);
            Assert.Equal(expectedStage, stage);

            UsbDiagnostics.AnalyzePnpError43(devices, sec);

            var f = Assert.Single(sec.Findings);
            Assert.Equal(Severity.Aviso, f.Sev);
            Assert.StartsWith("storage.usb_code43.", f.Id, StringComparison.Ordinal);
            Assert.Contains(expectedStage, f.Evidence);
            Assert.Contains(expectedCaveat, f.Explain, StringComparison.OrdinalIgnoreCase);
        });
    }

    // ------------------------------------------------------------------ 4. RAM Upgrade Advisor

    [Theory]
    [InlineData("pt-BR", "2 × 8 GB", "troca dos módulos", "valide no manual", "tensão")]
    [InlineData("en", "2 × 8 GB", "replacing", "validate in the manual", "voltage")]
    public void EvaluateRamUpgradeAllSlotsOccupiedRepeatedLowMemorySuggestsKitAndCaveats(
        string lang, string expectedKit, string expectedReplaceTerm, string expectedMaxTerm, string expectedCaveatTerm)
    {
        WithLang(lang, () =>
        {
            var facts = new SystemFacts
            {
                RamInstalledGB = 8,
                RamGB = 7.9,
                AvailGB = 1.2,
                AvailPct = 15.0,
                RamModules = 2,
                RamModuleCapacitiesGB = new List<int> { 4, 4 },
                RamType = "DDR4",
                RamConfiguredMTs = 2666,
                RamSlotsTotal = 2,
                RamMaxCapacityGB = 32,
                RepeatedLowMemory = true
            };
            var sec = new SectionResult { Key = Insights.SectionKey, Title = Insights.SectionTitle };

            Insights.EvaluateRamUpgrade(sec, facts);

            var f = Assert.Single(sec.Findings);
            Assert.Equal(Severity.Aviso, f.Sev);
            Assert.Equal("analise.ram_upgrade_advisor", f.Id);
            Assert.Contains("2 × 4 GB DDR4-2666", f.Evidence);
            Assert.Contains(expectedKit, f.Action);
            Assert.Contains(expectedReplaceTerm, f.Action, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("32 GB", f.Action);
            Assert.Contains(expectedMaxTerm, f.Action, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(expectedCaveatTerm, f.Action, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Theory]
    [InlineData("pt-BR", "repita a medição")]
    [InlineData("en", "repeat the measurement")]
    public void EvaluateRamUpgradeIsolatedScanReturnsInfoAndRecommendsRepeating(string lang, string expectedPhrase)
    {
        WithLang(lang, () =>
        {
            var facts = new SystemFacts
            {
                RamInstalledGB = 8,
                RamGB = 7.9,
                AvailGB = 1.5,
                AvailPct = 19.0,
                RamModules = 2,
                RamModuleCapacitiesGB = new List<int> { 4, 4 },
                RamType = "DDR4",
                RamConfiguredMTs = 2666,
                RamSlotsTotal = 2,
                RepeatedLowMemory = false
            };
            var sec = new SectionResult { Key = Insights.SectionKey, Title = Insights.SectionTitle };

            Insights.EvaluateRamUpgrade(sec, facts);

            var f = Assert.Single(sec.Findings);
            Assert.Equal(Severity.Info, f.Sev);
            Assert.Equal("analise.ram_upgrade_advisor", f.Id);
            Assert.Contains(expectedPhrase, f.Action, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Theory]
    [InlineData("pt-BR", "adicionar um módulo compatível")]
    [InlineData("en", "add a matching module")]
    public void EvaluateRamUpgradeFreeSlotSuggestsAddingMatchingModule(string lang, string expectedPhrase)
    {
        WithLang(lang, () =>
        {
            var facts = new SystemFacts
            {
                RamInstalledGB = 8,
                RamGB = 7.9,
                AvailGB = 1.1,
                AvailPct = 14.0,
                RamModules = 1,
                RamModuleCapacitiesGB = new List<int> { 8 },
                RamType = "DDR4",
                RamConfiguredMTs = 2666,
                RamSlotsTotal = 2,
                RepeatedLowMemory = true
            };
            var sec = new SectionResult { Key = Insights.SectionKey, Title = Insights.SectionTitle };

            Insights.EvaluateRamUpgrade(sec, facts);

            var f = Assert.Single(sec.Findings);
            Assert.Equal(Severity.Aviso, f.Sev);
            Assert.Contains(expectedPhrase, f.Action, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Theory]
    [InlineData("pt-BR", "não pode ser substituída")]
    [InlineData("en", "cannot be replaced")]
    public void EvaluateRamUpgradeSolderedRamWarnsCannotBeReplaced(string lang, string expectedPhrase)
    {
        WithLang(lang, () =>
        {
            var facts = new SystemFacts
            {
                RamInstalledGB = 8,
                RamGB = 7.9,
                AvailGB = 1.0,
                AvailPct = 12.0,
                RamModules = 2,
                RamModuleCapacitiesGB = new List<int> { 4, 4 },
                RamSoldered = true,
                RamSlotsTotal = 2,
                RepeatedLowMemory = true
            };
            var sec = new SectionResult { Key = Insights.SectionKey, Title = Insights.SectionTitle };

            Insights.EvaluateRamUpgrade(sec, facts);

            var f = Assert.Single(sec.Findings);
            Assert.Equal(Severity.Aviso, f.Sev);
            Assert.Contains(expectedPhrase, f.Explain, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Theory]
    [InlineData("pt-BR", "quantidade de slots")]
    [InlineData("en", "verify the slot count")]
    public void EvaluateRamUpgradeUnknownSlotsAdvisesVerifyingBeforeBuying(string lang, string expectedPhrase)
    {
        WithLang(lang, () =>
        {
            var facts = new SystemFacts
            {
                RamInstalledGB = 8,
                RamGB = 7.9,
                AvailGB = 1.0,
                AvailPct = 12.0,
                RamModules = 2,
                RamModuleCapacitiesGB = new List<int> { 4, 4 },
                RamSlotsTotal = null,
                RepeatedLowMemory = true
            };
            var sec = new SectionResult { Key = Insights.SectionKey, Title = Insights.SectionTitle };

            Insights.EvaluateRamUpgrade(sec, facts);

            var f = Assert.Single(sec.Findings);
            Assert.Equal(Severity.Aviso, f.Sev);
            Assert.Contains(expectedPhrase, f.Action, StringComparison.OrdinalIgnoreCase);
        });
    }

    // ------------------------------------------------------------------ 5. ActionPlan & ToolHistory

    [Fact]
    public void ActionPlanWorkProfileRanksStabilityAndMemoryAheadOfDisplayTweaksWithMetadata()
    {
        WithLang("pt-BR", () =>
        {
            var findings = new List<Finding>
            {
                new(Severity.Aviso, "Monitor abaixo da taxa máxima", "60 Hz (suporta 144 Hz)",
                    "O monitor aceita taxa mais alta.", "Ajustar taxa de atualização nas configurações de vídeo.", Impact: 90)
                {
                    Id = "display.refresh_rate",
                    Section = "monitores"
                },
                new(Severity.Aviso, "Pouca memória disponível", "1,2 GB livres",
                    "Pouca RAM disponível agora.", "Feche abas e programas em segundo plano.", Impact: 30)
                {
                    Id = "memoria.low_available",
                    Section = "memoria"
                },
                new(Severity.Aviso, "Eventos de estabilidade (7 dias)", "2 eventos",
                    "Foram registrados eventos de estabilidade.", "Verifique driver e temperatura.", Impact: 25)
                {
                    Id = "eventos.stability",
                    Section = "eventos"
                }
            };

            var plan = ActionPlan.Build(findings, UsageProfile.Work);
            Assert.Equal(3, plan.Count);

            var stab = plan.Single(s => s.FindingId == "eventos.stability");
            var mem = plan.Single(s => s.FindingId == "memoria.low_available");
            var disp = plan.Single(s => s.FindingId == "display.refresh_rate");

            Assert.True(stab.Order < disp.Order);
            Assert.True(mem.Order < disp.Order);
            Assert.Equal(EvidenceConfidence.Alta, stab.Confidence);
            Assert.Equal(ActionRisk.Baixo, mem.Risk);
            Assert.Equal(ActionRisk.Baixo, disp.Risk);
            Assert.False(string.IsNullOrWhiteSpace(stab.PostActionHint));
            Assert.False(string.IsNullOrWhiteSpace(mem.PostActionHint));
            Assert.False(string.IsNullOrWhiteSpace(disp.PostActionHint));
        });
    }

    [Theory]
    [InlineData("pt-BR", "não pode ser recuperada pelo histórico")]
    [InlineData("en", "cannot be recovered from history")]
    public void ToolRunnerHintsAndIrreversibleNoteForPrintUnstick(string lang, string expectedIrreversible)
    {
        WithLang(lang, () =>
        {
            var verify = ToolRunner.VerifyHintFor("PRINT_UNSTICK");
            var irrev = ToolRunner.IrreversibleNoteFor("print_unstick");

            Assert.False(string.IsNullOrWhiteSpace(verify));
            Assert.NotNull(irrev);
            Assert.Contains(expectedIrreversible, irrev, StringComparison.OrdinalIgnoreCase);
            Assert.Null(ToolRunner.VerifyHintFor("UNKNOWN_TOOL_ID"));
            Assert.Null(ToolRunner.IrreversibleNoteFor("SYS_SFC"));
        });
    }

    [Fact]
    public void ToolHistoryEntryRoundTripsNewMetadataAndDeserializesLegacyJson()
    {
        var when = new DateTime(2026, 12, 25, 19, 30, 0);
        var entry = new ToolHistoryEntry(
            when,
            "PRINT_UNSTICK",
            true,
            "Queue cleared",
            ExpectedPrintUnstickCommands,
            RebootPending: true,
            VerifyHint: "Send a test page",
            IrreversibleNote: "A cleared print queue cannot be recovered from history.");

        var json = JsonSerializer.Serialize(entry);
        var roundTripped = JsonSerializer.Deserialize<ToolHistoryEntry>(json);
        Assert.NotNull(roundTripped);
        Assert.Equal(when, roundTripped!.When);
        Assert.Equal("PRINT_UNSTICK", roundTripped.ToolId);
        Assert.True(roundTripped.Ok);
        Assert.Equal("Queue cleared", roundTripped.Summary);
        Assert.Equal(ExpectedPrintUnstickCommands, roundTripped.Commands);
        Assert.True(roundTripped.RebootPending);
        Assert.Equal("Send a test page", roundTripped.VerifyHint);
        Assert.Equal("A cleared print queue cannot be recovered from history.", roundTripped.IrreversibleNote);

        // Legacy entry without the new optional fields must deserialize cleanly.
        var dir = NewTempDir("wd_toolhist");
        try
        {
            Directory.CreateDirectory(dir);
            var legacyJson = """[{"When":"2026-10-01T12:00:00","ToolId":"SYS_SFC","Ok":true,"Summary":"OK"}]""";
            using var doc = JsonDocument.Parse(legacyJson);
            var propNames = doc.RootElement[0].EnumerateObject().Select(p => p.Name).ToArray();
            Assert.Equal(LegacyToolHistoryFields, propNames);

            var histPath = Path.Combine(dir, "tools-history.json");
            File.WriteAllText(histPath, legacyJson);

            var runner = new ToolRunner(new SnapshotStore(dir), dryRun: true);
            var loaded = runner.History();
            var legacy = Assert.Single(loaded);
            Assert.Equal("SYS_SFC", legacy.ToolId);
            Assert.True(legacy.Ok);
            Assert.Equal("OK", legacy.Summary);
            Assert.Null(legacy.Commands);
            Assert.False(legacy.RebootPending);
            Assert.Null(legacy.VerifyHint);
            Assert.Null(legacy.IrreversibleNote);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
