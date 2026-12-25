using System.Security.Cryptography;
using System.Text;
using WinDiag.Core.Model;

namespace WinDiag.Core.Live;

/// <summary>Snapshot leve de um aplicativo agrupado por nome durante a captura de Trabalho.</summary>
public sealed class ProcessSample
{
    /// <summary>Nome agrupado do aplicativo.</summary>
    public string AppName { get; set; } = "";
    /// <summary>CPU total usada pelo aplicativo (% da capacidade total da CPU).</summary>
    public double CpuTotalPct { get; set; }
    /// <summary>Soma do working set dos processos do aplicativo, em MB (inclui páginas compartilhadas).</summary>
    public double WorkingSetMB { get; set; }
    /// <summary>Quantidade de processos agrupados.</summary>
    public int ProcessCount { get; set; }
    /// <summary>true se inclui o próprio processo WinDiag.</summary>
    public bool IsWinDiag { get; set; }
}

/// <summary>Marcação manual feita pelo usuário durante uma captura (ex.: "Travou agora").</summary>
public sealed class CaptureMarker
{
    /// <summary>Deslocamento em ms desde o início da captura (relógio monotônico).</summary>
    public long OffsetMs { get; set; }
    /// <summary>Tipo da marcação (padrão: "slowdown").</summary>
    public string Kind { get; set; } = "slowdown";
    /// <summary>Nota opcional.</summary>
    public string? Note { get; set; }
}

/// <summary>Sessão estruturada de captura (Jogos ou Trabalho), serializável em JSON versionado.</summary>
public sealed class CaptureSession
{
    /// <summary>Versão do contrato JSON da sessão.</summary>
    public int SchemaVersion { get; set; } = 1;
    /// <summary>Versão das fórmulas/unidades das métricas.</summary>
    public int MetricVersion { get; set; } = 1;
    /// <summary>Identificador único da sessão.</summary>
    public string SessionId { get; set; } = Guid.NewGuid().ToString("D");
    /// <summary>Perfil da sessão ("work" ou "gaming").</summary>
    public string Profile { get; set; } = "work";
    /// <summary>Horário de início em UTC.</summary>
    public DateTime StartedAtUtc { get; set; } = DateTime.UtcNow;
    /// <summary>Intervalo nominal entre amostras, em ms.</summary>
    public int IntervalMs { get; set; } = 1000;
    /// <summary>Duração efetiva da captura, em ms.</summary>
    public long DurationMs { get; set; }
    /// <summary>Processadores lógicos ativos na máquina.</summary>
    public int LogicalProcessors { get; set; } = Environment.ProcessorCount;
    /// <summary>RAM visível ao Windows, em MiB (denominador de <c>AvailableMemoryPct</c>).</summary>
    public long? TotalVisibleMemoryMiB { get; set; }
    /// <summary>Impressão digital local de hardware (excluída de exportações compartilháveis).</summary>
    public string? HardwareFingerprint { get; set; }
    /// <summary>true se a captura foi cancelada antes do fim.</summary>
    public bool Cancelled { get; set; }
    /// <summary>Marcações feitas pelo usuário.</summary>
    public List<CaptureMarker> Markers { get; set; } = new();
    /// <summary>Amostras coletadas.</summary>
    public List<CaptureSample> Samples { get; set; } = new();

    /// <summary>Gera hash curto local para detectar troca de hardware entre sessões.</summary>
    public static string? ComputeHardwareFingerprint(SystemFacts? facts)
    {
        if (facts is null) return null;
        var key = $"{facts.CpuName}|{Math.Round(facts.RamForThresholdGB, 1)}|{facts.BoardModel}";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        return Convert.ToHexString(bytes)[..16].ToLowerInvariant();
    }

    /// <summary>Ajusta o instante de uma marcação dentro de <c>[0, duração]</c>.</summary>
    public bool AdjustMarker(int index, long deltaMs)
    {
        if (index < 0 || index >= Markers.Count) return false;
        long maxMs = Math.Max(DurationMs, Samples.Count > 0 ? Samples.Max(s => s.OffsetMs) : 0L);
        Markers[index].OffsetMs = Math.Clamp(Markers[index].OffsetMs + deltaMs, 0L, maxMs);
        return true;
    }
}

/// <summary>Análise de uma janela ±15 s ao redor de uma marcação "Travou agora".</summary>
public sealed class MarkerWindowReport
{
    /// <summary>Índice da marcação na sessão.</summary>
    public int MarkerIndex { get; init; }
    /// <summary>Deslocamento da marcação em ms.</summary>
    public long OffsetMs { get; init; }
    /// <summary>Início da janela em ms.</summary>
    public long WindowStartMs { get; init; }
    /// <summary>Fim da janela em ms.</summary>
    public long WindowEndMs { get; init; }
    /// <summary>true se a marcação ficou perto do início ou fim da sessão (menos de 15 s de cada lado).</summary>
    public bool WindowIncomplete { get; init; }
    /// <summary>Quantidade de amostras válidas (RAM %) na janela.</summary>
    public int ValidSamples { get; init; }
    /// <summary>Segundos com RAM disponível abaixo de 10% na janela.</summary>
    public int LowMemorySamples { get; init; }
    /// <summary>Mínimo de RAM disponível (%) na janela.</summary>
    public double? MinAvailableMemoryPct { get; init; }
    /// <summary>Mediana de RAM disponível (%) na janela.</summary>
    public double? MedianAvailableMemoryPct { get; init; }
    /// <summary>Latência P95 de leitura de disco (ms) na janela.</summary>
    public double? DiskReadLatencyP95Ms { get; init; }
    /// <summary>Latência P95 de leitura de disco (ms) no restante da sessão.</summary>
    public double? SessionBaselineDiskLatencyP95Ms { get; init; }
    /// <summary>true se a latência de disco subiu acima da linha de base na janela.</summary>
    public bool DiskLatencyElevated { get; init; }
    /// <summary>true se a cobertura ficou abaixo do mínimo (24 amostras válidas).</summary>
    public bool InsufficientData { get; init; }
    /// <summary>true se há cobertura suficiente e ao menos 20 s abaixo de 10% de RAM.</summary>
    public bool LowMemoryAlert { get; init; }
    /// <summary>true quando a falta de RAM coincide com aumento de latência de disco.</summary>
    public bool PriorityHigh { get; init; }
    /// <summary>Nível de confiança ("none", "moderate" ou "high").</summary>
    public string Confidence { get; init; } = "none";
    /// <summary>Aplicativo com maior uso de memória na janela.</summary>
    public string? TopMemoryApp { get; init; }
    /// <summary>Working set (MB) do aplicativo líder de memória.</summary>
    public double? TopMemoryAppWorkingSetMB { get; init; }
    /// <summary>Aplicativo com maior uso de CPU na janela.</summary>
    public string? TopCpuApp { get; init; }
    /// <summary>CPU total (%) do aplicativo líder.</summary>
    public double? TopCpuAppPct { get; init; }
    /// <summary>true se o próprio WinDiag apareceu entre os processos medidos na janela.</summary>
    public bool WinDiagActiveInWindow { get; init; }
    /// <summary>Título curto para o modo Simples.</summary>
    public string SimpleTitle { get; init; } = "";
    /// <summary>Explicação objetiva para o modo Simples.</summary>
    public string SimpleSummary { get; init; } = "";
    /// <summary>Próximo teste sugerido.</summary>
    public string NextTest { get; init; } = "";
    /// <summary>Notas adicionais do modo Detalhado.</summary>
    public List<string> DetailedNotes { get; } = new();
}

/// <summary>Resumo interpretado de uma sessão de Trabalho.</summary>
public sealed class WorkSessionReport
{
    /// <summary>ID da sessão analisada.</summary>
    public string SessionId { get; init; } = "";
    /// <summary>Perfil da sessão.</summary>
    public string Profile { get; init; } = "work";
    /// <summary>Duração em ms.</summary>
    public long DurationMs { get; init; }
    /// <summary>Total de amostras únicas com RAM % válida.</summary>
    public int ValidSamples { get; init; }
    /// <summary>Mediana de RAM disponível (GB).</summary>
    public double? MedianAvailableMemoryGB { get; init; }
    /// <summary>Mediana de RAM disponível (%).</summary>
    public double? MedianAvailableMemoryPct { get; init; }
    /// <summary>Mínimo de RAM disponível (%).</summary>
    public double? MinAvailableMemoryPct { get; init; }
    /// <summary>Segundos únicos abaixo de 10% de RAM (sem dupla contagem em marcações sobrepostas).</summary>
    public int UniqueSecondsBelowLowMemory { get; init; }
    /// <summary>Quantidade de janelas marcadas com alerta de pouca RAM.</summary>
    public int LowMemoryWindowsCount { get; init; }
    /// <summary>Latência de leitura de disco P95 (ms) da sessão.</summary>
    public double? DiskReadLatencyP95Ms { get; init; }
    /// <summary>Páginas lidas/s (P95) da sessão.</summary>
    public double? PagesInputP95 { get; init; }
    /// <summary>Uso do arquivo de paginação P95 (%).</summary>
    public double? PageFileUsageP95Pct { get; init; }
    /// <summary>CPU total P95 (%).</summary>
    public double? CpuTotalP95Pct { get; init; }
    /// <summary>Total de marcações feitas na sessão.</summary>
    public int MarkerCount { get; init; }
    /// <summary>Análise por marcação.</summary>
    public List<MarkerWindowReport> MarkerReports { get; } = new();
    /// <summary>Resumo dos picos quando não há marcações (não afirma lentidão percebida).</summary>
    public string? UnmarkedPeakSummary { get; init; }
    /// <summary>Aviso sobre dupla contagem de páginas compartilhadas em working set.</summary>
    public string? SharedMemoryCaveat { get; init; }
}

/// <summary>Analisa sessões de captura e janelas ±15 s em torno de marcações.</summary>
public static class WorkSessionAnalyzer
{
    /// <summary>Metade da janela ao redor da marcação (15 s).</summary>
    public const long WindowHalfMs = 15_000;
    /// <summary>Mínimo de amostras válidas na janela de 30 s para emitir alerta de duração.</summary>
    public const int MinValidSamplesInWindow = 24;
    /// <summary>Mínimo de segundos com RAM baixa na janela para alertar.</summary>
    public const int MinLowMemorySecondsInWindow = 20;
    /// <summary>Limiar de RAM disponível (%) considerado baixo.</summary>
    public const double LowMemoryThresholdPct = 10.0;
    /// <summary>Limiar mínimo (ms) para considerar latência de leitura de disco elevada.</summary>
    private const double ElevatedDiskLatencyMs = 20.0;

    /// <summary>Analisa uma sessão de captura completa.</summary>
    public static WorkSessionReport Analyze(CaptureSession session)
    {
        var dedup = DeduplicateSamples(session.Samples);
        long durMs = session.DurationMs > 0 ? session.DurationMs : (dedup.Count > 0 ? dedup.Max(s => s.OffsetMs) : 0L);

        var ramPctVals = dedup.Where(s => s.AvailableMemoryPct.HasValue).Select(s => s.AvailableMemoryPct).ToList();
        var ramGbVals = dedup.Where(s => s.RamAvailGB.HasValue).Select(s => s.RamAvailGB).ToList();
        var diskVals = dedup.Where(s => s.DiskReadLatencyMs.HasValue).Select(s => s.DiskReadLatencyMs).ToList();
        var pagesVals = dedup.Where(s => s.HardFaultsPerSec.HasValue).Select(s => s.HardFaultsPerSec).ToList();
        var pfVals = dedup.Where(s => s.PageFileUsagePct.HasValue).Select(s => s.PageFileUsagePct).ToList();
        var cpuVals = dedup.Where(s => s.CpuPct.HasValue).Select(s => s.CpuPct).ToList();

        int uniqueLowRam = dedup.Count(s => s.AvailableMemoryPct.HasValue && s.AvailableMemoryPct.Value < LowMemoryThresholdPct);
        bool hasMultiProc = dedup.Any(s => s.TopProcesses is { Count: > 0 } tp && tp.Any(p => p.ProcessCount > 1));

        var rep = new WorkSessionReport
        {
            SessionId = session.SessionId,
            Profile = session.Profile,
            DurationMs = durMs,
            ValidSamples = ramPctVals.Count,
            MedianAvailableMemoryGB = ramGbVals.Count > 0 ? Math.Round(Capture.Percentile(ramGbVals, 50), 2) : null,
            MedianAvailableMemoryPct = ramPctVals.Count > 0 ? Math.Round(Capture.Percentile(ramPctVals, 50), 1) : null,
            MinAvailableMemoryPct = ramPctVals.Count > 0 ? Math.Round(ramPctVals.Min(x => x!.Value), 1) : null,
            UniqueSecondsBelowLowMemory = uniqueLowRam,
            DiskReadLatencyP95Ms = diskVals.Count > 0 ? Math.Round(Capture.Percentile(diskVals, 95), 1) : null,
            PagesInputP95 = pagesVals.Count > 0 ? Math.Round(Capture.Percentile(pagesVals, 95), 0) : null,
            PageFileUsageP95Pct = pfVals.Count > 0 ? Math.Round(Capture.Percentile(pfVals, 95), 1) : null,
            CpuTotalP95Pct = cpuVals.Count > 0 ? Math.Round(Capture.Percentile(cpuVals, 95), 1) : null,
            MarkerCount = session.Markers.Count,
            SharedMemoryCaveat = hasMultiProc
                ? Loc.T("Ao somar o working set de aplicativos com vários processos, páginas compartilhadas podem ser contadas mais de uma vez.",
                    "When summing working sets across multi-process apps, shared pages may be counted more than once.")
                : null,
        };

        for (int i = 0; i < session.Markers.Count; i++)
        {
            var mr = AnalyzeMarker(i, session.Markers[i], dedup, durMs);
            rep.MarkerReports.Add(mr);
        }

        var lowWinCount = rep.MarkerReports.Count(m => m.LowMemoryAlert);
        if (session.Markers.Count == 0)
        {
            var peakParts = new List<string>();
            if (rep.MinAvailableMemoryPct.HasValue)
                peakParts.Add(Loc.T($"menor RAM disponível: {Fmt.Num(rep.MinAvailableMemoryPct.Value, 1)}%", $"lowest available RAM: {Fmt.Num(rep.MinAvailableMemoryPct.Value, 1)}%"));
            if (rep.UniqueSecondsBelowLowMemory > 0)
                peakParts.Add(Loc.T($"{rep.UniqueSecondsBelowLowMemory} s abaixo de 10% de RAM", $"{rep.UniqueSecondsBelowLowMemory} s below 10% RAM"));
            if (rep.DiskReadLatencyP95Ms.HasValue)
                peakParts.Add(Loc.T($"latência de leitura P95: {Fmt.Num(rep.DiskReadLatencyP95Ms.Value, 1)} ms", $"read latency P95: {Fmt.Num(rep.DiskReadLatencyP95Ms.Value, 1)} ms"));
            if (rep.CpuTotalP95Pct.HasValue)
                peakParts.Add(Loc.T($"CPU total P95: {Fmt.Num(rep.CpuTotalP95Pct.Value, 0)}%", $"total CPU P95: {Fmt.Num(rep.CpuTotalP95Pct.Value, 0)}%"));
            var detail = peakParts.Count > 0 ? string.Join(" · ", peakParts) : Loc.T("sem amostras suficientes", "not enough samples");
            return CopyWithSummary(rep, lowWinCount, Loc.T(
                $"Nenhuma travada foi marcada pelo usuário. Picos medidos na sessão: {detail}.",
                $"No slowdown was marked by the user. Measured session peaks: {detail}."));
        }

        return CopyWithSummary(rep, lowWinCount, null);
    }

    /// <summary>Clona os campos imutáveis ajustando contagem de janelas e resumo sem marcações.</summary>
    private static WorkSessionReport CopyWithSummary(WorkSessionReport src, int lowWinCount, string? unmarked)
    {
        var r = new WorkSessionReport
        {
            SessionId = src.SessionId,
            Profile = src.Profile,
            DurationMs = src.DurationMs,
            ValidSamples = src.ValidSamples,
            MedianAvailableMemoryGB = src.MedianAvailableMemoryGB,
            MedianAvailableMemoryPct = src.MedianAvailableMemoryPct,
            MinAvailableMemoryPct = src.MinAvailableMemoryPct,
            UniqueSecondsBelowLowMemory = src.UniqueSecondsBelowLowMemory,
            LowMemoryWindowsCount = lowWinCount,
            DiskReadLatencyP95Ms = src.DiskReadLatencyP95Ms,
            PagesInputP95 = src.PagesInputP95,
            PageFileUsageP95Pct = src.PageFileUsageP95Pct,
            CpuTotalP95Pct = src.CpuTotalP95Pct,
            MarkerCount = src.MarkerCount,
            UnmarkedPeakSummary = unmarked,
            SharedMemoryCaveat = src.SharedMemoryCaveat,
        };
        r.MarkerReports.AddRange(src.MarkerReports);
        return r;
    }

    /// <summary>Deduplica amostras por segundo (offset arredondado), garantindo que uma amostra nunca conte duas vezes.</summary>
    internal static List<CaptureSample> DeduplicateSamples(IReadOnlyList<CaptureSample> samples)
    {
        var map = new Dictionary<long, CaptureSample>();
        foreach (var s in samples)
        {
            long offset = s.OffsetMs > 0 ? s.OffsetMs : Math.Max(0L, (s.Second - 1) * 1000L);
            long bucket = (long)Math.Round(offset / 1000d);
            if (!map.ContainsKey(bucket))
            {
                s.OffsetMs = offset;
                map[bucket] = s;
            }
        }
        return map.OrderBy(k => k.Key).Select(k => k.Value).ToList();
    }

    /// <summary>Analisa a janela ±15 s em torno de uma marcação.</summary>
    private static MarkerWindowReport AnalyzeMarker(int idx, CaptureMarker marker, List<CaptureSample> all, long durationMs)
    {
        long start = marker.OffsetMs - WindowHalfMs;
        long end = marker.OffsetMs + WindowHalfMs;
        bool incomplete = start < 0 || (durationMs > 0 && end > durationMs);
        long clampedStart = Math.Max(0L, start);
        long clampedEnd = durationMs > 0 ? Math.Min(durationMs, end) : end;

        var inWin = all.Where(s => s.OffsetMs >= clampedStart && s.OffsetMs <= clampedEnd).ToList();
        var rest = all.Where(s => s.OffsetMs < clampedStart || s.OffsetMs > clampedEnd).ToList();

        var winRam = inWin.Where(s => s.AvailableMemoryPct.HasValue).Select(s => s.AvailableMemoryPct).ToList();
        int valid = winRam.Count;
        int lowCount = winRam.Count(v => v!.Value < LowMemoryThresholdPct);

        var winDisk = inWin.Where(s => s.DiskReadLatencyMs.HasValue).Select(s => s.DiskReadLatencyMs).ToList();
        var restDisk = rest.Where(s => s.DiskReadLatencyMs.HasValue).Select(s => s.DiskReadLatencyMs).ToList();
        double? winDiskP95 = winDisk.Count > 0 ? Math.Round(Capture.Percentile(winDisk, 95), 1) : null;
        double? baseDiskP95 = restDisk.Count > 0 ? Math.Round(Capture.Percentile(restDisk, 95), 1) : null;
        bool diskElevated = winDiskP95.HasValue && winDiskP95.Value >= ElevatedDiskLatencyMs
            && (!baseDiskP95.HasValue || winDiskP95.Value >= baseDiskP95.Value * 1.5);

        bool insufficient = valid < MinValidSamplesInWindow;
        bool lowAlert = !insufficient && lowCount >= MinLowMemorySecondsInWindow;
        bool priorityHigh = lowAlert && diskElevated;
        string confidence = insufficient ? "none" : priorityHigh ? "high" : lowAlert ? "moderate" : "none";

        var procs = inWin.Where(s => s.TopProcesses is { Count: > 0 }).SelectMany(s => s.TopProcesses!).ToList();
        var topMem = procs.OrderByDescending(p => p.WorkingSetMB).FirstOrDefault();
        var topCpu = procs.OrderByDescending(p => p.CpuTotalPct).FirstOrDefault();
        bool winDiagSeen = procs.Any(p => p.IsWinDiag);

        string timeStr = TimeSpan.FromMilliseconds(marker.OffsetMs).ToString(@"mm\:ss", System.Globalization.CultureInfo.InvariantCulture);
        string title, summary, next;
        if (insufficient)
        {
            title = Loc.T("Dados insuficientes", "Insufficient data");
            summary = Loc.T(
                $"A marcação em {timeStr} teve apenas {valid} amostra(s) válida(s) na janela de 30 s (mínimo: {MinValidSamplesInWindow}). Lacunas não contam como 0%.",
                $"The marker at {timeStr} had only {valid} valid sample(s) in the 30 s window (minimum: {MinValidSamplesInWindow}). Gaps never count as 0%.");
            next = Loc.T("Repita a captura mantendo o aplicativo aberto até o fim do período.", "Repeat the capture keeping the app open until the end of the period.");
        }
        else if (lowAlert)
        {
            title = priorityHigh
                ? Loc.T("Pouca memória e leitura lenta de disco na lentidão", "Low memory and slow disk reads during slowdown")
                : Loc.T("Pouca memória durante a lentidão", "Low memory during slowdown");
            var appPart = topMem is not null ? Loc.T($" Maior uso de memória medido: {topMem.AppName} ({Fmt.Num(topMem.WorkingSetMB, 0)} MB).", $" Largest measured memory user: {topMem.AppName} ({Fmt.Num(topMem.WorkingSetMB, 0)} MB).") : "";
            var diskPart = diskElevated ? Loc.T($" A latência de leitura do disco também subiu para {Fmt.Num(winDiskP95!.Value, 1)} ms (P95).", $" Disk read latency also rose to {Fmt.Num(winDiskP95!.Value, 1)} ms (P95).") : "";
            summary = Loc.T(
                $"Em {timeStr}, {lowCount} de {valid} s próximos à marcação ficaram abaixo de 10% de RAM disponível.{appPart}{diskPart}",
                $"At {timeStr}, {lowCount} of {valid} s near the marker had less than 10% available RAM.{appPart}{diskPart}");
            next = Loc.T("Feche abas ou aplicativos pesados e repita a mesma tarefa para comparar.", "Close heavy tabs or apps and repeat the same task to compare.");
        }
        else
        {
            title = Loc.T("Sem falta prolongada de memória na marcação", "No prolonged low memory at marker");
            summary = Loc.T(
                $"Em {timeStr}, apenas {lowCount} de {valid} s ficaram abaixo de 10% de RAM disponível (abaixo do critério de {MinLowMemorySecondsInWindow} s).",
                $"At {timeStr}, only {lowCount} of {valid} s fell below 10% available RAM (below the {MinLowMemorySecondsInWindow} s threshold).");
            next = diskElevated
                ? Loc.T("A latência de leitura de disco subiu nessa janela; verifique processos de disco e saúde do SSD.", "Disk read latency rose in this window; check disk activity and SSD health.")
                : Loc.T("Repita a tarefa marcando novamente quando sentir travada para confirmar o padrão.", "Repeat the task marking again when it slows down to confirm the pattern.");
        }

        var rep = new MarkerWindowReport
        {
            MarkerIndex = idx,
            OffsetMs = marker.OffsetMs,
            WindowStartMs = clampedStart,
            WindowEndMs = clampedEnd,
            WindowIncomplete = incomplete,
            ValidSamples = valid,
            LowMemorySamples = lowCount,
            MinAvailableMemoryPct = winRam.Count > 0 ? Math.Round(winRam.Min(x => x!.Value), 1) : null,
            MedianAvailableMemoryPct = winRam.Count > 0 ? Math.Round(Capture.Percentile(winRam, 50), 1) : null,
            DiskReadLatencyP95Ms = winDiskP95,
            SessionBaselineDiskLatencyP95Ms = baseDiskP95,
            DiskLatencyElevated = diskElevated,
            InsufficientData = insufficient,
            LowMemoryAlert = lowAlert,
            PriorityHigh = priorityHigh,
            Confidence = confidence,
            TopMemoryApp = topMem?.AppName,
            TopMemoryAppWorkingSetMB = topMem?.WorkingSetMB,
            TopCpuApp = topCpu?.AppName,
            TopCpuAppPct = topCpu?.CpuTotalPct,
            WinDiagActiveInWindow = winDiagSeen,
            SimpleTitle = title,
            SimpleSummary = summary,
            NextTest = next,
        };
        if (incomplete)
            rep.DetailedNotes.Add(Loc.T("Janela incompleta: a marcação ocorreu a menos de 15 s da borda da sessão.", "Incomplete window: the marker occurred less than 15 s from the session edge."));
        if (winDiagSeen)
            rep.DetailedNotes.Add(Loc.T("O próprio WinDiag estava ativo nesta janela (overhead incluído nas medições).", "WinDiag itself was active in this window (overhead included in measurements)."));
        if (!winDiskP95.HasValue)
            rep.DetailedNotes.Add(Loc.T("Latência de leitura de disco indisponível nesta janela.", "Disk read latency unavailable in this window."));
        return rep;
    }
}
