using System.Text.RegularExpressions;

namespace WinDiag.Core.Audit;

/// <summary>
/// Trava imutável de segurança para auditoria e limpeza: impede desinstalar, desabilitar ou excluir
/// drivers, runtimes essenciais, SDKs, antivírus, serviços do Windows, drivers kernel/FS e tarefas do sistema.
/// </summary>
public static class CleanupSafetyGuard
{
    /// <summary>Programas protegidos (drivers, runtimes, SDKs, WebView2 e antivírus).</summary>
    private static readonly Regex ProtectedAppRegex = new(
        @"NVIDIA.*(Driver|PhysX|Audio|HD Audio|Virtual Audio|Install Application|App)|Intel\(R\)|Realtek|AMD.*(Driver|Chipset|Software)|Radeon|Chipset|Management Engine|Visual C\+\+|\.NET|WebView2|Windows Software Development Kit|Kaspersky|Microsoft Defender|Windows Defender|SecurityHealth|Bitdefender|Malwarebytes|ESET|CrowdStrike|SentinelOne",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Serviços do Windows e de segurança que nunca podem ser alterados ou removidos.</summary>
    private static readonly HashSet<string> ProtectedServices = new(StringComparer.OrdinalIgnoreCase)
    {
        "WinDefend", "MDCoreSvc", "Sense", "WdNisSvc", "SecurityHealthService",
        "mpssvc", "BFE", "EventLog", "RpcSs", "Dhcp", "Dnscache", "Spooler", "wuauserv", "TrustedInstaller",
    };

    /// <summary>Prefixos de serviços de segurança, NVIDIA e GameInput protegidos.</summary>
    private static readonly Regex ProtectedServicePrefixRegex = new(
        @"^(AVP|klvssbridge|klif|klhk|kavfs|WdFilter|WdBoot|WinDefend|MDCoreSvc|Sense|WdNisSvc|NvContainer|GameInput)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Entradas de inicialização protegidas.</summary>
    private static readonly Regex ProtectedStartupRegex = new(
        @"^(SecurityHealth|RtkAudUService|RtkNGUI|IgfxTray|NvBackend|NvCplDaemon|WindowsDefender)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Padrões de resíduos em StartupApproved gerados por instaladores/telemetria.</summary>
    private static readonly Regex ResidualApprovedRegex = new(
        @"^(AF_counter_|AF_uuid_)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Padrões de aplicativos antigos frequentemente deixados como resíduo.</summary>
    private static readonly Regex ResidualAppRegex = new(
        @"BitTorrent|BlueStacks|Glary|Movavi|BS\.?Player|AdobeGC|Adobe Genuine|Futuremark|PnkBstr|PunkBuster|Miniconda|HOOPSON|HP Deskjet",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Extrai o primeiro caminho absoluto <c>.exe</c> de uma linha de comando, mesmo quando o arquivo não existe mais.</summary>
    private static readonly Regex UnquotedExeRegex = new(
        @"^([A-Za-z]:\\[^<>|""?*]+?\.exe)(?:\s|$)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Detecta se uma linha de comando ou <c>PathName</c> aponta para driver kernel/sistema de arquivos.</summary>
    /// <param name="pathName">Linha de comando ou caminho do serviço.</param>
    /// <param name="serviceType">Campo <c>ServiceType</c> do WMI (pode ser vazio).</param>
    public static bool IsDriverService(string? pathName, string? serviceType)
    {
        if (!string.IsNullOrWhiteSpace(serviceType)
            && (serviceType.Contains("Kernel", StringComparison.OrdinalIgnoreCase)
                || serviceType.Contains("File System", StringComparison.OrdinalIgnoreCase)))
            return true;

        if (string.IsNullOrWhiteSpace(pathName)) return false;
        var p = pathName.Trim().Trim('"');
        return p.StartsWith(@"\??\", StringComparison.Ordinal)
               || p.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase)
               || p.Contains(@"\System32\drivers\", StringComparison.OrdinalIgnoreCase)
               || Regex.IsMatch(p, @"\.sys(\s|$|"")", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    /// <summary>Verifica se um programa instalado é protegido e não pode ser desinstalado pela limpeza segura.</summary>
    /// <param name="name">Nome do programa (<c>DisplayName</c>).</param>
    /// <param name="publisher">Publicador.</param>
    /// <param name="reason">Motivo da proteção, quando retornar true.</param>
    public static bool IsProtectedApp(string? name, string? publisher, out string? reason)
    {
        var n = name ?? "";
        var p = publisher ?? "";
        if (ProtectedAppRegex.IsMatch(n))
        {
            reason = Loc.T("Driver, runtime essencial ou componente de segurança protegido.", "Protected driver, essential runtime or security component.");
            return true;
        }
        if (Regex.IsMatch(p, @"^(Kaspersky|Intel\(R\) Corporation|Intel Corporation|Realtek|Realtek Semiconductor)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            && Regex.IsMatch(n, @"driver|chipset|engine|audio|ethernet|wireless|bluetooth|kaspersky", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
        {
            reason = Loc.T("Driver ou componente de segurança do fabricante protegido.", "Protected vendor driver or security component.");
            return true;
        }
        reason = null;
        return false;
    }

    /// <summary>Verifica se um serviço é protegido (sistema, driver kernel/FS ou segurança/antivírus).</summary>
    /// <param name="name">Nome interno do serviço.</param>
    /// <param name="displayName">Nome amigável do serviço.</param>
    /// <param name="pathName">Linha de comando do serviço.</param>
    /// <param name="serviceType">Tipo reportado pelo WMI.</param>
    /// <param name="reason">Motivo da proteção, quando retornar true.</param>
    public static bool IsProtectedService(string? name, string? displayName, string? pathName, string? serviceType, out string? reason)
    {
        if (IsDriverService(pathName, serviceType))
        {
            reason = Loc.T("Driver de kernel ou sistema de arquivos protegido.", "Protected kernel or file-system driver.");
            return true;
        }
        var n = (name ?? "").Trim();
        var d = (displayName ?? "").Trim();
        if (ProtectedServices.Contains(n) || ProtectedServicePrefixRegex.IsMatch(n))
        {
            reason = Loc.T("Serviço essencial do Windows ou de segurança.", "Essential Windows or security service.");
            return true;
        }
        if (Regex.IsMatch(d, @"Kaspersky|Windows Defender|Microsoft Defender|Realtek|Intel\(R\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
        {
            reason = Loc.T("Serviço de driver ou segurança protegido.", "Protected driver or security service.");
            return true;
        }
        var p = Environment.ExpandEnvironmentVariables(pathName ?? "");
        if (IsWindowsSystemPath(p))
        {
            reason = Loc.T("Serviço interno do Windows (System32/svchost).", "Built-in Windows service (System32/svchost).");
            return true;
        }
        reason = null;
        return false;
    }

    /// <summary>Verifica se uma tarefa agendada pertence ao Windows/Defender e deve permanecer protegida.</summary>
    /// <param name="taskPath">Caminho da pasta da tarefa.</param>
    /// <param name="taskName">Nome da tarefa.</param>
    /// <param name="reason">Motivo da proteção, quando retornar true.</param>
    public static bool IsProtectedTask(string? taskPath, string? taskName, out string? reason)
    {
        var path = (taskPath ?? "").Trim();
        var name = (taskName ?? "").Trim();
        if (path.StartsWith(@"\Microsoft\Windows\", StringComparison.OrdinalIgnoreCase)
            || path.Equals(@"\Microsoft\Windows", StringComparison.OrdinalIgnoreCase)
            || path.Contains(@"\Microsoft\Windows Defender", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Windows Defender", StringComparison.OrdinalIgnoreCase))
        {
            reason = Loc.T("Tarefa interna do Windows protegida.", "Protected built-in Windows task.");
            return true;
        }
        reason = null;
        return false;
    }

    /// <summary>Verifica se uma entrada de inicialização é protegida.</summary>
    /// <param name="name">Nome da entrada.</param>
    /// <param name="command">Comando associado.</param>
    /// <param name="reason">Motivo da proteção, quando retornar true.</param>
    public static bool IsProtectedStartup(string? name, string? command, out string? reason)
    {
        if (ProtectedStartupRegex.IsMatch(name ?? ""))
        {
            reason = Loc.T("Entrada de driver ou segurança protegida.", "Protected driver or security startup entry.");
            return true;
        }
        var cmd = Environment.ExpandEnvironmentVariables(command ?? "");
        if (IsWindowsSystemPath(cmd))
        {
            reason = Loc.T("Executável interno do Windows protegido.", "Protected built-in Windows executable.");
            return true;
        }
        reason = null;
        return false;
    }

    /// <summary>true se o texto representa um caminho dentro de System32/SysWOW64/servicing ou svchost.</summary>
    /// <param name="path">Caminho ou linha de comando expandida.</param>
    public static bool IsWindowsSystemPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        return Regex.IsMatch(path, @"\\Windows\\(System32|SysWOW64|servicing)\\|svchost\.exe", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    /// <summary>
    /// Extrai o caminho de executável local (<c>.exe</c>) de uma linha de comando com ou sem aspas,
    /// mesmo quando o arquivo não existe mais no disco (necessário para detectar órfãos).
    /// Retorna null para drivers kernel/FS (<c>\??\</c>, <c>\SystemRoot\</c>, <c>.sys</c>).
    /// </summary>
    /// <param name="commandLine">Linha de comando bruta do Registro, serviço ou tarefa.</param>
    public static string? TryExtractExecutablePath(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine)) return null;
        if (IsDriverService(commandLine, null)) return null;
        var text = Environment.ExpandEnvironmentVariables(commandLine.Trim());
        if (text.Length == 0) return null;

        if (text[0] == '"')
        {
            int end = text.IndexOf('"', 1);
            var quoted = (end > 1 ? text[1..end] : text[1..]).Trim();
            if (quoted.EndsWith(".sys", StringComparison.OrdinalIgnoreCase)) return null;
            return quoted.Length > 0 ? quoted : null;
        }

        var m = UnquotedExeRegex.Match(text);
        if (m.Success) return m.Groups[1].Value.Trim();

        int sp = text.AsSpan().IndexOfAny(' ', '\t');
        var first = (sp < 0 ? text : text[..sp]).Trim();
        if (first.Length > 0 && Regex.IsMatch(first, @"^[A-Za-z]:\\", RegexOptions.CultureInvariant) && !first.EndsWith(".sys", StringComparison.OrdinalIgnoreCase))
            return first;
        return null;
    }

    /// <summary>true se o nome de valor em <c>StartupApproved</c> casa resíduos conhecidos (ex.: <c>AF_counter_*</c>).</summary>
    /// <param name="name">Nome do valor em <c>StartupApproved</c>.</param>
    public static bool IsResidualStartupApprovedName(string name) =>
        ResidualApprovedRegex.IsMatch(name ?? "");

    /// <summary>true se o texto contém padrão de aplicativo antigo frequentemente deixado como resíduo.</summary>
    /// <param name="text">Nome ou caminho avaliado.</param>
    public static bool MatchesResidualAppPattern(string? text) =>
        !string.IsNullOrWhiteSpace(text) && ResidualAppRegex.IsMatch(text);
}
