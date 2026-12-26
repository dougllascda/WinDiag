using System.Diagnostics.Eventing.Reader;
using System.Text.RegularExpressions;
using WinDiag.Core.Model;
using WinDiag.Core.Util;

namespace WinDiag.Core.Collectors;

/// <summary>
/// Log de eventos do Windows (System e Application): erros críticos desde o boot e eventos ligados a engasgos
/// (TDR de vídeo, I/O de disco, WHEA, Kernel-Power 41) nos últimos 7 dias. Fonte: EventLogReader.
/// Parte dos logs pode exigir administrador; falhas de leitura viram notas.
/// </summary>
public sealed class EventsCollector : ICollector
{
    /// <inheritdoc/>
    public string Key => "eventos";
    /// <inheritdoc/>
    public string Title => Loc.T("Eventos do Windows", "Windows events");

    /// <summary>Evento lido do log, com a mensagem formatada sob demanda.</summary>
    /// <param name="Log">Nome do log (System ou Application).</param>
    /// <param name="Provider">Provedor (fonte) do evento.</param>
    /// <param name="Id">ID do evento.</param>
    /// <param name="Level">Nível (1 crítico, 2 erro, 3 aviso, 4 informação).</param>
    /// <param name="Time">Data e hora local de criação.</param>
    /// <param name="Message">Obtém o texto já formatado (vazio se o provedor não registra texto).</param>
    private sealed record Ev(string Log, string Provider, int Id, int Level, DateTime Time, Func<string> Message);

    /// <inheritdoc/>
    public SectionResult Collect(SystemFacts facts)
    {
        var res = new SectionResult { Key = Key, Title = Title };
        facts.ReviewedStabilityEvents.Clear();
        Action<string> onReadError = _ => facts.AddPartialReason("events_unavailable");
        try { Boot(res, onReadError); } catch (Exception ex) { res.Note(Loc.T("Eventos desde o boot: ", "Events since boot: ") + ex.Message.Trim()); }
        try { Stability(res, facts, onReadError); } catch (Exception ex) { res.Note(Loc.T("Eventos de estabilidade: ", "Stability events: ") + ex.Message.Trim()); }
        try { CollectTimeline(res, facts, onReadError); } catch (Exception ex) { res.Note(Loc.T("Linha do tempo de estabilidade: ", "Stability timeline: ") + ex.Message.Trim()); }
        return res;
    }

    /// <summary>Regex que identifica indicação explícita de falha em mensagens de geração de despejo (<c>volmgr</c>).</summary>
    private static readonly Regex DumpFailureRegex = new(@"\b(falh\w*|fail\w*|erro\w*|error\w*|unable|não foi possível|nao foi possivel)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>true se o evento é um registro <c>volmgr 162</c> de geração bem-sucedida de arquivo de despejo (crash dump), que não deve ser classificado como falha de disco.</summary>
    /// <param name="provider">Nome do provedor do evento.</param>
    /// <param name="id">ID do evento.</param>
    /// <param name="msg">Mensagem formatada (pode ser vazia).</param>
    internal static bool IsSuccessfulDumpEvent(string provider, int id, string msg) =>
        string.Equals(provider, "volmgr", StringComparison.OrdinalIgnoreCase)
        && id == 162
        && !DumpFailureRegex.IsMatch(msg ?? "");

    /// <summary>Classifica um evento pelo provedor/ID e devolve (categoria, significado no idioma atual). Categoria "OTHER" e texto vazio quando não reconhecido.</summary>
    /// <param name="provider">Nome do provedor do evento.</param>
    /// <param name="id">ID do evento.</param>
    /// <param name="msg">Mensagem formatada (pode ser vazia).</param>
    public static (string Kind, string Text) Explain(string provider, int id, string msg)
    {
        const RegexOptions I = RegexOptions.IgnoreCase;
        if (IsSuccessfulDumpEvent(provider, id, msg))
            return ("DUMP_OK", Loc.T("O arquivo de despejo (crash dump) foi gerado com êxito após uma parada do sistema. Isso é um registro informativo de diagnóstico e, sozinho, não indica falha de disco.", "The crash dump file was generated successfully after a system stop. This is diagnostic information and, by itself, does not indicate a disk failure."));
        if (string.Equals(provider, "volmgr", StringComparison.OrdinalIgnoreCase) && id == 161)
            return ("DUMP_FAIL", Loc.T("O Windows não conseguiu gerar o arquivo de despejo (crash dump) após uma parada. Pode indicar falta de espaço, pagefile desativado ou problema no volume de destino.", "Windows could not generate the crash dump file after a stop. This may indicate low disk space, a disabled pagefile or an issue on the target volume."));
        if (provider == "Service Control Manager" && Regex.IsMatch(msg, @"VMSP|Virtualiza|hipervisor|hypervisor|Hyper-V|Nested|vmcompute|WSL|M.quina Virtual", I))
            return ("VIRT", Loc.T("Falha ao iniciar serviço ligado à virtualização (Hyper-V/VM/WSL). Em geral não afeta jogos; costuma vir de ordem de inicialização ou recursos de virtualização incompletos.", "Failure starting a virtualization-related service (Hyper-V/VM/WSL). It usually does not affect games; it often comes from startup order or incomplete virtualization features."));
        if (provider == "Service Control Manager")
            return ("SVC", Loc.T("Um serviço falhou ao iniciar ou foi encerrado. Veja o nome do serviço na mensagem para avaliar a importância.", "A service failed to start or was terminated. Check the service name in the message to judge its importance."));
        if (Regex.IsMatch(provider, "Display|nvlddmkm", I))
            return ("GPU", Loc.T("O driver de vídeo parou de responder e foi reiniciado (TDR). Aponta instabilidade de driver, overclock ou energia.", "The video driver stopped responding and was reset (TDR). Points to driver instability, overclocking or power issues."));
        if (Regex.IsMatch(provider, "^(disk|storahci|stornvme|volmgr)$", I))
            return ("DISK", Loc.T("Problema de I/O em disco (repetição, reset ou erro de leitura/gravação). Pode ser cabo SATA, disco falhando ou driver.", "Disk I/O problem (retry, reset or read/write error). May be a SATA cable, a failing disk or a driver."));
        if (Regex.IsMatch(provider, "WHEA", I))
            return ("HW", Loc.T("Erro de hardware corrigido ou fatal (CPU, memória ou barramento PCIe). Se for frequente, indica instabilidade.", "Corrected or fatal hardware error (CPU, memory or PCIe bus). If frequent, it indicates instability."));
        if (Regex.IsMatch(provider, "Kernel-Power", I) && id == 41)
            return ("POWER", Loc.T("O sistema reiniciou sem desligar corretamente (queda de energia, travamento ou reset).", "The system restarted without shutting down cleanly (power loss, freeze or reset)."));
        if (provider == "DistributedCOM")
            return ("COM", Loc.T("Erro de permissão DCOM. Muito comum e geralmente inofensivo.", "DCOM permission error. Very common and usually harmless."));
        return ("OTHER", "");
    }

    /// <summary>Teto de eventos lidos por log desde o boot (limita tempo e memória; se atingido, a contagem é mostrada como "N+").</summary>
    private const int BootCap = 300;
    /// <summary>Teto de eventos de estabilidade lidos nos últimos 7 dias.</summary>
    private const int StabilityCap = 400;
    /// <summary>Teto de eventos lidos para montar a linha do tempo de estabilidade e telas azuis.</summary>
    private const int TimelineCap = 400;

    /// <summary>Texto de contagem: o número exato, ou "N+" quando a leitura atingiu o teto (o total real pode ser maior).</summary>
    /// <param name="count">Quantidade lida.</param>
    /// <param name="capped">true se a leitura parou no teto.</param>
    /// <param name="cap">Teto de leitura.</param>
    internal static string CountText(int count, bool capped, int cap) =>
        capped ? cap.ToString(System.Globalization.CultureInfo.InvariantCulture) + "+" : count.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Formata a data no padrão UTC exigido pelo XPath de EventLogQuery (SystemTime em UTC, milissegundos zerados).</summary>
    private static string XTime(DateTime local) => local.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.000'Z'", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Indica se o evento pertence ao conjunto revisado de queda/estabilidade registrado nos fatos.</summary>
    /// <param name="provider">Nome do provedor do evento.</param>
    /// <param name="id">ID do evento.</param>
    private static bool IsReviewedStabilityEvent(string provider, int id) =>
        (Regex.IsMatch(provider, "Kernel-Power", RegexOptions.IgnoreCase) && id == 41)
        || (string.Equals(provider, "Microsoft-Windows-WER-SystemErrorReporting", StringComparison.OrdinalIgnoreCase) && id == 1001)
        || (string.Equals(provider, "BugCheck", StringComparison.OrdinalIgnoreCase) && id == 1001)
        || (string.Equals(provider, "volmgr", StringComparison.OrdinalIgnoreCase) && (id == 161 || id == 162))
        || Regex.IsMatch(provider, "WHEA", RegexOptions.IgnoreCase)
        || (Regex.IsMatch(provider, "Display|nvlddmkm", RegexOptions.IgnoreCase) && id == 4101);

    /// <summary>Adiciona um evento revisado de estabilidade a <see cref="SystemFacts.ReviewedStabilityEvents"/> sem duplicatas e sem mensagens ou caminhos.</summary>
    /// <param name="facts">Fatos do sistema a preencher.</param>
    /// <param name="provider">Nome do provedor do evento.</param>
    /// <param name="eventId">ID do evento.</param>
    /// <param name="recordTime">Data e hora de registro do evento.</param>
    /// <param name="message">Mensagem usada apenas para decodificar o código bugcheck em eventos 1001.</param>
    private static void RecordStabilityEvent(SystemFacts facts, string provider, int eventId, DateTime recordTime, string? message)
    {
        if (!IsReviewedStabilityEvent(provider, eventId)) return;
        var utc = recordTime == DateTime.MinValue ? DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc) : recordTime.ToUniversalTime();
        bool isBugCheck = eventId == 1001
            && (string.Equals(provider, "Microsoft-Windows-WER-SystemErrorReporting", StringComparison.OrdinalIgnoreCase)
                || string.Equals(provider, "BugCheck", StringComparison.OrdinalIgnoreCase));
        string? stopCode = isBugCheck ? CrashTimeline.DecodeStopCode(message)?.Code : null;

        var idx = facts.ReviewedStabilityEvents.FindIndex(x =>
            string.Equals(x.Provider, provider, StringComparison.OrdinalIgnoreCase)
            && x.EventId == eventId
            && x.RecordedAtUtc == utc);
        if (idx >= 0)
        {
            if (facts.ReviewedStabilityEvents[idx].StopCode == null && stopCode != null)
                facts.ReviewedStabilityEvents[idx] = facts.ReviewedStabilityEvents[idx] with { StopCode = stopCode };
            return;
        }
        facts.ReviewedStabilityEvents.Add(new StabilityEventFact(provider, eventId, utc, stopCode));
    }

    /// <summary>Consulta o log (mais recentes primeiro) com um filtro XPath e lê até <paramref name="max"/> eventos. Falha de leitura (ex.: log protegido sem administrador) vira nota e devolve o que foi lido.</summary>
    private static List<Ev> Read(string log, string xpath, int max, SectionResult res, Action<string>? onReadError = null)
    {
        var list = new List<Ev>();
        try
        {
            var q = new EventLogQuery(log, PathType.LogName, xpath) { ReverseDirection = true };
            using var reader = new EventLogReader(q);
            EventRecord? rec;
            while (list.Count < max && (rec = reader.ReadEvent()) != null)
            {
                using (rec)
                {
                    var r = rec;
                    string? msg = null;
                    try { msg = r.FormatDescription(); } catch (Exception) { /* provedor sem texto registrado */ }
                    list.Add(new Ev(log, r.ProviderName ?? "", r.Id, r.Level ?? 4, r.TimeCreated ?? DateTime.MinValue, () => msg ?? ""));
                }
            }
        }
        catch (Exception ex)
        {
            var note = Loc.T($"Log {log}: leitura falhou ({ex.Message.Trim()})", $"Log {log}: read failed ({ex.Message.Trim()})");
            res.Note(note);
            onReadError?.Invoke(note);
        }
        return list;
    }

    /// <summary>Colapsa espaços/quebras de linha e trunca a mensagem para caber na tabela.</summary>
    private static string Clean(string s, int max)
    {
        s = Regex.Replace(s, @"\s+", " ").Trim();
        return s.Length > max ? s[..max] + "..." : s;
    }

    /// <summary>Erros críticos e de erro (Level 1 ou 2) desde o último boot, nos logs System e Application, agrupados por provedor e ID (12 mais frequentes).</summary>
    private static void Boot(SectionResult res, Action<string>? onReadError = null)
    {
        DateTime boot;
        var os = Wmi.First("SELECT LastBootUpTime FROM Win32_OperatingSystem");
        var lb = Fmt.ParseWmiDate(os?.P("LastBootUpTime"));
        // Win32_OperatingSystem.LastBootUpTime é mais fiel que o tempo do processo; este só é usado se o WMI falhar.
        if (lb != null) boot = lb.Value;
        else
        {
            boot = DateTime.Now - TimeSpan.FromMilliseconds(Environment.TickCount64);
            res.Note(Loc.T("Hora do boot (Win32_OperatingSystem) indisponível; usado o tempo ligado do processo.", "Boot time (Win32_OperatingSystem) unavailable; process uptime used instead."));
        }

        // Level 1 = Crítico, 2 = Erro (Level 3 = aviso fica de fora). O filtro por data usa UTC.
        var xp = $"*[System[(Level=1 or Level=2) and TimeCreated[@SystemTime>='{XTime(boot)}']]]";
        var all = new List<Ev>();
        bool capped = false;
        foreach (var log in new[] { "System", "Application" })
        {
            var part = Read(log, xp, BootCap, res, onReadError);
            if (part.Count >= BootCap) capped = true;
            all.AddRange(part);
        }
        if (all.Count > BootCap) capped = true;
        var events = all.OrderByDescending(e => e.Time).Take(BootCap).ToList();
        string total = CountText(events.Count, capped, BootCap);

        var g = res.Group(Loc.T("Erros desde o boot", "Errors since boot"));
        g.Add(Loc.T("Último boot", "Last boot"), Fmt.DateTime(boot));
        if (events.Count == 0)
        {
            g.Add(Loc.T("Erros (nível 1 ou 2)", "Errors (level 1 or 2)"), Loc.T("nenhum desde o último boot", "none since the last boot"));
            res.Find(Severity.Ok, Loc.T("Erros desde o boot", "Errors since boot"), Loc.T("0 erros críticos", "0 critical errors"), id: "eventos.boot_errors");
            return;
        }

        g.Add(Loc.T("Erros (nível 1 ou 2)", "Errors (level 1 or 2)"), total);
        if (capped) g.Notes.Add(Loc.T($"A leitura para em {BootCap} eventos por log; o total real pode ser maior.", $"Reading stops at {BootCap} events per log; the real total may be higher."));
        var tb = g.Table(Loc.T("Erros agrupados (12 mais frequentes)", "Grouped errors (12 most frequent)"), Loc.T("Qtd", "Count"), Loc.T("Registro", "Log"), Loc.T("Fonte", "Source"), "ID", Loc.T("Último", "Last"), Loc.T("Mensagem", "Message"), Loc.T("Significado", "Meaning"));
        int virt = 0, dumpOk = 0, other = 0;
        var groups = events.GroupBy(e => e.Provider + "|" + e.Id).OrderByDescending(x => x.Count()).Take(12);
        foreach (var grp in groups)
        {
            var e = grp.First();
            var msg = Clean(e.Message(), 150);
            var x = Explain(e.Provider, e.Id, msg);
            tb.AddRow(grp.Count(), e.Log, e.Provider, e.Id, e.Time.ToString("HH:mm:ss"), msg, x.Text);
            if (x.Kind == "VIRT") virt += grp.Count();
            else if (x.Kind == "DUMP_OK") dumpOk += grp.Count();
            else other += grp.Count();
        }
        if (other == 0)
        {
            var infoEvid = dumpOk > 0 && virt > 0
                ? Loc.T($"{virt} erro(s) de serviços de virtualização e {dumpOk} registro(s) de despejo gerado", $"{virt} virtualization service error(s) and {dumpOk} generated crash dump record(s)")
                : dumpOk > 0
                    ? Loc.T($"{dumpOk} registro(s) informativo(s) de despejo gerado com êxito", $"{dumpOk} informational generated crash dump record(s)")
                    : Loc.T($"{virt} erro(s) de serviços de virtualização", $"{virt} virtualization service error(s)");
            var infoTitle = dumpOk > 0 && virt == 0
                ? Loc.T("Arquivo de despejo gerado", "Crash dump generated")
                : Loc.T("Erros desde o boot", "Errors since boot");
            var infoExplain = dumpOk > 0 && virt == 0
                ? Loc.T("O arquivo de despejo (crash dump) foi gerado com êxito. Esse registro é informativo e, sozinho, não indica falha de disco.", "The crash dump file was generated successfully. This record is informational and, by itself, does not indicate a disk failure.")
                : Loc.T("São falhas de inicialização de serviços da pilha de virtualização. Não costumam afetar jogos.", "These are startup failures of virtualization stack services. They do not usually affect games.");
            res.Find(Severity.Info, infoTitle, infoEvid, infoExplain, id: "eventos.boot_errors");
        }
        else
            res.Find(Severity.Aviso, Loc.T("Erros desde o boot", "Errors since boot"), Loc.T($"{total} evento(s) de erro; veja a lista acima", $"{total} error event(s); see the list above"),
                Loc.T("Erros registrados desde que o PC ligou. A fonte e o ID acima indicam o componente.", "Errors logged since the PC was turned on. The source and ID above indicate the component."),
                Loc.T("Pesquise o ID do evento junto com a fonte para detalhes.", "Search for the event ID together with the source for details."), id: "eventos.boot_errors",
                simple: Loc.T("O Windows registrou erros desde que o PC ligou. Nem todo erro é grave; a lista mostra de onde cada um veio.", "Windows logged errors since the PC was turned on. Not every error is serious; the list shows where each one came from."));
    }

    /// <summary>Eventos dos últimos 7 dias ligados a engasgos: TDR de vídeo (Display 4101), erros de disco/volume (nível erro ou pior), WHEA e Kernel-Power 41. Avisa se houver algum.</summary>
    private static void Stability(SectionResult res, SystemFacts facts, Action<string>? onReadError = null)
    {
        var since = DateTime.Now.AddDays(-7);
        string[] provs = { "Display", "nvlddmkm", "disk", "storahci", "stornvme", "volmgr", "Microsoft-Windows-WHEA-Logger", "Microsoft-Windows-Kernel-Power" };
        var pc = string.Join(" or ", provs.Select(p => $"Provider[@Name='{p}']"));
        var xp = $"*[System[({pc}) and TimeCreated[@SystemTime>='{XTime(since)}']]]";
        var raw = Read("System", xp, StabilityCap, res, onReadError);
        bool capped = raw.Count >= StabilityCap;

        // Filtro fino depois do XPath: 4101 é o evento de TDR ("driver parou de responder e se recuperou"); disco só conta nível <= 3 para ignorar ruído informativo.
        var ev = raw.Where(e =>
            (Regex.IsMatch(e.Provider, "Display|nvlddmkm", RegexOptions.IgnoreCase) && e.Id == 4101) ||
            (Regex.IsMatch(e.Provider, "^(disk|storahci|stornvme|volmgr)$", RegexOptions.IgnoreCase) && e.Level <= 3) ||
            Regex.IsMatch(e.Provider, "WHEA", RegexOptions.IgnoreCase) ||
            (Regex.IsMatch(e.Provider, "Kernel-Power", RegexOptions.IgnoreCase) && e.Id == 41)).ToList();

        var items = ev.Select(e => (e.Provider, e.Id, e.Level, e.Time, Message: Clean(e.Message(), 150))).ToList();
        foreach (var item in items)
            RecordStabilityEvent(facts, item.Provider, item.Id, item.Time, item.Message);
        EvaluateStability(res, items, capped);
    }

    /// <summary>Avalia os eventos de estabilidade já lidos, preservando a mensagem técnica original e separando registros informativos <c>volmgr 162</c> (despejo gerado com êxito) de alertas reais de disco ou estabilidade.</summary>
    /// <param name="res">Seção de eventos em construção.</param>
    /// <param name="events">Eventos filtrados de estabilidade.</param>
    /// <param name="capped">true se a leitura atingiu o teto de eventos.</param>
    internal static void EvaluateStability(SectionResult res, IReadOnlyList<(string Provider, int Id, int Level, DateTime Time, string Message)> events, bool capped)
    {
        var g = res.Group(Loc.T("Eventos ligados a engasgos (7 dias)", "Events related to stutters (7 days)"));
        if (events.Count == 0)
        {
            g.Add(Loc.T("Resultado", "Result"), Loc.T("nenhum evento de TDR de vídeo, I/O de disco, WHEA ou desligamento inesperado", "no video TDR, disk I/O, WHEA or unexpected shutdown events"));
            res.Find(Severity.Ok, Loc.T("Eventos de estabilidade (7 dias)", "Stability events (7 days)"), Loc.T("Sem TDR, erros de disco, WHEA ou Kernel-Power 41", "No TDR, disk errors, WHEA or Kernel-Power 41"), id: "eventos.stability");
            return;
        }

        var tb = g.Table(Loc.T("Eventos agrupados", "Grouped events"), Loc.T("Qtd", "Count"), Loc.T("Fonte", "Source"), "ID", Loc.T("Último", "Last"), Loc.T("Mensagem", "Message"), Loc.T("Significado", "Meaning"));
        int dumpOkCount = 0;
        int realCount = 0;
        foreach (var grp in events.GroupBy(e => e.Provider + "|" + e.Id).OrderByDescending(x => x.Count()))
        {
            var e = grp.First();
            var msg = Clean(e.Message, 150);
            var x = Explain(e.Provider, e.Id, msg);
            tb.AddRow(grp.Count(), e.Provider, e.Id, e.Time.ToString(Loc.IsPt ? "dd/MM HH:mm" : "MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture), msg, x.Text);
            if (x.Kind == "DUMP_OK") dumpOkCount += grp.Count();
            else realCount += grp.Count();
        }

        if (dumpOkCount > 0)
            res.Find(Severity.Info, Loc.T("Arquivo de despejo gerado (7 dias)", "Crash dump generated (7 days)"),
                Loc.T($"{dumpOkCount} registro(s) volmgr 162 de despejo gerado com êxito", $"{dumpOkCount} volmgr 162 record(s) of a crash dump generated successfully"),
                Loc.T("O arquivo de despejo (crash dump) foi gerado com êxito após uma parada do sistema. Isso é apenas informativo e, sozinho, não indica falha de armazenamento.", "The crash dump file was generated successfully after a system stop. This is informational only and, by itself, does not indicate a storage failure."),
                id: "eventos.dump_generated",
                simple: Loc.T("O Windows registrou que conseguiu salvar um arquivo de diagnóstico após uma parada anterior. Isso não indica defeito no disco.", "Windows recorded that it saved a diagnostic file after a previous stop. This does not indicate a disk defect."));

        if (realCount == 0) return;

        var cnt = capped ? $"{StabilityCap}+" : realCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
        res.Find(Severity.Aviso, Loc.T("Eventos de estabilidade (7 dias)", "Stability events (7 days)"), Loc.T($"{cnt} evento(s) relacionados a driver de vídeo, disco ou hardware", $"{cnt} event(s) related to the video driver, disk or hardware"),
            Loc.T("Esses eventos estão ligados a travadas e instabilidade. Veja o significado de cada grupo acima.", "These events are linked to freezes and instability. See the meaning of each group above."),
            Loc.T("Se houver TDR de vídeo, atualize/reinstale o driver e verifique energia e temperatura. Se houver erro de disco, verifique cabo SATA e S.M.A.R.T.", "If there is a video TDR, update/reinstall the driver and check power and temperature. If there is a disk error, check the SATA cable and S.M.A.R.T."), id: "eventos.stability",
            simple: Loc.T("O Windows registrou travas do driver de vídeo, erros de disco ou desligamentos inesperados na última semana. Vale conferir driver, cabos e temperatura.", "Windows logged video driver hangs, disk errors or unexpected shutdowns in the last week. It is worth checking the driver, cables and temperature."));
    }

    /// <summary>Lê eventos de boot, queda, bugcheck e despejo dos últimos 7 dias com filtro por ID e monta a linha do tempo informativa.</summary>
    /// <param name="res">Seção de eventos em construção.</param>
    /// <param name="facts">Fatos do sistema a preencher com eventos revisados.</param>
    /// <param name="onReadError">Callback opcional chamado quando a leitura do log falha.</param>
    private static void CollectTimeline(SectionResult res, SystemFacts facts, Action<string>? onReadError = null)
    {
        var since = XTime(DateTime.Now.AddDays(-7));
        var xp = "*[System[TimeCreated[@SystemTime>='" + since + "'] and ("
            + "(Provider[@Name='Microsoft-Windows-Kernel-General'] and EventID=12) or "
            + "(Provider[@Name='EventLog'] and (EventID=6005 or EventID=6008)) or "
            + "(Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41) or "
            + "(Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'] and EventID=1001) or "
            + "(Provider[@Name='BugCheck'] and EventID=1001) or "
            + "(Provider[@Name='volmgr'] and (EventID=161 or EventID=162))"
            + ")]]";
        var raw = Read("System", xp, TimelineCap, res, onReadError);
        bool capped = raw.Count >= TimelineCap;
        var mapped = raw.Select(e => new CrashRawEvent(e.Provider, e.Id, e.Level, e.Time, Clean(e.Message(), 600))).ToList();
        foreach (var e in mapped)
            RecordStabilityEvent(facts, e.Provider, e.Id, e.RecordTime, e.Message);
        var incidents = CrashTimeline.Correlate(mapped);

        var g = res.Group(Loc.T("Linha do tempo de estabilidade e telas azuis", "Stability and BSOD timeline"));
        if (capped)
            g.Notes.Add(Loc.T($"A leitura para em {TimelineCap} eventos; incidentes mais antigos podem não aparecer.", $"Reading stops at {TimelineCap} events; older incidents may not appear."));

        if (incidents.Count == 0)
        {
            g.Add(Loc.T("Resultado", "Result"), Loc.T("nenhum incidente de parada ou reinício inesperado nos últimos 7 dias", "no stop or unexpected restart incidents in the last 7 days"));
            return;
        }

        g.Add(Loc.T("Incidentes (7 dias)", "Incidents (7 days)"), incidents.Count);
        foreach (var inc in incidents)
        {
            var when = Fmt.DateTimeSec(inc.CrashTime ?? inc.RecordedTime);
            var tag = !string.IsNullOrEmpty(inc.StopCode)
                ? $"{inc.StopCode} ({inc.StopCodeName})"
                : Loc.T("Parada/despejo", "Stop/dump");
            var header = $"{when} — {tag}";

            var lines = new List<string>();
            if (inc.BootTime.HasValue)
                lines.Add(Loc.T($"Início do boot: {Fmt.DateTimeSec(inc.BootTime)}", $"Boot start: {Fmt.DateTimeSec(inc.BootTime)}"));
            lines.Add(inc.CrashTime.HasValue
                ? Loc.T($"Hora estimada da queda: {Fmt.DateTimeSec(inc.CrashTime)}", $"Estimated crash time: {Fmt.DateTimeSec(inc.CrashTime)}")
                : Loc.T("Hora estimada da queda: desconhecida", "Estimated crash time: unknown"));
            lines.Add(Loc.T($"Hora do registro: {Fmt.DateTimeSec(inc.RecordedTime)}", $"Record time: {Fmt.DateTimeSec(inc.RecordedTime)}"));
            if (!string.IsNullOrEmpty(inc.DumpFolderPath))
                lines.Add(inc.DumpFolderExists
                    ? Loc.T($"Pasta de despejo: {inc.DumpFolderPath} (existente; conteúdo não lido)", $"Dump folder: {inc.DumpFolderPath} (exists; contents not read)")
                    : Loc.T($"Pasta de despejo: {inc.DumpFolderPath} (não encontrada)", $"Dump folder: {inc.DumpFolderPath} (not found)"));
            foreach (var s in inc.Sources)
            {
                var line = $"[{Fmt.DateTimeSec(s.RecordTime)}] {s.Provider} ({s.Id}): {Clean(s.Message, 220)}";
                if (!string.IsNullOrWhiteSpace(s.Explanation)) line += $" — {s.Explanation}";
                lines.Add(line);
            }

            g.Details.Add(new InfoDetailBlock(header, inc.Summary, lines, inc.DumpFolderExists ? inc.DumpFolderPath : null));
        }
    }
}
