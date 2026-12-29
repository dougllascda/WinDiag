using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using WinDiag.App.Themes;
using WinDiag.Core;
using WinDiag.Core.Sensors;

namespace WinDiag.App.Views;

/// <summary>Aba "Configurações": aparência, modo, idioma, fonte (PSU), sensores, dados e sobre.</summary>
public sealed class SettingsView : UserControl
{
    /// <summary>Rótulos do seletor de tema, na ordem de <see cref="ThemeMode"/> (o índice vira o valor do enum).</summary>
    private static readonly string[] ThemeLabels = { Loc.T("Automático", "Automatic"), Loc.T("Claro", "Light"), Loc.T("Escuro", "Dark") };
    /// <summary>Rótulos do seletor Simples/Detalhado (índice 0 = Simples).</summary>
    private static readonly string[] ModeLabels = { Loc.T("Simples", "Simple"), Loc.T("Detalhado", "Detailed") };
    /// <summary>Rótulos do seletor de idioma, alinhados a <see cref="LangCodes"/>.</summary>
    private static readonly string[] LangLabels = { Loc.T("Automático", "Automatic"), "Português", "English" };
    /// <summary>Códigos gravados em <c>UserPrefs.Language</c>; "Auto" segue o idioma do Windows.</summary>
    private static readonly string[] LangCodes = { "Auto", "pt-BR", "en" };
    /// <summary>Opções de retenção de sessões salvas exibidas nas configurações.</summary>
    private static readonly int[] RetentionValues = { 10, 30, 60, 100 };
    /// <summary>Rótulos do seletor de retenção, alinhados a <see cref="RetentionValues"/>.</summary>
    private static readonly string[] RetentionLabels = { "10", "30", "60", "100" };

    /// <summary>Refaz a varredura (usado ao salvar a fonte).</summary>
    private readonly Func<Task> _rescan;
    /// <summary>Seletor de tema; sincronizado com <see cref="ThemeManager.Changed"/> caso o tema mude por outro caminho.</summary>
    private readonly Segmented _theme;
    /// <summary>Seletor Simples/Detalhado; sincronizado com <see cref="Ui.ModeChanged"/>.</summary>
    private readonly Segmented _mode;
    /// <summary>Seletor de perfil Jogos/Trabalho; sincronizado com <see cref="ProfileUi.Changed"/>.</summary>
    private readonly Segmented _profile;
    /// <summary>Handlers de eventos estáticos, guardados para remoção em <c>Unloaded</c>.</summary>
    private readonly Action _onProfile;
    /// <summary>Handler de troca de tema, guardado para remoção em <c>Unloaded</c>.</summary>
    private readonly Action _onTheme;
    /// <summary>Handler de troca de modo Simples/Detalhado, guardado para remoção em <c>Unloaded</c>.</summary>
    private readonly Action _onMode;
    /// <summary>Rótulos do seletor de perfil.</summary>
    private static readonly string[] ProfileLabels = { Loc.T("Jogos", "Gaming"), Loc.T("Trabalho", "Work") };
    /// <summary>Campo da potência da fonte (somente dígitos, validado também ao salvar).</summary>
    private readonly TextBox _watts = new() { Width = 90, MaxLength = 4, HorizontalAlignment = HorizontalAlignment.Left };
    /// <summary>Campo opcional do modelo da fonte.</summary>
    private readonly TextBox _model = new() { Width = 260, MaxLength = 60, HorizontalAlignment = HorizontalAlignment.Left };
    /// <summary>Mensagem de resultado do bloco "Minha fonte".</summary>
    private readonly TextBlock _psuMsg = new() { Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
    /// <summary>Mensagem de resultado do bloco "Dados" (também usada em erros de reinício).</summary>
    private readonly TextBlock _dataMsg = new() { Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };

    /// <summary>Pasta do histórico de leituras (scan_*.json) usada pela comparação "desde a última leitura".</summary>
    private static string HistoryDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinDiag", "history");

    /// <summary>Consulta ao estado dos sensores feita pela janela principal (true = detectar de novo); nula se indisponível.</summary>
    private readonly Func<bool, Task<SensorStatus?>>? _sensorStatus;
    /// <summary>Contêiner das linhas de estado dos sensores.</summary>
    private readonly StackPanel _sensorBox = new();
    /// <summary>Botão "Verificar de novo"; desabilitado durante a consulta.</summary>
    private Button? _sensorRecheck;
    /// <summary>true depois da primeira consulta; ela só ocorre quando a aba fica visível (evita custo ao abrir o app).</summary>
    private bool _sensorsChecked;
    /// <summary>true durante a consulta, para não disparar duas ao mesmo tempo.</summary>
    private bool _sensorsBusy;

    /// <summary>Cria a aba; <paramref name="rescan"/> refaz a varredura (usado ao salvar a fonte); <paramref name="sensorStatus"/> lê o estado dos sensores (true = detectar de novo).</summary>
    public SettingsView(Func<Task> rescan, Func<bool, Task<SensorStatus?>>? sensorStatus = null, Func<Task<WinDiag.Core.Update.UpdateInfo?>>? checkNow = null)
    {
        _rescan = rescan;
        _sensorStatus = sensorStatus;
        _checkNow = checkNow;
        var prefs = Prefs.Read();
        var root = new StackPanel();

        // Perfil de uso (a janela principal refaz a leitura ao receber ProfileUi.Changed)
        _profile = new Segmented(ProfileLabels, ProfileUi.IsWork ? 1 : 0, i => ProfileUi.Set(i == 1 ? WinDiag.Core.Model.UsageProfile.Work : WinDiag.Core.Model.UsageProfile.Gaming));
        _onProfile = () => _profile.Select(ProfileUi.IsWork ? 1 : 0);
        var profileBody = new StackPanel();
        profileBody.Children.Add(Labeled(Loc.T("Uso do PC", "PC use"), _profile));
        profileBody.Children.Add(Ui.Muted(Loc.T("Jogos mostra GPU, PCIe, monitores, sessão de jogo e captura. Trabalho mostra impressoras, programas de fábrica, bateria, atualizações e inicialização. Ao trocar, a leitura é refeita.",
            "Gaming shows GPU, PCIe, displays, game session and capture. Work shows printers, factory-installed programs, battery, updates and startup. Changing it runs the scan again.")));
        root.Children.Add(Block("Perfil de uso", "Usage profile", profileBody));

        // Aparência
        _theme = new Segmented(ThemeLabels, (int)ThemeManager.Mode, i => ThemeManager.SetMode((ThemeMode)i));
        _onTheme = () => _theme.Select((int)ThemeManager.Mode);
        root.Children.Add(Block("Aparência", "Appearance", Labeled(Loc.T("Tema", "Theme"), _theme)));

        // Modo
        _mode = new Segmented(ModeLabels, Ui.Simple ? 0 : 1, i => Ui.SetSimple(i == 0));
        _onMode = () => _mode.Select(Ui.Simple ? 0 : 1);
        var modeBody = new StackPanel();
        modeBody.Children.Add(Labeled(Loc.T("Modo de exibição", "Display mode"), _mode));
        modeBody.Children.Add(Ui.Muted(Loc.T("Simples mostra frases curtas e só as abas principais; Detalhado mostra todas as abas e os detalhes técnicos.", "Simple shows short sentences and only the main tabs; Detailed shows all tabs and the technical details.")));
        root.Children.Add(Block("Modo", "Mode", modeBody));

        // Idioma
        int lang = Math.Max(0, Array.FindIndex(LangCodes, c => string.Equals(c, prefs.Language, StringComparison.OrdinalIgnoreCase)));
        var langBody = new StackPanel();
        _langCode = LangCodes[lang];
        langBody.Children.Add(Labeled(Loc.T("Idioma", "Language"), new Segmented(LangLabels, lang, i => OnLanguagePicked(LangCodes[i]))));
        langBody.Children.Add(Ui.Muted(Loc.T("Aplicado ao reiniciar o aplicativo.", "Applied when the application restarts.")));
        root.Children.Add(Block("Idioma", "Language", langBody));

        // Minha fonte
        _watts.Text = prefs.PsuWatts?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
        _model.Text = prefs.PsuModel ?? "";
        _watts.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(char.IsDigit);
        DataObject.AddPastingHandler(_watts, (_, e) =>
        {
            if (e.DataObject.GetData(DataFormats.UnicodeText) is not string s || !s.All(char.IsDigit)) e.CancelCommand();
        });
        var save = new Button { Content = Loc.T("Salvar", "Save"), Padding = new Thickness(16, 5, 16, 5), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
        save.Click += async (_, _) => await SavePsuAsync(save);
        var psu = new StackPanel();
        psu.Children.Add(Ui.Muted(Loc.T("A fonte de alimentação não é detectável por software. Informe a potência para que o diagnóstico compare com o consumo estimado.", "The power supply cannot be detected by software. Enter its wattage so the diagnosis can compare it with the estimated consumption."), 12.5));
        psu.Children.Add(Labeled(Loc.T("Potência (W, 150 a 2000)", "Wattage (W, 150 to 2000)"), _watts));
        psu.Children.Add(Labeled(Loc.T("Modelo (opcional)", "Model (optional)"), _model));
        psu.Children.Add(save);
        psu.Children.Add(_psuMsg);
        root.Children.Add(Block("Minha fonte", "My power supply", psu));

        // Sensores
        root.Children.Add(Block("Sensores", "Sensors", BuildSensors()));
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && !_sensorsChecked) _ = CheckSensorsAsync(false);
        };

        // Dados
        root.Children.Add(Block("Dados", "Data", BuildData()));

        // Atualizações
        root.Children.Add(Block("Atualizações", "Updates", BuildUpdates(prefs)));

        // Sobre
        root.Children.Add(Block("Sobre", "About", BuildAbout()));

        Content = root;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    /// <summary>Assina eventos estáticos ao carregar e sincroniza seletores com o estado atual.</summary>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ProfileUi.Changed -= _onProfile;
        ProfileUi.Changed += _onProfile;
        ThemeManager.Changed -= _onTheme;
        ThemeManager.Changed += _onTheme;
        Ui.ModeChanged -= _onMode;
        Ui.ModeChanged += _onMode;
        _onProfile();
        _onTheme();
        _onMode();
    }

    /// <summary>Solta eventos estáticos ao descarregar para evitar vazamento de memória.</summary>
    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        ProfileUi.Changed -= _onProfile;
        ThemeManager.Changed -= _onTheme;
        Ui.ModeChanged -= _onMode;
    }

    /// <summary>Idioma já gravado nesta sessão, para ignorar reescolha do mesmo valor.</summary>
    private string _langCode = "Auto";

    /// <summary>Grava o idioma escolhido e oferece reiniciar agora (a nova instância pode pedir o UAC de novo).</summary>
    private void OnLanguagePicked(string code)
    {
        if (string.Equals(code, _langCode, StringComparison.OrdinalIgnoreCase)) return;
        _langCode = code;
        Prefs.Update(p => p.Language = code);
        bool restart = ConfirmDialog.Ask(Window.GetWindow(this), "WinDiag",
            Loc.T("Reiniciar agora para aplicar o idioma?", "Restart now to apply the language?"),
            Loc.T("Se escolher Não, o idioma será aplicado na próxima abertura do aplicativo. Ao reiniciar, o Windows pode pedir a confirmação de administrador (UAC) de novo.",
                  "If you choose No, the language will be applied the next time the application opens. When restarting, Windows may ask for administrator confirmation (UAC) again."));
        if (!restart) return;
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return;
            using var started = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
            if (started == null) throw new InvalidOperationException(Loc.T("o processo não foi iniciado", "the process did not start"));
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            Say(_dataMsg, Loc.T("Não foi possível reiniciar: ", "Could not restart: ") + ex.Message, "WarnBrush");
        }
    }

    /// <summary>Bloco de configuração: cartão com título (e glossário) e conteúdo.</summary>
    private static Border Block(string ptTitle, string enTitle, UIElement content)
    {
        var sp = new StackPanel();
        sp.Children.Add(Ui.CardTitleInfo(Loc.T(ptTitle, enTitle), ptTitle));
        sp.Children.Add(content);
        return Ui.Card(sp);
    }

    /// <summary>Linha "rótulo + controle" em duas colunas.</summary>
    private static Grid Labeled(string label, UIElement control)
    {
        var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var l = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Text = label };
        l.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        Grid.SetColumn(control, 1);
        g.Children.Add(l);
        g.Children.Add(control);
        return g;
    }

    /// <summary>Valida a potência (150 a 2000 W), grava via <see cref="Prefs.Update"/> e refaz a varredura, pois o diagnóstico de fonte depende desse valor.</summary>
    private async Task SavePsuAsync(Button save)
    {
        string raw = _watts.Text.Trim();
        int? watts = null;
        if (raw.Length > 0)
        {
            if (!int.TryParse(raw, out var w) || w < 150 || w > 2000)
            {
                Say(_psuMsg, Loc.T("Informe uma potência entre 150 e 2000 W (ou deixe em branco para não informar).", "Enter a wattage between 150 and 2000 W (or leave it blank to omit it)."), "BadBrush");
                return;
            }
            watts = w;
        }
        string? model = string.IsNullOrWhiteSpace(_model.Text) ? null : _model.Text.Trim();
        Prefs.Update(p =>
        {
            p.PsuWatts = watts;
            p.PsuModel = model;
        });
        save.IsEnabled = false;
        Say(_psuMsg, Loc.T("Salvo. Refazendo a leitura...", "Saved. Scanning again..."), "MutedBrush");
        try
        {
            await _rescan();
            Say(_psuMsg, Loc.T("Salvo e leitura refeita.", "Saved and scan repeated."), "OkBrush");
        }
        catch (Exception ex)
        {
            Say(_psuMsg, Loc.T("Salvo, mas a leitura falhou: ", "Saved, but the scan failed: ") + ex.Message, "WarnBrush");
        }
        finally { save.IsEnabled = true; }
    }

    /// <summary>Mostra uma mensagem colorida pela chave de pincel do tema.</summary>
    private static void Say(TextBlock t, string text, string brushKey)
    {
        t.Text = text;
        t.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
    }

    /// <summary>Monta o bloco de sensores; a consulta real só ocorre quando a aba é exibida pela primeira vez.</summary>
    private StackPanel BuildSensors()
    {
        var sp = new StackPanel();
        _sensorBox.Children.Add(Ui.Muted(Loc.T("Verificando as fontes de sensores...", "Checking the sensor sources..."), 13));
        sp.Children.Add(_sensorBox);
        _sensorRecheck = new Button { Content = Loc.T("Verificar de novo", "Check again"), Padding = new Thickness(12, 4, 12, 4), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
        _sensorRecheck.Click += async (_, _) => await CheckSensorsAsync(true);
        sp.Children.Add(_sensorRecheck);
        return sp;
    }

    /// <summary>Consulta HWiNFO, LibreHardwareMonitor e o driver em segundo plano e preenche as linhas; falhas viram mensagem, nunca exceção.</summary>
    private async Task CheckSensorsAsync(bool recheck)
    {
        if (_sensorsBusy || _sensorStatus == null) return;
        _sensorsBusy = true;
        _sensorsChecked = true;
        if (_sensorRecheck != null) _sensorRecheck.IsEnabled = false;
        try
        {
            var st = await _sensorStatus(recheck);
            _sensorBox.Children.Clear();
            if (st == null)
            {
                _sensorBox.Children.Add(Ui.Muted(Loc.T("Não foi possível consultar as fontes de sensores.", "Could not query the sensor sources."), 13));
                return;
            }
            _sensorBox.Children.Add(Ui.LabelValue("HWiNFO", st.HwInfoAvailable ? Loc.T("detectado (Shared Memory ligada)", "detected (Shared Memory on)") : Loc.T("não detectado", "not detected"),
                Ui.Res(st.HwInfoAvailable ? "OkBrush" : "MutedBrush")));
            if (!st.HwInfoAvailable)
                _sensorBox.Children.Add(Ui.Muted(Loc.T("Dica: abra o HWiNFO e ligue \"Shared Memory Support\" nas configurações dele para o WinDiag ler todos os sensores.", "Tip: open HWiNFO and turn on \"Shared Memory Support\" in its settings so WinDiag can read all sensors.")));
            _sensorBox.Children.Add(Ui.LabelValue("LibreHardwareMonitor", st.LhmAvailable
                ? (string.IsNullOrWhiteSpace(st.LhmVersion) ? Loc.T("disponível", "available") : Loc.T("versão ", "version ") + st.LhmVersion)
                : Loc.T("indisponível", "unavailable")));
            string driver = string.IsNullOrWhiteSpace(st.DriverName) ? Loc.T("nenhum", "none") : st.DriverName;
            _sensorBox.Children.Add(Ui.LabelValue(Loc.T("Driver de kernel", "Kernel driver"), st.KernelDriverAvailable ? driver + Loc.T(" (ativo)", " (active)") : driver + Loc.T(" (inativo)", " (inactive)")));
            foreach (var n in st.Notes) _sensorBox.Children.Add(Ui.Muted(n));
        }
        catch (Exception ex)
        {
            _sensorBox.Children.Clear();
            _sensorBox.Children.Add(Ui.Muted(Loc.T("Falha ao verificar os sensores: ", "Failed to check the sensors: ") + ex.Message, 13));
        }
        finally
        {
            _sensorsBusy = false;
            if (_sensorRecheck != null) _sensorRecheck.IsEnabled = true;
        }
    }

    /// <summary>Monta o bloco de dados: pastas de histórico, sessões, logs e preferências, com ações de abrir, retenção e limpar.</summary>
    private StackPanel BuildData()
    {
        var sp = new StackPanel();
        sp.Children.Add(Ui.LabelValue(Loc.T("Histórico de leituras", "Scan history"), HistoryDir));
        sp.Children.Add(Ui.LabelValue(Loc.T("Sessões de desempenho", "Performance sessions"), WinDiag.Core.Live.SessionStore.DefaultDir));
        sp.Children.Add(Ui.LabelValue(Loc.T("Registros de erro (logs)", "Error logs"), App.LogDirectory));
        sp.Children.Add(Ui.LabelValue(Loc.T("Preferências", "Preferences"), WinDiag.Core.Settings.UserPrefs.FilePath));
        int retIdx = NearestRetentionIndex(Prefs.Read().SessionRetentionCount);
        var retSeg = new Segmented(RetentionLabels, retIdx, i => Prefs.Update(p => p.SessionRetentionCount = RetentionValues[i]));
        System.Windows.Automation.AutomationProperties.SetName(retSeg, Loc.T("Retenção de sessões", "Session retention"));
        sp.Children.Add(Labeled(Loc.T("Retenção de sessões", "Session retention"), retSeg));
        var row = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        var openHist = new Button { Content = Loc.T("Abrir pasta do histórico", "Open history folder"), Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 4) };
        openHist.Click += (_, _) => OpenFolder(HistoryDir);
        var openLogs = new Button { Content = Loc.T("Abrir pasta dos logs", "Open logs folder"), Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 4) };
        openLogs.Click += (_, _) => OpenFolder(App.LogDirectory);
        var clear = new Button { Content = Loc.T("Limpar histórico", "Clear history"), Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 4) };
        clear.Click += (_, _) => ClearHistory();
        var clearSessions = new Button { Content = Loc.T("Limpar sessões", "Clear sessions"), Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 0, 4) };
        clearSessions.Click += (_, _) => ClearSessions();
        row.Children.Add(openHist);
        row.Children.Add(openLogs);
        row.Children.Add(clear);
        row.Children.Add(clearSessions);
        sp.Children.Add(row);
        sp.Children.Add(_dataMsg);
        return sp;
    }

    /// <summary>Encontra o índice exato ou mais próximo em <see cref="RetentionValues"/> para a quantidade informada.</summary>
    private static int NearestRetentionIndex(int count)
    {
        int best = 0;
        int bestDist = int.MaxValue;
        for (int i = 0; i < RetentionValues.Length; i++)
        {
            int dist = Math.Abs(RetentionValues[i] - count);
            if (dist < bestDist)
            {
                bestDist = dist;
                best = i;
            }
        }
        return best;
    }

    /// <summary>Abre uma pasta no Explorer, criando-a se não existir.</summary>
    private void OpenFolder(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            WinDiag.Core.Util.Shell.OpenUnelevated(dir);
        }
        catch (Exception ex) { Say(_dataMsg, Loc.T("Não foi possível abrir a pasta: ", "Could not open the folder: ") + ex.Message, "WarnBrush"); }
    }

    /// <summary>Apaga só os scan_*.json do histórico, depois de confirmar; snapshots de otimizações não são tocados.</summary>
    private void ClearHistory()
    {
        if (!ConfirmDialog.Ask(Window.GetWindow(this), "WinDiag", Loc.T("Limpar o histórico de leituras?", "Clear the scan history?"),
                Loc.T("Os arquivos de leituras anteriores em " + HistoryDir + " serão apagados. A comparação \"desde a última leitura\" recomeça do zero. Snapshots de otimizações não são afetados.",
                      "The files of previous scans in " + HistoryDir + " will be deleted. The \"since the last scan\" comparison starts over. Optimization snapshots are not affected."),
                warn: true, okText: Loc.T("Limpar", "Clear"), cancelText: Loc.T("Cancelar", "Cancel")))
            return;
        try
        {
            int n = 0;
            if (Directory.Exists(HistoryDir))
            {
                foreach (var f in Directory.GetFiles(HistoryDir, "scan_*.json"))
                {
                    File.Delete(f);
                    n++;
                }
            }
            Say(_dataMsg, n + Loc.T(" arquivo(s) removido(s).", " file(s) removed."), "OkBrush");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Say(_dataMsg, Loc.T("Não foi possível limpar tudo: ", "Could not clear everything: ") + ex.Message, "WarnBrush");
        }
    }

    /// <summary>Apaga só as sessões de desempenho salvas, depois de confirmar; snapshots de desfazer não são afetados.</summary>
    private void ClearSessions()
    {
        if (!ConfirmDialog.Ask(Window.GetWindow(this), "WinDiag", Loc.T("Limpar as sessões de desempenho?", "Clear performance sessions?"),
                Loc.T("Os arquivos de sessões salvas em " + WinDiag.Core.Live.SessionStore.DefaultDir + " serão apagados. Os snapshots de desfazer em %ProgramData%\\WinDiagMaint\\snapshots NÃO são afetados.",
                      "Saved session files in " + WinDiag.Core.Live.SessionStore.DefaultDir + " will be deleted. Undo snapshots in %ProgramData%\\WinDiagMaint\\snapshots are NOT affected."),
                warn: true, okText: Loc.T("Limpar", "Clear"), cancelText: Loc.T("Cancelar", "Cancel"), defaultCancel: true))
            return;
        try
        {
            int n = new WinDiag.Core.Live.SessionStore().ClearAll();
            Say(_dataMsg, n + Loc.T(" sessão(ões) removida(s).", " session(s) removed."), "OkBrush");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Say(_dataMsg, Loc.T("Não foi possível limpar todas as sessões: ", "Could not clear all sessions: ") + ex.Message, "WarnBrush");
        }
    }

    /// <summary>Monta o bloco "Sobre": versão, licença, repositório e avisos de terceiros.</summary>
    private StackPanel BuildAbout()
    {
        var sp = new StackPanel();
        sp.Children.Add(Ui.LabelValue(Loc.T("Versão", "Version"), AppInfo.Version));
        sp.Children.Add(Ui.LabelValue(Loc.T("Licença", "License"), Loc.T("© 2026 dougllascda. Todos os direitos reservados.", "© 2026 dougllascda. All rights reserved.")));
        sp.Children.Add(Labeled(Loc.T("Texto da licença", "License text"), LicenseLink()));

        var link = new Hyperlink(new Run(AppInfo.RepoUrl));
        if (Uri.TryCreate(AppInfo.RepoUrl, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp))
            link.NavigateUri = u;
        link.SetResourceReference(TextElement.ForegroundProperty, "AccentBrush");
        link.RequestNavigate += (_, e) =>
        {
            try { WinDiag.Core.Util.Shell.OpenUnelevated(e.Uri.AbsoluteUri); } catch { /* sem navegador padrão */ }
            e.Handled = true;
        };
        var linkText = new TextBlock { TextWrapping = TextWrapping.Wrap };
        linkText.Inlines.Add(link);
        sp.Children.Add(Labeled(Loc.T("Repositório", "Repository"), linkText));

        var notices = new Button { Content = Loc.T("Avisos de terceiros", "Third-party notices"), Padding = new Thickness(12, 4, 12, 4), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
        notices.Click += (_, _) => ShowNotices();
        sp.Children.Add(notices);
        return sp;
    }

    /// <summary>Verificação imediata de atualização feita pela janela principal; nula se indisponível.</summary>
    private readonly Func<Task<WinDiag.Core.Update.UpdateInfo?>>? _checkNow;
    /// <summary>Códigos gravados em <c>UserPrefs.UpdateFrequency</c>, na ordem do seletor (nomes de <c>UpdateFrequency</c>).</summary>
    private static readonly string[] UpdateCodes = { "OnStartup", "Daily", "Weekly", "Monthly", "Manual" };
    /// <summary>Rótulos do seletor de frequência, alinhados a <see cref="UpdateCodes"/>.</summary>
    private static readonly string[] UpdateLabels = { Loc.T("Ao abrir o app", "On app start"), Loc.T("Diariamente", "Daily"), Loc.T("Semanalmente", "Weekly"), Loc.T("Mensalmente", "Monthly"), Loc.T("Manualmente", "Manually") };
    /// <summary>Linha "Última verificação".</summary>
    private readonly TextBlock _lastCheck = new() { Margin = new Thickness(0, 6, 0, 0) };
    /// <summary>Resultado da última verificação manual.</summary>
    private readonly TextBlock _updateMsg = new() { Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };

    /// <summary>Texto "Última verificação: data ou nunca".</summary>
    private static string LastCheckText(DateTime? utc) =>
        Loc.T("Última verificação: ", "Last check: ") + (utc.HasValue ? Fmt.DateTime(utc.Value.ToLocalTime()) : Loc.T("nunca", "never"));

    /// <summary>Bloco "Atualizações": frequência, última verificação, "Verificar agora" e o aviso sobre o acesso à internet.</summary>
    private StackPanel BuildUpdates(WinDiag.Core.Settings.UserPrefs prefs)
    {
        var sp = new StackPanel();
        int idx = Math.Max(0, Array.IndexOf(UpdateCodes, WinDiag.Core.Settings.UserPrefs.UpdateFrequencyOf(prefs).ToString()));
        var seg = new Segmented(UpdateLabels, idx, i => Prefs.Update(p => p.UpdateFrequency = UpdateCodes[i]));
        System.Windows.Automation.AutomationProperties.SetName(seg, Loc.T("Verificar atualizações", "Check for updates"));
        sp.Children.Add(Labeled(Loc.T("Verificar atualizações", "Check for updates"), seg));
        _lastCheck.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        _lastCheck.Text = LastCheckText(prefs.LastUpdateCheckUtc);
        sp.Children.Add(_lastCheck);

        var now = new Button { Content = Loc.T("Verificar agora", "Check now"), Padding = new Thickness(12, 4, 12, 4), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0), IsEnabled = _checkNow is not null };
        System.Windows.Automation.AutomationProperties.SetName(now, Loc.T("Verificar atualizações agora", "Check for updates now"));
        now.Click += async (_, _) => await CheckNowAsync(now);
        sp.Children.Add(now);
        sp.Children.Add(_updateMsg);
        sp.Children.Add(Ui.Muted(Loc.T("O WinDiag não baixa nem executa código de terceiros. A verificação de atualizações consulta apenas o repositório oficial no GitHub e nada é instalado sem a sua confirmação. Ferramentas de rede e o DISM usam a internet quando você as executa.",
            "WinDiag does not download or run third-party code. The update check queries only the official GitHub repository and nothing is installed without your confirmation. The network tools and DISM use the internet when you run them."), 12.5));
        return sp;
    }

    /// <summary>"Verificar agora": consulta a versão (ignora a versão pulada), mostra o resultado e deixa a faixa de aviso aparecer se houver versão nova.</summary>
    private async Task CheckNowAsync(Button btn)
    {
        if (_checkNow is null) return;
        btn.IsEnabled = false;
        Say(_updateMsg, Loc.T("Verificando...", "Checking..."), "MutedBrush");
        try
        {
            var info = await _checkNow();
            _lastCheck.Text = LastCheckText(Prefs.Read().LastUpdateCheckUtc);
            if (info is null) Say(_updateMsg, Loc.T("Não foi possível verificar agora.", "Could not check right now."), "WarnBrush");
            else if (!info.IsNewer) Say(_updateMsg, Loc.T($"Você está na versão mais recente ({AppInfo.Version}).", $"You are on the latest version ({AppInfo.Version})."), "OkBrush");
            else Say(_updateMsg, Loc.T($"WinDiag {info.Version} disponível. Veja a faixa no topo da janela.", $"WinDiag {info.Version} available. See the banner at the top of the window."), "InfoBrush");
        }
        catch { Say(_updateMsg, Loc.T("Não foi possível verificar agora.", "Could not check right now."), "WarnBrush"); }
        finally { btn.IsEnabled = true; }
    }

    /// <summary>Link da licença; só abre o URL fixo do repositório.</summary>
    private static TextBlock LicenseLink()
    {
        var link = new Hyperlink(new Run(Loc.T("Licença", "License"))) { NavigateUri = new Uri(AboutWindow.LicenseUrl) };
        link.SetResourceReference(TextElement.ForegroundProperty, "AccentBrush");
        link.RequestNavigate += (_, e) =>
        {
            try { WinDiag.Core.Util.Shell.OpenUnelevated(e.Uri.AbsoluteUri); } catch { /* sem navegador padrão */ }
            e.Handled = true;
        };
        var t = new TextBlock { TextWrapping = TextWrapping.Wrap };
        t.Inlines.Add(link);
        return t;
    }

    /// <summary>Abre o arquivo THIRD-PARTY-NOTICES ao lado do executável ou, se não houver, mostra um resumo embutido.</summary>
    private void ShowNotices()
    {
        foreach (var name in new[] { "THIRD-PARTY-NOTICES.txt", "THIRD-PARTY-NOTICES.md", "THIRD-PARTY-NOTICES" })
        {
            var path = Path.Combine(AppContext.BaseDirectory, name);
            if (!File.Exists(path)) continue;
            try
            {
                WinDiag.Core.Util.Shell.OpenUnelevated(path);
                return;
            }
            catch { /* sem programa associado: mostra o texto embutido */ }
        }
        MessageBox.Show(Window.GetWindow(this),
            Loc.T("© 2026 dougllascda. Todos os direitos reservados.\n\n" +
            "Usa o .NET (Microsoft, licença MIT) e os pacotes System.Management, System.Diagnostics.PerformanceCounter (Microsoft, MIT) e CommunityToolkit.Mvvm (.NET Foundation, MIT). " +
            "Os ícones vêm da fonte Segoe Fluent Icons / Segoe MDL2 Assets do próprio Windows.\n\n" +
            "O arquivo THIRD-PARTY-NOTICES completo não foi encontrado ao lado do executável.",
            "© 2026 dougllascda. All rights reserved.\n\n" +
            "It uses .NET (Microsoft, MIT license) and the packages System.Management, System.Diagnostics.PerformanceCounter (Microsoft, MIT) and CommunityToolkit.Mvvm (.NET Foundation, MIT). " +
            "The icons come from the Segoe Fluent Icons / Segoe MDL2 Assets font that ships with Windows.\n\n" +
            "The full THIRD-PARTY-NOTICES file was not found next to the executable."),
            Loc.T("Avisos de terceiros", "Third-party notices"), MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
