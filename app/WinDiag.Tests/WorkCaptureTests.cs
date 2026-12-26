using System.Text.RegularExpressions;
using WinDiag.Core;
using WinDiag.Core.Live;
using WinDiag.Core.Settings;

namespace WinDiag.Tests;

/// <summary>Testes unitários da captura de Trabalho 1.4.0: janelas ±15 s, armazenamento e comparação de sessões.</summary>
[Collection("Loc")]
public class WorkCaptureTests
{
    private static readonly Regex PtLeak = new(
        @"[ãõçáéíóúâêôà]|\b(não|você|sessão|memória|latência|janela|travada|pouca|marcação|amostra|melhora|pioraram|inconclusiva|incompatível|diferente|disco)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly long[] MarkerAt10s = { 10_000L };
    private static readonly long[] MarkerAt15s = { 15_000L };
    private static readonly long[] MarkerAt20s = { 20_000L };
    private static readonly long[] MarkerAt30s = { 30_000L };
    private static readonly long[] MarkersEdgeAndMid = { 5_000L, 30_000L, 55_000L };
    private static readonly long[] OverlappingMarkerOffsets = { 40_000L, 45_000L };
    private static readonly long[] TwoMarkers = { 15_000L, 40_000L };
    private static readonly long[] ThreeMarkers5Min = { 60_000L, 120_000L, 180_000L };
    private static readonly long[] ThreeMarkers10Min = { 60_000L, 180_000L, 300_000L };

    private static CaptureSession BuildSession(
        int totalSeconds,
        Func<int, double?> ramPctAt,
        Func<int, double?>? diskLatencyAt = null,
        long[]? markerOffsetsMs = null,
        string profile = "work",
        string? hardwareFingerprint = "hw-baseline-0001",
        DateTime? startedAtUtc = null,
        int logicalProcessors = 8,
        long? totalVisibleMemoryMiB = 16384,
        bool includeTopProcesses = false)
    {
        var session = new CaptureSession
        {
            Profile = profile,
            StartedAtUtc = startedAtUtc ?? new DateTime(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc),
            IntervalMs = 1000,
            DurationMs = totalSeconds * 1000L,
            LogicalProcessors = logicalProcessors,
            TotalVisibleMemoryMiB = totalVisibleMemoryMiB,
            HardwareFingerprint = hardwareFingerprint,
        };

        if (markerOffsetsMs is not null)
        {
            foreach (var offset in markerOffsetsMs)
                session.Markers.Add(new CaptureMarker { OffsetMs = offset, Kind = "slowdown" });
        }

        for (int sec = 0; sec < totalSeconds; sec++)
        {
            var pct = ramPctAt(sec);
            var sample = new CaptureSample
            {
                Second = sec + 1,
                OffsetMs = sec * 1000L,
                CpuPct = 35.0,
                HardFaultsPerSec = 40.0,
                PageFileUsagePct = 20.0,
                AvailableMemoryPct = pct,
                RamAvailGB = pct.HasValue ? Math.Round(16.0 * pct.Value / 100.0, 2) : null,
                DiskReadLatencyMs = diskLatencyAt?.Invoke(sec),
            };
            if (includeTopProcesses && sec % 5 == 0)
            {
                sample.TopProcesses = new List<ProcessSample>
                {
                    new() { AppName = "chrome", CpuTotalPct = 18.5, WorkingSetMB = 4200, ProcessCount = 12, IsWinDiag = false },
                    new() { AppName = "WinDiag", CpuTotalPct = 1.2, WorkingSetMB = 120, ProcessCount = 1, IsWinDiag = true },
                };
            }
            session.Samples.Add(sample);
        }

        return session;
    }

    [Fact]
    public void LowMemoryBoundary_19SecondsDoesNotAlert_20SecondsAlerts()
    {
        // 19 s abaixo de 10% (seg 20..38) e seg 39 exatamente em 10% (não conta como < 10%)
        var session19 = BuildSession(60, sec => sec >= 20 && sec < 39 ? 8.0 : sec == 39 ? 10.0 : 30.0, markerOffsetsMs: MarkerAt30s);
        var rep19 = WorkSessionAnalyzer.Analyze(session19);
        var m19 = Assert.Single(rep19.MarkerReports);
        Assert.True(m19.ValidSamples >= WorkSessionAnalyzer.MinValidSamplesInWindow);
        Assert.False(m19.InsufficientData);
        Assert.Equal(19, m19.LowMemorySamples);
        Assert.False(m19.LowMemoryAlert);
        Assert.Equal("none", m19.Confidence);
        Assert.Equal(0, rep19.LowMemoryWindowsCount);

        // 20 s abaixo de 10% (seg 20..39) -> dispara alerta
        var session20 = BuildSession(60, sec => sec >= 20 && sec < 40 ? 8.0 : 30.0, markerOffsetsMs: MarkerAt30s);
        var rep20 = WorkSessionAnalyzer.Analyze(session20);
        var m20 = Assert.Single(rep20.MarkerReports);
        Assert.True(m20.ValidSamples >= WorkSessionAnalyzer.MinValidSamplesInWindow);
        Assert.False(m20.InsufficientData);
        Assert.Equal(20, m20.LowMemorySamples);
        Assert.True(m20.LowMemoryAlert);
        Assert.False(m20.PriorityHigh);
        Assert.Equal("moderate", m20.Confidence);
        Assert.Equal(1, rep20.LowMemoryWindowsCount);
    }

    [Fact]
    public void CoverageGate_Below24ValidSamples_SetsInsufficientData_AndGapsNeverCountAsZero()
    {
        // Janela [15..45] tem 31 slots: 23 com RAM baixa (5%) e 8 nulos -> apenas 23 válidas (< 24)
        var nullGapSession = BuildSession(60, sec => sec >= 15 && sec <= 22 ? null : 5.0, markerOffsetsMs: MarkerAt30s);
        var nullGapReport = WorkSessionAnalyzer.Analyze(nullGapSession);
        var mNull = Assert.Single(nullGapReport.MarkerReports);
        Assert.Equal(23, mNull.ValidSamples);
        Assert.Equal(23, mNull.LowMemorySamples);
        Assert.True(mNull.InsufficientData);
        Assert.False(mNull.LowMemoryAlert);
        Assert.Equal("none", mNull.Confidence);

        // Lacunas de tempo: apenas 20 amostras presentes na janela [15..45], todas < 10%
        var missingSampleSession = BuildSession(60, _ => 4.0, markerOffsetsMs: MarkerAt30s);
        missingSampleSession.Samples.RemoveAll(s => s.OffsetMs >= 15_000 && s.OffsetMs <= 25_000);
        var missingReport = WorkSessionAnalyzer.Analyze(missingSampleSession);
        var mMissing = Assert.Single(missingReport.MarkerReports);
        Assert.Equal(20, mMissing.ValidSamples);
        Assert.True(mMissing.InsufficientData);
        Assert.False(mMissing.LowMemoryAlert);

        // Nulos nunca contam como 0% de RAM: 24 válidas em 40% + 7 nulos na janela => 0 s abaixo de 10%
        var highWithNulls = BuildSession(60, sec => sec >= 15 && sec <= 21 ? null : 40.0, markerOffsetsMs: MarkerAt30s);
        var highReport = WorkSessionAnalyzer.Analyze(highWithNulls);
        var mHigh = Assert.Single(highReport.MarkerReports);
        Assert.Equal(24, mHigh.ValidSamples);
        Assert.False(mHigh.InsufficientData);
        Assert.Equal(0, mHigh.LowMemorySamples);
        Assert.False(mHigh.LowMemoryAlert);
    }

    [Fact]
    public void IncompleteWindow_MarkerNearStartOrEnd_FlagsWindowIncomplete()
    {
        var session = BuildSession(60, _ => 30.0, markerOffsetsMs: MarkersEdgeAndMid);
        var report = WorkSessionAnalyzer.Analyze(session);
        Assert.Equal(3, report.MarkerReports.Count);

        var startMarker = report.MarkerReports[0];
        Assert.True(startMarker.WindowIncomplete);
        Assert.Equal(0L, startMarker.WindowStartMs);
        Assert.Equal(20_000L, startMarker.WindowEndMs);
        Assert.NotEmpty(startMarker.DetailedNotes);

        var midMarker = report.MarkerReports[1];
        Assert.False(midMarker.WindowIncomplete);
        Assert.Equal(15_000L, midMarker.WindowStartMs);
        Assert.Equal(45_000L, midMarker.WindowEndMs);

        var endMarker = report.MarkerReports[2];
        Assert.True(endMarker.WindowIncomplete);
        Assert.Equal(40_000L, endMarker.WindowStartMs);
        Assert.Equal(60_000L, endMarker.WindowEndMs);
    }

    [Fact]
    public void OverlappingMarkers_DeduplicateUniqueSecondsBelowLowMemory()
    {
        // 25 segundos abaixo de 10% (seg 30..54), cobertos pelas duas janelas [25..55] e [30..60]
        var session = BuildSession(90, sec => sec >= 30 && sec < 55 ? 6.0 : 35.0, markerOffsetsMs: OverlappingMarkerOffsets);
        // Amostra duplicada no mesmo segundo (bucket 40) também deve ser deduplicada
        session.Samples.Add(new CaptureSample { Second = 41, OffsetMs = 40_200L, AvailableMemoryPct = 5.0, RamAvailGB = 0.8 });

        var report = WorkSessionAnalyzer.Analyze(session);
        Assert.Equal(2, report.MarkerReports.Count);
        Assert.All(report.MarkerReports, m =>
        {
            Assert.True(m.LowMemoryAlert);
            Assert.Equal(25, m.LowMemorySamples);
        });
        Assert.Equal(2, report.LowMemoryWindowsCount);
        Assert.Equal(25, report.UniqueSecondsBelowLowMemory);
    }

    [Fact]
    public void DeduplicateSamples_PreservesDistinct1HzSamplesAcrossEarlyWakeups()
    {
        var samples = new List<CaptureSample>
        {
            new() { Second = 1, OffsetMs = 1005L, AvailableMemoryPct = 30.0 },
            new() { Second = 2, OffsetMs = 1998L, AvailableMemoryPct = 28.0 },
            new() { Second = 2, OffsetMs = 2050L, AvailableMemoryPct = 27.0 },
        };

        var dedup = WorkSessionAnalyzer.DeduplicateSamples(samples);
        Assert.Equal(2, dedup.Count);
        Assert.Equal(1005L, dedup[0].OffsetMs);
        Assert.Equal(1998L, dedup[1].OffsetMs);
    }

    [Fact]
    public void UnmarkedSession_PopulatesMeasuredPeakSummaryWithoutClaimingPerceivedSlowdown()
    {
        Loc.Set("pt-BR");
        var session = BuildSession(
            60,
            sec => sec >= 10 && sec < 15 ? 7.5 : 35.0,
            diskLatencyAt: _ => 14.2);

        var report = WorkSessionAnalyzer.Analyze(session);
        Assert.Equal(0, report.MarkerCount);
        Assert.Empty(report.MarkerReports);
        Assert.Equal(0, report.LowMemoryWindowsCount);
        Assert.Equal(5, report.UniqueSecondsBelowLowMemory);

        var summary = report.UnmarkedPeakSummary;
        Assert.NotNull(summary);
        Assert.Contains("Nenhuma travada foi marcada", summary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("5 s", summary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("14", summary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AdjustMarker_ShiftsTimestampAndClampsToSessionBounds()
    {
        var session = BuildSession(60, _ => 30.0, markerOffsetsMs: MarkerAt20s);

        Assert.True(session.AdjustMarker(0, -5_000));
        Assert.Equal(15_000L, session.Markers[0].OffsetMs);

        Assert.True(session.AdjustMarker(0, -30_000));
        Assert.Equal(0L, session.Markers[0].OffsetMs);

        Assert.True(session.AdjustMarker(0, 90_000));
        Assert.Equal(60_000L, session.Markers[0].OffsetMs);

        Assert.False(session.AdjustMarker(-1, -5_000));
        Assert.False(session.AdjustMarker(1, -5_000));
    }

    [Fact]
    public void DiskReadLatencyP95_ElevatedSetsHighPriority_AndNullHandledCleanly()
    {
        // Elevada (>= 20 ms e >= 1.5x linha de base 5 ms) durante janela com RAM baixa
        var elevated = BuildSession(
            60,
            sec => sec >= 20 && sec < 42 ? 6.0 : 35.0,
            diskLatencyAt: sec => sec >= 15 && sec <= 45 ? 28.0 : 5.0,
            markerOffsetsMs: MarkerAt30s);
        var mElev = Assert.Single(WorkSessionAnalyzer.Analyze(elevated).MarkerReports);
        Assert.True(mElev.LowMemoryAlert);
        Assert.Equal(28.0, mElev.DiskReadLatencyP95Ms);
        Assert.Equal(5.0, mElev.SessionBaselineDiskLatencyP95Ms);
        Assert.True(mElev.DiskLatencyElevated);
        Assert.True(mElev.PriorityHigh);
        Assert.Equal("high", mElev.Confidence);

        // Abaixo de 1.5x da linha de base (24 ms vs base 20 ms -> limiar seria 30 ms)
        var notRelative = BuildSession(
            60,
            sec => sec >= 20 && sec < 42 ? 6.0 : 35.0,
            diskLatencyAt: sec => sec >= 15 && sec <= 45 ? 24.0 : 20.0,
            markerOffsetsMs: MarkerAt30s);
        var mNotRel = Assert.Single(WorkSessionAnalyzer.Analyze(notRelative).MarkerReports);
        Assert.True(mNotRel.LowMemoryAlert);
        Assert.False(mNotRel.DiskLatencyElevated);
        Assert.False(mNotRel.PriorityHigh);
        Assert.Equal("moderate", mNotRel.Confidence);

        // Latência nula tratada sem exceção
        var nullDisk = BuildSession(
            60,
            sec => sec >= 20 && sec < 42 ? 6.0 : 35.0,
            diskLatencyAt: _ => null,
            markerOffsetsMs: MarkerAt30s);
        var mNull = Assert.Single(WorkSessionAnalyzer.Analyze(nullDisk).MarkerReports);
        Assert.Null(mNull.DiskReadLatencyP95Ms);
        Assert.Null(mNull.SessionBaselineDiskLatencyP95Ms);
        Assert.False(mNull.DiskLatencyElevated);
        Assert.True(mNull.LowMemoryAlert);
        Assert.False(mNull.PriorityHigh);
        Assert.Equal("moderate", mNull.Confidence);
        Assert.NotEmpty(mNull.DetailedNotes);
    }

    [Fact]
    public void SessionStore_RoundTripsRotatesDeletesValidatesSchemaAndPreservesSnapshots()
    {
        var root = Path.Combine(Path.GetTempPath(), "wd_sessions_" + Guid.NewGuid().ToString("N"));
        var sessionsDir = Path.Combine(root, "sessions");
        var snapshotsDir = Path.Combine(root, "snapshots");
        try
        {
            Directory.CreateDirectory(snapshotsDir);
            var snapshotSentinel = Path.Combine(snapshotsDir, "snapshot_keep.json");
            File.WriteAllText(snapshotSentinel, "{\"keep\":true}");

            var store = new SessionStore(sessionsDir, maxSessions: 3);
            var baseUtc = new DateTime(2026, 12, 25, 10, 0, 0, DateTimeKind.Utc);
            string firstSavedPath = "";
            string lastSavedPath = "";

            for (int i = 0; i < 5; i++)
            {
                var s = BuildSession(
                    30,
                    sec => sec < 5 ? 8.0 : 35.0,
                    diskLatencyAt: _ => 10.0 + i,
                    markerOffsetsMs: MarkerAt15s,
                    profile: i == 4 ? "gaming" : "work",
                    startedAtUtc: baseUtc.AddMinutes(i),
                    includeTopProcesses: true);
                s.SessionId = $"1111111{i}-0000-0000-0000-000000000000";
                var path = store.Save(s);
                if (i == 0) firstSavedPath = path;
                if (i == 4) lastSavedPath = path;
            }

            // Rotação mantém apenas as 3 mais recentes (i = 4, 3, 2)
            var all = store.List();
            Assert.Equal(3, all.Count);
            Assert.False(File.Exists(firstSavedPath));
            Assert.Equal("11111114-0000-0000-0000-000000000000", all[0].Session.SessionId);
            Assert.Equal("11111112-0000-0000-0000-000000000000", all[2].Session.SessionId);

            // Filtro por perfil e round-trip completo
            Assert.Equal(2, store.List("work").Count);
            Assert.Single(store.List("gaming"));
            var loaded = SessionStore.Load(lastSavedPath);
            Assert.Equal("gaming", loaded.Profile);
            Assert.Equal(30, loaded.Samples.Count);
            Assert.Single(loaded.Markers);
            Assert.Equal(15_000L, loaded.Markers[0].OffsetMs);
            Assert.NotNull(loaded.Samples[0].TopProcesses);

            // Delete apenas dentro da pasta de sessões
            Assert.False(store.Delete(snapshotSentinel));
            Assert.True(File.Exists(snapshotSentinel));
            Assert.True(store.Delete(lastSavedPath));
            Assert.False(store.Delete(lastSavedPath));
            Assert.Equal(2, store.List().Count);

            // ClearAll limpa só sessões e preserva pasta irmã snapshots
            Assert.Equal(2, store.ClearAll());
            Assert.Empty(store.List());
            Assert.True(File.Exists(snapshotSentinel));
            Assert.Equal("{\"keep\":true}", File.ReadAllText(snapshotSentinel));

            // SchemaVersion incompatível lança NotSupportedException
            Assert.Throws<NotSupportedException>(() => SessionStore.Deserialize("{\"schemaVersion\":99,\"profile\":\"work\"}"));
            var badSchemaFile = Path.Combine(sessionsDir, "session_bad_schema.json");
            File.WriteAllText(badSchemaFile, "{\"schemaVersion\":99,\"profile\":\"work\"}");
            Assert.Throws<NotSupportedException>(() => SessionStore.Load(badSchemaFile));
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
        }
    }

    [Fact]
    public void SessionComparator_EvaluatesVerdictsNormalizationProfilesAndHardwareWarnings()
    {
        var heavy = BuildSession(60, sec => sec < 25 ? 6.0 : 30.0, _ => 32.0, markerOffsetsMs: TwoMarkers);
        var light = BuildSession(60, sec => sec < 5 ? 6.0 : 45.0, _ => 8.0);

        // Improved
        var improved = SessionComparator.Compare(heavy, light);
        Assert.True(improved.Compatible);
        Assert.False(improved.UsedNormalizedRates);
        Assert.Equal(ComparisonVerdict.Improved, improved.Verdict);
        Assert.Equal(-20, improved.DeltaLowRamSec);
        Assert.Equal(-2, improved.DeltaMarkers);

        // Worsened
        var worsened = SessionComparator.Compare(light, heavy);
        Assert.True(worsened.Compatible);
        Assert.Equal(ComparisonVerdict.Worsened, worsened.Verdict);
        Assert.Equal(20, worsened.DeltaLowRamSec);

        // Mixed (RAM melhorou, latência de disco piorou)
        var mixedBefore = BuildSession(60, sec => sec < 25 ? 6.0 : 30.0, _ => 5.0, markerOffsetsMs: MarkerAt30s);
        var mixedAfter = BuildSession(60, sec => sec < 5 ? 6.0 : 35.0, _ => 28.0, markerOffsetsMs: MarkerAt30s);
        var mixed = SessionComparator.Compare(mixedBefore, mixedAfter);
        Assert.True(mixed.Compatible);
        Assert.Equal(ComparisonVerdict.Mixed, mixed.Verdict);

        // Inconclusive (< 24 amostras válidas)
        var sparse = BuildSession(60, sec => sec < 20 ? 8.0 : null, _ => 10.0);
        var inconclusive = SessionComparator.Compare(sparse, light);
        Assert.True(inconclusive.Compatible);
        Assert.Equal(ComparisonVerdict.Inconclusive, inconclusive.Verdict);
        Assert.NotEmpty(inconclusive.Warnings);

        // Normalização por duração: 5 min (300 s) vs 10 min (600 s) com mesmo nº bruto de segundos baixos (60 s) e marcações (3)
        // Em 5 min: 20% low RAM e 0.60/min; em 10 min: 10% low RAM e 0.30/min -> Improved com taxas normalizadas
        var s5Min = BuildSession(300, sec => sec < 60 ? 7.0 : 40.0, _ => 10.0, markerOffsetsMs: ThreeMarkers5Min);
        var s10Min = BuildSession(600, sec => sec < 60 ? 7.0 : 40.0, _ => 10.0, markerOffsetsMs: ThreeMarkers10Min);
        var norm = SessionComparator.Compare(s5Min, s10Min);
        Assert.True(norm.Compatible);
        Assert.True(norm.UsedNormalizedRates);
        Assert.Equal(ComparisonVerdict.Improved, norm.Verdict);
        Assert.Equal(20.0, norm.BeforeLowRamPctOfSession);
        Assert.Equal(10.0, norm.AfterLowRamPctOfSession);
        Assert.Equal(0.6, norm.BeforeMarkersPerMin);
        Assert.Equal(0.3, norm.AfterMarkersPerMin);
        Assert.NotEmpty(norm.Warnings);

        // Perfis incompatíveis (work vs gaming)
        var gaming = BuildSession(60, _ => 40.0, profile: "gaming");
        var incompat = SessionComparator.Compare(heavy, gaming);
        Assert.False(incompat.Compatible);
        Assert.Equal(ComparisonVerdict.Inconclusive, incompat.Verdict);
        Assert.False(string.IsNullOrWhiteSpace(incompat.IncompatibleReason));

        // Improved apenas por latência de disco/marcações (mesmos segundos de pouca RAM): omite "(0 s ...)"
        var sameRamSlowDisk = BuildSession(60, sec => sec < 10 ? 6.0 : 40.0, _ => 35.0, markerOffsetsMs: MarkerAt30s);
        var sameRamFastDisk = BuildSession(60, sec => sec < 10 ? 6.0 : 40.0, _ => 6.0);
        var diskImproved = SessionComparator.Compare(sameRamSlowDisk, sameRamFastDisk);
        Assert.True(diskImproved.Compatible);
        Assert.False(diskImproved.UsedNormalizedRates);
        Assert.Equal(ComparisonVerdict.Improved, diskImproved.Verdict);
        Assert.Equal(0, diskImproved.DeltaLowRamSec);
        Assert.DoesNotContain("0 s", diskImproved.SummaryText, StringComparison.OrdinalIgnoreCase);

        // Aviso de troca de hardware
        var otherHw = BuildSession(60, sec => sec < 5 ? 6.0 : 45.0, _ => 8.0, hardwareFingerprint: "hw-upgraded-9999");
        var hwCmp = SessionComparator.Compare(heavy, otherHw);
        Assert.True(hwCmp.Compatible);
        Assert.Contains(hwCmp.Warnings, w => w.Contains("hardware", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void WorkCapture_InEnglish_HasNoPortugueseLeak()
    {
        Loc.Set("en");
        try
        {
            // Analisador: janela incompleta + alerta prioritário + WinDiag ativo + multi-processo
            var sAlert = BuildSession(
                60,
                sec => sec < 25 ? 6.0 : 35.0,
                diskLatencyAt: sec => sec <= 25 ? 30.0 : 5.0,
                markerOffsetsMs: MarkerAt10s,
                includeTopProcesses: true);
            var repAlert = WorkSessionAnalyzer.Analyze(sAlert);
            Assert.DoesNotMatch(PtLeak, repAlert.SharedMemoryCaveat ?? "");
            foreach (var m in repAlert.MarkerReports)
            {
                Assert.DoesNotMatch(PtLeak, m.SimpleTitle);
                Assert.DoesNotMatch(PtLeak, m.SimpleSummary);
                Assert.DoesNotMatch(PtLeak, m.NextTest);
                foreach (var note in m.DetailedNotes) Assert.DoesNotMatch(PtLeak, note);
            }

            // Analisador: dados insuficientes, sem alerta (com e sem disco elevado) e sessão sem marcações
            var sInsuff = BuildSession(60, sec => sec < 15 ? 5.0 : null, diskLatencyAt: _ => null, markerOffsetsMs: MarkerAt30s);
            var mInsuff = Assert.Single(WorkSessionAnalyzer.Analyze(sInsuff).MarkerReports);
            Assert.DoesNotMatch(PtLeak, mInsuff.SimpleTitle);
            Assert.DoesNotMatch(PtLeak, mInsuff.SimpleSummary);
            Assert.DoesNotMatch(PtLeak, mInsuff.NextTest);
            foreach (var note in mInsuff.DetailedNotes) Assert.DoesNotMatch(PtLeak, note);

            var sOkDiskHigh = BuildSession(60, _ => 45.0, diskLatencyAt: sec => sec >= 15 && sec <= 45 ? 35.0 : 4.0, markerOffsetsMs: MarkerAt30s);
            var mOkDiskHigh = Assert.Single(WorkSessionAnalyzer.Analyze(sOkDiskHigh).MarkerReports);
            Assert.DoesNotMatch(PtLeak, mOkDiskHigh.SimpleTitle);
            Assert.DoesNotMatch(PtLeak, mOkDiskHigh.SimpleSummary);
            Assert.DoesNotMatch(PtLeak, mOkDiskHigh.NextTest);

            var sOk = BuildSession(60, _ => 45.0, diskLatencyAt: _ => null, markerOffsetsMs: MarkerAt30s);
            var mOk = Assert.Single(WorkSessionAnalyzer.Analyze(sOk).MarkerReports);
            Assert.DoesNotMatch(PtLeak, mOk.SimpleTitle);
            Assert.DoesNotMatch(PtLeak, mOk.SimpleSummary);
            Assert.DoesNotMatch(PtLeak, mOk.NextTest);

            var sUnmarked = BuildSession(60, sec => sec < 5 ? 7.0 : 40.0, diskLatencyAt: _ => 12.0);
            var unmarked = WorkSessionAnalyzer.Analyze(sUnmarked).UnmarkedPeakSummary;
            Assert.NotNull(unmarked);
            Assert.DoesNotMatch(PtLeak, unmarked);

            // Comparador: todos os vereditos, avisos e incompatibilidades
            var heavy = BuildSession(60, sec => sec < 25 ? 6.0 : 30.0, _ => 30.0, markerOffsetsMs: MarkerAt30s);
            var light = BuildSession(60, sec => sec < 5 ? 6.0 : 45.0, _ => 6.0, hardwareFingerprint: "hw-other-2", logicalProcessors: 16);
            var mixedAfter = BuildSession(60, sec => sec < 5 ? 6.0 : 45.0, _ => 40.0, markerOffsetsMs: MarkerAt30s);
            var s10Min = BuildSession(600, sec => sec < 60 ? 7.0 : 40.0, _ => 10.0);
            var gaming = BuildSession(60, _ => 40.0, profile: "gaming");
            var diffMetricVer = BuildSession(60, _ => 40.0);
            diffMetricVer.MetricVersion = 2;
            var sameRamSlowDisk = BuildSession(60, sec => sec < 10 ? 6.0 : 40.0, _ => 35.0, markerOffsetsMs: MarkerAt30s);
            var sameRamFastDisk = BuildSession(60, sec => sec < 10 ? 6.0 : 40.0, _ => 6.0);
            var diskImprovedEn = SessionComparator.Compare(sameRamSlowDisk, sameRamFastDisk);
            Assert.Equal(ComparisonVerdict.Improved, diskImprovedEn.Verdict);
            Assert.DoesNotContain("0 s", diskImprovedEn.SummaryText, StringComparison.OrdinalIgnoreCase);

            var comparisons = new[]
            {
                SessionComparator.Compare(heavy, light),
                SessionComparator.Compare(light, heavy),
                SessionComparator.Compare(heavy, mixedAfter),
                SessionComparator.Compare(sInsuff, light),
                SessionComparator.Compare(heavy, s10Min),
                SessionComparator.Compare(heavy, gaming),
                SessionComparator.Compare(heavy, diffMetricVer),
                diskImprovedEn,
            };

            foreach (var cmp in comparisons)
            {
                Assert.DoesNotMatch(PtLeak, cmp.SummaryText);
                Assert.DoesNotMatch(PtLeak, cmp.IncompatibleReason ?? "");
                foreach (var w in cmp.Warnings) Assert.DoesNotMatch(PtLeak, w);
            }

            var ex = Assert.Throws<NotSupportedException>(() => SessionStore.Deserialize("{\"schemaVersion\":99}"));
            Assert.DoesNotMatch(PtLeak, ex.Message);
        }
        finally { Loc.Set("pt-BR"); }
    }

    [Fact]
    public void UserPrefs_SessionRetention_DefaultsClampsAndRoundTrips()
    {
        Assert.Equal(30, new UserPrefs().SessionRetentionCount);
        Assert.Equal(1, UserPrefs.ClampSessionRetention(0));
        Assert.Equal(1, UserPrefs.ClampSessionRetention(-10));
        Assert.Equal(60, UserPrefs.ClampSessionRetention(60));
        Assert.Equal(200, UserPrefs.ClampSessionRetention(250));

        var dir = Path.Combine(Path.GetTempPath(), "wd_prefs_" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "settings.json");
        try
        {
            Directory.CreateDirectory(dir);

            File.WriteAllText(path, "{\"sessionRetentionCount\": 0}");
            Assert.Equal(30, UserPrefs.Load(path).SessionRetentionCount);

            File.WriteAllText(path, "{\"sessionRetentionCount\": -5}");
            Assert.Equal(30, UserPrefs.Load(path).SessionRetentionCount);

            File.WriteAllText(path, "{\"sessionRetentionCount\": 999}");
            Assert.Equal(200, UserPrefs.Load(path).SessionRetentionCount);

            var custom = new UserPrefs { SessionRetentionCount = 60 };
            Assert.True(custom.Save(path));
            Assert.Equal(60, UserPrefs.Load(path).SessionRetentionCount);
        }
        finally
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void SessionStore_RespectsCustomMaxSessionsAndClearAllKeepsUnrelatedFiles()
    {
        var root = Path.Combine(Path.GetTempPath(), "wd_ret_" + Guid.NewGuid().ToString("N"));
        var sessionsDir = Path.Combine(root, "sessions");
        var otherDir = Path.Combine(root, "other");
        try
        {
            Directory.CreateDirectory(sessionsDir);
            Directory.CreateDirectory(otherDir);
            var unrelatedInSessions = Path.Combine(sessionsDir, "notes.txt");
            var unrelatedInOther = Path.Combine(otherDir, "keep.json");
            File.WriteAllText(unrelatedInSessions, "keep me");
            File.WriteAllText(unrelatedInOther, "{\"ok\":true}");

            var store = new SessionStore(sessionsDir, maxSessions: 2);
            var baseUtc = new DateTime(2026, 12, 26, 6, 0, 0, DateTimeKind.Utc);
            for (int i = 0; i < 4; i++)
            {
                var s = BuildSession(10, _ => 40.0, startedAtUtc: baseUtc.AddMinutes(i));
                s.SessionId = $"2222222{i}-0000-0000-0000-000000000000";
                store.Save(s);
            }

            var remaining = store.List();
            Assert.Equal(2, remaining.Count);
            Assert.Equal("22222223-0000-0000-0000-000000000000", remaining[0].Session.SessionId);
            Assert.Equal("22222222-0000-0000-0000-000000000000", remaining[1].Session.SessionId);

            Assert.Equal(2, store.ClearAll());
            Assert.Empty(store.List());
            Assert.True(File.Exists(unrelatedInSessions));
            Assert.True(File.Exists(unrelatedInOther));
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
        }
    }
}
