using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using WinDiag.App.Themes;
using WinDiag.Business.Contracts;
using WinDiag.Core;
using WinDiag.Core.Live;
using WinDiag.Core.Model;
using WinDiag.Core.Report;

namespace WinDiag.App.Views;

/// <summary>Janela de pré-visualização e salvamento do resumo empresarial JSON (contrato <c>schemaVersion = 1</c>).</summary>
public sealed class BusinessExportWindow : Window
{
    /// <summary>Fatos coletados na última varredura.</summary>
    private readonly SystemFacts _facts;
    /// <summary>Última sessão de Trabalho salva localmente, se disponível.</summary>
    private readonly CaptureSession? _latestWorkSession;
    /// <summary>Identificador estável da leitura enquanto a janela permanecer aberta.</summary>
    private readonly Guid _readingId = Guid.NewGuid();
    /// <summary>Instante UTC estável da leitura enquanto a janela permanecer aberta.</summary>
    private readonly DateTime _capturedAtUtc = DateTime.UtcNow;
    /// <summary>Selo exibindo o tipo de leitura atual.</summary>
    private readonly Border _kindPill;
    /// <summary>Texto interno do selo de tipo de leitura.</summary>
    private readonly TextBlock _kindPillText;
    /// <summary>Caixa de seleção opcional para incluir métricas da última sessão de Trabalho.</summary>
    private readonly CheckBox _includeSessionCheck;
    /// <summary>Faixa exibida quando a leitura é parcial.</summary>
    private readonly Border _partialBanner;
    /// <summary>Lista textual dos motivos de leitura parcial.</summary>
    private readonly TextBlock _partialReasonsText;
    /// <summary>Caixa de texto somente leitura com a pré-visualização do JSON.</summary>
    private readonly TextBox _jsonPreview;
    /// <summary>JSON atual serializado conforme as opções da janela.</summary>
    private string _json = "";

    /// <summary>Caminho completo do arquivo salvo, ou null se o usuário cancelar.</summary>
    public string? SavedPath { get; private set; }

    /// <summary>Cria a janela modal para pré-visualizar e exportar o resumo empresarial JSON.</summary>
    /// <param name="facts">Fatos coletados da máquina.</param>
    /// <param name="latestWorkSession">Última sessão de Trabalho salva, opcional.</param>
    public BusinessExportWindow(SystemFacts facts, CaptureSession? latestWorkSession = null)
    {
        _facts = facts ?? throw new ArgumentNullException(nameof(facts));
        _latestWorkSession = latestWorkSession;

        Title = Loc.T("Exportar resumo empresarial JSON", "Export business summary JSON");
        Width = 780;
        Height = 680;
        MinWidth = 600;
        MinHeight = 460;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ThemeManager.Register(this);

        var root = new Grid { Margin = new Thickness(24) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Cabeçalho + selos
        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        var titleRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        titleRow.Children.Add(new TextBlock
        {
            Text = Loc.T("Resumo empresarial JSON", "Business summary JSON"),
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        titleRow.Children.Add(UiExtra.Pill($"schemaVersion: {BusinessReading.CurrentSchemaVersion}", "InfoBrush"));
        _kindPill = UiExtra.Pill("", "AccentBrush");
        _kindPillText = (TextBlock)_kindPill.Child;
        titleRow.Children.Add(_kindPill);
        header.Children.Add(titleRow);
        var subtitle = Ui.Muted(Loc.T(
            "Revise o conteúdo antes de salvar. Nada é enviado pela rede e nenhum dado pessoal ou bruto sai deste computador.",
            "Review the contents before saving. Nothing is sent over the network and no personal or raw data leaves this computer."), 12.5);
        subtitle.Margin = new Thickness(0, 4, 0, 0);
        header.Children.Add(subtitle);
        var compat = Ui.Muted(Loc.T(
            "Compatível com importação direta no painel WinDiag Business.",
            "Compatible with direct import into the WinDiag Business panel."), 12);
        compat.Margin = new Thickness(0, 2, 0, 0);
        header.Children.Add(compat);
        root.Children.Add(header);

        // Opção de incluir última sessão de Trabalho
        string sessionLabel = Loc.T("Incluir métricas da última sessão de Trabalho salva", "Include metrics from the latest saved Work session");
        if (latestWorkSession is not null)
            sessionLabel += " (" + Fmt.DateTimeSec(latestWorkSession.StartedAtUtc.ToLocalTime()) + ")";
        _includeSessionCheck = new CheckBox
        {
            Content = sessionLabel,
            IsChecked = latestWorkSession is not null && facts.Profile == UsageProfile.Work,
            Margin = new Thickness(0, 0, 0, 10),
            Visibility = latestWorkSession is not null ? Visibility.Visible : Visibility.Collapsed
        };
        System.Windows.Automation.AutomationProperties.SetName(_includeSessionCheck, sessionLabel);
        _includeSessionCheck.Checked += (_, _) => RefreshPreview();
        _includeSessionCheck.Unchecked += (_, _) => RefreshPreview();
        Grid.SetRow(_includeSessionCheck, 1);
        root.Children.Add(_includeSessionCheck);

        // Aviso de leitura parcial
        var partialStack = new StackPanel();
        var partialTitle = UiExtra.Text(Loc.T("Leitura parcial", "Partial read"), "WarnBrush", 12.5, FontWeights.SemiBold);
        partialStack.Children.Add(partialTitle);
        _partialReasonsText = UiExtra.Text("", "WarnBrush", 12);
        _partialReasonsText.Margin = new Thickness(0, 2, 0, 0);
        partialStack.Children.Add(_partialReasonsText);
        _partialBanner = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 0, 0, 10),
            Child = partialStack,
            Visibility = Visibility.Collapsed
        };
        _partialBanner.SetResourceReference(Border.BorderBrushProperty, "WarnBrush");
        Grid.SetRow(_partialBanner, 2);
        root.Children.Add(_partialBanner);

        // Cartão compacto de 2 colunas: incluído vs excluído
        var fieldsCard = BuildFieldsCard();
        fieldsCard.Margin = new Thickness(0, 0, 0, 10);
        Grid.SetRow(fieldsCard, 3);
        root.Children.Add(fieldsCard);

        // Pré-visualização rolável do JSON
        var previewGrid = new Grid();
        previewGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        previewGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var previewLabel = Ui.Muted(Loc.T("Pré-visualização do JSON (somente leitura)", "JSON preview (read-only)"), 12);
        previewLabel.Margin = new Thickness(0, 0, 0, 4);
        previewGrid.Children.Add(previewLabel);

        _jsonPreview = new TextBox
        {
            Style = (Style)Application.Current.FindResource("ValueBox"),
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            TextWrapping = TextWrapping.NoWrap,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        System.Windows.Automation.AutomationProperties.SetName(_jsonPreview, Loc.T("Pré-visualização do JSON empresarial", "Business JSON preview"));

        var previewScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = _jsonPreview
        };
        SmoothScroll.Attach(previewScroll);

        var previewBorder = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 8, 10, 8),
            Child = previewScroll
        };
        previewBorder.SetResourceReference(Border.BackgroundProperty, "InputBrush");
        previewBorder.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
        Grid.SetRow(previewBorder, 1);
        previewGrid.Children.Add(previewBorder);

        Grid.SetRow(previewGrid, 4);
        root.Children.Add(previewGrid);

        // Botões inferiores
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0)
        };
        var cancelBtn = new Button
        {
            Content = Loc.T("Cancelar", "Cancel"),
            IsCancel = true,
            MinWidth = 100
        };
        cancelBtn.Click += Cancel_Click;
        var saveBtn = new Button
        {
            Content = Loc.T("Salvar JSON...", "Save JSON..."),
            IsDefault = true,
            MinWidth = 130,
            Margin = new Thickness(10, 0, 0, 0)
        };
        saveBtn.Click += Save_Click;
        buttons.Children.Add(cancelBtn);
        buttons.Children.Add(saveBtn);
        Grid.SetRow(buttons, 5);
        root.Children.Add(buttons);

        Content = root;
        RefreshPreview();
    }

    /// <summary>Constrói o cartão compacto com duas colunas listando campos incluídos e excluídos.</summary>
    private static Border BuildFieldsCard()
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var included = BuildGroupColumn(
            Loc.T("Incluído no JSON", "Included in JSON"),
            "OkBrush",
            BusinessSummaryBuilder.IncludedFieldGroups());
        var excluded = BuildGroupColumn(
            Loc.T("Excluído (não sai do PC)", "Excluded (stays on this PC)"),
            "MutedBrush",
            BusinessSummaryBuilder.ExcludedFieldGroups());

        Grid.SetColumn(included, 0);
        Grid.SetColumn(excluded, 2);
        grid.Children.Add(included);
        grid.Children.Add(excluded);
        return Ui.Card(grid);
    }

    /// <summary>Monta uma coluna de itens com título colorido conforme o tema.</summary>
    /// <param name="title">Título da coluna.</param>
    /// <param name="titleBrushKey">Chave de pincel do tema para o título.</param>
    /// <param name="items">Itens exibidos como lista.</param>
    private static StackPanel BuildGroupColumn(string title, string titleBrushKey, IReadOnlyList<string> items)
    {
        var sp = new StackPanel();
        var heading = UiExtra.Text(title, titleBrushKey, 12.5, FontWeights.SemiBold);
        heading.Margin = new Thickness(0, 0, 0, 4);
        sp.Children.Add(heading);
        foreach (var item in items)
        {
            var line = Ui.Muted("• " + item, 11.5);
            line.Margin = new Thickness(0, 1, 0, 0);
            sp.Children.Add(line);
        }
        return sp;
    }

    /// <summary>Reconstrói a leitura, atualiza selos, aviso parcial e o texto da pré-visualização JSON.</summary>
    private void RefreshPreview()
    {
        var session = _includeSessionCheck.IsChecked == true ? _latestWorkSession : null;
        var reading = BusinessSummaryBuilder.Build(_facts, session, _readingId, _capturedAtUtc);
        _json = BusinessReadingSerializer.Serialize(reading);
        _jsonPreview.Text = _json;

        bool isSession = string.Equals(reading.ReadingKind, "session", StringComparison.OrdinalIgnoreCase);
        _kindPillText.Text = isSession
            ? Loc.T("Sessão de Trabalho", "Work session")
            : Loc.T("Leitura pontual", "Point in time");
        _kindPill.SetResourceReference(Border.BackgroundProperty, isSession ? "OkSoftBrush" : "SelectedBrush");
        _kindPillText.SetResourceReference(TextBlock.ForegroundProperty, isSession ? "OkBrush" : "AccentBrush");

        if (reading.IsPartial)
        {
            _partialBanner.Visibility = Visibility.Visible;
            _partialReasonsText.Text = reading.PartialReasons.Count > 0
                ? string.Join(", ", reading.PartialReasons)
                : Loc.T("Alguns dados não estavam disponíveis.", "Some data was unavailable.");
        }
        else
        {
            _partialBanner.Visibility = Visibility.Collapsed;
            _partialReasonsText.Text = "";
        }
    }

    /// <summary>Abre o diálogo de salvamento e grava o JSON em UTF-8 sem BOM.</summary>
    /// <param name="sender">Origem do evento.</param>
    /// <param name="e">Argumentos do clique.</param>
    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = Loc.T("Salvar resumo empresarial JSON", "Save business summary JSON"),
            Filter = Loc.T("Resumo empresarial JSON (*.json)|*.json", "Business summary JSON (*.json)|*.json"),
            FilterIndex = 1,
            DefaultExt = ".json",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = BusinessSummaryBuilder.DefaultFileName(),
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
        };
        if (dlg.ShowDialog(this) != true) return;

        try
        {
            File.WriteAllText(dlg.FileName, _json, new UTF8Encoding(false));
            SavedPath = dlg.FileName;
            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                Loc.T("Não foi possível salvar o resumo empresarial: ", "Could not save the business summary: ") + ex.Message,
                "WinDiag",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    /// <summary>Fecha a janela sem gravar arquivos nem alterar configurações.</summary>
    /// <param name="sender">Origem do evento.</param>
    /// <param name="e">Argumentos do clique.</param>
    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
