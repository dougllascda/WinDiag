using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using WinDiag.Core;
using WinDiag.Core.Live;

// WinDiag.Cli: ferramenta de linha de comando sem interface e sem UAC (asInvoker), usada em testes e depuração.
// Somente leitura: as fontes de dados são as mesmas dos coletores (WMI, registro, contadores, powercfg/bcdedit/fltmc/nvidia-smi);
// sem administrador, campos que o exigem aparecem como "n/d" com uma nota. As opções de otimização rodam sempre em simulação (dry-run).
//
// Uso:
//   WinDiag.Cli --lang pt-BR|en|auto   (opção global, em qualquer posição) idioma dos textos; padrão: preferência do usuário / idioma do Windows
//   WinDiag.Cli --profile gaming|work  (opção global, em qualquer posição) perfil de uso desta execução (não grava nas preferências)
//   WinDiag.Cli --bloat                 programas de fábrica que a lista do WinDiag reconhece nesta máquina
//   WinDiag.Cli --dump [arquivo.json]   varredura completa em JSON (stdout se sem arquivo); resumo por seção em stderr
//   WinDiag.Cli --business-json [arquivo.json]  resumo Business (allowlist sem PII) em JSON (stdout se sem arquivo)
//   WinDiag.Cli --validate-business-json <arquivo.json>  valida um JSON Business contra o contrato estrito
//   WinDiag.Cli --history               nota, plano de ação e diff com a última leitura gravada (não grava nada)
//   WinDiag.Cli --live [n]              n amostras ao vivo (padrão 3), uma por segundo
//   WinDiag.Cli --replay-session <arq.json> [depois.json]  reanalisa sessão salva ou compara Antes x Depois (somente leitura)
//   WinDiag.Cli --sensors [n]           n leituras do hub de sensores (padrão 1): status + leituras
//   WinDiag.Cli --fixes                 estado de cada otimização do catálogo
//   WinDiag.Cli --dry-enable ID         simula ligar a otimização ID (nada é gravado)
//   WinDiag.Cli --dry-disable ID        simula desligar a otimização ID a partir do snapshot que a aplicou
//   WinDiag.Cli --tools                  lista as ferramentas; --dry-tool ID simula uma delas
//   WinDiag.Cli --audit                  auditoria somente leitura de persistência, serviços, tarefas e processos ocultos
//   WinDiag.Cli --dry-cleanup            simula (Dry-Run) a limpeza segura sobre os candidatos detectados (nada é alterado)
//   WinDiag.Cli --check-update | --download-update   consulta/baixa a última versão (rede, só quando pedido; não aplica)
Console.OutputEncoding = Encoding.UTF8;
WinDiag.Core.Model.UsageProfile? profileOverride = null;

// Opção global --lang: aplica o idioma antes de qualquer outra coisa e a remove dos argumentos.
{
    var rest = new List<string>();
    string? lang = null;
    for (int a = 0; a < args.Length; a++)
    {
        if (args[a] == "--lang" && a + 1 < args.Length) { lang = args[++a]; continue; }
        if (args[a] == "--profile" && a + 1 < args.Length)
        {
            var pv = args[++a];
            if (pv.Equals("gaming", StringComparison.OrdinalIgnoreCase)) profileOverride = WinDiag.Core.Model.UsageProfile.Gaming;
            else if (pv.Equals("work", StringComparison.OrdinalIgnoreCase)) profileOverride = WinDiag.Core.Model.UsageProfile.Work;
            else { Console.Error.WriteLine("--profile: gaming|work"); Environment.Exit(1); }
            continue;
        }
        rest.Add(args[a]);
    }
    if (lang is not null) Loc.Set(lang);
    else
    {
        try { Loc.Set(WinDiag.Core.Settings.UserPrefs.Load().Language); } catch (Exception) { /* mantém o idioma do Windows */ }
    }
    args = rest.ToArray();
}
// Fluxo geral: as opções globais acima já foram removidas de "args"; abaixo, o primeiro argumento escolhe UM modo de execução,
// que devolve o código de saída (0 = ok, 1 = uso incorreto/Id desconhecido, 2 = simulação de otimização falhou).
// Saída em JSON indentado e sem escape de acentos, para ficar legível e comparável entre execuções.
var opts = new JsonSerializerOptions
{
    WriteIndented = true,
    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
};

if (args.Length > 0 && args[0] == "--live")
{
    int n = args.Length > 1 && int.TryParse(args[1], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var k) && k > 0 ? k : 3;
    using var sampler = new LiveSampler();
    for (int i = 0; i < n; i++)
    {
        Console.WriteLine(JsonSerializer.Serialize(sampler.Sample(), opts));
        Thread.Sleep(1000);
    }
    return 0;
}

// --replay-session <arq.json> [depois.json]  reanalisa sessão salva (ou compara Antes x Depois; 100% somente leitura)
if (args.Length > 0 && args[0] == "--replay-session")
{
    if (args.Length < 2 || string.IsNullOrWhiteSpace(args[1]))
    {
        Console.Error.WriteLine(Loc.T("uso: WinDiag.Cli --replay-session <arq.json> [depois.json]",
            "usage: WinDiag.Cli --replay-session <file.json> [after.json]"));
        return 1;
    }
    if (!File.Exists(args[1]))
    {
        Console.Error.WriteLine(Loc.T("Arquivo não encontrado: ", "File not found: ") + args[1]);
        return 1;
    }
    if (args.Length > 2 && (string.IsNullOrWhiteSpace(args[2]) || !File.Exists(args[2])))
    {
        Console.Error.WriteLine(Loc.T("Arquivo não encontrado: ", "File not found: ") + args[2]);
        return 1;
    }

    CaptureSession before;
    try
    {
        before = SessionStore.Load(args[1]);
    }
    catch (NotSupportedException ex)
    {
        Console.Error.WriteLine(Loc.T("Versão de sessão não suportada: ", "Unsupported session version: ") + ex.Message);
        return 2;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine(Loc.T("Falha ao carregar sessão: ", "Failed to load session: ") + ex.Message);
        return 2;
    }

    CaptureSession? after = null;
    if (args.Length > 2)
    {
        try
        {
            after = SessionStore.Load(args[2]);
        }
        catch (NotSupportedException ex)
        {
            Console.Error.WriteLine(Loc.T("Versão de sessão não suportada: ", "Unsupported session version: ") + ex.Message);
            return 2;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(Loc.T("Falha ao carregar segunda sessão: ", "Failed to load second session: ") + ex.Message);
            return 2;
        }
    }

    static string FmtGb(double? v) => v.HasValue ? $"{Fmt.Num(v.Value, 2)} GB" : Fmt.NA;
    static string FmtPct(double? v) => v.HasValue ? $"{Fmt.Num(v.Value, 1)}%" : Fmt.NA;
    static string FmtMs(double? v) => v.HasValue ? $"{Fmt.Num(v.Value, 1)} ms" : Fmt.NA;

    var rep = WorkSessionAnalyzer.Analyze(before);
    Console.WriteLine(Loc.T($"Sessão {rep.SessionId} | perfil={rep.Profile} | amostras válidas={rep.ValidSamples}",
        $"Session {rep.SessionId} | profile={rep.Profile} | valid samples={rep.ValidSamples}"));
    Console.WriteLine(Loc.T($"  RAM disponível (mediana): {FmtGb(rep.MedianAvailableMemoryGB)} ({FmtPct(rep.MedianAvailableMemoryPct)}) | RAM < 10% (seg. únicos): {rep.UniqueSecondsBelowLowMemory} s",
        $"  Available RAM (median): {FmtGb(rep.MedianAvailableMemoryGB)} ({FmtPct(rep.MedianAvailableMemoryPct)}) | RAM < 10% (unique sec): {rep.UniqueSecondsBelowLowMemory} s"));
    Console.WriteLine(Loc.T($"  Latência leitura disco P95: {FmtMs(rep.DiskReadLatencyP95Ms)} | marcações: {rep.MarkerCount}",
        $"  Disk read latency P95: {FmtMs(rep.DiskReadLatencyP95Ms)} | markers: {rep.MarkerCount}"));
    if (rep.MarkerReports.Count > 0)
    {
        foreach (var m in rep.MarkerReports)
        {
            var ts = TimeSpan.FromMilliseconds(Math.Max(0L, m.OffsetMs)).ToString(@"mm\:ss", System.Globalization.CultureInfo.InvariantCulture);
            var mVerdict = m.InsufficientData
                ? Loc.T("dados insuficientes", "insufficient data")
                : m.PriorityHigh
                    ? Loc.T("alerta alto", "high alert")
                    : m.LowMemoryAlert
                        ? Loc.T("alerta pouca RAM", "low-RAM alert")
                        : Loc.T("sem alerta", "no alert");
            Console.WriteLine($"  #{m.MarkerIndex + 1} [{ts}] ({mVerdict}) {m.SimpleTitle}");
            Console.WriteLine($"      {m.SimpleSummary}");
        }
    }
    else if (!string.IsNullOrEmpty(rep.UnmarkedPeakSummary))
    {
        Console.WriteLine("  " + rep.UnmarkedPeakSummary);
    }
    if (!string.IsNullOrEmpty(rep.SharedMemoryCaveat))
        Console.WriteLine(Loc.T("  Nota: ", "  Note: ") + rep.SharedMemoryCaveat);

    if (after is not null)
    {
        var cmp = SessionComparator.Compare(before, after);
        var verdictText = cmp.Verdict switch
        {
            ComparisonVerdict.Improved => Loc.T("Melhorou", "Improved"),
            ComparisonVerdict.Worsened => Loc.T("Piorou", "Worsened"),
            ComparisonVerdict.Mixed => Loc.T("Misto", "Mixed"),
            _ => Loc.T("Inconclusivo", "Inconclusive"),
        };
        var compatText = cmp.Compatible
            ? Loc.T("sim", "yes")
            : Loc.T("não", "no") + (string.IsNullOrEmpty(cmp.IncompatibleReason) ? "" : $" ({cmp.IncompatibleReason})");
        Console.WriteLine();
        Console.WriteLine(Loc.T($"Comparação (Antes -> Depois): compatível={compatText} | veredito={verdictText}",
            $"Comparison (Before -> After): compatible={compatText} | verdict={verdictText}"));
        foreach (var w in cmp.Warnings)
            Console.WriteLine(Loc.T("  Aviso: ", "  Warning: ") + w);
        if (cmp.Compatible)
        {
            Console.WriteLine(Loc.T($"  RAM mediana: {FmtGb(cmp.BeforeMedianRamGB)} -> {FmtGb(cmp.AfterMedianRamGB)}",
                $"  Median RAM: {FmtGb(cmp.BeforeMedianRamGB)} -> {FmtGb(cmp.AfterMedianRamGB)}"));
            var lowRamLine = cmp.UsedNormalizedRates && cmp.BeforeLowRamPctOfSession.HasValue && cmp.AfterLowRamPctOfSession.HasValue
                ? $"{cmp.BeforeLowRamSec} s ({FmtPct(cmp.BeforeLowRamPctOfSession)}) -> {cmp.AfterLowRamSec} s ({FmtPct(cmp.AfterLowRamPctOfSession)})"
                : $"{cmp.BeforeLowRamSec} s -> {cmp.AfterLowRamSec} s";
            Console.WriteLine(Loc.T($"  Segundos com RAM < 10%: {lowRamLine}", $"  Seconds with RAM < 10%: {lowRamLine}"));
            Console.WriteLine(Loc.T($"  Latência leitura disco P95: {FmtMs(cmp.BeforeDiskP95Ms)} -> {FmtMs(cmp.AfterDiskP95Ms)}",
                $"  Disk read latency P95: {FmtMs(cmp.BeforeDiskP95Ms)} -> {FmtMs(cmp.AfterDiskP95Ms)}"));
            var markersLine = cmp.UsedNormalizedRates && cmp.BeforeMarkersPerMin.HasValue && cmp.AfterMarkersPerMin.HasValue
                ? $"{cmp.BeforeMarkers} ({Fmt.Num(cmp.BeforeMarkersPerMin.Value, 2)}/min) -> {cmp.AfterMarkers} ({Fmt.Num(cmp.AfterMarkersPerMin.Value, 2)}/min)"
                : $"{cmp.BeforeMarkers} -> {cmp.AfterMarkers}";
            Console.WriteLine(Loc.T($"  Marcações: {markersLine}", $"  Markers: {markersLine}"));
        }
        Console.WriteLine(Loc.T("  Resumo: ", "  Summary: ") + cmp.SummaryText);
    }

    return 0;
}

// --sensors [n]           status das fontes de sensores e n leituras do SensorHub (padrão 1), uma por segundo
if (args.Length > 0 && args[0] == "--sensors")
{
    int n = args.Length > 1 && int.TryParse(args[1], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var k) && k > 0 ? k : 1;
    var open = System.Diagnostics.Stopwatch.StartNew();
    using var hub = new WinDiag.Core.Sensors.SensorHub();
    Console.WriteLine(Loc.T($"Hub aberto em {open.ElapsedMilliseconds} ms", $"Hub opened in {open.ElapsedMilliseconds} ms"));
    var st = hub.Status;
    Console.WriteLine(Loc.T($"HWiNFO={st.HwInfoAvailable} LHM={st.LhmAvailable} (versão {st.LhmVersion ?? "n/d"}) Driver={(st.KernelDriverAvailable ? st.DriverName : "nenhum")}", $"HWiNFO={st.HwInfoAvailable} LHM={st.LhmAvailable} (version {st.LhmVersion ?? "n/a"}) Driver={(st.KernelDriverAvailable ? st.DriverName : "none")}"));
    foreach (var note in st.Notes) Console.WriteLine(Loc.T("  nota: ", "  note: ") + note);
    for (int i = 0; i < n; i++)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var snap = hub.Read();
        Console.WriteLine(Loc.T($"--- leitura {i + 1}/{n}: {snap.Readings.Count} sensores em {sw.ElapsedMilliseconds} ms; fontes: {(snap.SourcesUsed.Count == 0 ? "nenhuma" : string.Join(", ", snap.SourcesUsed))}",
            $"--- reading {i + 1}/{n}: {snap.Readings.Count} sensors in {sw.ElapsedMilliseconds} ms; sources: {(snap.SourcesUsed.Count == 0 ? "none" : string.Join(", ", snap.SourcesUsed))}"));
        foreach (var r in snap.Readings)
            Console.WriteLine($"  [{WinDiag.Core.Sensors.HardwareKinds.HardwareKindLabel(r.HardwareKind)}] {r.Hardware} | {r.Name} = {WinDiag.Core.Collectors.SensorsCollector.FormatValue(r)} ({r.Kind}, {r.Source})");
        if (i < n - 1) Thread.Sleep(1000);
    }
    return 0;
}

// --fixes                 status de cada otimização (lê o sistema, não altera nada)
// --dry-enable ID         simula ligar (nada é gravado)
// --dry-disable ID        simula desligar só este item a partir do snapshot que o aplicou
if (args.Length > 0 && (args[0] == "--fixes" || args[0] == "--dry-enable" || args[0] == "--dry-disable"))
{
    // A varredura completa é necessária porque o estado e a aplicabilidade de cada item dependem dos fatos coletados.
    var engine = new ScanEngine { ProfileOverride = profileOverride };
    await engine.RunAsync();
    // dryRun: true garante que nada é alterado nem gravado (nem snapshot), mesmo nos comandos --dry-*.
    var fx = new WinDiag.Core.Fixes.FixEngine(dryRun: true);
    var statuses = fx.GetStatuses(engine.Facts);
    if (args[0] == "--fixes")
    {
        foreach (var s in statuses)
            Console.WriteLine($"{s.Fix.Id,-16} {s.Kind,-13} {s.StatusText}");
        return 0;
    }
    var id = args.Length > 1 ? args[1] : "";
    var st = statuses.FirstOrDefault(s => string.Equals(s.Fix.Id, id, StringComparison.OrdinalIgnoreCase));
    if (st is null) { Console.Error.WriteLine(Loc.T("Id desconhecido: ", "Unknown id: ") + id); return 1; }
    var res = args[0] == "--dry-enable" ? fx.Enable(st.Fix, engine.Facts) : fx.Disable(st);
    Console.WriteLine(Loc.T($"Ok={res.Ok} Reinicio={res.RebootNeeded} Erro={res.Error}", $"Ok={res.Ok} Reboot={res.RebootNeeded} Error={res.Error}"));
    foreach (var m in res.Messages) Console.WriteLine("  " + m);
    return res.Ok ? 0 : 2;
}

// --bloat                 lista o que o BloatwareDb classificou nesta máquina (só leitura)
if (args.Length > 0 && args[0] == "--bloat")
{
    var facts = new WinDiag.Core.Model.SystemFacts();
    var sec = new WinDiag.Core.Collectors.WorkCollector().Collect(facts);
    Console.WriteLine(Loc.T($"{facts.Bloat.Count} programa(s) reconhecido(s) pela lista:", $"{facts.Bloat.Count} program(s) recognised by the list:"));
    foreach (var b in facts.Bloat)
    {
        Console.WriteLine($"  [{WinDiag.Core.Work.BloatwareDb.Label(b.Verdict),-9}] {b.Name} | {(string.IsNullOrEmpty(b.Publisher) ? Fmt.NA : b.Publisher)}{(b.IsAppx ? " | Appx" : "")}");
        Console.WriteLine($"      {b.Reason}");
        if (!string.IsNullOrEmpty(b.UninstallCommand)) Console.WriteLine($"      {Loc.T("desinstalar", "uninstall")}: {b.UninstallCommand}");
    }
    foreach (var n in sec.Notes) Console.Error.WriteLine(Loc.T("nota: ", "note: ") + n);
    return 0;
}

if (args.Length > 0 && args[0] == "--history")
{
    var engine = new ScanEngine { ProfileOverride = profileOverride };
    await engine.RunAsync();
    var all = engine.AllFindings().ToList();
    var prof = engine.Facts.Profile;
    var score = WinDiag.Core.Rules.GameScore.Compute(all, prof, engine.WorkReadingsPartial);
    Console.WriteLine(Loc.T($"Nota: {score.Score}/100 ({score.Grade})", $"Score: {score.Score}/100 ({score.Grade})"));
    Console.WriteLine(score.Summary);
    foreach (var pt in score.Parts) Console.WriteLine($"  -{pt.Lost,2}  {pt.Area}: {pt.Reason}");
    Console.WriteLine();
    Console.WriteLine(Loc.T("Plano de ação:", "Action plan:"));
    foreach (var st in WinDiag.Core.Rules.ActionPlan.Build(all, prof))
        Console.WriteLine($"  {st.Order}. [{st.Cost}] {st.Title} | {Loc.T("Onde", "Where")}: {st.Where} | {st.What} | {Loc.T("Ganho", "Gain")}: {st.Gain}");
    Console.WriteLine();
    var prev = WinDiag.Core.History.ScanHistory.LoadLatest(profile: prof);
    if (prev is null) { Console.WriteLine(Loc.T("Sem leitura anterior em ", "No previous scan in ") + WinDiag.Core.History.ScanHistory.DefaultDir); return 0; }
    // Compare + Summarize (em vez de RecordAndCompare) para não gravar um novo arquivo no histórico.
    var d = WinDiag.Core.History.ScanHistory.Compare(prev, WinDiag.Core.History.ScanHistory.Summarize(engine));
    Console.WriteLine(Loc.T($"Comparação com {Fmt.DateTime(prev.When)}: nota {d.PreviousScore} -> {d.CurrentScore}", $"Comparison with {Fmt.DateTime(prev.When)}: score {d.PreviousScore} -> {d.CurrentScore}"));
    void Show(string name, IEnumerable<WinDiag.Core.History.FindingChange> l) { foreach (var c in l) Console.WriteLine($"  {name}: {c.Title} ({c.OldSev?.ToString() ?? "-"} -> {c.NewSev?.ToString() ?? "-"})"); }
    Show(Loc.T("Resolvido", "Resolved"), d.Resolved); Show(Loc.T("Melhorou", "Improved"), d.Improved); Show(Loc.T("Piorou", "Worsened"), d.Worsened); Show(Loc.T("Novo", "New"), d.New);
    foreach (var c in d.FactChanges) Console.WriteLine($"  {Loc.T("Fato", "Fact")}: {c.Label}: {c.Old} -> {c.New}");
    if (d.IsEmpty) Console.WriteLine(Loc.T("  Nenhuma mudança.", "  No changes."));
    return 0;
}

if (args.Length > 0 && args[0] == "--dump")
{
    var engine = new ScanEngine { ProfileOverride = profileOverride };
    await engine.RunAsync();
    // JSON em stdout (ou no arquivo informado); o resumo por seção vai para stderr para não misturar com o JSON.
    var dump = new { engine.Facts, Sections = engine.Results };
    var json = JsonSerializer.Serialize(dump, opts);
    if (args.Length > 1) File.WriteAllText(args[1], json, new UTF8Encoding(false));
    else Console.WriteLine(json);
    foreach (var r in engine.Results)
        Console.Error.WriteLine(Loc.T($"{r.Key,-14} {r.Elapsed.TotalMilliseconds,7:0} ms  grupos={r.Groups.Count} findings={r.Findings.Count} notas={r.Notes.Count}{(r.Error is null ? "" : "  ERRO: " + r.Error)}",
            $"{r.Key,-14} {r.Elapsed.TotalMilliseconds,7:0} ms  groups={r.Groups.Count} findings={r.Findings.Count} notes={r.Notes.Count}{(r.Error is null ? "" : "  ERROR: " + r.Error)}"));
    return 0;
}

if (args.Length > 0 && args[0] == "--business-json")
{
    var engine = new ScanEngine { ProfileOverride = profileOverride };
    await engine.RunAsync();
    var json = WinDiag.Core.Report.BusinessSummaryBuilder.BuildJson(engine.Facts);
    if (args.Length > 1 && !string.IsNullOrWhiteSpace(args[1]))
    {
        var full = Path.GetFullPath(args[1]);
        var dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(full, json, new UTF8Encoding(false));
    }
    else
    {
        Console.WriteLine(json);
    }
    return 0;
}

if (args.Length > 0 && args[0] == "--validate-business-json")
{
    if (args.Length < 2 || string.IsNullOrWhiteSpace(args[1]))
    {
        Console.Error.WriteLine(Loc.T("uso: WinDiag.Cli --validate-business-json <arquivo.json>",
            "usage: WinDiag.Cli --validate-business-json <file.json>"));
        return 1;
    }
    if (!File.Exists(args[1]))
    {
        Console.Error.WriteLine(Loc.T("Arquivo não encontrado: ", "File not found: ") + args[1]);
        return 1;
    }
    try
    {
        var reading = WinDiag.Business.Contracts.BusinessReadingSerializer.DeserializeAndValidate(File.ReadAllText(args[1], Encoding.UTF8));
        Console.WriteLine(Loc.T(
            $"Válido: schemaVersion={reading.SchemaVersion} readingKind={reading.ReadingKind} profile={reading.Profile} validSamples={reading.ValidSamples} isPartial={reading.IsPartial}",
            $"Valid: schemaVersion={reading.SchemaVersion} readingKind={reading.ReadingKind} profile={reading.Profile} validSamples={reading.ValidSamples} isPartial={reading.IsPartial}"));
        return 0;
    }
    catch (WinDiag.Business.Contracts.BusinessContractException ex)
    {
        Console.Error.WriteLine(Loc.T($"JSON Business inválido ({ex.ErrorCode}): ", $"Invalid Business JSON ({ex.ErrorCode}): ") + ex.Message);
        return 2;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine(Loc.T("Falha ao validar JSON Business: ", "Failed to validate Business JSON: ") + ex.Message);
        return 2;
    }
}

// --tools                 lista as ferramentas (Id, grupo, administrador, reinício)
// --dry-tool ID           simula a ferramenta ID (nada é executado nem gravado)
if (args.Length > 0 && args[0] == "--tools")
{
    foreach (var tl in WinDiag.Core.Tools.ToolCatalog.All)
        Console.WriteLine($"{tl.Id,-20} {WinDiag.Core.Tools.ToolCatalog.CategoryName(tl.Category),-18} {Loc.T("admin", "admin")}={(tl.NeedsAdmin ? Loc.T("sim", "yes") : Loc.T("não", "no"))} {Loc.T("reinício", "restart")}={(tl.NeedsRestart ? Loc.T("sim", "yes") : Loc.T("não", "no"))}");
    return 0;
}

if (args.Length > 0 && args[0] == "--dry-tool")
{
    var tid = args.Length > 1 ? args[1] : "";
    var tool = WinDiag.Core.Tools.ToolCatalog.Get(tid);
    if (tool is null) { Console.Error.WriteLine(Loc.T("Id desconhecido: ", "Unknown id: ") + tid); return 1; }
    var runner = new WinDiag.Core.Tools.ToolRunner(dryRun: true);
    var tres = await runner.RunAsync(tool, null, CancellationToken.None, null);
    Console.WriteLine(Loc.T($"Ok={tres.Ok} Reinicio={tres.RebootNeeded} Erro={tres.Error}", $"Ok={tres.Ok} Reboot={tres.RebootNeeded} Error={tres.Error}"));
    foreach (var m in tres.Messages) Console.WriteLine("  " + m);
    return tres.Ok ? 0 : 2;
}

// --check-update          consulta a última versão publicada (única chamada de rede do CLI; só quando pedida)
// --download-update       baixa e verifica (SHA-256) o arquivo do tipo detectado da última versão, mesmo que não seja mais nova; não aplica
if (args.Length > 0 && (args[0] == "--check-update" || args[0] == "--download-update"))
{
    var ui = await WinDiag.Core.Update.UpdateCheck.CheckAsync(CancellationToken.None);
    if (ui is null) { Console.Error.WriteLine(Loc.T("Não foi possível consultar a última versão.", "Could not check the latest version.")); return 2; }
    Console.WriteLine(Loc.T($"Versão atual: {AppInfo.Version}; mais recente: {ui.Version}; mais nova: {ui.IsNewer}", $"Current version: {AppInfo.Version}; latest: {ui.Version}; newer: {ui.IsNewer}"));
    Console.WriteLine(ui.Url);
    foreach (var a in ui.Assets) Console.WriteLine($"  {a.Name} ({a.Size} bytes) {a.DownloadUrl}");
    if (args[0] == "--check-update") return 0;
    var kind = WinDiag.Core.Update.UpdateInstaller.DetectKind();
    Console.WriteLine(Loc.T($"Tipo de instalação detectado: {kind}", $"Detected install type: {kind}"));
    try
    {
        var dl = await WinDiag.Core.Update.UpdateInstaller.DownloadAsync(ui, kind, new Progress<double>(d => Console.Error.Write($"\r{d:P0}  ")), CancellationToken.None);
        Console.Error.WriteLine();
        Console.WriteLine(Loc.T("Baixado e verificado (SHA-256): ", "Downloaded and verified (SHA-256): ") + dl.Path);
        return 0;
    }
    catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 2; }
}
// --audit                 auditoria somente leitura de persistência e processos ocultos
if (args.Length > 0 && (args[0] == "--audit" || args[0] == "--dry-cleanup"))
{
    var rep = WinDiag.Core.Audit.PersistenceAuditor.Audit();
    if (args[0] == "--audit")
    {
        Console.WriteLine(Loc.T($"Auditoria somente leitura (Admin={rep.IsAdmin}, OutroUsuario={rep.ElevatedAsOtherUser}):",
            $"Read-only audit (Admin={rep.IsAdmin}, OtherUser={rep.ElevatedAsOtherUser}):"));
        Console.WriteLine(Loc.T($"  Inicialização: {rep.Startup.Count} (órfãos={rep.Startup.Count(x => x.IsOrphan)}, dup={rep.Startup.Count(x => x.IsDuplicate)}, resíduos={rep.Startup.Count(x => x.IsResidualApproved)})",
            $"  Startup: {rep.Startup.Count} (orphans={rep.Startup.Count(x => x.IsOrphan)}, dup={rep.Startup.Count(x => x.IsDuplicate)}, residual={rep.Startup.Count(x => x.IsResidualApproved)})"));
        Console.WriteLine(Loc.T($"  Serviços terceiros: {rep.Services.Count} (órfãos={rep.Services.Count(x => x.IsOrphan)}, drivers protegidos={rep.Services.Count(x => x.IsDriver)})",
            $"  Third-party services: {rep.Services.Count} (orphans={rep.Services.Count(x => x.IsOrphan)}, protected drivers={rep.Services.Count(x => x.IsDriver)})"));
        Console.WriteLine(Loc.T($"  Tarefas não-Windows/ocultas: {rep.Tasks.Count} (órfãs={rep.Tasks.Count(x => x.IsOrphan)}, residuais={rep.Tasks.Count(x => x.IsResidual)})",
            $"  Non-Windows/hidden tasks: {rep.Tasks.Count} (orphans={rep.Tasks.Count(x => x.IsOrphan)}, residual={rep.Tasks.Count(x => x.IsResidual)})"));
        Console.WriteLine(Loc.T($"  Processos ocultos: {rep.HiddenProcesses.Count}", $"  Hidden processes: {rep.HiddenProcesses.Count}"));
        Console.WriteLine(Loc.T($"  Bindings WMI: {rep.WmiBindings.Count}", $"  WMI bindings: {rep.WmiBindings.Count}"));
        Console.WriteLine(Loc.T($"  Programas instalados: {rep.InstalledApps.Count} (redundantes={rep.InstalledApps.Count(x => x.RedundancyGroup is not null)}, alertas={rep.InstalledApps.Count(x => x.SuspiciousEntry)})",
            $"  Installed programs: {rep.InstalledApps.Count} (redundant={rep.InstalledApps.Count(x => x.RedundancyGroup is not null)}, alerts={rep.InstalledApps.Count(x => x.SuspiciousEntry)})"));
        Console.WriteLine(Loc.T($"  Candidatos à limpeza: {rep.Candidates.Count}", $"  Cleanup candidates: {rep.Candidates.Count}"));
        foreach (var c in rep.Candidates)
            Console.WriteLine($"    [{c.Reversibility}] {c.Title} -> {c.Target}");
        foreach (var a in rep.InstalledApps.Where(x => x.SuspiciousEntry))
            Console.WriteLine($"    [!] {a.Name}: {a.SuspiciousReason}");
        foreach (var n in rep.Notes) Console.Error.WriteLine(Loc.T("nota: ", "note: ") + n);
        return 0;
    }

    var engine = new WinDiag.Core.Audit.SafeCleanupEngine();
    var plan = engine.BuildPreview(rep.Candidates, rep.IsAdmin, rep.ElevatedAsOtherUser);
    var res = await engine.ExecuteAsync(plan, dryRun: true, null, CancellationToken.None);
    foreach (var m in res.Messages) Console.WriteLine(m);
    foreach (var n in rep.Notes) Console.Error.WriteLine(Loc.T("nota: ", "note: ") + n);
    return 0;
}

Console.Error.WriteLine(Loc.T("uso: WinDiag.Cli [--lang pt-BR|en|auto] [--profile gaming|work] --bloat | --dump [arquivo.json] | --business-json [arquivo.json] | --validate-business-json <arquivo.json> | --history | --live [n] | --replay-session <arq.json> [depois.json] | --sensors [n] | --fixes | --dry-enable ID | --dry-disable ID | --tools | --dry-tool ID | --audit | --dry-cleanup | --check-update | --download-update",
    "usage: WinDiag.Cli [--lang pt-BR|en|auto] [--profile gaming|work] --bloat | --dump [file.json] | --business-json [file.json] | --validate-business-json <file.json> | --history | --live [n] | --replay-session <file.json> [after.json] | --sensors [n] | --fixes | --dry-enable ID | --dry-disable ID | --tools | --dry-tool ID | --audit | --dry-cleanup | --check-update | --download-update"));
return 1;

