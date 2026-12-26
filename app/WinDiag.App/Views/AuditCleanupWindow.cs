using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using WinDiag.Core;
using WinDiag.Core.Audit;
using WinDiag.Core.Fixes;
using WinDiag.Core.Model;
using WinDiag.Core.Tools;

namespace WinDiag.App.Views;

/// <summary>
/// Janela modal "Auditoria e limpeza segura": executa a inspeção somente leitura de persistência,
/// tarefas agendadas, serviços, processos ocultos (com Authenticode), bindings WMI e redundâncias,
/// permitindo simulação prévia (Dry-Run) e limpeza seletiva com snapshots ou backups.
/// </summary>
public sealed class AuditCleanupWindow : Window
{
    /// <summary>Obtém os fatos mais recentes da varredura principal.</summary>
    private readonly Func<SystemFacts?> _getFacts;
    /// <summary>Refaz a varredura principal ao fechar se houver alterações.</summary>
    private readonly Func<Task> _rescan;
    /// <summary>Callback para navegar até a ferramenta DISK_CLEANUP na aba Ferramentas.</summary>
    private readonly Action _openDiskCleanup;
    /// <summary>Motor de limpeza segura.</summary>
    private readonly SafeCleanupEngine _cleanup = new();
    /// <summary>Botão de execução da auditoria.</summary>
    private readonly Button _auditBtn;
    /// <summary>Botão de simulação Dry-Run.</summary>
    private readonly Button _dryBtn;
    /// <summary>Botão de execução real dos itens marcados.</summary>
    private readonly Button _applyBtn;
    /// <summary>Botão de cancelamento da operação atual.</summary>
    private readonly Button _cancelBtn;
    /// <summary>Checkbox para criar ponto de restauração antes de itens de Nível 2.</summary>
    private readonly CheckBox _restorePointChk;
    /// <summary>Texto de status no topo da janela.</summary>
    private readonly TextBlock _statusText;
    /// <summary>Painel da aba de limpeza segura.</summary>
    private readonly StackPanel _cleanupPanel = new();
    /// <summary>Painel da aba de inicialização.</summary>
    private readonly StackPanel _startupPanel = new();
    /// <summary>Painel da aba de serviços.</summary>
    private readonly StackPanel _servicesPanel = new();
    /// <summary>Painel da aba de tarefas agendadas.</summary>
    private readonly StackPanel _tasksPanel = new();
    /// <summary>Painel da aba de processos ocultos.</summary>
    private readonly StackPanel _procsPanel = new();
    /// <summary>Painel da aba de programas e WMI.</summary>
    private readonly StackPanel _appsPanel = new();
    /// <summary>Painel de log da simulação e execução.</summary>
    private readonly StackPanel _logPanel = new();
    /// <summary>Mapeamento entre checkboxes e candidatos de limpeza.</summary>
    private readonly List<(CheckBox Box, CleanupCandidate Candidate)> _checks = new();
    /// <summary>Último relatório coletado.</summary>
    private AuditReport? _report;
    /// <summary>Token de cancelamento da tarefa em andamento.</summary>
    private CancellationTokenSource? _cts;
    /// <summary>true enquanto uma auditoria ou limpeza está rodando.</summary>
    private bool _busy;
    /// <summary>true se alguma alteração foi executada com sucesso.</summary>
    private bool _changed;

    /// <summary>Cria a janela modal de auditoria e limpeza segura.</summary>
    /// <param name="getFacts">Leitor dos fatos da última varredura.</param>
    /// <param name="rescan">Callback para reexecutar a varredura principal.</param>
    /// <param name="openDiskCleanup">Callback para focar a ferramenta <c>DISK_CLEANUP</c>.</param>
    public AuditCleanupWindow(Func<SystemFacts?> getFacts, Func<Task> rescan, Action openDiskCleanup)
    {
        _getFacts = getFacts;
        _rescan = rescan;
        _openDiskCleanup = openDiskCleanup;

        Title = Loc.T("Auditoria e limpeza segura", "Audit and safe cleanup");
        Width = 980;
        Height = 720;
        MinWidth = 720;
        MinHeight = 500;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Themes.ThemeManager.Register(this);

        var root = new Grid { Margin = new Thickness(20) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var intro = new StackPanel();
        intro.Children.Add(Ui.CardTitle(Loc.T("Auditoria de persistência e limpeza segura", "Persistence audit and safe cleanup")));
        intro.Children.Add(Ui.Muted(Ui.Simple
            ? Loc.T(
                "A auditoria é 100% somente leitura. Drivers, runtimes, antivírus, tarefas do Windows e drivers kernel nunca podem ser alterados. Todos os itens começam desmarcados: veja a prévia das alterações antes de aplicar.",
                "The audit is 100% read-only. Drivers, runtimes, antivirus software, Windows tasks and kernel drivers can never be modified. All items start unchecked: preview changes before applying.")
            : Loc.T(
                "A auditoria é 100% somente leitura. Drivers, runtimes, antivírus, tarefas do Windows e drivers kernel nunca podem ser alterados. Todos os itens começam desmarcados: simule (Dry-Run) antes de aplicar.",
                "The audit is 100% read-only. Drivers, runtimes, antivirus software, Windows tasks and kernel drivers can never be modified. All items start unchecked: simulate (Dry-Run) before applying."), 12.5));
        root.Children.Add(intro);

        var bar = new WrapPanel { Margin = new Thickness(0, 12, 0, 10) };
        _auditBtn = MakeButton(Loc.T("Executar auditoria", "Run audit"), async (_, _) => await RunAuditAsync());
        _dryBtn = MakeButton(
            Ui.Simple
                ? Loc.T("Ver prévia das alterações", "Preview changes")
                : Loc.T("Simular selecionados (Dry-Run)", "Simulate selected (Dry-Run)"),
            async (_, _) => await RunCleanupAsync(dryRun: true));
        _applyBtn = MakeButton(Loc.T("Aplicar selecionados", "Apply selected"), async (_, _) => await RunCleanupAsync(dryRun: false));
        _cancelBtn = MakeButton(Loc.T("Cancelar", "Cancel"), (_, _) => _cts?.Cancel());
        var tempBtn = MakeButton(Loc.T("Limpeza de temporários", "Temporary files cleanup"), (_, _) =>
        {
            if (_busy) return;
            Close();
            _openDiskCleanup();
        });
        var histBtn = MakeButton(Loc.T("Histórico / Desfazer", "History / Undo"), (_, _) =>
        {
            var w = new SnapshotHistoryWindow(_rescan, _getFacts()?.IsAdmin ?? false) { Owner = this };
            w.ShowDialog();
        });

        _cancelBtn.IsEnabled = false;
        _dryBtn.IsEnabled = false;
        _applyBtn.IsEnabled = false;

        bar.Children.Add(_auditBtn);
        bar.Children.Add(_dryBtn);
        bar.Children.Add(_applyBtn);
        bar.Children.Add(_cancelBtn);
        bar.Children.Add(tempBtn);
        bar.Children.Add(histBtn);

        _restorePointChk = new CheckBox
        {
            Content = Loc.T("Criar ponto de restauração antes (itens de Nível 2)", "Create a restore point first (Level 2 items)"),
            IsChecked = true,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 6, 12, 0),
        };
        _statusText = Ui.Muted(Loc.T("Clique em \"Executar auditoria\" para iniciar a leitura.", "Click \"Run audit\" to start reading."), 12);
        var controls = new StackPanel();
        controls.Children.Add(bar);
        controls.Children.Add(_restorePointChk);
        controls.Children.Add(_statusText);
        Grid.SetRow(controls, 1);
        root.Children.Add(controls);

        var tabs = new TabControl { Margin = new Thickness(0, 10, 0, 10) };
        tabs.Items.Add(MakeTab(Loc.T("Limpeza Segura", "Safe Cleanup"), _cleanupPanel));
        tabs.Items.Add(MakeTab(Loc.T("Inicialização", "Startup"), _startupPanel));
        tabs.Items.Add(MakeTab(Loc.T("Serviços", "Services"), _servicesPanel));
        tabs.Items.Add(MakeTab(Loc.T("Tarefas", "Tasks"), _tasksPanel));
        tabs.Items.Add(MakeTab(Loc.T("Processos ocultos", "Hidden processes"), _procsPanel));
        tabs.Items.Add(MakeTab(Loc.T("Programas & WMI", "Programs & WMI"), _appsPanel));
        Grid.SetRow(tabs, 2);
        root.Children.Add(tabs);

        var logBorder = Ui.Card(new ScrollViewer
        {
            MaxHeight = 140,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = _logPanel,
        });
        Grid.SetRow(logBorder, 3);
        root.Children.Add(logBorder);

        Content = root;
        Closing += (_, e) => { if (_busy) e.Cancel = true; };
        Closed += async (_, _) => { if (_changed) { try { await _rescan(); } catch { } } };
    }

    /// <summary>Cria um botão estilizado com acessibilidade básica.</summary>
    /// <param name="text">Rótulo do botão.</param>
    /// <param name="onClick">Manipulador de clique.</param>
    private static Button MakeButton(string text, RoutedEventHandler onClick)
    {
        var b = new Button
        {
            Content = text,
            Padding = new Thickness(12, 6, 12, 6),
            Margin = new Thickness(0, 0, 8, 6),
        };
        AutomationProperties.SetName(b, text);
        b.Click += onClick;
        return b;
    }

    /// <summary>Cria uma aba com rolagem suave.</summary>
    /// <param name="header">Título da aba.</param>
    /// <param name="content">Painel interno.</param>
    private static TabItem MakeTab(string header, UIElement content)
    {
        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(8),
            Content = content,
        };
        SmoothScroll.Attach(scroll);
        return new TabItem { Header = header, Content = scroll };
    }

    /// <summary>Retorna os candidatos atualmente marcados pelo usuário.</summary>
    private List<CleanupCandidate> SelectedCandidates() =>
        _checks.Where(x => x.Box.IsChecked == true).Select(x => x.Candidate).ToList();

    /// <summary>Atualiza estado habilitado dos botões conforme execução e seleção.</summary>
    private void UpdateButtons()
    {
        _auditBtn.IsEnabled = !_busy;
        _cancelBtn.IsEnabled = _busy;
        bool hasSelected = !_busy && _report is not null && _checks.Any(x => x.Box.IsChecked == true);
        _dryBtn.IsEnabled = hasSelected;
        _applyBtn.IsEnabled = hasSelected;
    }

    /// <summary>Adiciona uma linha ao painel de log.</summary>
    /// <param name="text">Mensagem.</param>
    /// <param name="brushKey">Chave de pincel do tema.</param>
    private void AppendLog(string text, string brushKey = "TextBrush")
    {
        var tb = new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Margin = new Thickness(0, 1, 0, 1),
        };
        tb.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
        _logPanel.Children.Add(tb);
    }

    /// <summary>Executa a auditoria somente leitura em thread de fundo.</summary>
    private async Task RunAuditAsync()
    {
        if (_busy) return;
        _busy = true;
        _cts = new CancellationTokenSource();
        _logPanel.Children.Clear();
        _statusText.Text = Loc.T("Executando auditoria somente leitura...", "Running read-only audit...");
        UpdateButtons();

        try
        {
            var token = _cts.Token;
            var rep = await Task.Run(() => PersistenceAuditor.Audit(ct: token), token);
            _report = rep;
            RenderReport(rep);
            _statusText.Text = Loc.T(
                $"Auditoria concluída: {rep.Candidates.Count} item(ns) candidatos, {rep.Startup.Count} entradas de inicialização, {rep.Services.Count} serviços de terceiros, {rep.Tasks.Count} tarefas, {rep.HiddenProcesses.Count} processos ocultos.",
                $"Audit finished: {rep.Candidates.Count} candidate(s), {rep.Startup.Count} startup entries, {rep.Services.Count} third-party services, {rep.Tasks.Count} tasks, {rep.HiddenProcesses.Count} hidden processes.");
            foreach (var n in rep.Notes) AppendLog("• " + n, "WarnBrush");
        }
        catch (OperationCanceledException)
        {
            _statusText.Text = Loc.T("Auditoria cancelada.", "Audit cancelled.");
        }
        catch (Exception ex)
        {
            _statusText.Text = Loc.T("Falha na auditoria: ", "Audit failed: ") + ex.Message;
            AppendLog(ex.Message, "BadBrush");
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            _busy = false;
            UpdateButtons();
        }
    }

    /// <summary>Executa simulação (Dry-Run) ou limpeza real dos itens marcados.</summary>
    /// <param name="dryRun">true para apenas simular.</param>
    private async Task RunCleanupAsync(bool dryRun)
    {
        if (_busy || _report is null) return;
        var selected = SelectedCandidates();
        if (selected.Count == 0) return;

        var plan = _cleanup.BuildPreview(selected, _report.IsAdmin, _report.ElevatedAsOtherUser);
        if (!dryRun)
        {
            var allowedCount = plan.Items.Count(i => i.Allowed);
            if (allowedCount == 0)
            {
                _logPanel.Children.Clear();
                foreach (var it in plan.Items)
                    AppendLog(Loc.T($"[BLOQUEADO] {it.Candidate.Title}: {it.BlockReason}", $"[BLOCKED] {it.Candidate.Title}: {it.BlockReason}"), "WarnBrush");
                return;
            }
            var summary = string.Join("\n", plan.Items.Where(i => i.Allowed).Select(i => "• " + i.Candidate.Title));
            var msg = Loc.T(
                $"Confirmar aplicação de {allowedCount} ação(ões)?\n\n{summary}",
                $"Confirm applying {allowedCount} action(s)?\n\n{summary}");
            if (MessageBox.Show(this, msg, Loc.T("Confirmar limpeza segura", "Confirm safe cleanup"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
        }

        using var ticket = dryRun ? null : Operations.TryBegin(Loc.T("Auditoria e limpeza segura", "Audit and safe cleanup"));
        if (!dryRun && ticket is null) { Operations.WarnBusy(this); return; }

        _busy = true;
        _cts = new CancellationTokenSource();
        _logPanel.Children.Clear();
        _statusText.Text = dryRun
            ? (Ui.Simple
                ? Loc.T("Preparando prévia das alterações...", "Preparing change preview...")
                : Loc.T("Executando simulação (Dry-Run)...", "Running simulation (Dry-Run)..."))
            : Loc.T("Aplicando limpeza segura...", "Applying safe cleanup...");
        UpdateButtons();

        try
        {
            if (dryRun && Ui.Simple)
            {
                string pre = Loc.T("[prévia] ", "[preview] ");
                foreach (var item in plan.Items)
                {
                    var c = item.Candidate;
                    if (!item.Allowed)
                        AppendLog(Loc.T($"[BLOQUEADO] {c.Title}: {item.BlockReason}", $"[BLOCKED] {c.Title}: {item.BlockReason}"), "WarnBrush");
                    else
                        AppendLog($"{pre}{c.Title} → {item.SimplePreview}", "MutedBrush");
                }
                _statusText.Text = Loc.T("Prévia concluída. Nada foi alterado no sistema.", "Preview completed. Nothing was changed on the system.");
                return;
            }

            var progress = new Progress<string>(line =>
            {
                var key = line.Contains("[ERRO]", StringComparison.Ordinal) || line.Contains("[ERROR]", StringComparison.Ordinal)
                    ? "BadBrush"
                    : line.Contains("[BLOQUEADO]", StringComparison.Ordinal) || line.Contains("[BLOCKED]", StringComparison.Ordinal)
                        ? "WarnBrush"
                        : line.Contains("[OK]", StringComparison.Ordinal)
                            ? "OkBrush"
                            : "MutedBrush";
                AppendLog(line, key);
            });

            if (!dryRun && plan.HasLevel2Actions && _restorePointChk.IsChecked == true)
            {
                var rp = ToolCatalog.Get("RESTORE_POINT");
                if (rp is not null)
                {
                    AppendLog(Loc.T("Criando ponto de restauração...", "Creating restore point..."), "MutedBrush");
                    var runner = new ToolRunner();
                    var rpRes = await runner.RunAsync(rp, progress, _cts.Token, null);
                    if (!rpRes.Ok)
                        AppendLog(Loc.T("Aviso: ponto de restauração não foi criado: ", "Warning: restore point was not created: ") + rpRes.Error, "WarnBrush");
                }
            }

            var res = await _cleanup.ExecuteAsync(plan, dryRun, progress, _cts.Token);
            if (!dryRun)
            {
                _changed = true;
                _statusText.Text = res.Ok
                    ? Loc.T("Limpeza concluída. Reexecute a auditoria para atualizar a lista.", "Cleanup completed. Re-run the audit to refresh the list.")
                    : Loc.T("Limpeza concluída com avisos/erros. Veja o log abaixo.", "Cleanup finished with warnings/errors. See log below.");
            }
            else
            {
                _statusText.Text = Loc.T("Simulação concluída. Nada foi alterado no sistema.", "Simulation completed. Nothing was changed on the system.");
            }
        }
        catch (OperationCanceledException)
        {
            _statusText.Text = Loc.T("Operação cancelada.", "Operation cancelled.");
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            _busy = false;
            UpdateButtons();
        }
    }

    /// <summary>Preenche todas as abas com o resultado da auditoria.</summary>
    /// <param name="rep">Relatório coletado.</param>
    private void RenderReport(AuditReport rep)
    {
        _checks.Clear();
        _cleanupPanel.Children.Clear();
        _startupPanel.Children.Clear();
        _servicesPanel.Children.Clear();
        _tasksPanel.Children.Clear();
        _procsPanel.Children.Clear();
        _appsPanel.Children.Clear();

        if (rep.Candidates.Count == 0)
            _cleanupPanel.Children.Add(Ui.Empty(Loc.T("Nenhuma ação de limpeza sugerida.", "No cleanup actions suggested.")));
        else
        {
            AddCandidateGroup(rep, CleanupReversibility.ReversibleSnapshot,
                Loc.T("Nível 1 — Reversível por Snapshot", "Level 1 — Reversible via Snapshot"));
            AddCandidateGroup(rep, CleanupReversibility.BackupBeforeDelete,
                Loc.T("Nível 2 — Backup (.reg/.xml) antes de remover", "Level 2 — Backup (.reg/.xml) before removal"));
            AddCandidateGroup(rep, CleanupReversibility.InteractiveExternal,
                Loc.T("Nível 3 — Desinstalação oficial interativa", "Level 3 — Official interactive uninstall"));
        }

        if (rep.Startup.Count == 0) _startupPanel.Children.Add(Ui.Empty());
        foreach (var st in rep.Startup)
        {
            var flags = new List<string>();
            if (st.IsOrphan) flags.Add(st.InstalledSiblingVersion is not null ? Loc.T("VERSÃO ANTIGA", "OLD VERSION") : Loc.T("ÓRFÃO", "ORPHAN"));
            if (st.IsDuplicate) flags.Add(Loc.T("DUPLICADO", "DUPLICATE"));
            if (st.IsResidualApproved) flags.Add(Loc.T("RESÍDUO", "RESIDUAL"));
            if (st.Protected) flags.Add(Loc.T("PROTEGIDO", "PROTECTED"));
            if (st.IsRunOnce) flags.Add("RunOnce");
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = $"{st.Name}  [{st.Location}]{(flags.Count > 0 ? "  •  " + string.Join(", ", flags) : "")}", FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            if (!string.IsNullOrWhiteSpace(st.Command)) sp.Children.Add(Ui.Muted(st.Command, 11.5));
            _startupPanel.Children.Add(Ui.Card(sp));
        }

        if (rep.Services.Count == 0) _servicesPanel.Children.Add(Ui.Empty());
        foreach (var s in rep.Services)
        {
            var badge = s.IsOrphan ? (s.InstalledSiblingVersion is not null ? Loc.T("VERSÃO ANTIGA", "OLD VERSION") : Loc.T("ÓRFÃO", "ORPHAN")) : s.IsDriver ? Loc.T("DRIVER (PROTEGIDO)", "DRIVER (PROTECTED)") : s.Protected ? Loc.T("PROTEGIDO", "PROTECTED") : s.StartMode;
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = $"{s.Name} ({s.DisplayName})  •  {badge}  •  {s.State}", FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            sp.Children.Add(Ui.Muted(s.PathName, 11.5));
            _servicesPanel.Children.Add(Ui.Card(sp));
        }

        if (rep.Tasks.Count == 0) _tasksPanel.Children.Add(Ui.Empty());
        foreach (var t in rep.Tasks)
        {
            var flags = new List<string> { t.State };
            if (t.Hidden) flags.Add(Loc.T("OCULTA", "HIDDEN"));
            if (t.IsOrphan) flags.Add(t.InstalledSiblingVersion is not null ? Loc.T("VERSÃO ANTIGA", "OLD VERSION") : Loc.T("ÓRFÃ", "ORPHAN"));
            if (t.IsResidual) flags.Add(Loc.T("RESIDUAL", "RESIDUAL"));
            if (t.Protected) flags.Add(Loc.T("PROTEGIDA", "PROTECTED"));
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = $"{t.FullPath}  •  {string.Join(", ", flags)}", FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            if (!string.IsNullOrWhiteSpace(t.Actions)) sp.Children.Add(Ui.Muted(t.Actions, 11.5));
            _tasksPanel.Children.Add(Ui.Card(sp));
        }

        if (rep.HiddenProcesses.Count == 0) _procsPanel.Children.Add(Ui.Empty());
        foreach (var p in rep.HiddenProcesses)
        {
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = $"{p.ProcessName}  •  {p.InstanceCount}x  •  {Fmt.Num(p.RamMB, 1)} MB  •  {p.Signature}{(string.IsNullOrWhiteSpace(p.Signer) ? "" : " (" + p.Signer + ")")}", FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            sp.Children.Add(Ui.Muted(p.ExecutablePath, 11.5));
            _procsPanel.Children.Add(Ui.Card(sp));
        }

        if (rep.WmiBindings.Count > 0)
        {
            _appsPanel.Children.Add(Ui.CardTitle(Loc.T("Persistência WMI (root\\subscription — somente leitura)", "WMI persistence (root\\subscription — read-only)")));
            foreach (var w in rep.WmiBindings)
            {
                var sp = new StackPanel();
                sp.Children.Add(Ui.Muted("Filter: " + w.Filter, 11.5));
                sp.Children.Add(Ui.Muted("Consumer: " + w.Consumer, 11.5));
                _appsPanel.Children.Add(Ui.Card(sp));
            }
        }

        _appsPanel.Children.Add(Ui.CardTitle(Loc.T("Programas instalados, redundâncias e alertas", "Installed programs, redundancies and alerts")));
        if (rep.InstalledApps.Count == 0) _appsPanel.Children.Add(Ui.Empty());
        foreach (var a in rep.InstalledApps)
        {
            var tags = new List<string>();
            if (a.SuspiciousEntry) tags.Add(Loc.T("VERIFICAR COM ANTIVÍRUS", "SCAN WITH ANTIVIRUS"));
            if (a.RedundancyGroup is not null) tags.Add(Loc.T("REDUNDANTE: ", "REDUNDANT: ") + a.RedundancyGroup);
            if (a.Protected) tags.Add(Loc.T("PROTEGIDO", "PROTECTED"));
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = $"{a.Name} {a.Version}{(tags.Count > 0 ? "  •  " + string.Join(", ", tags) : "")}", FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            var meta = string.Join(" | ", new[] { a.Publisher, a.InstallDate, a.UninstallString }.Where(x => !string.IsNullOrWhiteSpace(x)));
            if (meta.Length > 0) sp.Children.Add(Ui.Muted(meta, 11.5));
            if (!string.IsNullOrWhiteSpace(a.SuspiciousReason))
            {
                var warn = Ui.Muted(a.SuspiciousReason, 11.5);
                warn.SetResourceReference(TextBlock.ForegroundProperty, "WarnBrush");
                sp.Children.Add(warn);
            }
            _appsPanel.Children.Add(Ui.Card(sp));
        }
    }

    /// <summary>Adiciona um grupo de candidatos de limpeza filtrados por nível de reversibilidade.</summary>
    /// <param name="rep">Relatório da auditoria.</param>
    /// <param name="level">Nível de reversibilidade.</param>
    /// <param name="title">Título da seção.</param>
    private void AddCandidateGroup(AuditReport rep, CleanupReversibility level, string title)
    {
        var list = rep.Candidates.Where(c => c.Reversibility == level).ToList();
        if (list.Count == 0) return;
        var head = UiExtra.Text(title, "AccentBrush", 14, FontWeights.SemiBold);
        head.Margin = new Thickness(0, 8, 0, 6);
        _cleanupPanel.Children.Add(head);

        foreach (var c in list)
        {
            var cb = new CheckBox
            {
                IsChecked = false,
                Content = new TextBlock { Text = c.Title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap },
            };
            AutomationProperties.SetName(cb, c.Title);
            cb.Checked += (_, _) => UpdateButtons();
            cb.Unchecked += (_, _) => UpdateButtons();
            _checks.Add((cb, c));

            var sp = new StackPanel();
            sp.Children.Add(cb);
            sp.Children.Add(Ui.Muted(c.Target, 11.5));
            sp.Children.Add(Ui.Muted(c.Reason, 11.5));
            _cleanupPanel.Children.Add(Ui.Card(sp));
        }
    }
}
