using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using WinDiag.Core;
using WinDiag.Core.Live;
using WinDiag.Core.Model;
using WinDiag.Core.Settings;

namespace WinDiag.App.Views;

/// <summary>Aba "Captura" / "Investigar lentidão": amostragem 1/s, marcações ao vivo, resumo e comparação.</summary>
public sealed class CaptureView : UserControl, IDisposable
{
    // Cores: somente chaves do tema (Ui.Res); nenhum valor fixo.
    /// <summary>Cabeçalhos da tabela de percentis.</summary>
    private static readonly string[] SummaryColumns = { Loc.T("Métrica", "Metric"), "P50", "P95", "P99", Loc.T("Máx.", "Max.") };
    /// <summary>Cabeçalhos da tabela de comparação Antes × Depois.</summary>
    private static readonly string[] ComparisonColumns =
    {
        Loc.T("Indicador", "Indicator"),
        Loc.T("Antes", "Before"),
        Loc.T("Depois", "After"),
        Loc.T("Diferença", "Delta"),
    };

    /// <summary>Título principal adaptado ao perfil ativo.</summary>
    private readonly TextBlock _heading = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 8) };
    /// <summary>Título do cartão de controles adaptado ao perfil ativo.</summary>
    private readonly TextBlock _cardTitle = Ui.CardTitle("");
    /// <summary>Explicação curta abaixo do título do cartão.</summary>
    private readonly TextBlock _cardHint = Ui.Muted("");
    /// <summary>Seletor de duração: botões de opção estilizados nos dois temas.</summary>
    private readonly StackPanel _dur = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 12, 0) };
    /// <summary>Inicia a captura (estilo de destaque).</summary>
    private readonly Button _start = new() { Content = Loc.T("Iniciar", "Start"), Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(0, 0, 8, 0), Style = (Style)Application.Current.FindResource("AccentButton") };
    /// <summary>Interrompe a captura em andamento.</summary>
    private readonly Button _stop = new() { Content = Loc.T("Parar", "Stop"), Padding = new Thickness(16, 6, 16, 6), IsEnabled = false };
    /// <summary>Contagem regressiva exibida ao lado dos botões.</summary>
    private readonly TextBlock _countdown = new() { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    /// <summary>Botão para registrar marcação "Travou agora" durante a captura.</summary>
    private readonly Button _markBtn = new()
    {
        Content = Loc.T("Travou agora", "Slowed down now"),
        Padding = new Thickness(14, 5, 14, 5),
        Margin = new Thickness(0, 0, 8, 0),
        IsEnabled = false,
        Style = (Style)Application.Current.FindResource("AccentButton"),
    };
    /// <summary>Botão compacto para recuar em 5 s a última marcação caso o clique tenha atrasado.</summary>
    private readonly Button _adjustBackBtn = new()
    {
        Content = "-5 s",
        Padding = new Thickness(10, 5, 10, 5),
        Margin = new Thickness(0, 0, 12, 0),
        IsEnabled = false,
        ToolTip = Loc.T("Recua a última marcação em 5 s se a tela travou antes do clique.", "Shifts the latest marker back by 5 s if the UI lagged before your click."),
    };
    /// <summary>Contador e horário da última marcação registrada.</summary>
    private readonly TextBlock _markerStatus = Ui.Muted("", 12.5);
    /// <summary>Jogo detectado durante a captura (visível apenas no perfil Jogos).</summary>
    private readonly TextBlock _game = Ui.Muted(Loc.T("Jogo detectado: n/d", "Game detected: n/a"), 13);
    /// <summary>Gráfico de CPU, GPU 3D, DPC e disco (0–100 %).</summary>
    private readonly LineChart _chart = new() { MaxPoints = 600, YUnit = "%" };
    /// <summary>Gráfico de RAM disponível em GB; a escala sobe se a leitura passar do total estimado.</summary>
    private readonly LineChart _ramChart = new() { MaxPoints = 600, YUnit = " GB", YFormat = "0.#", MinHeight = 110 };
    /// <summary>Área onde o resumo final, ações e comparação são inseridos.</summary>
    private readonly StackPanel _result = new();
    /// <summary>Área dedicada ao resultado da comparação ou limpeza de sessões.</summary>
    private readonly StackPanel _comparisonHost = new();
    /// <summary>Cronômetro monotônico da captura ativa para carimbar marcações antes da primeira amostra.</summary>
    private readonly Stopwatch _sw = new();
    /// <summary>Deslocamento (ms) da última amostra recebida; -1 antes da primeira amostra.</summary>
    private long _lastSampleOffsetMs = -1;
    /// <summary>Cronômetro desde a última amostra recebida, para alinhar marcações ao relógio da captura.</summary>
    private readonly Stopwatch _sinceLastSample = new();
    /// <summary>Marcações registradas durante a captura atual.</summary>
    private readonly List<CaptureMarker> _markers = new();
    /// <summary>Cancelamento da captura em curso; nulo quando parada.</summary>
    private CancellationTokenSource? _cts;
    /// <summary>Duração escolhida (s), usada no cálculo do tempo restante e no botão Repetir.</summary>
    private int _total;
    /// <summary>true quando a captura atual foi iniciada no perfil Trabalho.</summary>
    private bool _runningWork;
    /// <summary>true após <see cref="Dispose"/>: impede mexer na interface de uma janela já fechada.</summary>
    private bool _disposed;
    /// <summary>Fornece a VRAM total para calcular a razão de uso de memória de vídeo.</summary>
    private readonly Func<double?>? _getVram;
    /// <summary>Fornece os fatos da última varredura completa (impressão digital de hardware e VRAM).</summary>
    private readonly Func<SystemFacts?>? _getFacts;

    /// <summary>Monta a aba de captura adaptada ao perfil ativo.</summary>
    /// <param name="getVramMiB">Fornece a VRAM total (MiB) da última varredura; null quando indisponível.</param>
    /// <param name="getFacts">Fornece os fatos completos da última varredura para impressão digital de hardware.</param>
    public CaptureView(Func<double?>? getVramMiB = null, Func<SystemFacts?>? getFacts = null)
    {
        _getVram = getVramMiB;
        _getFacts = getFacts;
        var root = new StackPanel();
        root.Children.Add(_heading);

        _countdown.Foreground = Ui.Res("TextBrush");
        _markerStatus.VerticalAlignment = VerticalAlignment.Center;
        _markerStatus.Margin = new Thickness(0);

        var body = new StackPanel();
        body.Children.Add(_cardTitle);
        body.Children.Add(_cardHint);
        var bar = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 8) };
        bar.Children.Add(new TextBlock { Text = Loc.T("Duração:", "Duration:"), Foreground = Ui.Res("MutedBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        bar.Children.Add(_dur);
        bar.Children.Add(_start);
        bar.Children.Add(_stop);
        bar.Children.Add(_countdown);
        body.Children.Add(bar);

        var markBar = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 8) };
        markBar.Children.Add(_markBtn);
        markBar.Children.Add(_adjustBackBtn);
        markBar.Children.Add(_markerStatus);
        body.Children.Add(markBar);

        _game.Foreground = Ui.Res("TextBrush");
        body.Children.Add(_game);
        root.Children.Add(Ui.Card(body));

        _chart.AddSeries("CPU %", Ui.Res("AccentBrush"));
        _chart.AddSeries("GPU 3D %", Ui.Res("OkBrush"));
        _chart.AddSeries("DPC %", Ui.Res("WarnBrush"));
        _chart.AddSeries(Loc.T("Disco %", "Disk %"), Ui.Res("BadBrush"));
        _chart.Height = 190;
        var c1 = new StackPanel();
        c1.Children.Add(Ui.CardTitle(Loc.T("Uso ao vivo (0–100 %)", "Live usage (0–100 %)")));
        c1.Children.Add(_chart);
        root.Children.Add(Ui.Card(c1));

        _ramChart.AddSeries(Loc.T("RAM disponível (GB)", "Available RAM (GB)"), Ui.Res("InfoBrush"));
        _ramChart.YMax = RamTotalGB();
        _ramChart.Height = 130;
        var c2 = new StackPanel();
        c2.Children.Add(Ui.CardTitle(Loc.T("RAM disponível", "Available RAM")));
        c2.Children.Add(_ramChart);
        root.Children.Add(Ui.Card(c2));

        root.Children.Add(_result);
        Content = root;

        ApplyProfileUi();
        UpdateMarkerStatus();

        _start.Click += async (_, _) => await StartAsync();
        _stop.Click += (_, _) => Stop();
        _markBtn.Click += (_, _) => AddMarker();
        _adjustBackBtn.Click += (_, _) => AdjustLastMarkerBack();
        ProfileUi.Changed += OnProfileChanged;
        // Não cancela em Unloaded: trocar de aba não deve interromper a captura.
        // O descarte acontece no fechamento da janela (MainWindow.Closing).
    }

    /// <summary>Adapta título, descrições, opções de duração e indicador de jogo ao perfil ativo.</summary>
    private void ApplyProfileUi(int? preferredDuration = null)
    {
        bool work = ProfileUi.IsWork;
        _heading.Text = work
            ? Loc.T("Investigar lentidão (Trabalho)", "Investigate slowdown (Work)")
            : Loc.T("Captura de stutter", "Stutter capture");
        _cardTitle.Text = work
            ? Loc.T("Medição durante o trabalho (somente leitura)", "Measurement while working (read-only)")
            : Loc.T("Medição durante o jogo (somente leitura)", "Measurement while gaming (read-only)");
        _cardHint.Text = work
            ? Loc.T("Mede RAM disponível, latência de disco, CPU e aplicativos a cada segundo. Inicie, trabalhe normalmente e clique em \"Travou agora\" quando sentir lentidão.",
                "Measures available RAM, disk latency, CPU and apps every second. Start, work normally and click \"Slowed down now\" when you feel a slowdown.")
            : Loc.T("Mede, a cada segundo, CPU, DPC/interrupções, disco, paginação, RAM e memória de vídeo. Inicie, volte para o jogo e jogue normalmente até o tempo acabar.",
                "Measures CPU, DPC/interrupts, disk, paging, RAM and video memory every second. Start, go back to the game and play normally until the time runs out.");
        _game.Visibility = work ? Visibility.Collapsed : Visibility.Visible;

        var options = work ? Capture.WorkDurationOptions : Capture.DurationOptions;
        int defaultDur = preferredDuration.HasValue && options.Contains(preferredDuration.Value)
            ? preferredDuration.Value
            : (work ? 300 : 60);
        _dur.Children.Clear();
        foreach (var s in options)
        {
            _dur.Children.Add(new RadioButton
            {
                Content = s >= 60 ? $"{s / 60} min" + (s % 60 != 0 ? $" {s % 60} s" : "") : $"{s} s",
                Tag = s,
                GroupName = "capdur",
                IsChecked = s == defaultDur,
                Foreground = Ui.Res("TextBrush"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 16, 0),
            });
        }
    }

    /// <summary>Reage à troca de perfil fora da captura ativa.</summary>
    private void OnProfileChanged()
    {
        if (_disposed) return;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke((Action)OnProfileChanged);
            return;
        }
        if (_cts is null) ApplyProfileUi();
    }

    /// <summary>RAM física total arredondada para cima (escala do gráfico de RAM).</summary>
    private static double RamTotalGB()
    {
        try { return Math.Ceiling(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1073741824d); }
        catch { return 32; }
    }

    /// <summary>Formata um deslocamento em ms no padrão mm:ss.</summary>
    private static string FormatOffset(long offsetMs) =>
        TimeSpan.FromMilliseconds(Math.Max(0L, offsetMs)).ToString(@"mm\:ss", CultureInfo.InvariantCulture);

    /// <summary>Registra uma marcação manual de lentidão alinhada ao relógio das amostras.</summary>
    private void AddMarker()
    {
        if (_cts is null || !_sw.IsRunning) return;
        long offsetMs = _lastSampleOffsetMs >= 0
            ? _lastSampleOffsetMs + _sinceLastSample.ElapsedMilliseconds
            : _sw.ElapsedMilliseconds;
        _markers.Add(new CaptureMarker { OffsetMs = Math.Max(0L, offsetMs), Kind = "slowdown" });
        _adjustBackBtn.IsEnabled = true;
        UpdateMarkerStatus();
    }

    /// <summary>Recua a marcação mais recente em 5 s (mínimo 0) para compensar atraso ao clicar.</summary>
    private void AdjustLastMarkerBack()
    {
        if (_markers.Count == 0) return;
        var last = _markers[^1];
        last.OffsetMs = Math.Max(0L, last.OffsetMs - 5_000L);
        UpdateMarkerStatus();
    }

    /// <summary>Atualiza o rótulo com a contagem e o horário da última marcação.</summary>
    private void UpdateMarkerStatus()
    {
        if (_markers.Count == 0)
        {
            _markerStatus.Text = _cts is not null
                ? Loc.T("Marcações: 0 (clique em \"Travou agora\" se sentir lentidão)", "Markers: 0 (click \"Slowed down now\" if it slows down)")
                : Loc.T("Marcações: 0", "Markers: 0");
            return;
        }
        var last = FormatOffset(_markers[^1].OffsetMs);
        _markerStatus.Text = Loc.T($"Marcações: {_markers.Count} (última em {last})", $"Markers: {_markers.Count} (last at {last})");
    }

    /// <summary>Executa a captura em tarefa de fundo, salva a sessão e exibe o resumo apropriado ao perfil.</summary>
    private async Task StartAsync(int? overrideDuration = null, UsageProfile? overrideProfile = null)
    {
        if (_cts is not null) return;
        var activeProfile = overrideProfile ?? ProfileUi.Current;
        _runningWork = activeProfile == UsageProfile.Work;
        int fallbackDur = _runningWork ? 300 : 60;
        _total = overrideDuration
            ?? (_dur.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true)?.Tag is int t ? t : fallbackDur);

        _cts = new CancellationTokenSource();
        var cts = _cts;
        _markers.Clear();
        _lastSampleOffsetMs = -1;
        _sinceLastSample.Reset();
        _sw.Restart();
        _start.IsEnabled = false;
        _dur.IsEnabled = false;
        _stop.IsEnabled = true;
        _markBtn.IsEnabled = true;
        _adjustBackBtn.IsEnabled = false;
        UpdateMarkerStatus();

        _result.Children.Clear();
        _comparisonHost.Children.Clear();
        _chart.Clear();
        _ramChart.Clear();
        _ramChart.YMax = RamTotalGB();
        _game.Text = Loc.T("Jogo detectado: n/d", "Game detected: n/a");
        _countdown.Text = Loc.T($"Restam {_total} s", $"{_total} s left");

        SystemFacts? facts = null;
        double? vram = null;
        try { facts = _getFacts?.Invoke(); } catch { }
        try { vram = _getVram?.Invoke() ?? facts?.GpuVramMiB; } catch { }

        var progress = new Progress<CaptureSample>(OnSample);
        CaptureSession? session = null;
        string? failure = null;
        try
        {
            session = await Capture.RunSessionAsync(
                _total,
                activeProfile,
                progress,
                vram,
                CaptureSession.ComputeHardwareFingerprint(facts),
                cts.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { failure = ex.Message; }

        _sw.Stop();
        _sinceLastSample.Stop();
        _cts = null;
        cts.Dispose();
        if (_disposed) return;

        _start.IsEnabled = true;
        _dur.IsEnabled = true;
        _stop.IsEnabled = false;
        _markBtn.IsEnabled = false;
        _adjustBackBtn.IsEnabled = false;
        ApplyProfileUi(_total);

        _countdown.Text = failure is not null ? Loc.T("Falha na captura: ", "Capture failed: ") + failure
            : session?.Cancelled == true ? Loc.T("Captura interrompida.", "Capture stopped.")
            : Loc.T("Captura concluída.", "Capture finished.");

        if (session is null) return;
        long maxOffsetMs = Math.Max(0L, session.DurationMs);
        foreach (var marker in _markers)
            marker.OffsetMs = Math.Clamp(marker.OffsetMs, 0L, maxOffsetMs);
        session.Markers.AddRange(_markers);
        if (session.Samples.Count == 0)
        {
            _result.Children.Add(Ui.Card(Ui.Muted(Loc.T("Nenhuma amostra foi coletada.", "No samples were collected."))));
            return;
        }

        try { new SessionStore(maxSessions: UserPrefs.ClampSessionRetention(Prefs.Read().SessionRetentionCount)).Save(session); } catch { /* falha de disco nunca interrompe o resumo */ }

        bool showWorkReport = string.Equals(session.Profile, "work", StringComparison.OrdinalIgnoreCase) || session.Markers.Count > 0;
        var sum = Capture.Summarize(session.Samples, vram);
        sum.Cancelled = session.Cancelled;
        if (showWorkReport) ShowWorkSummary(session, sum);
        else ShowGamingSummary(sum);
        AppendActionBar(session);
    }

    /// <summary>Recebe uma amostra por segundo (UI thread) e atualiza gráficos, contagem e jogo detectado.</summary>
    private void OnSample(CaptureSample s)
    {
        if (_disposed) return;
        _lastSampleOffsetMs = s.OffsetMs;
        _sinceLastSample.Restart();
        _chart.Push(s.CpuPct, s.Gpu3DPct, s.DpcPct, s.DiskBusyPct);
        if (s.RamAvailGB.HasValue && s.RamAvailGB.Value > _ramChart.YMax) _ramChart.YMax = Math.Ceiling(s.RamAvailGB.Value / 8) * 8;
        _ramChart.Push(s.RamAvailGB);
        _countdown.Text = Loc.T($"Restam {Math.Max(0, _total - s.Second)} s", $"{Math.Max(0, _total - s.Second)} s left");
        if (!_runningWork)
        {
            _game.Text = s.GamePid.HasValue
                ? Loc.T("Jogo detectado: ", "Game detected: ") + $"{s.GameName} ({s.GamePid})"
                  + (s.GameWorkingSetMB.HasValue ? Loc.T(" | memória ", " | memory ") + $"{Fmt.Num(s.GameWorkingSetMB.Value, 0)} MB" : "")
                  + (s.GameCpuPct.HasValue ? $" | CPU {Fmt.Num(s.GameCpuPct.Value, 1)} %" : "")
                  + (s.GamePageFaultsPerSec.HasValue ? Loc.T(" | falhas de página ", " | page faults ") + $"{Fmt.Num(s.GamePageFaultsPerSec.Value, 0)}/s" : "")
                : Loc.T("Jogo detectado: n/d (nenhum processo com uso de GPU 3D)", "Game detected: n/a (no process using the 3D GPU)");
        }
    }

    /// <summary>Monta o resumo de Trabalho (ou com marcações): KPIs da sessão, cartões de janelas ±15 s e tabela de percentis.</summary>
    private void ShowWorkSummary(CaptureSession session, CaptureSummary sum)
    {
        var report = WorkSessionAnalyzer.Analyze(session);
        _result.Children.Clear();

        var kpi = new StackPanel();
        kpi.Children.Add(Ui.CardTitle(Loc.T("Resumo da investigação", "Investigation summary")));
        string durText = FormatOffset(report.DurationMs);
        string cancelTag = session.Cancelled ? Loc.T(" · interrompida", " · stopped") : "";
        kpi.Children.Add(Ui.Muted(
            Loc.T($"{sum.SampleCount} amostra(s) · duração {durText} · {report.MarkerCount} marcação(ões){cancelTag} · {Fmt.DateTimeSec(DateTime.Now)}",
                $"{sum.SampleCount} sample(s) · duration {durText} · {report.MarkerCount} marker(s){cancelTag} · {Fmt.DateTimeSec(DateTime.Now)}"),
            12));

        string ramMed = report.MedianAvailableMemoryGB.HasValue
            ? $"{Fmt.Num(report.MedianAvailableMemoryGB.Value, 2)} GB" + (report.MedianAvailableMemoryPct.HasValue ? $" ({Fmt.Num(report.MedianAvailableMemoryPct.Value, 1)}%)" : "")
            : Fmt.NA;
        kpi.Children.Add(Ui.LabelValue(Loc.T("Mediana de RAM disponível", "Median available RAM"), ramMed));
        kpi.Children.Add(Ui.LabelValue(
            Loc.T("Menor RAM disponível", "Lowest available RAM"),
            report.MinAvailableMemoryPct.HasValue ? $"{Fmt.Num(report.MinAvailableMemoryPct.Value, 1)} %" : Fmt.NA,
            report.MinAvailableMemoryPct is < WorkSessionAnalyzer.LowMemoryThresholdPct ? Ui.Res("WarnBrush") : null));
        kpi.Children.Add(Ui.LabelValue(
            Loc.T("Tempo abaixo de 10% de RAM", "Time below 10% RAM"),
            $"{report.UniqueSecondsBelowLowMemory} s",
            report.UniqueSecondsBelowLowMemory > 0 ? Ui.Res("WarnBrush") : null));
        kpi.Children.Add(Ui.LabelValue(
            Loc.T("Latência de leitura de disco (P95)", "Disk read latency (P95)"),
            report.DiskReadLatencyP95Ms.HasValue ? $"{Fmt.Num(report.DiskReadLatencyP95Ms.Value, 1)} ms" : Fmt.NA));
        kpi.Children.Add(Ui.LabelValue(
            Loc.T("Páginas lidas do disco/s (P95)", "Pages read from disk/s (P95)"),
            report.PagesInputP95.HasValue ? $"{Fmt.Num(report.PagesInputP95.Value, 0)} /s" : Fmt.NA));
        kpi.Children.Add(Ui.LabelValue(
            Loc.T("Uso do arquivo de paginação (P95)", "Page file usage (P95)"),
            report.PageFileUsageP95Pct.HasValue ? $"{Fmt.Num(report.PageFileUsageP95Pct.Value, 1)} %" : Fmt.NA));
        kpi.Children.Add(Ui.LabelValue(
            Loc.T("CPU total (P95)", "Total CPU (P95)"),
            report.CpuTotalP95Pct.HasValue ? $"{Fmt.Num(report.CpuTotalP95Pct.Value, 1)} %" : Fmt.NA));

        if (!string.IsNullOrWhiteSpace(report.UnmarkedPeakSummary))
        {
            var unmarked = UiExtra.Text(report.UnmarkedPeakSummary, "TextBrush", 13);
            unmarked.Margin = new Thickness(0, 8, 0, 2);
            kpi.Children.Add(unmarked);
        }
        if (!string.IsNullOrWhiteSpace(report.SharedMemoryCaveat))
            kpi.Children.Add(Ui.Muted(report.SharedMemoryCaveat, 12));
        _result.Children.Add(Ui.Card(kpi));

        foreach (var mr in report.MarkerReports)
            _result.Children.Add(BuildMarkerCard(mr, report.SharedMemoryCaveat));

        _result.Children.Add(BuildPercentilesCard(sum));
    }

    /// <summary>Constrói o cartão individual de uma marcação (±15 s) com resumo, próximo teste e ressalvas.</summary>
    private static Border BuildMarkerCard(MarkerWindowReport mr, string? sharedMemoryCaveat)
    {
        var box = new StackPanel();
        var header = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
        var (pillLabel, pillBrush) = mr.InsufficientData
            ? (Loc.T("Dados insuficientes", "Insufficient data"), "MutedBrush")
            : mr.PriorityHigh
                ? (Loc.T("Alta confiança", "High confidence"), "BadBrush")
                : mr.LowMemoryAlert
                    ? (Loc.T("Confiança moderada", "Moderate confidence"), "WarnBrush")
                    : (Loc.T("Sem alerta de RAM", "No RAM alert"), "OkBrush");
        header.Children.Add(UiExtra.Pill(pillLabel, pillBrush));
        var title = Ui.CardTitle($"#{mr.MarkerIndex + 1} · {FormatOffset(mr.OffsetMs)} — {mr.SimpleTitle}");
        title.Margin = new Thickness(0);
        header.Children.Add(title);
        box.Children.Add(header);

        box.Children.Add(Ui.Muted(
            Loc.T($"Janela ±15 s ({FormatOffset(mr.WindowStartMs)} – {FormatOffset(mr.WindowEndMs)}) · {mr.ValidSamples} amostra(s) válida(s) · {mr.LowMemorySamples} s abaixo de 10% de RAM",
                $"±15 s window ({FormatOffset(mr.WindowStartMs)} – {FormatOffset(mr.WindowEndMs)}) · {mr.ValidSamples} valid sample(s) · {mr.LowMemorySamples} s below 10% RAM"),
            12));

        var summary = UiExtra.Text(mr.SimpleSummary, "TextBrush", 13);
        summary.Margin = new Thickness(0, 6, 0, 2);
        box.Children.Add(summary);
        box.Children.Add(UiExtra.Detail(Loc.T("Próximo teste", "Next test"), mr.NextTest));

        if (!string.IsNullOrWhiteSpace(mr.TopMemoryApp) && mr.TopMemoryAppWorkingSetMB.HasValue)
            box.Children.Add(Ui.Muted(Loc.T($"Maior uso de memória na janela: {mr.TopMemoryApp} ({Fmt.Num(mr.TopMemoryAppWorkingSetMB.Value, 0)} MB)", $"Top memory app in window: {mr.TopMemoryApp} ({Fmt.Num(mr.TopMemoryAppWorkingSetMB.Value, 0)} MB)")));
        if (!string.IsNullOrWhiteSpace(mr.TopCpuApp) && mr.TopCpuAppPct.HasValue)
            box.Children.Add(Ui.Muted(Loc.T($"Maior uso de CPU na janela: {mr.TopCpuApp} ({Fmt.Num(mr.TopCpuAppPct.Value, 1)}%)", $"Top CPU app in window: {mr.TopCpuApp} ({Fmt.Num(mr.TopCpuAppPct.Value, 1)}%)")));

        if (mr.WindowIncomplete)
        {
            var banner = Ui.WarnBanner(Loc.T("Janela incompleta: a marcação ocorreu a menos de 15 s do início ou do fim da sessão.", "Incomplete window: the marker occurred less than 15 s from the start or end of the session."));
            banner.Margin = new Thickness(0, 8, 0, 4);
            box.Children.Add(banner);
        }

        foreach (var note in mr.DetailedNotes)
        {
            if (mr.WindowIncomplete && (note.Contains("Janela incompleta", StringComparison.OrdinalIgnoreCase) || note.Contains("Incomplete window", StringComparison.OrdinalIgnoreCase)))
                continue;
            box.Children.Add(Ui.Muted("• " + note));
        }

        if (!string.IsNullOrWhiteSpace(sharedMemoryCaveat) && !string.IsNullOrWhiteSpace(mr.TopMemoryApp))
            box.Children.Add(Ui.Muted(sharedMemoryCaveat, 11.5));

        return Ui.Card(box);
    }

    /// <summary>Constrói o cartão com a tabela de percentis (P50/P95/P99/máx.) da sessão.</summary>
    private static Border BuildPercentilesCard(CaptureSummary sum)
    {
        var body = new StackPanel();
        body.Children.Add(Ui.CardTitle(Loc.T("Percentis da sessão", "Session percentiles")));
        AddPercentileTable(body, sum);
        body.Children.Add(Ui.Muted(Loc.T("Medições indicam correlação, não causa comprovada.", "Measurements indicate correlation, not a proven cause.")));
        return Ui.Card(body);
    }

    /// <summary>Monta o cartão de percentis e interpretações do modo Jogos.</summary>
    private void ShowGamingSummary(CaptureSummary sum)
    {
        var body = new StackPanel();
        body.Children.Add(Ui.CardTitle(Loc.T("Resumo da captura", "Capture summary")));
        body.Children.Add(Ui.Muted($"{sum.SampleCount}" + Loc.T(" amostra(s)", " sample(s)") + (sum.GameName is not null ? Loc.T(" | jogo: ", " | game: ") + $"{sum.GameName} ({sum.GamePid})" : "") + $" | {Fmt.DateTimeSec(DateTime.Now)}", 12));
        AddPercentileTable(body, sum);
        var h = new TextBlock { Text = Loc.T("Interpretação", "Interpretation"), Foreground = Ui.Res("AccentBrush"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 3) };
        body.Children.Add(h);
        foreach (var line in sum.Interpretation)
            body.Children.Add(new TextBlock { Text = "• " + line, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2), Foreground = Ui.Res("TextBrush") });
        if (sum.PresentMonHint is not null) body.Children.Add(Ui.Muted(sum.PresentMonHint));
        body.Children.Add(Ui.Muted(Loc.T("Medições indicam correlação, não causa comprovada.", "Measurements indicate correlation, not a proven cause.")));
        _result.Children.Clear();
        _result.Children.Add(Ui.Card(body));
    }

    /// <summary>Adiciona a grade de percentis a um painel quando há amostras válidas.</summary>
    private static void AddPercentileTable(StackPanel body, CaptureSummary sum)
    {
        if (sum.Rows.Count == 0 || sum.SampleCount == 0) return;
        var t = new InfoTable();
        t.Columns.AddRange(SummaryColumns);
        static string F(double? v, string u) => v.HasValue ? Fmt.Num(v.Value, 1) + (u.Length > 0 ? " " + u : "") : Fmt.NA;
        foreach (var r in sum.Rows) t.Rows.Add(new List<string> { r.Metric, F(r.P50, r.Unit), F(r.P95, r.Unit), F(r.P99, r.Unit), F(r.Max, r.Unit) });
        var grid = Ui.Table(t);
        grid.Margin = new Thickness(0, 8, 0, 8);
        grid.IsReadOnly = true;
        body.Children.Add(grid);
    }

    /// <summary>Adiciona a barra de ações pós-captura (Repetir, Comparar, Limpar) e o painel de comparação.</summary>
    private void AppendActionBar(CaptureSession current)
    {
        var actions = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 8) };

        var repeatProfile = string.Equals(current.Profile, "work", StringComparison.OrdinalIgnoreCase)
            ? UsageProfile.Work
            : UsageProfile.Gaming;
        var repeatBtn = new Button
        {
            Content = Loc.T("Repetir teste", "Repeat test"),
            Padding = new Thickness(14, 6, 14, 6),
            Margin = new Thickness(0, 0, 8, 6),
            Style = (Style)Application.Current.FindResource("AccentButton"),
        };
        repeatBtn.Click += async (_, _) => await StartAsync(_total, repeatProfile);

        var compareBtn = new Button
        {
            Content = Loc.T("Comparar com sessão anterior", "Compare with previous session"),
            Padding = new Thickness(14, 6, 14, 6),
            Margin = new Thickness(0, 0, 8, 6),
        };
        compareBtn.Click += (_, _) => CompareWithPrevious(current);

        var clearBtn = new Button
        {
            Content = Loc.T("Limpar sessões salvas", "Clear saved sessions"),
            Padding = new Thickness(14, 6, 14, 6),
            Margin = new Thickness(0, 0, 0, 6),
        };
        clearBtn.Click += (_, _) => ClearSavedSessions();

        actions.Children.Add(repeatBtn);
        actions.Children.Add(compareBtn);
        actions.Children.Add(clearBtn);

        _result.Children.Add(actions);
        _comparisonHost.Children.Clear();
        _result.Children.Add(_comparisonHost);
    }

    /// <summary>Carrega a sessão anterior compatível do mesmo perfil e renderiza a comparação Antes × Depois.</summary>
    private void CompareWithPrevious(CaptureSession current)
    {
        _comparisonHost.Children.Clear();
        List<SessionEntry> saved;
        try { saved = new SessionStore().List(current.Profile); }
        catch (Exception ex)
        {
            _comparisonHost.Children.Add(Ui.Card(Ui.Muted(Loc.T("Falha ao ler sessões salvas: ", "Failed to read saved sessions: ") + ex.Message)));
            return;
        }

        var others = saved.Where(e => !string.Equals(e.Session.SessionId, current.SessionId, StringComparison.OrdinalIgnoreCase)).ToList();
        var prev = others.FirstOrDefault(e => e.Session.SchemaVersion == current.SchemaVersion && e.Session.MetricVersion == current.MetricVersion)
            ?? others.FirstOrDefault();
        if (prev is null)
        {
            _comparisonHost.Children.Add(Ui.Card(Ui.Muted(Loc.T(
                "Nenhuma sessão anterior compatível encontrada para este perfil. Faça outra captura para comparar.",
                "No previous compatible session found for this profile. Run another capture to compare."))));
            return;
        }

        var cmp = SessionComparator.Compare(prev.Session, current);
        var box = new StackPanel();
        var header = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
        var (verdictLabel, verdictBrush) = cmp.Verdict switch
        {
            ComparisonVerdict.Improved => (Loc.T("Melhorou", "Improved"), "OkBrush"),
            ComparisonVerdict.Worsened => (Loc.T("Piorou", "Worsened"), "BadBrush"),
            ComparisonVerdict.Mixed => (Loc.T("Misto", "Mixed"), "WarnBrush"),
            _ => (Loc.T("Inconclusivo", "Inconclusive"), "MutedBrush"),
        };
        header.Children.Add(UiExtra.Pill(verdictLabel, verdictBrush));
        var title = Ui.CardTitle(Loc.T("Comparação: Antes × Depois", "Comparison: Before × After"));
        title.Margin = new Thickness(0);
        header.Children.Add(title);
        box.Children.Add(header);

        box.Children.Add(Ui.Muted(
            Loc.T($"Antes: {Fmt.DateTimeSec(prev.Session.StartedAtUtc.ToLocalTime())}  →  Depois: {Fmt.DateTimeSec(current.StartedAtUtc.ToLocalTime())}",
                $"Before: {Fmt.DateTimeSec(prev.Session.StartedAtUtc.ToLocalTime())}  →  After: {Fmt.DateTimeSec(current.StartedAtUtc.ToLocalTime())}"),
            12));

        var summary = UiExtra.Text(cmp.SummaryText, "TextBrush", 13);
        summary.Margin = new Thickness(0, 6, 0, 6);
        box.Children.Add(summary);

        foreach (var w in cmp.Warnings)
            box.Children.Add(Ui.WarnBanner(w));

        if (!cmp.Compatible)
        {
            if (!string.IsNullOrWhiteSpace(cmp.IncompatibleReason))
                box.Children.Add(Ui.WarnBanner(cmp.IncompatibleReason));
            _comparisonHost.Children.Add(Ui.Card(box));
            return;
        }

        var table = new InfoTable();
        table.Columns.AddRange(ComparisonColumns);
        static string FNum(double? v, string unit, int dec = 1) => v.HasValue ? Fmt.Num(v.Value, dec) + " " + unit : Fmt.NA;
        static string FDelta(double? v, string unit, int dec = 1) => v.HasValue ? (v.Value > 0 ? "+" : "") + Fmt.Num(v.Value, dec) + " " + unit : Fmt.NA;
        static string FDeltaInt(int v, string unit) => (v > 0 ? "+" : "") + v.ToString(Loc.Culture) + (unit.Length > 0 ? " " + unit : "");

        table.Rows.Add(new List<string>
        {
            Loc.T("Mediana de RAM disponível", "Median available RAM"),
            FNum(cmp.BeforeMedianRamGB, "GB", 2),
            FNum(cmp.AfterMedianRamGB, "GB", 2),
            FDelta(cmp.DeltaRamGB, "GB", 2),
        });

        if (cmp.UsedNormalizedRates && cmp.BeforeLowRamPctOfSession.HasValue && cmp.AfterLowRamPctOfSession.HasValue)
        {
            double deltaPct = Math.Round(cmp.AfterLowRamPctOfSession.Value - cmp.BeforeLowRamPctOfSession.Value, 1);
            table.Rows.Add(new List<string>
            {
                Loc.T("Tempo abaixo de 10% de RAM", "Time below 10% RAM"),
                $"{Fmt.Num(cmp.BeforeLowRamPctOfSession.Value, 1)}% ({cmp.BeforeLowRamSec} s)",
                $"{Fmt.Num(cmp.AfterLowRamPctOfSession.Value, 1)}% ({cmp.AfterLowRamSec} s)",
                FDelta(deltaPct, "pp", 1),
            });
        }
        else
        {
            table.Rows.Add(new List<string>
            {
                Loc.T("Tempo abaixo de 10% de RAM", "Time below 10% RAM"),
                $"{cmp.BeforeLowRamSec} s",
                $"{cmp.AfterLowRamSec} s",
                FDeltaInt(cmp.DeltaLowRamSec, "s"),
            });
        }

        table.Rows.Add(new List<string>
        {
            Loc.T("Latência de leitura de disco (P95)", "Disk read latency (P95)"),
            FNum(cmp.BeforeDiskP95Ms, "ms", 1),
            FNum(cmp.AfterDiskP95Ms, "ms", 1),
            FDelta(cmp.DeltaDiskP95Ms, "ms", 1),
        });

        if (cmp.UsedNormalizedRates && cmp.BeforeMarkersPerMin.HasValue && cmp.AfterMarkersPerMin.HasValue)
        {
            double deltaRate = Math.Round(cmp.AfterMarkersPerMin.Value - cmp.BeforeMarkersPerMin.Value, 2);
            table.Rows.Add(new List<string>
            {
                Loc.T("Marcações \"Travou agora\"", "\"Slowed down now\" markers"),
                $"{Fmt.Num(cmp.BeforeMarkersPerMin.Value, 2)}/min ({cmp.BeforeMarkers})",
                $"{Fmt.Num(cmp.AfterMarkersPerMin.Value, 2)}/min ({cmp.AfterMarkers})",
                FDelta(deltaRate, "/min", 2),
            });
        }
        else
        {
            table.Rows.Add(new List<string>
            {
                Loc.T("Marcações \"Travou agora\"", "\"Slowed down now\" markers"),
                cmp.BeforeMarkers.ToString(Loc.Culture),
                cmp.AfterMarkers.ToString(Loc.Culture),
                FDeltaInt(cmp.DeltaMarkers, ""),
            });
        }

        var grid = Ui.Table(table);
        grid.Margin = new Thickness(0, 6, 0, 4);
        grid.IsReadOnly = true;
        box.Children.Add(grid);
        _comparisonHost.Children.Add(Ui.Card(box));
    }

    /// <summary>Pede confirmação e remove apenas as sessões salvas (preservando os snapshots de otimização).</summary>
    private void ClearSavedSessions()
    {
        bool ok = ConfirmDialog.Ask(
            Window.GetWindow(this),
            Loc.T("Limpar sessões salvas", "Clear saved sessions"),
            Loc.T("Apagar todas as sessões de captura salvas?", "Delete all saved capture sessions?"),
            Loc.T("Isso remove apenas os arquivos de sessões de desempenho. Os snapshots de desfazer das otimizações são preservados.",
                "This only removes performance session files. Optimization undo snapshots are preserved."),
            warn: true,
            okText: Loc.T("Limpar", "Clear"),
            cancelText: Loc.T("Cancelar", "Cancel"),
            defaultCancel: true);
        if (!ok) return;

        _comparisonHost.Children.Clear();
        try
        {
            int removed = new SessionStore().ClearAll();
            _comparisonHost.Children.Add(Ui.Card(Ui.Muted(Loc.T(
                $"{removed} sessão(ões) removida(s). Os snapshots de desfazer das otimizações foram preservados.",
                $"{removed} session(s) removed. Optimization undo snapshots were preserved."))));
        }
        catch (Exception ex)
        {
            _comparisonHost.Children.Add(Ui.Card(Ui.Muted(Loc.T("Falha ao limpar sessões: ", "Failed to clear sessions: ") + ex.Message)));
        }
    }

    /// <summary>Pede o cancelamento; ignora se a fonte já foi descartada.</summary>
    private void Stop()
    {
        try { _cts?.Cancel(); } catch (ObjectDisposedException) { }
    }

    /// <summary>Cancela uma captura em andamento, solta eventos e impede atualizações depois do fechamento da janela.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ProfileUi.Changed -= OnProfileChanged;
        Stop();
    }
}
