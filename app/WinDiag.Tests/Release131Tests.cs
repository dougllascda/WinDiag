using System.Net;
using WinDiag.Core;
using WinDiag.Core.Collectors;
using WinDiag.Core.Model;
using WinDiag.Core.Report;
using WinDiag.Core.Rules;
using WinDiag.Core.Util;

namespace WinDiag.Tests;

/// <summary>Testes de regressão da Etapa 0 (v1.3.1): instalador, escala de CPU, volmgr 162, perfil no relatório, RAM e SMART.</summary>
[Collection("Loc")]
public class Release131Tests
{
    private static void InEnglish(Action body)
    {
        Loc.Set("en");
        try { body(); }
        finally { Loc.Set("pt-BR"); }
    }

    // ---------------------------------------------------------------- CPU por processo

    [Fact]
    public void CpuScale_NormalizesByLogicalProcessors()
    {
        Assert.Equal(0.0, ProcessCollector.NormalizeCpuPct(0, 6));
        Assert.Equal(14.3, Math.Round(ProcessCollector.NormalizeCpuPct(86, 6)!.Value, 1));
        Assert.Equal(100.0, ProcessCollector.NormalizeCpuPct(600, 6));
        Assert.Null(ProcessCollector.NormalizeCpuPct(86, 0));
        Assert.Null(ProcessCollector.NormalizeCpuPct(86, -2));

        Assert.Equal("0%", ProcessCollector.FormatTotalCpu(0, 6));
        Assert.Equal("14,3%", ProcessCollector.FormatTotalCpu(86, 6));
        Assert.Equal("100%", ProcessCollector.FormatTotalCpu(600, 6));
        Assert.Equal("n/d", ProcessCollector.FormatTotalCpu(86, 0));
        Assert.Equal("0,86 proc. lógico", ProcessCollector.FormatLogicalEquivalent(86));

        InEnglish(() =>
        {
            Assert.Equal("14.3%", ProcessCollector.FormatTotalCpu(86, 6));
            Assert.Equal("n/a", ProcessCollector.FormatTotalCpu(86, 0));
            Assert.Equal("0.86 logical CPU", ProcessCollector.FormatLogicalEquivalent(86));
        });
    }

    // ---------------------------------------------------------------- volmgr 162

    [Fact]
    public void Volmgr162_SuccessIsInformational_AndPreservesMessage()
    {
        var ptMsg = "A criação do arquivo de despejo foi concluída com êxito.";
        var enMsg = "Dump file generation succeeded.";

        Assert.True(EventsCollector.IsSuccessfulDumpEvent("volmgr", 162, ptMsg));
        Assert.Equal("DUMP_OK", EventsCollector.Explain("volmgr", 162, ptMsg).Kind);
        Assert.Equal("DUMP_FAIL", EventsCollector.Explain("volmgr", 161, "Falha na criação do despejo.").Kind);
        Assert.False(EventsCollector.IsSuccessfulDumpEvent("volmgr", 162, "Falha ao criar despejo."));
        Assert.Equal("DISK", EventsCollector.Explain("volmgr", 162, "Falha ao criar despejo.").Kind);

        var res = new SectionResult { Key = "eventos", Title = "Eventos" };
        EventsCollector.EvaluateStability(res, new[]
        {
            ("volmgr", 162, 2, new DateTime(2026, 12, 24, 15, 0, 0), ptMsg),
        }, capped: false);

        Assert.DoesNotContain(res.Findings, f => f.Id == "eventos.stability");
        var info = Assert.Single(res.Findings, f => f.Id == "eventos.dump_generated");
        Assert.Equal(Severity.Info, info.Sev);
        var tb = res.Groups.Single().Tables.Single();
        Assert.Contains("Mensagem", tb.Columns);
        Assert.Contains(ptMsg, tb.Rows.Single());

        InEnglish(() =>
        {
            var enRes = new SectionResult { Key = "eventos", Title = "Events" };
            EventsCollector.EvaluateStability(enRes, new[]
            {
                ("volmgr", 162, 2, new DateTime(2026, 12, 24, 15, 0, 0), enMsg),
            }, capped: false);
            Assert.DoesNotContain(enRes.Findings, f => f.Id == "eventos.stability");
            Assert.Contains(enRes.Findings, f => f.Id == "eventos.dump_generated" && f.Sev == Severity.Info);
            Assert.Contains(enMsg, enRes.Groups.Single().Tables.Single().Rows.Single());
        });
    }

    [Fact]
    public void Stability_WithVolmgr161OrDisk_StillWarns_WithoutCountingDumpOk()
    {
        var res = new SectionResult { Key = "eventos", Title = "Eventos" };
        EventsCollector.EvaluateStability(res, new[]
        {
            ("volmgr", 162, 2, new DateTime(2026, 12, 24, 15, 0, 0), "Dump file generation succeeded."),
            ("volmgr", 161, 2, new DateTime(2026, 12, 24, 14, 0, 0), "Dump file creation failed."),
        }, capped: false);

        var warn = Assert.Single(res.Findings, f => f.Id == "eventos.stability");
        Assert.Equal(Severity.Aviso, warn.Sev);
        Assert.StartsWith("1 evento(s)", warn.Evidence);
        Assert.Contains(res.Findings, f => f.Id == "eventos.dump_generated" && f.Sev == Severity.Info);
    }

    // ---------------------------------------------------------------- Perfil no relatório

    private static ScanEngine EngineWithProfile(UsageProfile profile)
    {
        var e = new ScanEngine();
        e.Facts.Profile = profile;
        var gpu = new SectionResult { Key = "gpu", Title = "Placa de vídeo" };
        gpu.Group("Detalhes").Add("Modelo", "RTX 5060");
        gpu.Find(Severity.Aviso, "HAGS desligado", "evidência GPU", impact: 60, id: "gpu.hags");
        var work = new SectionResult { Key = "trabalho", Title = "Trabalho" };
        work.Find(Severity.Aviso, "Impressão parada", "evidência fila", impact: 50, id: "trabalho.print_stuck", scope: Scope.Work);
        e.Results.Add(gpu);
        e.Results.Add(work);
        return e;
    }

    [Fact]
    public void ReportWriter_WorkProfile_UsesWorkHeadings_AndFiltersScope_KeepingDetails()
    {
        var e = EngineWithProfile(UsageProfile.Work);

        var html = ReportWriter.BuildHtml(e);
        var htmlText = WebUtility.HtmlDecode(html);
        var txt = ReportWriter.BuildTxt(e);

        Assert.Contains("Perfil: Trabalho", htmlText);
        Assert.Contains("Perfil: Trabalho", txt);
        Assert.Contains("Pontos de atenção prováveis para trabalho", htmlText);
        Assert.Contains("Pontos de atenção prováveis para trabalho", txt);
        Assert.DoesNotContain("Gargalos prováveis para jogos", htmlText);
        Assert.DoesNotContain("Gargalos prováveis para jogos", txt);
        Assert.Contains("Impressão parada", htmlText);
        Assert.Contains("Impressão parada", txt);
        // Detalhes de vídeo permanecem na seção dedicada, fora do resumo e do diagnóstico de Trabalho.
        Assert.Contains("RTX 5060", htmlText);
        Assert.Contains("RTX 5060", txt);
        var summaryStart = htmlText.IndexOf("<section id=\"p0\"", StringComparison.Ordinal);
        var summaryEnd = htmlText.IndexOf("</section>", summaryStart, StringComparison.Ordinal);
        var summaryPanel = htmlText[summaryStart..summaryEnd];
        Assert.Contains("Impressão parada", summaryPanel);
        Assert.DoesNotContain("HAGS desligado", summaryPanel);
        var diagStart = htmlText.LastIndexOf("<section id=", StringComparison.Ordinal);
        var diagPanel = htmlText[diagStart..];
        Assert.Contains("Impressão parada", diagPanel);
        Assert.DoesNotContain("HAGS desligado", diagPanel);

        InEnglish(() =>
        {
            var enHtml = ReportWriter.BuildHtml(e);
            var enTxt = ReportWriter.BuildTxt(e);
            Assert.Contains("Profile: Work", enHtml);
            Assert.Contains("Profile: Work", enTxt);
            Assert.Contains("Likely attention points for work", enHtml);
            Assert.Contains("Likely attention points for work", enTxt);
            Assert.DoesNotContain("Likely bottlenecks for gaming", enHtml);
            Assert.DoesNotContain("Likely bottlenecks for gaming", enTxt);
        });
    }

    [Fact]
    public void ReportWriter_GamingProfile_PreservesGamingHeadings()
    {
        var e = EngineWithProfile(UsageProfile.Gaming);
        var html = WebUtility.HtmlDecode(ReportWriter.BuildHtml(e));
        var txt = ReportWriter.BuildTxt(e);
        Assert.Contains("Perfil: Jogos", html);
        Assert.Contains("Gargalos prováveis para jogos", html);
        Assert.Contains("Gargalos prováveis para jogos", txt);
        Assert.Contains("HAGS desligado", html);
    }

    // ---------------------------------------------------------------- RAM velocidade vs capacidade

    [Fact]
    public void RamAtMax_WithLowAvailableMemory_DoesNotClaimNothingToImprove()
    {
        var f = InsightsTests.ReferenceMachine();
        f.RamGB = 7.81;
        f.RamInstalledGB = 8.0;
        f.AvailGB = 0.4;
        f.AvailPct = 5.1;

        var r = Insights.Analyze(f, new List<SectionResult>());
        var ram = r.Findings.Single(x => x.Id == "analise.ram_at_max");
        Assert.Equal(Severity.Ok, ram.Sev);
        Assert.Contains("Frequência da RAM no máximo", ram.Title);
        Assert.DoesNotContain("nada na RAM atual", ram.Action);
        Assert.DoesNotContain("Não há o que melhorar aqui", ram.Simple);
        Assert.Contains("capacidade", ram.Action, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("capacidade", ram.Simple, StringComparison.OrdinalIgnoreCase);
    }

    // ---------------------------------------------------------------- SSD S.M.A.R.T.

    [Fact]
    public void Smart_AssessSsdWear_LabelsRawAndNormalized_AndMarksUnconfirmed()
    {
        var attrs = new Dictionary<int, SmartAttr> { [231] = new SmartAttr(231, 93, 93, 7) };
        var a = Smart.AssessSsdWear("SSD GENERICO XYZ", attrs, null);
        Assert.NotNull(a);
        Assert.False(a!.LifeConfirmed);
        Assert.Null(a.RemainingLifePct);
        Assert.Contains("ID 231", a.Source);
        Assert.Contains("bruto=7", a.Summary);
        Assert.Contains("normalizado=93", a.Summary);
        Assert.Contains("Vida útil não confirmada", a.Summary);

        InEnglish(() =>
        {
            var en = Smart.AssessSsdWear("SSD GENERICO XYZ", attrs, null)!;
            Assert.False(en.LifeConfirmed);
            Assert.Contains("raw=7", en.Summary);
            Assert.Contains("normalized=93", en.Summary);
            Assert.Contains("Remaining life unconfirmed", en.Summary);
        });

        var win = Smart.AssessSsdWear("SSD GENERICO XYZ", attrs, 12);
        Assert.NotNull(win);
        Assert.True(win!.LifeConfirmed);
        Assert.Equal(88, win.RemainingLifePct);
        Assert.Contains("Windows (MSFT_StorageReliabilityCounter)", win.Source);
    }

    // ---------------------------------------------------------------- Instalador Inno Setup

    [Fact]
    public void InstallerIss_RunEntries_IncludeRunAsCurrentUser()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "installer", "WinDiag.iss")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var issPath = Path.Combine(dir!.FullName, "installer", "WinDiag.iss");
        var bytes = File.ReadAllBytes(issPath);
        Assert.True(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF,
            "WinDiag.iss precisa manter UTF-8 com BOM.");

        var lines = File.ReadAllLines(issPath);
        var runStart = Array.FindIndex(lines, l => l.Trim().Equals("[Run]", StringComparison.OrdinalIgnoreCase));
        Assert.True(runStart >= 0);
        var runLines = lines.Skip(runStart + 1)
            .TakeWhile(l => !l.TrimStart().StartsWith('['))
            .Where(l => l.TrimStart().StartsWith("Filename:", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.Equal(2, runLines.Count);
        Assert.All(runLines, l => Assert.Contains("runascurrentuser", l, StringComparison.OrdinalIgnoreCase));
    }
}
