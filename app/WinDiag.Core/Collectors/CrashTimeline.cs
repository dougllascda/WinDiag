using System.Globalization;
using System.Text.RegularExpressions;

namespace WinDiag.Core.Collectors;

/// <summary>Evento bruto lido do log do Windows para correlação da linha do tempo de estabilidade.</summary>
/// <param name="Provider">Provedor (fonte) do evento.</param>
/// <param name="Id">ID do evento.</param>
/// <param name="Level">Nível do evento (1 crítico, 2 erro, 3 aviso, 4 informação).</param>
/// <param name="RecordTime">Data e hora local em que o evento foi gravado no log.</param>
/// <param name="Message">Mensagem formatada do evento.</param>
public sealed record CrashRawEvent(string Provider, int Id, int Level, DateTime RecordTime, string Message);

/// <summary>Evento de origem incluído em um incidente correlacionado.</summary>
/// <param name="Provider">Provedor (fonte) do evento.</param>
/// <param name="Id">ID do evento.</param>
/// <param name="RecordTime">Data e hora local de gravação no log.</param>
/// <param name="Message">Mensagem formatada do evento.</param>
/// <param name="Explanation">Explicação neutra no idioma atual.</param>
public sealed record CrashSourceEvent(string Provider, int Id, DateTime RecordTime, string Message, string Explanation);

/// <summary>Incidente correlacionado de parada inesperada, tela azul ou geração de despejo.</summary>
/// <param name="IncidentId">Identificador estável do incidente.</param>
/// <param name="BootTime">Hora do boot que iniciou o ciclo, se conhecida.</param>
/// <param name="CrashTime">Hora estimada da queda extraída do EventLog 6008, ou null quando indisponível.</param>
/// <param name="RecordedTime">Data e hora mais recente entre os eventos do incidente.</param>
/// <param name="StopCode">Código de parada hexadecimal normalizado (ex.: 0x000001CA), se presente.</param>
/// <param name="StopCodeName">Nome simbólico do código de parada, se presente.</param>
/// <param name="Summary">Resumo neutro do incidente no idioma atual.</param>
/// <param name="DumpFolderPath">Pasta de despejo associada ao incidente, se conhecida.</param>
/// <param name="DumpFolderExists">true se o arquivo ou pasta de despejo existe no sistema (sem ler seu conteúdo).</param>
/// <param name="Sources">Eventos de origem que compõem o incidente.</param>
public sealed record CrashIncident(
    string IncidentId,
    DateTime? BootTime,
    DateTime? CrashTime,
    DateTime RecordedTime,
    string? StopCode,
    string? StopCodeName,
    string Summary,
    string? DumpFolderPath,
    bool DumpFolderExists,
    IReadOnlyList<CrashSourceEvent> Sources);

/// <summary>Correlaciona eventos de boot, queda inesperada, bugcheck e despejo em incidentes independentes.</summary>
public static class CrashTimeline
{
    /// <summary>Janela máxima entre marcadores de início de boot (Kernel-General 12 e EventLog 6005) do mesmo ciclo.</summary>
    private static readonly TimeSpan BootMergeWindow = TimeSpan.FromSeconds(60);

    /// <summary>Pasta padrão de minidumps do Windows.</summary>
    private const string DefaultMinidumpFolder = @"C:\Windows\Minidump";

    /// <summary>Expressão para capturar código de parada hexadecimal de 1 a 8 dígitos (evita ponteiros de 64 bits).</summary>
    private static readonly Regex HexCodeRegex = new(@"\b0x([0-9a-fA-F]{1,8})\b", RegexOptions.Compiled);

    /// <summary>Expressão para capturar caracteres invisíveis de direção (LRM/RLM/bidi).</summary>
    private static readonly Regex BidiMarksRegex = new(@"[\u200E\u200F\u202A-\u202E]", RegexOptions.Compiled);

    /// <summary>Expressão para capturar data numérica com barras (dd/MM/yyyy ou MM/dd/yyyy).</summary>
    private static readonly Regex SlashDateRegex = new(@"\b(\d{1,2})/(\d{1,2})/(\d{4})\b", RegexOptions.Compiled);

    /// <summary>Expressão para capturar data ISO (yyyy-MM-dd).</summary>
    private static readonly Regex IsoDateRegex = new(@"\b(\d{4})-(\d{1,2})-(\d{1,2})\b", RegexOptions.Compiled);

    /// <summary>Expressão para capturar hora com segundos e AM/PM opcional.</summary>
    private static readonly Regex TimeRegex = new(@"\b(\d{1,2}):(\d{2}):(\d{2})(?:\s*(AM|PM))?\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>Expressão para capturar caminho de arquivo de despejo (.dmp/.mdmp).</summary>
    private static readonly Regex DumpFileRegex = new(@"([A-Za-z]:\\[^\r\n""'<>|*?;,]+?\.(?:dmp|mdmp))", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>Expressão para capturar caminho de pasta Minidump.</summary>
    private static readonly Regex MinidumpDirRegex = new(@"([A-Za-z]:\\[^\r\n""'<>|*?;,]*?Minidump)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>Expressão para detectar dicas de texto em português em datas ambíguas do EventLog 6008.</summary>
    private static readonly Regex PtDateHintRegex = new(@"\b(no dia|desligamento|inesperado)\b|\bàs\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>Expressão para detectar dicas de texto em inglês em datas ambíguas do EventLog 6008.</summary>
    private static readonly Regex EnDateHintRegex = new(@"\b(on|shutdown|unexpected)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>Decodifica um código bugcheck hexadecimal a partir da mensagem e devolve (código normalizado, nome, significado neutro).</summary>
    /// <param name="message">Texto da mensagem contendo o código bugcheck.</param>
    public static (string Code, string Name, string Meaning)? DecodeStopCode(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return null;
        var m = HexCodeRegex.Match(message);
        if (!m.Success) return null;
        if (!uint.TryParse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var val)) return null;

        var code = $"0x{val:X8}";
        return code switch
        {
            "0x000001CA" => (code, "SYNTHETIC_WATCHDOG_TIMEOUT",
                Loc.T("O sistema parou de responder e atingiu o tempo limite do watchdog sintético. Não atribua a falha a Hyper-V, SSD ou RAM sem evidências adicionais.",
                      "The system stopped responding and hit the synthetic watchdog timeout. Do not attribute the fault to Hyper-V, SSD, or RAM without additional evidence.")),
            "0x000000EF" => (code, "CRITICAL_PROCESS_DIED",
                Loc.T("Um processo crítico do sistema encerrou inesperadamente. Pode envolver arquivos do sistema, driver ou instabilidade de hardware; exige análise adicional.",
                      "A critical system process terminated unexpectedly. May involve OS files, drivers, or hardware instability; requires further analysis.")),
            "0x0000009F" => (code, "DRIVER_POWER_STATE_FAILURE",
                Loc.T("Um driver não concluiu uma transição de energia a tempo (suspensão, retomada ou desligamento).",
                      "A driver did not complete a power state transition in time (sleep, resume, or shutdown).")),
            "0x00000116" => (code, "VIDEO_TDR_FAILURE",
                Loc.T("O driver de vídeo parou de responder e não se recuperou a tempo. Costuma envolver driver de GPU, energia ou temperatura.",
                      "The video driver stopped responding and failed to recover in time. Often involves GPU drivers, power, or temperature.")),
            "0x00000124" => (code, "WHEA_UNCORRECTABLE_ERROR",
                Loc.T("Erro fatal de hardware reportado pela arquitetura WHEA (CPU, memória, barramento PCIe ou energia).",
                      "Fatal hardware error reported by WHEA (CPU, memory, PCIe bus, or power).")),
            "0x00000133" => (code, "DPC_WATCHDOG_VIOLATION",
                Loc.T("O sistema permaneceu bloqueado em DPC/interrupção por tempo excessivo. Costuma envolver driver ou firmware; exige depuração adicional.",
                      "The system stayed blocked in a DPC/interrupt for too long. Often involves drivers or firmware; requires further debugging.")),
            "0x0000001A" => (code, "MEMORY_MANAGEMENT",
                Loc.T("Falha grave no gerenciamento de memória do kernel. Pode envolver RAM, driver ou sistema de arquivos; exige testes adicionais.",
                      "Severe kernel memory management error. May involve RAM, drivers, or the filesystem; requires further testing.")),
            "0x0000007A" => (code, "KERNEL_DATA_INPAGE_ERROR",
                Loc.T("O kernel não conseguiu ler uma página de memória necessária do armazenamento. Pode envolver disco, cabo, driver ou memória.",
                      "The kernel could not read a required memory page from storage. May involve disk, cable, driver, or memory.")),
            _ => (code, "UNKNOWN",
                Loc.T($"Código de parada {code} registrado sem descrição mapeada.",
                      $"Stop code {code} recorded without a mapped description.")),
        };
    }

    /// <summary>Agrupa eventos em incidentes por ciclo de boot (Kernel-General 12 / EventLog 6005) e retorna do mais recente ao mais antigo.</summary>
    /// <param name="events">Eventos brutos coletados do log System.</param>
    /// <param name="fileExists">Verificador opcional de existência de arquivo (padrão: <see cref="File.Exists"/>).</param>
    /// <param name="dirExists">Verificador opcional de existência de pasta (padrão: <see cref="Directory.Exists"/>).</param>
    public static List<CrashIncident> Correlate(
        IReadOnlyList<CrashRawEvent> events,
        Func<string, bool>? fileExists = null,
        Func<string, bool>? dirExists = null)
    {
        if (events.Count == 0) return new List<CrashIncident>();
        var checkFile = fileExists ?? File.Exists;
        var checkDir = dirExists ?? Directory.Exists;

        var ordered = events.OrderBy(e => e.RecordTime).ToList();
        var incidents = new List<CrashIncident>();
        var currentCycle = new List<CrashRawEvent>();
        bool hasBootBoundary = false;
        DateTime? currentBootTime = null;
        int seq = 0;

        void FlushCycle()
        {
            if (currentCycle.Count == 0) return;
            seq++;
            incidents.Add(BuildIncident(seq, currentBootTime, currentCycle, checkFile, checkDir));
            currentCycle.Clear();
        }

        foreach (var ev in ordered)
        {
            if (IsBootBoundary(ev))
            {
                if (!hasBootBoundary)
                {
                    hasBootBoundary = true;
                    currentBootTime = ev.RecordTime;
                }
                else if (currentBootTime.HasValue && (ev.RecordTime - currentBootTime.Value) <= BootMergeWindow)
                {
                    // Mesmo ciclo de boot (Kernel-General 12 e EventLog 6005 próximos).
                }
                else
                {
                    FlushCycle();
                    currentBootTime = ev.RecordTime;
                }
                continue;
            }

            if (!IsIncidentEvent(ev)) continue;

            if (hasBootBoundary)
                currentCycle.Add(ev);
            else
            {
                // Sem marcador de ciclo de boot para correlacionar com segurança: mantém cada evento separado.
                seq++;
                incidents.Add(BuildIncident(seq, null, new[] { ev }, checkFile, checkDir));
            }
        }

        FlushCycle();
        return incidents.OrderByDescending(i => i.RecordedTime).ToList();
    }

    /// <summary>Indica se o evento marca o início de um ciclo de boot (Kernel-General 12 ou EventLog 6005).</summary>
    /// <param name="e">Evento bruto.</param>
    private static bool IsBootBoundary(CrashRawEvent e) =>
        (e.Id == 12 && (Eq(e.Provider, "Microsoft-Windows-Kernel-General") || Eq(e.Provider, "Kernel-General")))
        || (e.Id == 6005 && Eq(e.Provider, "EventLog"));

    /// <summary>Indica se o evento pertence a um incidente de queda, bugcheck ou despejo.</summary>
    /// <param name="e">Evento bruto.</param>
    private static bool IsIncidentEvent(CrashRawEvent e) =>
        (e.Id == 41 && IsKernelPower(e.Provider))
        || (e.Id == 1001 && IsBugCheckSource(e.Provider))
        || ((e.Id == 161 || e.Id == 162) && Eq(e.Provider, "volmgr"))
        || (e.Id == 6008 && Eq(e.Provider, "EventLog"));

    /// <summary>Indica se o provedor é Kernel-Power.</summary>
    /// <param name="provider">Nome do provedor.</param>
    private static bool IsKernelPower(string provider) =>
        Eq(provider, "Microsoft-Windows-Kernel-Power") || Eq(provider, "Kernel-Power");

    /// <summary>Indica se o provedor é WER-SystemErrorReporting ou BugCheck.</summary>
    /// <param name="provider">Nome do provedor.</param>
    private static bool IsBugCheckSource(string provider) =>
        Eq(provider, "Microsoft-Windows-WER-SystemErrorReporting")
        || Eq(provider, "WER-SystemErrorReporting")
        || Eq(provider, "BugCheck");

    /// <summary>Comparação de provedor sem diferenciar maiúsculas e minúsculas.</summary>
    /// <param name="a">Primeiro nome.</param>
    /// <param name="b">Segundo nome.</param>
    private static bool Eq(string a, string b) =>
        string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Monta um <see cref="CrashIncident"/> a partir de um ou mais eventos correlacionados.</summary>
    /// <param name="seq">Número sequencial cronológico para gerar um identificador único.</param>
    /// <param name="bootTime">Hora do boot do ciclo, se conhecida.</param>
    /// <param name="group">Eventos do incidente.</param>
    /// <param name="checkFile">Verificador de existência de arquivo.</param>
    /// <param name="checkDir">Verificador de existência de pasta.</param>
    private static CrashIncident BuildIncident(
        int seq,
        DateTime? bootTime,
        IReadOnlyList<CrashRawEvent> group,
        Func<string, bool> checkFile,
        Func<string, bool> checkDir)
    {
        var sources = group.Select(e => new CrashSourceEvent(e.Provider, e.Id, e.RecordTime, e.Message, ExplainSource(e))).ToList();
        var recordedTime = group.Max(e => e.RecordTime);
        var anchor = bootTime ?? recordedTime;
        var incidentId = $"{anchor:yyyyMMdd-HHmmss}-{seq}";

        DateTime? crashTime = null;
        foreach (var ev in group)
        {
            if (ev.Id == 6008 && Eq(ev.Provider, "EventLog"))
            {
                crashTime = ExtractCrashTime(ev.Message);
                if (crashTime.HasValue) break;
            }
        }

        (string Code, string Name, string Meaning)? decoded = null;
        foreach (var ev in group)
        {
            if (ev.Id == 1001 && IsBugCheckSource(ev.Provider))
            {
                decoded = DecodeStopCode(ev.Message);
                if (decoded.HasValue) break;
            }
        }

        var (dumpFolder, dumpExists) = ResolveDumpPath(group, checkFile, checkDir);
        var summary = BuildSummary(group, decoded);

        return new CrashIncident(
            incidentId,
            bootTime,
            crashTime,
            recordedTime,
            decoded?.Code,
            decoded?.Name,
            summary,
            dumpFolder,
            dumpExists,
            sources);
    }

    /// <summary>Gera a explicação neutra de um evento individual para exibição na linha do tempo.</summary>
    /// <param name="e">Evento bruto.</param>
    private static string ExplainSource(CrashRawEvent e)
    {
        if (e.Id == 1001 && IsBugCheckSource(e.Provider))
        {
            var dec = DecodeStopCode(e.Message);
            if (dec.HasValue)
                return $"{dec.Value.Code} ({dec.Value.Name}): {dec.Value.Meaning}";
            return Loc.T("Registro de bugcheck (tela azul) sem código hexadecimal identificado.",
                         "Bugcheck (BSOD) record without an identified hexadecimal stop code.");
        }
        if (e.Id == 6008 && Eq(e.Provider, "EventLog"))
            return Loc.T("O desligamento anterior foi inesperado. A hora da queda pode constar na mensagem.",
                         "The previous shutdown was unexpected. The crash time may appear in the message.");
        if (e.Id == 41 && IsKernelPower(e.Provider))
            return Loc.T("Reinício sem desligamento limpo; sozinho não identifica a causa.",
                         "Restart without clean shutdown; alone it does not identify the cause.");

        var explained = EventsCollector.Explain(e.Provider, e.Id, e.Message);
        return explained.Text;
    }

    /// <summary>Constrói o resumo neutro do incidente priorizando código de parada quando houver.</summary>
    /// <param name="group">Eventos do incidente.</param>
    /// <param name="decoded">Código de parada decodificado, se houver.</param>
    private static string BuildSummary(IReadOnlyList<CrashRawEvent> group, (string Code, string Name, string Meaning)? decoded)
    {
        if (decoded.HasValue)
            return $"{decoded.Value.Code} ({decoded.Value.Name}) — {decoded.Value.Meaning}";

        bool hasKp41 = group.Any(e => e.Id == 41 && IsKernelPower(e.Provider));
        if (hasKp41)
            return Loc.T("Desligamento inesperado (Kernel-Power 41) — causa desconhecida (sem evidência adicional).",
                         "Unexpected shutdown (Kernel-Power 41) — unknown cause (no additional evidence).");

        bool hasDumpFail = group.Any(e => Eq(e.Provider, "volmgr") && e.Id == 161);
        bool hasDumpOk = group.Any(e => EventsCollector.IsSuccessfulDumpEvent(e.Provider, e.Id, e.Message));
        bool has6008 = group.Any(e => Eq(e.Provider, "EventLog") && e.Id == 6008);

        if (has6008)
            return Loc.T("Desligamento anterior inesperado — causa desconhecida (sem evidência adicional).",
                         "Previous unexpected shutdown — unknown cause (no additional evidence).");
        if (hasDumpFail)
            return Loc.T("Falha ao gerar arquivo de despejo (crash dump).",
                         "Failed to generate crash dump file.");
        if (hasDumpOk)
            return Loc.T("Arquivo de despejo (crash dump) gerado com êxito (informativo; não indica falha de disco por si só).",
                         "Crash dump file generated successfully (informational; does not indicate a disk failure by itself).");

        return Loc.T("Evento de estabilidade registrado.", "Stability event recorded.");
    }

    /// <summary>Extrai a hora estimada da queda de mensagens do EventLog 6008, ou null se ausente/ambígua.</summary>
    /// <param name="message">Mensagem do EventLog 6008.</param>
    private static DateTime? ExtractCrashTime(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return null;
        var clean = BidiMarksRegex.Replace(message, "");
        var tm = TimeRegex.Match(clean);
        if (!tm.Success) return null;

        if (!int.TryParse(tm.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var hour)
            || !int.TryParse(tm.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var minute)
            || !int.TryParse(tm.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var second))
            return null;

        var ampm = tm.Groups[4].Value;
        if (!string.IsNullOrEmpty(ampm))
        {
            if (hour < 1 || hour > 12) return null;
            bool isPm = string.Equals(ampm, "PM", StringComparison.OrdinalIgnoreCase);
            if (isPm && hour != 12) hour += 12;
            else if (!isPm && hour == 12) hour = 0;
        }
        if (hour > 23 || minute > 59 || second > 59) return null;

        int year, month, day;
        var iso = IsoDateRegex.Match(clean);
        if (iso.Success)
        {
            if (!int.TryParse(iso.Groups[1].Value, out year)
                || !int.TryParse(iso.Groups[2].Value, out month)
                || !int.TryParse(iso.Groups[3].Value, out day))
                return null;
        }
        else
        {
            var dm = SlashDateRegex.Match(clean);
            if (!dm.Success) return null;
            if (!int.TryParse(dm.Groups[1].Value, out var a)
                || !int.TryParse(dm.Groups[2].Value, out var b)
                || !int.TryParse(dm.Groups[3].Value, out year))
                return null;

            if (a > 12 && b <= 12) { day = a; month = b; }
            else if (b > 12 && a <= 12) { month = a; day = b; }
            else
            {
                bool assumePt = !string.IsNullOrEmpty(ampm) ? false
                    : PtDateHintRegex.IsMatch(clean) ? true
                    : EnDateHintRegex.IsMatch(clean) ? false
                    : Loc.IsPt;
                day = assumePt ? a : b;
                month = assumePt ? b : a;
            }
        }

        try { return new DateTime(year, month, day, hour, minute, second); }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    /// <summary>Extrai o caminho de arquivo/pasta de despejo e verifica sua existência sem ler o conteúdo.</summary>
    /// <param name="group">Eventos do incidente.</param>
    /// <param name="checkFile">Verificador de existência de arquivo.</param>
    /// <param name="checkDir">Verificador de existência de pasta.</param>
    private static (string? FolderPath, bool Exists) ResolveDumpPath(
        IReadOnlyList<CrashRawEvent> group,
        Func<string, bool> checkFile,
        Func<string, bool> checkDir)
    {
        foreach (var ev in group)
        {
            bool eligible = (ev.Id == 1001 && IsBugCheckSource(ev.Provider))
                || (ev.Id == 162 && Eq(ev.Provider, "volmgr"));
            if (!eligible || string.IsNullOrWhiteSpace(ev.Message)) continue;

            var fm = DumpFileRegex.Match(ev.Message);
            if (fm.Success)
            {
                var filePath = fm.Groups[1].Value.Trim();
                var dir = Path.GetDirectoryName(filePath);
                bool fileFound = checkFile(filePath);
                // Evita considerar C:\Windows como pasta de despejo existente quando MEMORY.DMP foi removido.
                bool exists = fileFound || (!string.IsNullOrEmpty(dir) && IsMinidumpFolder(dir) && checkDir(dir));
                return (string.IsNullOrEmpty(dir) ? filePath : dir, exists);
            }

            var dm = MinidumpDirRegex.Match(ev.Message);
            if (dm.Success)
            {
                var dir = dm.Groups[1].Value.Trim();
                return (dir, checkDir(dir));
            }
        }

        if (group.Any(e => EventsCollector.IsSuccessfulDumpEvent(e.Provider, e.Id, e.Message)))
            return (DefaultMinidumpFolder, checkDir(DefaultMinidumpFolder));

        return (null, false);
    }

    /// <summary>true quando o caminho termina com o nome da pasta Minidump.</summary>
    /// <param name="path">Caminho de pasta.</param>
    private static bool IsMinidumpFolder(string path) =>
        string.Equals(Path.GetFileName(path.TrimEnd('\\', '/')), "Minidump", StringComparison.OrdinalIgnoreCase);
}
