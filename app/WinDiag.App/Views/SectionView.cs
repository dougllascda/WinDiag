using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using WinDiag.Core;
using WinDiag.Core.Model;

namespace WinDiag.App.Views;

/// <summary>Renderização genérica de uma SectionResult: grupos, tabelas, blocos detalhados, verificações e notas.</summary>
public sealed class SectionView : UserControl
{
    /// <summary>Monta a visualização de uma seção; <paramref name="showTitle"/> exibe o título acima dos cartões.</summary>
    public SectionView(SectionResult r, bool showTitle)
    {
        var root = new StackPanel();
        if (showTitle)
        {
            var title = new TextBlock { Text = r.Title, FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 8) };
            root.Children.Add(Ui.WithInfo(title, r.Title));
        }

        if (r.Groups.Count == 0 && r.Findings.Count == 0)
            root.Children.Add(Ui.Empty());

        foreach (var g in r.Groups)
        {
            var body = new StackPanel();
            body.Children.Add(Ui.CardTitleInfo(g.Title));
            foreach (var row in g.Rows)
                body.Children.Add(Ui.LabelValue(row.Label, row.Value, row.Sev.HasValue ? Ui.SevBrush(row.Sev.Value) : null));
            foreach (var t in g.Tables)
            {
                if (!string.IsNullOrWhiteSpace(t.Title))
                    body.Children.Add(new TextBlock { Text = t.Title, Foreground = Ui.Res("MutedBrush"), Margin = new Thickness(0, 8, 0, 3), FontWeight = FontWeights.SemiBold });
                body.Children.Add(Ui.Table(t));
            }
            foreach (var d in g.Details)
                body.Children.Add(BuildDetailExpander(d));
            foreach (var n in g.Notes) body.Children.Add(Ui.Muted(n));
            root.Children.Add(Ui.Card(body));
        }

        if (r.Findings.Count > 0)
        {
            var body = new StackPanel();
            body.Children.Add(Ui.CardTitle(Loc.T("Verificações", "Checks")));
            var ordered = r.Findings.OrderByDescending(f => f.Sev).ToList();
            body.Children.Add(Ui.FindingList(ordered));
            root.Children.Add(Ui.Card(body));
        }

        if (r.Notes.Count > 0)
        {
            var notes = new StackPanel { Margin = new Thickness(2, 0, 0, 10) };
            foreach (var n in r.Notes) notes.Children.Add(Ui.Muted("• " + n));
            root.Children.Add(notes);
        }
        Content = root;
    }

    /// <summary>Cria um bloco expansível com resumo, linhas detalhadas e atalho opcional para abrir pasta existente.</summary>
    /// <param name="d">Dados do bloco detalhado.</param>
    private static Expander BuildDetailExpander(InfoDetailBlock d)
    {
        var header = new TextBlock { Text = d.Header, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        header.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");

        var panel = new StackPanel { Margin = new Thickness(8, 4, 0, 4) };
        if (!string.IsNullOrWhiteSpace(d.Summary))
        {
            var summary = new TextBlock { Text = d.Summary, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
            summary.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            panel.Children.Add(summary);
        }
        foreach (var line in d.Lines)
        {
            if (!string.IsNullOrWhiteSpace(line))
                panel.Children.Add(Ui.Muted(line, 12));
        }
        if (!string.IsNullOrWhiteSpace(d.FolderPath) && Directory.Exists(d.FolderPath))
        {
            var folder = d.FolderPath;
            var openBtn = new Button { Content = Loc.T("Abrir pasta", "Open folder"), Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            System.Windows.Automation.AutomationProperties.SetName(openBtn, Loc.T("Abrir pasta: ", "Open folder: ") + folder);
            openBtn.Click += (_, _) =>
            {
                try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true }); }
                catch { /* abrir a pasta é um atalho opcional */ }
            };
            panel.Children.Add(openBtn);
        }

        var exp = new Expander
        {
            Header = header,
            Content = panel,
            Margin = new Thickness(0, 6, 0, 2),
            Padding = new Thickness(6, 4, 6, 4),
            BorderThickness = new Thickness(1),
        };
        exp.SetResourceReference(Control.BorderBrushProperty, "LineBrush");
        exp.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        return exp;
    }
}
