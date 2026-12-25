namespace WinDiag.Core.Live;

/// <summary>Veredito da comparação entre duas sessões (Antes e Depois).</summary>
public enum ComparisonVerdict
{
    /// <summary>Os indicadores comparáveis melhoraram na segunda sessão.</summary>
    Improved,
    /// <summary>Os indicadores comparáveis pioraram na segunda sessão.</summary>
    Worsened,
    /// <summary>Alguns indicadores melhoraram e outros pioraram.</summary>
    Mixed,
    /// <summary>Dados insuficientes ou incompatíveis para concluir.</summary>
    Inconclusive,
}

/// <summary>Resultado detalhado da comparação entre duas sessões de captura.</summary>
public sealed class SessionComparison
{
    /// <summary>ID da sessão anterior.</summary>
    public string BeforeSessionId { get; init; } = "";
    /// <summary>ID da sessão posterior.</summary>
    public string AfterSessionId { get; init; } = "";
    /// <summary>true se perfil e versões de contrato/métrica são compatíveis.</summary>
    public bool Compatible { get; init; }
    /// <summary>Motivo da incompatibilidade, quando houver.</summary>
    public string? IncompatibleReason { get; init; }
    /// <summary>Veredito final da comparação.</summary>
    public ComparisonVerdict Verdict { get; init; }
    /// <summary>Avisos (ex.: troca de hardware ou durações diferentes).</summary>
    public List<string> Warnings { get; } = new();
    /// <summary>true quando a comparação usou proporções/taxas por minuto devido a durações diferentes.</summary>
    public bool UsedNormalizedRates { get; init; }
    /// <summary>Mediana de RAM disponível (GB) antes.</summary>
    public double? BeforeMedianRamGB { get; init; }
    /// <summary>Mediana de RAM disponível (GB) depois.</summary>
    public double? AfterMedianRamGB { get; init; }
    /// <summary>Diferença na mediana de RAM disponível (GB).</summary>
    public double? DeltaRamGB => BeforeMedianRamGB.HasValue && AfterMedianRamGB.HasValue ? Math.Round(AfterMedianRamGB.Value - BeforeMedianRamGB.Value, 2) : null;
    /// <summary>Segundos com RAM abaixo de 10% antes.</summary>
    public int BeforeLowRamSec { get; init; }
    /// <summary>Segundos com RAM abaixo de 10% depois.</summary>
    public int AfterLowRamSec { get; init; }
    /// <summary>Diferença em segundos com pouca RAM (negativo = melhora).</summary>
    public int DeltaLowRamSec => AfterLowRamSec - BeforeLowRamSec;
    /// <summary>Proporção do tempo com RAM abaixo de 10% antes (%).</summary>
    public double? BeforeLowRamPctOfSession { get; init; }
    /// <summary>Proporção do tempo com RAM abaixo de 10% depois (%).</summary>
    public double? AfterLowRamPctOfSession { get; init; }
    /// <summary>Latência P95 de leitura de disco (ms) antes.</summary>
    public double? BeforeDiskP95Ms { get; init; }
    /// <summary>Latência P95 de leitura de disco (ms) depois.</summary>
    public double? AfterDiskP95Ms { get; init; }
    /// <summary>Diferença da latência P95 de disco (ms; negativo = melhora).</summary>
    public double? DeltaDiskP95Ms => BeforeDiskP95Ms.HasValue && AfterDiskP95Ms.HasValue ? Math.Round(AfterDiskP95Ms.Value - BeforeDiskP95Ms.Value, 1) : null;
    /// <summary>Marcações feitas antes.</summary>
    public int BeforeMarkers { get; init; }
    /// <summary>Marcações feitas depois.</summary>
    public int AfterMarkers { get; init; }
    /// <summary>Diferença de marcações (negativo = melhora).</summary>
    public int DeltaMarkers => AfterMarkers - BeforeMarkers;
    /// <summary>Marcações por minuto antes.</summary>
    public double? BeforeMarkersPerMin { get; init; }
    /// <summary>Marcações por minuto depois.</summary>
    public double? AfterMarkersPerMin { get; init; }
    /// <summary>Resumo em texto no idioma atual.</summary>
    public string SummaryText { get; init; } = "";
}

/// <summary>Compara duas sessões compatíveis (Antes × Depois) sem atribuir causalidade única.</summary>
public static class SessionComparator
{
    /// <summary>Compara <paramref name="before"/> com <paramref name="after"/>.</summary>
    public static SessionComparison Compare(CaptureSession before, CaptureSession after)
    {
        if (before.SchemaVersion != after.SchemaVersion || before.MetricVersion != after.MetricVersion)
            return new SessionComparison
            {
                BeforeSessionId = before.SessionId,
                AfterSessionId = after.SessionId,
                Compatible = false,
                IncompatibleReason = Loc.T("Versões de esquema ou métrica incompatíveis.", "Incompatible schema or metric versions."),
                Verdict = ComparisonVerdict.Inconclusive,
                SummaryText = Loc.T("Não foi possível comparar: as sessões usam versões diferentes de métrica.", "Could not compare: sessions use different metric versions."),
            };

        if (!string.Equals(before.Profile, after.Profile, StringComparison.OrdinalIgnoreCase))
            return new SessionComparison
            {
                BeforeSessionId = before.SessionId,
                AfterSessionId = after.SessionId,
                Compatible = false,
                IncompatibleReason = Loc.T("Perfis diferentes (Trabalho vs Jogos).", "Different profiles (Work vs Gaming)."),
                Verdict = ComparisonVerdict.Inconclusive,
                SummaryText = Loc.T("Compare apenas sessões do mesmo perfil.", "Only compare sessions from the same profile."),
            };

        var b = WorkSessionAnalyzer.Analyze(before);
        var a = WorkSessionAnalyzer.Analyze(after);
        var warnings = new List<string>();

        if (!string.IsNullOrEmpty(before.HardwareFingerprint) && !string.IsNullOrEmpty(after.HardwareFingerprint)
            && !string.Equals(before.HardwareFingerprint, after.HardwareFingerprint, StringComparison.OrdinalIgnoreCase))
            warnings.Add(Loc.T("Mudança de hardware detectada entre as sessões.", "Hardware change detected between sessions."));
        if (before.LogicalProcessors != after.LogicalProcessors || before.TotalVisibleMemoryMiB != after.TotalVisibleMemoryMiB)
            warnings.Add(Loc.T("CPU lógica ou RAM visível diferem entre as sessões.", "Logical CPU count or visible RAM differ between sessions."));

        double bDurMin = Math.Max(0.01, b.DurationMs / 60_000d);
        double aDurMin = Math.Max(0.01, a.DurationMs / 60_000d);
        bool diffDur = b.DurationMs > 0 && a.DurationMs > 0 && Math.Abs(a.DurationMs - b.DurationMs) / (double)Math.Max(b.DurationMs, a.DurationMs) > 0.10;
        if (diffDur)
            warnings.Add(Loc.T("Durações diferentes: comparação feita por proporção de tempo e marcações por minuto.", "Different durations: comparing by time proportion and markers per minute."));

        double? bLowPct = b.ValidSamples > 0 ? Math.Round(b.UniqueSecondsBelowLowMemory / (double)b.ValidSamples * 100d, 1) : null;
        double? aLowPct = a.ValidSamples > 0 ? Math.Round(a.UniqueSecondsBelowLowMemory / (double)a.ValidSamples * 100d, 1) : null;
        double? bPerMin = b.DurationMs > 0 ? Math.Round(b.MarkerCount / bDurMin, 2) : null;
        double? aPerMin = a.DurationMs > 0 ? Math.Round(a.MarkerCount / aDurMin, 2) : null;

        bool lowCoverage = b.ValidSamples < WorkSessionAnalyzer.MinValidSamplesInWindow || a.ValidSamples < WorkSessionAnalyzer.MinValidSamplesInWindow;
        var verdict = ComparisonVerdict.Inconclusive;
        int better = 0, worse = 0;

        if (!lowCoverage)
        {
            if (diffDur && bLowPct.HasValue && aLowPct.HasValue)
            {
                if (aLowPct.Value <= bLowPct.Value - 2.0) better++;
                else if (aLowPct.Value >= bLowPct.Value + 2.0) worse++;
            }
            else
            {
                if (a.UniqueSecondsBelowLowMemory < b.UniqueSecondsBelowLowMemory) better++;
                else if (a.UniqueSecondsBelowLowMemory > b.UniqueSecondsBelowLowMemory) worse++;
            }

            if (b.DiskReadLatencyP95Ms.HasValue && a.DiskReadLatencyP95Ms.HasValue)
            {
                double delta = a.DiskReadLatencyP95Ms.Value - b.DiskReadLatencyP95Ms.Value;
                if (delta <= -2.0) better++;
                else if (delta >= 2.0) worse++;
            }

            if (diffDur && bPerMin.HasValue && aPerMin.HasValue)
            {
                if (aPerMin.Value < bPerMin.Value) better++;
                else if (aPerMin.Value > bPerMin.Value) worse++;
            }
            else
            {
                if (a.MarkerCount < b.MarkerCount) better++;
                else if (a.MarkerCount > b.MarkerCount) worse++;
            }

            verdict = (better > 0, worse > 0) switch
            {
                (true, false) => ComparisonVerdict.Improved,
                (false, true) => ComparisonVerdict.Worsened,
                (true, true) => ComparisonVerdict.Mixed,
                _ => ComparisonVerdict.Inconclusive,
            };
        }
        else
        {
            warnings.Add(Loc.T("Cobertura insuficiente em uma ou ambas as sessões (mínimo: 24 amostras válidas).", "Insufficient coverage in one or both sessions (minimum: 24 valid samples)."));
        }

        int lowRamReduced = b.UniqueSecondsBelowLowMemory - a.UniqueSecondsBelowLowMemory;
        string summary = verdict switch
        {
            ComparisonVerdict.Improved => diffDur
                ? Loc.T("Na segunda sessão, a proporção de tempo com pouca memória ou as travadas por minuto melhoraram. Repita a tarefa para confirmar.", "In the second session, the low-memory share or markers per minute improved. Repeat the task to confirm.")
                : lowRamReduced > 0
                    ? Loc.T($"Na segunda sessão, houve melhora nos indicadores ({lowRamReduced} s a menos com pouca memória). Repita a tarefa para confirmar se a melhora se mantém.", $"The second session improved ({lowRamReduced} s less with low memory). Repeat the task to confirm it holds.")
                    : Loc.T("Na segunda sessão, houve melhora nos indicadores. Repita a tarefa para confirmar se a melhora se mantém.", "The second session improved. Repeat the task to confirm it holds."),
            ComparisonVerdict.Worsened => Loc.T("Os indicadores medidos pioraram na segunda sessão. Verifique se outros aplicativos ou tarefas rodaram ao mesmo tempo.", "Measured indicators worsened in the second session. Check whether other apps or tasks ran at the same time."),
            ComparisonVerdict.Mixed => Loc.T("Resultado misto: parte dos indicadores melhorou e outra piorou. Repita o teste nas mesmas condições.", "Mixed result: some indicators improved while others worsened. Repeat the test under the same conditions."),
            _ => Loc.T("Comparação inconclusiva: faltam amostras válidas ou não houve diferença relevante.", "Inconclusive comparison: insufficient valid samples or no meaningful difference."),
        };

        var result = new SessionComparison
        {
            BeforeSessionId = before.SessionId,
            AfterSessionId = after.SessionId,
            Compatible = true,
            Verdict = verdict,
            UsedNormalizedRates = diffDur,
            BeforeMedianRamGB = b.MedianAvailableMemoryGB,
            AfterMedianRamGB = a.MedianAvailableMemoryGB,
            BeforeLowRamSec = b.UniqueSecondsBelowLowMemory,
            AfterLowRamSec = a.UniqueSecondsBelowLowMemory,
            BeforeLowRamPctOfSession = bLowPct,
            AfterLowRamPctOfSession = aLowPct,
            BeforeDiskP95Ms = b.DiskReadLatencyP95Ms,
            AfterDiskP95Ms = a.DiskReadLatencyP95Ms,
            BeforeMarkers = b.MarkerCount,
            AfterMarkers = a.MarkerCount,
            BeforeMarkersPerMin = bPerMin,
            AfterMarkersPerMin = aPerMin,
            SummaryText = summary,
        };
        result.Warnings.AddRange(warnings);
        return result;
    }
}
