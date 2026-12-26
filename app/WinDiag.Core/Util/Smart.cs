using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WinDiag.Core.Util;

/// <summary>Atributo S.M.A.R.T. decodificado (bloco de 12 bytes do VendorSpecific).</summary>
/// <param name="Id">ID do atributo.</param>
/// <param name="Value">Valor normalizado atual.</param>
/// <param name="Worst">Pior valor normalizado.</param>
/// <param name="Raw">Valor bruto (48 bits).</param>
public sealed record SmartAttr(int Id, int Value, int Worst, long Raw);

/// <summary>Entrada do histórico (mesmo formato JSON da v7: Date, A5, A197, A198, A199).</summary>
public sealed class SmartHistoryEntry
{
    /// <summary>Data da leitura (dd/MM/yyyy).</summary>
    public string Date { get; set; } = "";
    /// <summary>Setores realocados (atributo 5).</summary>
    public long? A5 { get; set; }
    /// <summary>Setores pendentes (atributo 197).</summary>
    public long? A197 { get; set; }
    /// <summary>Incorrigíveis offline (atributo 198).</summary>
    public long? A198 { get; set; }
    /// <summary>Erros de CRC UDMA (atributo 199).</summary>
    public long? A199 { get; set; }
}

/// <summary>Série histórica de leituras S.M.A.R.T. de um único disco físico (formato v2).</summary>
public sealed class SmartHistorySeries
{
    /// <summary>Modelo do disco associado à série.</summary>
    public string Model { get; set; } = "";
    /// <summary>Leituras em ordem cronológica (limitadas às 60 mais recentes ao gravar).</summary>
    public List<SmartHistoryEntry> Entries { get; set; } = new();
}

/// <summary>Classificação da tendência de setores realocados entre leituras.</summary>
public enum SmartReallocTrendKind
{
    /// <summary>Sem leitura anterior utilizável para comparação.</summary>
    NoHistory,
    /// <summary>Identidade do disco incerta (serial ausente ou genérico); comparação omitida.</summary>
    UncertainIdentity,
    /// <summary>Sem aumento de setores realocados entre as leituras comparadas.</summary>
    Stable,
    /// <summary>Aumento detectado no contador de setores realocados.</summary>
    Increased
}

/// <summary>Resultado da avaliação de tendência de setores realocados de um disco.</summary>
/// <param name="Kind">Classificação da tendência.</param>
/// <param name="PreviousValue">Valor anterior do atributo 5, se houver.</param>
/// <param name="PreviousDate">Data da leitura anterior usada na comparação, se houver.</param>
/// <param name="CurrentValue">Valor atual do atributo 5, se houver.</param>
/// <param name="CurrentDate">Data da leitura atual.</param>
/// <param name="Delta">Diferença positiva entre a leitura atual e a anterior (0 nos demais casos).</param>
/// <param name="Summary">Resumo localizado da tendência.</param>
public sealed record SmartReallocTrend(
    SmartReallocTrendKind Kind,
    long? PreviousValue,
    string? PreviousDate,
    long? CurrentValue,
    string CurrentDate,
    long Delta,
    string Summary);

/// <summary>Leitura S.M.A.R.T. de uma instância WMI (um disco).</summary>
/// <param name="Instance">InstanceName da WMI (contém "Prod_modelo").</param>
/// <param name="Predict">PredictFailure informado pelo disco.</param>
/// <param name="Attrs">Atributos por ID.</param>
public sealed record SmartTable(string Instance, bool Predict, Dictionary<int, SmartAttr> Attrs);

/// <summary>Avaliação de desgaste/vida útil de SSD separando origem, escala bruta e escala normalizada.</summary>
/// <param name="Source">Origem da leitura (ex.: Windows ou ATA S.M.A.R.T.).</param>
/// <param name="Summary">Texto descritivo com os valores disponíveis e respectivas escalas.</param>
/// <param name="LifeConfirmed">true apenas quando a porcentagem de vida útil/desgaste tem interpretação confirmada.</param>
/// <param name="RemainingLifePct">Porcentagem restante quando confirmada; null caso contrário.</param>
public sealed record SmartWearAssessment(string Source, string Summary, bool LifeConfirmed, int? RemainingLifePct);

/// <summary>Decodificação do S.M.A.R.T. bruto (ATA) e histórico de leituras para detectar atributos que crescem. Fonte: WMI root\wmi (exige administrador); o histórico fica em %ProgramData%\WinDiagMaint\smart_history.json.</summary>
public static class Smart
{
    /// <summary>Opções do JSON do histórico: indentado para facilitar inspeção manual.</summary>
    private static readonly JsonSerializerOptions HistoryJson = new() { WriteIndented = true };

    /// <summary>Quantidade máxima de entradas preservadas por disco ao gravar a série histórica.</summary>
    private const int MaxSeriesEntries = 60;

    /// <summary>Seriais genéricos ou placeholders que não identificam um disco físico com segurança.</summary>
    private static readonly HashSet<string> PlaceholderSerials = new(StringComparer.OrdinalIgnoreCase)
    {
        "12345678", "NA", "NONE", "UNKNOWN", "DEFAULT", "GENERIC", "TOBEFILLEDBYOEM", "SERIAL"
    };

    /// <summary>Nomes em pt-BR dos atributos exibidos.</summary>
    public static readonly Dictionary<int, string> Names = new()
    {
        [5] = "Realocados", [9] = "Horas ligado", [12] = "Ciclos de energia", [177] = "Desgaste (SSD)",
        [187] = "Incorrigíveis reportados", [188] = "Timeout de comando", [194] = "Temperatura",
        [196] = "Eventos de realocação", [197] = "Pendentes", [198] = "Incorrigíveis offline",
        [199] = "CRC UDMA", [231] = "Vida restante (SSD)", [233] = "Média de wearout", [241] = "Total gravado (LBAs)"
    };

    /// <summary>Versão em inglês de <see cref="Names"/>.</summary>
    private static readonly Dictionary<int, string> NamesEn = new()
    {
        [5] = "Reallocated", [9] = "Power-on hours", [12] = "Power cycles", [177] = "Wear (SSD)",
        [187] = "Reported uncorrectable", [188] = "Command timeout", [194] = "Temperature",
        [196] = "Reallocation events", [197] = "Pending", [198] = "Offline uncorrectable",
        [199] = "UDMA CRC", [231] = "Remaining life (SSD)", [233] = "Wearout average", [241] = "Total written (LBAs)"
    };

    /// <summary>Atributos cujo bruto é específico do fabricante.</summary>
    public static readonly int[] VendorSpecificRaw = { 177, 231, 233, 241 };

    /// <summary>Nota exibida quando há atributos de bruto específico do fabricante.</summary>
    public const string VendorRawNote = "177/231/233/241: o valor bruto é específico do fabricante e a escala normalizada também pode variar; sem mapeamento validado para o modelo, não assuma porcentagem de vida útil.";

    /// <summary>Nota exibida (no idioma atual) quando há atributos de bruto específico do fabricante.</summary>
    public static string VendorRawNoteText => Loc.T(VendorRawNote, "177/231/233/241: both raw and normalized scales are vendor-specific; without a validated model mapping, do not assume a remaining-life percentage.");

    /// <summary>IDs ATA de desgaste/vida de SSD cuja escala varia conforme o fabricante e o modelo.</summary>
    private static readonly int[] WearAttrIds = { 231, 177, 233 };

    /// <summary>
    /// Avalia o indicador de desgaste/vida de um SSD rotulando origem e escalas (bruto e normalizado).
    /// Quando só há atributos ATA sem mapeamento validado para o modelo, mantém a vida útil como não confirmada.
    /// </summary>
    /// <param name="model">Modelo do SSD (para futura tabela de mapeamentos validados).</param>
    /// <param name="ataAttrs">Atributos ATA S.M.A.R.T. lidos (pode ser null).</param>
    /// <param name="windowsReliabilityWear">Valor <c>Wear</c> de <c>MSFT_StorageReliabilityCounter</c>, se disponível (0 a 100 = desgaste percentual).</param>
    public static SmartWearAssessment? AssessSsdWear(string? model, IReadOnlyDictionary<int, SmartAttr>? ataAttrs, long? windowsReliabilityWear)
    {
        if (windowsReliabilityWear is >= 0 and <= 100)
        {
            int wear = (int)windowsReliabilityWear.Value;
            int remaining = 100 - wear;
            var source = "Windows (MSFT_StorageReliabilityCounter)";
            var text = Loc.T(
                $"Desgaste reportado: {wear}% (restante estimado: {remaining}%) | Origem: {source}",
                $"Reported wear: {wear}% (estimated remaining: {remaining}%) | Source: {source}");
            return new SmartWearAssessment(source, text, true, remaining);
        }

        if (ataAttrs is null) return null;
        var found = new List<SmartAttr>();
        foreach (var id in WearAttrIds)
            if (ataAttrs.TryGetValue(id, out var attr)) found.Add(attr);
        if (found.Count == 0) return null;

        var parts = found.Select(a => Loc.T(
            $"ID {a.Id} ({NameOf(a.Id)}): bruto={a.Raw}, normalizado={a.Value}, pior={a.Worst}",
            $"ID {a.Id} ({NameOf(a.Id)}): raw={a.Raw}, normalized={a.Value}, worst={a.Worst}"));
        var src = "ATA S.M.A.R.T. (" + string.Join("/", found.Select(a => "ID " + a.Id)) + ")";
        var status = Loc.T("Vida útil não confirmada (sem mapeamento validado para este modelo)",
            "Remaining life unconfirmed (no validated mapping for this model)");
        return new SmartWearAssessment(src, $"{string.Join(" | ", parts)} — {status}", false, null);
    }

    /// <summary>Nome do atributo (no idioma atual) ou "outro" / "other".</summary>
    /// <param name="id">ID do atributo S.M.A.R.T.</param>
    public static string NameOf(int id) => (Loc.IsPt ? Names : NamesEn).TryGetValue(id, out var n) ? n : Loc.T("outro", "other");

    /// <summary>Valor bruto exibido: para 194 só o byte baixo (temperatura atual).</summary>
    public static long RawShown(SmartAttr a) => a.Id == 194 ? (a.Raw & 0xFF) : a.Raw;

    /// <summary>Decodifica o VendorSpecific (blocos de 12 bytes a partir do offset 2, até 362).</summary>
    public static Dictionary<int, SmartAttr> Parse(byte[]? vs)
    {
        var attrs = new Dictionary<int, SmartAttr>();
        if (vs is null) return attrs;
        // Layout ATA SMART: 2 bytes de revisão, depois até 30 blocos de 12 bytes: [0]=ID, [3]=valor normalizado, [4]=pior, [5..10]=bruto de 48 bits (little-endian). ID 0 = bloco vazio.
        for (int i = 2; i + 11 < vs.Length && i < 362; i += 12)
        {
            int id = vs[i];
            if (id == 0) continue;
            long raw = 0;
            for (int b = 5; b >= 0; b--) raw = (raw << 8) | vs[i + 5 + b];
            attrs[id] = new SmartAttr(id, vs[i + 3], vs[i + 4], raw);
        }
        return attrs;
    }

    /// <summary>Mantém só letras e dígitos, em maiúsculas (para comparar modelos).</summary>
    public static string Norm(string? s) => Regex.Replace(s ?? "", "[^A-Za-z0-9]", "").ToUpperInvariant();

    /// <summary>Extrai o "Prod_xxx" do InstanceName e compara com o modelo do disco.</summary>
    public static bool InstanceMatches(string? instance, string? model)
    {
        var m = Regex.Match(instance ?? "", @"Prod_([^\\&]+)");
        if (!m.Success) return false;
        var p = Norm(m.Groups[1].Value);
        return p.Length > 0 && Norm(model).Contains(p, StringComparison.Ordinal);
    }

    /// <summary>Normaliza um InstanceName/PNPDeviceID para comparação: maiúsculas e sem o sufixo "_N" que a WMI acrescenta à instância.</summary>
    /// <param name="s">InstanceName do MSStorageDriver ou PNPDeviceID do Win32_DiskDrive.</param>
    public static string NormInstance(string? s) => Regex.Replace((s ?? "").Trim().ToUpperInvariant(), @"_\d+$", "");

    /// <summary>
    /// Associa cada disco à sua instância de S.M.A.R.T. Primeiro pela instância do dispositivo (PNPDeviceID = InstanceName sem "_N"),
    /// marcando as instâncias já usadas; depois, pelo modelo, mas só quando a correspondência é única (um disco e uma instância livres).
    /// Se for ambígua (ex.: dois discos do mesmo modelo sem PNP), não atribui e <paramref name="ambiguous"/> fica true.
    /// </summary>
    /// <param name="disks">Discos: PNPDeviceID (pode ser nulo) e modelo.</param>
    /// <param name="instances">InstanceName de cada leitura S.M.A.R.T.</param>
    /// <param name="ambiguous">true se algum disco ficou sem atribuição por ambiguidade.</param>
    /// <returns>Para cada disco, o índice da instância ou null.</returns>
    public static int?[] MatchInstances(IReadOnlyList<(string? Pnp, string? Model)> disks, IReadOnlyList<string> instances, out bool ambiguous)
    {
        ambiguous = false;
        var result = new int?[disks.Count];
        var used = new bool[instances.Count];
        for (int d = 0; d < disks.Count; d++)
        {
            var pnp = NormInstance(disks[d].Pnp);
            if (pnp.Length == 0) continue;
            for (int i = 0; i < instances.Count; i++)
            {
                if (used[i] || NormInstance(instances[i]) != pnp) continue;
                result[d] = i; used[i] = true; break;
            }
        }
        var pending = Enumerable.Range(0, disks.Count).Where(d => result[d] is null).ToList();
        // Segunda passada (por modelo): só atribui quando há exatamente um candidato e nenhum outro disco pendente disputa a mesma instância.
        var plan = new List<(int Disk, int Inst)>();
        foreach (var d in pending)
        {
            var cands = Enumerable.Range(0, instances.Count).Where(i => !used[i] && InstanceMatches(instances[i], disks[d].Model)).ToList();
            if (cands.Count == 0) continue;
            bool rival = pending.Any(o => o != d && cands.Any(i => InstanceMatches(instances[i], disks[o].Model)));
            if (cands.Count == 1 && !rival) plan.Add((d, cands[0]));
            else ambiguous = true;
        }
        foreach (var (d, i) in plan) result[d] = i;
        return result;
    }

    /// <summary>Indica se o número de série do disco é confiável para identificar o dispositivo no histórico.</summary>
    /// <param name="serial">Número de série informado pelo Windows ou pelo disco.</param>
    public static bool IsReliableDiskSerial(string? serial)
    {
        if (string.IsNullOrWhiteSpace(serial)) return false;
        var alnum = Norm(serial);
        if (alnum.Length < 4 || alnum.All(c => c == '0')) return false;
        return !PlaceholderSerials.Contains(alnum);
    }

    /// <summary>SHA-256 do número de série (o histórico nunca guarda o serial em claro); null se vazio.</summary>
    public static string? SerialHash(string? serial)
    {
        if (string.IsNullOrWhiteSpace(serial)) return null;
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(serial.Trim()));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    /// <summary>Pasta de dados do WinDiag em %ProgramData%.</summary>
    public static string DataDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "WinDiagMaint");

    /// <summary>Caminho do histórico S.M.A.R.T.</summary>
    public static string HistoryFile => Path.Combine(DataDir, "smart_history.json");

    /// <summary>Lê o histórico. Em falha devolve o que conseguiu e informa o motivo em <paramref name="error"/>.</summary>
    public static Dictionary<string, SmartHistoryEntry> LoadHistory(out string? error, string? file = null)
    {
        error = null;
        var h = new Dictionary<string, SmartHistoryEntry>();
        var f = file ?? HistoryFile;
        try
        {
            if (!File.Exists(f)) return h;
            var bytes = File.ReadAllBytes(f);
            // O histórico da versão em PowerShell foi gravado com BOM UTF-8, que o JsonDocument rejeita; descarta o BOM.
            int skip = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
            using var doc = JsonDocument.Parse(new ReadOnlyMemory<byte>(bytes, skip, bytes.Length - skip));
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return h;
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                if (p.Value.ValueKind != JsonValueKind.Object) continue;
                h[p.Name] = ParseEntry(p.Value);
            }
        }
        catch (Exception ex)
        {
            error = ex.Message.Trim();
        }
        return h;
    }

    /// <summary>Lê o histórico em série (v2) ou o formato legado de entrada única (v1), descartando BOM UTF-8.</summary>
    /// <param name="error">Mensagem de erro caso a leitura falhe; null em sucesso.</param>
    /// <param name="file">Caminho alternativo do arquivo JSON (opcional).</param>
    public static Dictionary<string, SmartHistorySeries> LoadHistorySeries(out string? error, string? file = null)
    {
        error = null;
        var result = new Dictionary<string, SmartHistorySeries>();
        var f = file ?? HistoryFile;
        try
        {
            if (!File.Exists(f)) return result;
            var bytes = File.ReadAllBytes(f);
            int skip = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
            using var doc = JsonDocument.Parse(new ReadOnlyMemory<byte>(bytes, skip, bytes.Length - skip));
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return result;
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                if (p.Value.ValueKind != JsonValueKind.Object) continue;
                if (p.Value.TryGetProperty("Entries", out var entriesEl) && entriesEl.ValueKind == JsonValueKind.Array)
                {
                    var s = new SmartHistorySeries
                    {
                        Model = p.Value.TryGetProperty("Model", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() ?? "" : ""
                    };
                    foreach (var item in entriesEl.EnumerateArray())
                        if (item.ValueKind == JsonValueKind.Object) s.Entries.Add(ParseEntry(item));
                    result[p.Name] = s;
                }
                else if (p.Value.TryGetProperty("Date", out _) || p.Value.TryGetProperty("A5", out _)
                    || p.Value.TryGetProperty("A197", out _) || p.Value.TryGetProperty("A198", out _) || p.Value.TryGetProperty("A199", out _))
                {
                    result[p.Name] = new SmartHistorySeries { Entries = new List<SmartHistoryEntry> { ParseEntry(p.Value) } };
                }
            }
        }
        catch (Exception ex)
        {
            error = ex.Message.Trim();
        }
        return result;
    }

    /// <summary>Grava as séries históricas (v2), mantendo no máximo 60 entradas mais recentes por disco.</summary>
    /// <param name="series">Mapa hash-do-serial para série de leituras.</param>
    /// <param name="file">Caminho alternativo do arquivo JSON (opcional).</param>
    public static string? SaveHistorySeries(Dictionary<string, SmartHistorySeries> series, string? file = null)
    {
        try
        {
            var trimmed = new Dictionary<string, SmartHistorySeries>(series.Count);
            foreach (var (key, value) in series)
            {
                var entries = value.Entries.Count > MaxSeriesEntries
                    ? value.Entries.Skip(value.Entries.Count - MaxSeriesEntries).ToList()
                    : new List<SmartHistoryEntry>(value.Entries);
                trimmed[key] = new SmartHistorySeries { Model = value.Model, Entries = entries };
            }
            var f = file ?? HistoryFile;
            var dir = Path.GetDirectoryName(f);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var json = JsonSerializer.Serialize(trimmed, HistoryJson);
            File.WriteAllText(f, json, new UTF8Encoding(true));
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message.Trim();
        }
    }

    /// <summary>Avalia a tendência de setores realocados (atributo 5) comparando a leitura atual com a última anterior válida.</summary>
    /// <param name="serialHash">Hash SHA-256 de um serial confiável; null ou vazio omite a comparação.</param>
    /// <param name="currentRealloc">Valor atual do atributo 5.</param>
    /// <param name="todayDate">Data da leitura atual.</param>
    /// <param name="series">Série histórica do disco, se existir.</param>
    public static SmartReallocTrend EvaluateReallocationTrend(string? serialHash, long? currentRealloc, string todayDate, SmartHistorySeries? series)
    {
        if (string.IsNullOrWhiteSpace(serialHash))
            return new SmartReallocTrend(SmartReallocTrendKind.UncertainIdentity, null, null, currentRealloc, todayDate, 0,
                Loc.T("Identidade do disco incerta — comparação omitida.", "Disk identity uncertain — comparison omitted."));

        SmartHistoryEntry? prev = null;
        if (currentRealloc is not null && series is not null)
        {
            for (int i = series.Entries.Count - 1; i >= 0; i--)
            {
                if (series.Entries[i].A5 is not null) { prev = series.Entries[i]; break; }
            }
        }
        if (currentRealloc is null || prev is null)
            return new SmartReallocTrend(SmartReallocTrendKind.NoHistory, null, null, currentRealloc, todayDate, 0,
                Loc.T("Sem histórico anterior de realocação para comparação.", "No previous reallocation history for comparison."));

        long prevVal = prev.A5!.Value;
        long currVal = currentRealloc.Value;
        if (currVal == prevVal)
            return new SmartReallocTrend(SmartReallocTrendKind.Stable, prevVal, prev.Date, currVal, todayDate, 0,
                Loc.T($"Sem aumento entre as leituras ({prev.Date}: {prevVal} → {todayDate}: {currVal}).",
                    $"No increase between readings ({prev.Date}: {prevVal} → {todayDate}: {currVal})."));

        if (currVal > prevVal)
        {
            long delta = currVal - prevVal;
            return new SmartReallocTrend(SmartReallocTrendKind.Increased, prevVal, prev.Date, currVal, todayDate, delta,
                Loc.T($"Aumento de {delta} setor(es) realocado(s) ({prev.Date}: {prevVal} → {todayDate}: {currVal}). Faça backup e verifique com o utilitário do fabricante.",
                    $"Increase of {delta} reallocated sector(s) ({prev.Date}: {prevVal} → {todayDate}: {currVal}). Back up and check with the manufacturer's utility."));
        }

        return new SmartReallocTrend(SmartReallocTrendKind.NoHistory, prevVal, prev.Date, currVal, todayDate, 0,
            Loc.T($"Valor atual ({currVal}) menor que o anterior ({prev.Date}: {prevVal}); comparação omitida.",
                $"Current value ({currVal}) is lower than previous ({prev.Date}: {prevVal}); comparison omitted."));
    }

    /// <summary>Converte um objeto JSON em <see cref="SmartHistoryEntry"/>.</summary>
    /// <param name="e">Elemento JSON da entrada.</param>
    private static SmartHistoryEntry ParseEntry(JsonElement e) => new()
    {
        Date = e.TryGetProperty("Date", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() ?? "" : "",
        A5 = Num(e, "A5"),
        A197 = Num(e, "A197"),
        A198 = Num(e, "A198"),
        A199 = Num(e, "A199"),
    };

    /// <summary>Lê um número inteiro opcional do JSON; ausente ou de outro tipo vira null (entradas antigas/corrompidas não derrubam a leitura).</summary>
    private static long? Num(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var l)) return l;
        return null;
    }

    /// <summary>Grava o histórico (só deve ser chamado como administrador). Devolve null em sucesso ou a mensagem de erro.</summary>
    public static string? SaveHistory(Dictionary<string, SmartHistoryEntry> h, string? file = null)
    {
        try
        {
            var f = file ?? HistoryFile;
            var dir = Path.GetDirectoryName(f);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var json = JsonSerializer.Serialize(h, HistoryJson);
            File.WriteAllText(f, json, new UTF8Encoding(true));
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message.Trim();
        }
    }
}
