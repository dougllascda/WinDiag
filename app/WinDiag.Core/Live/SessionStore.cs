using System.Globalization;
using System.Text;
using System.Text.Json;

namespace WinDiag.Core.Live;

/// <summary>Sessão carregada do disco com seu caminho completo.</summary>
/// <param name="Path">Caminho do arquivo JSON.</param>
/// <param name="Session">Dados da sessão.</param>
public sealed record SessionEntry(string Path, CaptureSession Session);

/// <summary>
/// Armazena sessões de desempenho em <c>%LocalAppData%\WinDiag\sessions</c>.
/// Totalmente isolado dos snapshots de desfazer (<c>%ProgramData%\WinDiagMaint\snapshots</c>).
/// </summary>
public sealed class SessionStore
{
    /// <summary>Opções de serialização (camelCase neutro e cultura invariante).</summary>
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>Pasta padrão de sessões salvas.</summary>
    public static string DefaultDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinDiag", "sessions");

    /// <summary>Pasta usada por esta instância.</summary>
    public string Dir { get; }
    /// <summary>Quantidade máxima de arquivos mantidos na rotação.</summary>
    public int MaxSessions { get; }

    /// <summary>Cria o repositório de sessões.</summary>
    public SessionStore(string? dir = null, int maxSessions = 30)
    {
        Dir = dir ?? DefaultDir;
        MaxSessions = Math.Max(1, maxSessions);
    }

    /// <summary>Serializa uma sessão em JSON estável independente de idioma.</summary>
    public static string Serialize(CaptureSession session) => JsonSerializer.Serialize(session, JsonOpts);

    /// <summary>Desserializa e valida a versão de esquema de uma sessão JSON.</summary>
    public static CaptureSession Deserialize(string json)
    {
        var session = JsonSerializer.Deserialize<CaptureSession>(json, JsonOpts)
            ?? throw new InvalidDataException(Loc.T("Arquivo de sessão inválido ou vazio.", "Invalid or empty session file."));
        if (session.SchemaVersion != 1)
            throw new NotSupportedException(Loc.T(
                $"Versão de sessão incompatível ({session.SchemaVersion}). Esta versão aceita schemaVersion = 1.",
                $"Incompatible session version ({session.SchemaVersion}). This version supports schemaVersion = 1."));
        session.Markers ??= new List<CaptureMarker>();
        session.Samples ??= new List<CaptureSample>();
        return session;
    }

    /// <summary>Grava a sessão em disco, aplica rotação e devolve o caminho salvo.</summary>
    public string Save(CaptureSession session)
    {
        Directory.CreateDirectory(Dir);
        var stamp = session.StartedAtUtc.ToUniversalTime().ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        var id8 = (session.SessionId.Length >= 8 ? session.SessionId[..8] : session.SessionId).Replace("-", "", StringComparison.Ordinal);
        var path = Path.Combine(Dir, $"session_{stamp}_{id8}.json");
        File.WriteAllText(path, Serialize(session), new UTF8Encoding(false));
        Rotate();
        return path;
    }

    /// <summary>Carrega uma sessão de um arquivo específico.</summary>
    public static CaptureSession Load(string path) => Deserialize(File.ReadAllText(path, Encoding.UTF8));

    /// <summary>Lista as sessões salvas da mais recente para a mais antiga, ignorando arquivos corrompidos.</summary>
    public List<SessionEntry> List(string? profile = null)
    {
        var list = new List<SessionEntry>();
        if (!Directory.Exists(Dir)) return list;
        foreach (var file in Directory.GetFiles(Dir, "session_*.json").OrderByDescending(Path.GetFileName, StringComparer.Ordinal))
        {
            try
            {
                var s = Load(file);
                if (profile is null || string.Equals(s.Profile, profile, StringComparison.OrdinalIgnoreCase))
                    list.Add(new SessionEntry(file, s));
            }
            catch { }
        }
        return list;
    }

    /// <summary>Remove um arquivo de sessão específico dentro da pasta configurada.</summary>
    public bool Delete(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            var root = Path.GetFullPath(Dir).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(full)) return false;
            File.Delete(full);
            return true;
        }
        catch { return false; }
    }

    /// <summary>Apaga apenas os arquivos de sessão desta pasta (não afeta snapshots de desfazer).</summary>
    public int ClearAll()
    {
        if (!Directory.Exists(Dir)) return 0;
        int deleted = 0;
        foreach (var file in Directory.GetFiles(Dir, "session_*.json"))
        {
            try { File.Delete(file); deleted++; } catch { }
        }
        return deleted;
    }

    /// <summary>Remove arquivos mais antigos além de <see cref="MaxSessions"/>.</summary>
    private void Rotate()
    {
        foreach (var old in Directory.GetFiles(Dir, "session_*.json").OrderByDescending(Path.GetFileName, StringComparer.Ordinal).Skip(MaxSessions))
        {
            try { File.Delete(old); } catch { }
        }
    }
}
