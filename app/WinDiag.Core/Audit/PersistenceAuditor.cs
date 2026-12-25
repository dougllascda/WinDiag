using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using WinDiag.Core.Util;

namespace WinDiag.Core.Audit;

/// <summary>
/// Auditoria somente leitura de persistência e processos ocultos: chaves Run/RunOnce/StartupApproved,
/// pastas Inicializar, tarefas agendadas não-Windows ou ocultas, serviços de terceiros (incluindo órfãos),
/// processos sem janela com verificação Authenticode, persistência WMI e redundâncias entre programas instalados.
/// </summary>
public static class PersistenceAuditor
{
    /// <summary>Base relativa das chaves <c>StartupApproved</c> no Registro.</summary>
    private const string ApprovedBase = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved";

    /// <summary>Registro bruto de inicialização antes da classificação.</summary>
    /// <param name="RegistryPath">Caminho da chave no formato <c>HKLM:\...</c> ou <c>HKCU:\...</c>.</param>
    /// <param name="Location">Rótulo da origem.</param>
    /// <param name="Name">Nome do valor ou arquivo.</param>
    /// <param name="Command">Comando registrado.</param>
    /// <param name="Enabled">true se habilitado.</param>
    /// <param name="IsRunOnce">true se veio de RunOnce.</param>
    /// <param name="PerUser">true se pertence a HKCU.</param>
    /// <param name="IsApprovedOnly">true se veio apenas de StartupApproved (sem Run/pasta correspondente).</param>
    internal sealed record RawStartupRow(string RegistryPath, string Location, string Name, string Command, bool Enabled, bool IsRunOnce, bool PerUser, bool IsApprovedOnly);

    /// <summary>Registro bruto de serviço WMI antes da classificação.</summary>
    /// <param name="Name">Nome interno do serviço.</param>
    /// <param name="DisplayName">Nome exibido.</param>
    /// <param name="StartMode">Modo de início.</param>
    /// <param name="State">Estado atual.</param>
    /// <param name="ServiceType">Tipo reportado pelo WMI.</param>
    /// <param name="PathName">Caminho completo registrado.</param>
    internal sealed record RawServiceRow(string Name, string DisplayName, string StartMode, string State, string ServiceType, string PathName);

    /// <summary>Registro bruto de programa instalado antes da classificação.</summary>
    /// <param name="Name">Nome exibido.</param>
    /// <param name="Version">Versão.</param>
    /// <param name="Publisher">Publicador.</param>
    /// <param name="InstallDate">Data de instalação.</param>
    /// <param name="UninstallString">Comando de desinstalação interativa.</param>
    /// <param name="InstallLocation">Pasta de instalação.</param>
    /// <param name="FromUserHive">true se vem de HKCU.</param>
    /// <param name="IsAppx">true se é pacote Appx/MSIX.</param>
    internal sealed record RawInstalledAppRow(string Name, string Version, string Publisher, string InstallDate, string UninstallString, string InstallLocation, bool FromUserHive, bool IsAppx);

    /// <summary>Definição de grupo de redundância entre programas instalados ou serviços residuais.</summary>
    /// <param name="GroupKey">Chave interna do grupo.</param>
    /// <param name="Pt">Rótulo em português.</param>
    /// <param name="En">Rótulo em inglês.</param>
    /// <param name="Pattern">Regex aplicada a nomes de apps/serviços.</param>
    private sealed record RedundancyDef(string GroupKey, string Pt, string En, Regex Pattern);

    /// <summary>Grupos conhecidos de softwares com função sobreposta.</summary>
    private static readonly RedundancyDef[] RedundancyGroups =
    {
        new("route", "Otimizadores de rota", "Route optimizers", new Regex(@"\b(ExitLag|GearUP|NoPing|WTFast)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)),
        new("vpn", "VPNs / redes virtuais", "VPNs / virtual networks", new Regex(@"\b(Proton\s*VPN|Radmin\s*VPN|RvControlSvc|NordVPN|ExpressVPN|Surfshark|Mullvad)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)),
        new("recorder", "Gravadores / overlays", "Recorders / overlays", new Regex(@"(NVIDIA\s*(ShadowPlay|App)|Action!|Medal|Outplayed|Overwolf)", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)),
        new("screenshot", "Captura de tela", "Screenshot tools", new Regex(@"\b(Lightshot|Gyazo|Greenshot)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)),
    };

    /// <summary>Executa a auditoria completa (100% somente leitura).</summary>
    /// <param name="isAdminOverride">Sobrescrita opcional para testes.</param>
    /// <param name="elevatedAsOtherUserOverride">Sobrescrita opcional para testes.</param>
    /// <param name="ct">Token de cancelamento.</param>
    public static AuditReport Audit(bool? isAdminOverride = null, bool? elevatedAsOtherUserOverride = null, CancellationToken ct = default)
    {
        bool isAdmin = isAdminOverride ?? Tools.ToolRunner.IsAdministrator();
        bool otherUser = elevatedAsOtherUserOverride ?? SessionUser.ElevatedAsOtherUser;
        var report = new AuditReport { IsAdmin = isAdmin, ElevatedAsOtherUser = otherUser };

        if (otherUser)
            report.Notes.Add(Loc.T(
                "O WinDiag foi aberto com outra conta de administrador: entradas por usuário (HKCU e pasta Inicializar do usuário) foram omitidas.",
                "WinDiag was opened with another administrator account: per-user entries (HKCU and user Startup folder) were skipped."));

        ct.ThrowIfCancellationRequested();
        try { CollectStartup(report, otherUser); }
        catch (Exception ex) { report.Notes.Add(Loc.T("Inicialização: ", "Startup: ") + ex.Message.Trim()); }

        ct.ThrowIfCancellationRequested();
        try { CollectTasks(report); }
        catch (Exception ex) { report.Notes.Add(Loc.T("Tarefas agendadas: ", "Scheduled tasks: ") + ex.Message.Trim()); }

        ct.ThrowIfCancellationRequested();
        try { CollectServices(report); }
        catch (Exception ex) { report.Notes.Add(Loc.T("Serviços: ", "Services: ") + ex.Message.Trim()); }

        ct.ThrowIfCancellationRequested();
        try { CollectHiddenProcesses(report, ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { report.Notes.Add(Loc.T("Processos ocultos: ", "Hidden processes: ") + ex.Message.Trim()); }

        ct.ThrowIfCancellationRequested();
        try { CollectWmiPersistence(report); }
        catch (Exception ex) { report.Notes.Add(Loc.T("Persistência WMI: ", "WMI persistence: ") + ex.Message.Trim()); }

        ct.ThrowIfCancellationRequested();
        try { CollectInstalledApps(report, otherUser); }
        catch (Exception ex) { report.Notes.Add(Loc.T("Programas instalados: ", "Installed programs: ") + ex.Message.Trim()); }

        BuildCandidates(report);
        return report;
    }

    /// <summary>Classifica entradas brutas de inicialização (órfãs, duplicadas em WOW6432Node e resíduos em StartupApproved).</summary>
    /// <param name="raw">Entradas coletadas.</param>
    /// <param name="fileExists">Verificador de existência de arquivo (injetável em testes).</param>
    internal static List<AuditStartupEntry> AnalyzeStartupEntries(IReadOnlyList<RawStartupRow> raw, Func<string, bool>? fileExists = null)
    {
        fileExists ??= File.Exists;
        var hkcuRunNames = raw
            .Where(r => !r.IsApprovedOnly && !r.IsRunOnce && r.PerUser && r.Location.Contains("Run", StringComparison.OrdinalIgnoreCase))
            .Select(r => NormalizeName(r.Name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var activeNames = raw
            .Where(r => !r.IsApprovedOnly)
            .Select(r => NormalizeName(r.Name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var list = new List<AuditStartupEntry>();
        foreach (var r in raw)
        {
            if (r.IsApprovedOnly)
            {
                bool hasActive = activeNames.Contains(NormalizeName(r.Name));
                bool isResidual = !hasActive && (CleanupSafetyGuard.IsResidualStartupApprovedName(r.Name) || CleanupSafetyGuard.MatchesResidualAppPattern(r.Name));
                bool prot = CleanupSafetyGuard.IsProtectedStartup(r.Name, "", out var protReason);
                list.Add(new AuditStartupEntry
                {
                    RegistryPath = r.RegistryPath,
                    Location = r.Location,
                    Name = r.Name,
                    Command = "",
                    Enabled = r.Enabled,
                    IsResidualApproved = isResidual,
                    PerUser = r.PerUser,
                    Protected = prot,
                    ProtectionReason = protReason,
                });
                continue;
            }

            bool isProtected = CleanupSafetyGuard.IsProtectedStartup(r.Name, r.Command, out var reason);
            var exe = CleanupSafetyGuard.TryExtractExecutablePath(r.Command);
            bool? exists = exe is not null && Regex.IsMatch(exe, @"^[A-Za-z]:\\", RegexOptions.CultureInvariant)
                ? fileExists(exe)
                : null;
            bool isOrphan = !isProtected && exists == false;
            bool isDup = !isProtected
                         && !r.IsRunOnce
                         && r.RegistryPath.Contains("WOW6432Node", StringComparison.OrdinalIgnoreCase)
                         && hkcuRunNames.Contains(NormalizeName(r.Name));

            list.Add(new AuditStartupEntry
            {
                RegistryPath = r.RegistryPath,
                Location = r.Location,
                Name = r.Name,
                Command = r.Command,
                TargetExe = exe,
                TargetExists = exists,
                Enabled = r.Enabled,
                IsRunOnce = r.IsRunOnce,
                IsOrphan = isOrphan,
                IsDuplicate = isDup,
                PerUser = r.PerUser,
                Protected = isProtected,
                ProtectionReason = reason,
            });
        }
        return list;
    }

    /// <summary>Classifica serviços brutos em terceiros ativos, drivers protegidos e órfãos com executável ausente.</summary>
    /// <param name="raw">Serviços lidos do WMI.</param>
    /// <param name="fileExists">Verificador de existência de arquivo (injetável em testes).</param>
    internal static List<AuditServiceEntry> AnalyzeServices(IReadOnlyList<RawServiceRow> raw, Func<string, bool>? fileExists = null)
    {
        fileExists ??= File.Exists;
        var list = new List<AuditServiceEntry>();
        foreach (var r in raw)
        {
            if (string.IsNullOrWhiteSpace(r.PathName)) continue;
            var expanded = Environment.ExpandEnvironmentVariables(r.PathName);
            bool isDriver = CleanupSafetyGuard.IsDriverService(expanded, r.ServiceType);
            bool isWindowsPath = CleanupSafetyGuard.IsWindowsSystemPath(expanded);
            if (isWindowsPath && !isDriver) continue;

            bool isProtected = CleanupSafetyGuard.IsProtectedService(r.Name, r.DisplayName, expanded, r.ServiceType, out var reason);
            var exe = isDriver ? null : CleanupSafetyGuard.TryExtractExecutablePath(expanded);
            bool? exists = exe is not null && Regex.IsMatch(exe, @"^[A-Za-z]:\\", RegexOptions.CultureInvariant)
                ? fileExists(exe)
                : null;
            bool isOrphan = !isDriver && !isProtected && exists == false;

            list.Add(new AuditServiceEntry
            {
                Name = r.Name,
                DisplayName = r.DisplayName,
                StartMode = r.StartMode,
                State = r.State,
                ServiceType = r.ServiceType,
                PathName = r.PathName,
                TargetExe = exe,
                TargetExists = exists,
                IsDriver = isDriver,
                IsOrphan = isOrphan,
                Protected = isProtected,
                ProtectionReason = reason,
            });
        }
        return list
            .OrderByDescending(s => s.IsOrphan)
            .ThenBy(s => s.StartMode, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Classifica programas instalados detectando proteções, redundâncias (incluindo serviços residuais) e entradas anômalas.</summary>
    /// <param name="raw">Programas instalados.</param>
    /// <param name="serviceNames">Nomes de serviços terceiros ativos/conhecidos (ex.: <c>RvControlSvc</c>).</param>
    /// <param name="systemDriveRoot">Raiz da unidade do Windows (ex.: <c>C:\</c>).</param>
    /// <param name="fileExists">Verificador de existência de arquivo (injetável em testes).</param>
    internal static List<AuditInstalledApp> AnalyzeInstalledApps(
        IReadOnlyList<RawInstalledAppRow> raw,
        IReadOnlyCollection<string>? serviceNames = null,
        string? systemDriveRoot = null,
        Func<string, bool>? fileExists = null)
    {
        fileExists ??= File.Exists;
        var sysRoot = string.IsNullOrWhiteSpace(systemDriveRoot)
            ? (Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\")
            : systemDriveRoot;
        var svcs = serviceNames ?? Array.Empty<string>();

        var groupHits = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var gd in RedundancyGroups)
        {
            var matched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var app in raw)
            {
                var m = gd.Pattern.Match(app.Name);
                if (m.Success) matched.Add(NormalizeName(m.Value));
            }
            foreach (var sn in svcs)
            {
                var m = gd.Pattern.Match(sn);
                if (m.Success) matched.Add(NormalizeName(m.Value));
            }
            groupHits[gd.GroupKey] = matched.Count;
        }

        var list = new List<AuditInstalledApp>();
        foreach (var a in raw)
        {
            bool prot = CleanupSafetyGuard.IsProtectedApp(a.Name, a.Publisher, out var protReason);
            string? redundancy = null;
            foreach (var gd in RedundancyGroups)
            {
                if (groupHits[gd.GroupKey] >= 2 && gd.Pattern.IsMatch(a.Name))
                {
                    redundancy = Loc.T(gd.Pt, gd.En);
                    break;
                }
            }

            bool suspicious = false;
            string? suspReason = null;
            if (!a.IsAppx && !prot && string.IsNullOrWhiteSpace(a.Publisher))
            {
                var unExe = CleanupSafetyGuard.TryExtractExecutablePath(a.UninstallString);
                bool nonSystemDrive = unExe is not null
                    && Regex.IsMatch(unExe, @"^[A-Za-z]:\\", RegexOptions.CultureInvariant)
                    && !unExe.StartsWith(sysRoot, StringComparison.OrdinalIgnoreCase);
                bool missingUninstaller = unExe is not null && !fileExists(unExe);
                if (nonSystemDrive)
                {
                    suspicious = true;
                    suspReason = Loc.T("Sem publicador e desinstalador fora da unidade do sistema. Verifique a origem com o antivírus.", "No publisher and uninstaller outside the system drive. Verify the origin with your antivirus.");
                }
                else if (missingUninstaller)
                {
                    suspicious = true;
                    suspReason = Loc.T("Sem publicador e desinstalador inexistente no disco.", "No publisher and uninstaller missing on disk.");
                }
            }

            list.Add(new AuditInstalledApp
            {
                Name = a.Name,
                Version = a.Version,
                Publisher = a.Publisher,
                InstallDate = a.InstallDate,
                UninstallString = a.UninstallString,
                InstallLocation = a.InstallLocation,
                FromUserHive = a.FromUserHive,
                IsAppx = a.IsAppx,
                Protected = prot,
                ProtectionReason = protReason,
                RedundancyGroup = redundancy,
                SuspiciousEntry = suspicious,
                SuspiciousReason = suspReason,
            });
        }
        return list
            .OrderByDescending(x => x.SuspiciousEntry)
            .ThenByDescending(x => x.RedundancyGroup is not null)
            .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Gera a lista de candidatos à limpeza segura a partir do relatório (todos com <c>DefaultSelected = false</c>).</summary>
    /// <param name="report">Relatório já preenchido.</param>
    private static void BuildCandidates(AuditReport report)
    {
        int seq = 0;
        string NextId(string prefix) => $"{prefix}_{++seq}";

        foreach (var st in report.Startup)
        {
            if (st.Protected) continue;
            if (!st.IsOrphan && !st.IsDuplicate && !st.IsResidualApproved) continue;
            var reason = st.IsOrphan
                ? Loc.T("Executável não existe mais no disco (entrada órfã).", "Executable no longer exists on disk (orphan entry).")
                : st.IsDuplicate
                    ? Loc.T("Entrada duplicada em WOW6432Node já gerenciada em HKCU.", "Duplicate WOW6432Node entry already managed under HKCU.")
                    : Loc.T("Resíduo em StartupApproved sem entrada correspondente ativa.", "Residual StartupApproved entry without an active counterpart.");
            report.Candidates.Add(new CleanupCandidate
            {
                Id = NextId("reg"),
                Kind = CleanupActionKind.RemoveRegistryValue,
                Reversibility = CleanupReversibility.ReversibleSnapshot,
                Title = Loc.T($"Remover registro: {st.Name}", $"Remove registry entry: {st.Name}"),
                Target = $"{st.RegistryPath}\\{st.Name}",
                Reason = reason,
                RegistryPath = st.RegistryPath,
                RegistryValueName = st.Name,
                TargetExe = st.TargetExe,
                PerUser = st.PerUser,
                DefaultSelected = false,
            });
        }

        foreach (var svc in report.Services)
        {
            if (svc.Protected || svc.IsDriver) continue;
            if (svc.IsOrphan)
            {
                report.Candidates.Add(new CleanupCandidate
                {
                    Id = NextId("svcdel"),
                    Kind = CleanupActionKind.DeleteOrphanService,
                    Reversibility = CleanupReversibility.BackupBeforeDelete,
                    Title = Loc.T($"Remover serviço órfão: {svc.Name}", $"Remove orphan service: {svc.Name}"),
                    Target = $"{svc.Name} → {svc.TargetExe ?? svc.PathName}",
                    Reason = Loc.T("Executável do serviço não existe mais no disco. Um backup .reg será salvo antes da remoção.", "Service executable no longer exists on disk. A .reg backup will be saved before removal."),
                    ServiceName = svc.Name,
                    TargetExe = svc.TargetExe,
                    DefaultSelected = false,
                });
            }
            else if (string.Equals(svc.StartMode, "Auto", StringComparison.OrdinalIgnoreCase))
            {
                report.Candidates.Add(new CleanupCandidate
                {
                    Id = NextId("svcman"),
                    Kind = CleanupActionKind.ServiceToManual,
                    Reversibility = CleanupReversibility.ReversibleSnapshot,
                    Title = Loc.T($"Passar serviço para Manual: {svc.Name}", $"Set service to Manual: {svc.Name}"),
                    Target = $"{svc.Name} ({svc.DisplayName})",
                    Reason = Loc.T("Serviço de terceiros com início Automático. Em Manual continua funcionando quando o app precisar.", "Third-party service set to Automatic. On Manual it still runs when the app needs it."),
                    ServiceName = svc.Name,
                    DefaultSelected = false,
                });
            }
        }

        foreach (var task in report.Tasks)
        {
            if (task.Protected || (!task.IsOrphan && !task.IsResidual)) continue;
            report.Candidates.Add(new CleanupCandidate
            {
                Id = NextId("task"),
                Kind = CleanupActionKind.UnregisterScheduledTask,
                Reversibility = CleanupReversibility.BackupBeforeDelete,
                Title = Loc.T($"Remover tarefa agendada: {task.TaskName}", $"Remove scheduled task: {task.TaskName}"),
                Target = task.FullPath,
                Reason = task.IsOrphan
                    ? Loc.T("Executável da tarefa não existe mais no disco. Um backup .xml será salvo antes.", "Task executable no longer exists on disk. An .xml backup will be saved first.")
                    : Loc.T("Tarefa residual de programa antigo. Um backup .xml será salvo antes.", "Residual task from an old program. An .xml backup will be saved first."),
                TaskFullPath = task.FullPath,
                TargetExe = task.TargetExe,
                DefaultSelected = false,
            });
        }

        foreach (var app in report.InstalledApps)
        {
            if (app.Protected || app.RedundancyGroup is null || string.IsNullOrWhiteSpace(app.UninstallString)) continue;
            if (app.FromUserHive && !app.IsAppx) continue;
            report.Candidates.Add(new CleanupCandidate
            {
                Id = NextId("app"),
                Kind = CleanupActionKind.LaunchInteractiveUninstall,
                Reversibility = CleanupReversibility.InteractiveExternal,
                Title = Loc.T($"Desinstalar (interativo): {app.Name}", $"Uninstall (interactive): {app.Name}"),
                Target = app.Name,
                Reason = Loc.T($"Redundância detectada ({app.RedundancyGroup}). Abre o desinstalador oficial interativo.", $"Redundancy detected ({app.RedundancyGroup}). Opens the official interactive uninstaller."),
                UninstallApp = app,
                PerUser = app.FromUserHive,
                DefaultSelected = false,
            });
        }
    }

    /// <summary>Lê chaves Run/RunOnce, pastas Inicializar e StartupApproved.</summary>
    /// <param name="report">Relatório em construção.</param>
    /// <param name="otherUser">true se elevado com outra conta de administrador.</param>
    private static void CollectStartup(AuditReport report, bool otherUser)
    {
        var raw = new List<RawStartupRow>();
        var runKeys = new List<(string Path, string Loc, bool RunOnce, bool PerUser, string? ApPath)>
        {
            (@"HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "HKLM Run", false, false, @"HKLM:\" + ApprovedBase + @"\Run"),
            (@"HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce", "HKLM RunOnce", true, false, null),
            (@"HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "HKLM Run32", false, false, @"HKLM:\" + ApprovedBase + @"\Run32"),
            (@"HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\RunOnce", "HKLM RunOnce32", true, false, null),
        };
        if (!otherUser)
        {
            runKeys.Add((@"HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "HKCU Run", false, true, @"HKCU:\" + ApprovedBase + @"\Run"));
            runKeys.Add((@"HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce", "HKCU RunOnce", true, true, null));
        }

        foreach (var rk in runKeys)
        {
            using var k = Reg.Open(rk.Path);
            if (k is null) continue;
            foreach (var name in k.GetValueNames())
            {
                if (string.IsNullOrEmpty(name)) continue;
                var cmd = k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames)?.ToString() ?? "";
                bool enabled = rk.ApPath is null || Startup.IsEnabled(Reg.Get(rk.ApPath, name) as byte[]);
                raw.Add(new RawStartupRow(rk.Path, rk.Loc, name, cmd, enabled, rk.RunOnce, rk.PerUser, false));
            }
        }

        var folders = new List<(Environment.SpecialFolder Folder, string Loc, bool PerUser, string ApPath)>
        {
            (Environment.SpecialFolder.CommonStartup, Loc.T("Pasta Inicializar (comum)", "Startup folder (common)"), false, @"HKLM:\" + ApprovedBase + @"\StartupFolder"),
        };
        if (!otherUser)
            folders.Add((Environment.SpecialFolder.Startup, Loc.T("Pasta Inicializar (usuário)", "Startup folder (user)"), true, @"HKCU:\" + ApprovedBase + @"\StartupFolder"));

        foreach (var fd in folders)
        {
            var dir = Environment.GetFolderPath(fd.Folder);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles())
            {
                if (f.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                bool enabled = Startup.IsEnabled(Reg.Get(fd.ApPath, f.Name) as byte[]);
                raw.Add(new RawStartupRow(fd.ApPath, fd.Loc, Path.GetFileNameWithoutExtension(f.Name), f.FullName, enabled, false, fd.PerUser, false));
            }
        }

        var approvedKeys = new List<(string Path, string Loc, bool PerUser)>
        {
            (@"HKLM:\" + ApprovedBase + @"\Run", "HKLM StartupApproved\\Run", false),
            (@"HKLM:\" + ApprovedBase + @"\Run32", "HKLM StartupApproved\\Run32", false),
            (@"HKLM:\" + ApprovedBase + @"\StartupFolder", "HKLM StartupApproved\\StartupFolder", false),
        };
        if (!otherUser)
        {
            approvedKeys.Add((@"HKCU:\" + ApprovedBase + @"\Run", "HKCU StartupApproved\\Run", true));
            approvedKeys.Add((@"HKCU:\" + ApprovedBase + @"\StartupFolder", "HKCU StartupApproved\\StartupFolder", true));
        }

        var presentNames = raw.Select(x => NormalizeName(x.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var ak in approvedKeys)
        {
            using var k = Reg.Open(ak.Path);
            if (k is null) continue;
            foreach (var name in k.GetValueNames())
            {
                if (string.IsNullOrEmpty(name) || presentNames.Contains(NormalizeName(name))) continue;
                bool enabled = Startup.IsEnabled(k.GetValue(name) as byte[]);
                raw.Add(new RawStartupRow(ak.Path, ak.Loc, name, "", enabled, false, ak.PerUser, true));
            }
        }

        report.Startup.AddRange(AnalyzeStartupEntries(raw));
    }

    /// <summary>Lê tarefas agendadas ativas não-Windows ou ocultas via COM <c>Schedule.Service</c>.</summary>
    /// <param name="report">Relatório em construção.</param>
    private static void CollectTasks(AuditReport report)
    {
        var type = Type.GetTypeFromProgID("Schedule.Service");
        if (type is null)
        {
            report.Notes.Add(Loc.T("Agendador de Tarefas (COM) indisponível.", "Task Scheduler (COM) unavailable."));
            return;
        }
        object? svcObj = null;
        try
        {
            svcObj = Activator.CreateInstance(type);
            if (svcObj is null) return;
            dynamic svc = svcObj;
            svc.Connect();
            dynamic root = svc.GetFolder(@"\");
            WalkTaskFolder(root, report);
        }
        finally
        {
            if (svcObj is not null && Marshal.IsComObject(svcObj))
            {
                try { Marshal.FinalReleaseComObject(svcObj); } catch { }
            }
        }
    }

    /// <summary>Percorre recursivamente uma pasta do Agendador de Tarefas COM.</summary>
    /// <param name="folder">Objeto COM <c>ITaskFolder</c>.</param>
    /// <param name="report">Relatório em construção.</param>
    private static void WalkTaskFolder(dynamic folder, AuditReport report)
    {
        string folderPath = (string)folder.Path;
        if (!folderPath.EndsWith('\\')) folderPath += "\\";

        dynamic tasks = folder.GetTasks(0);
        foreach (dynamic t in tasks)
        {
            try
            {
                int stateCode = (int)t.State;
                if (stateCode == 1) continue; // Disabled
                string name = (string)t.Name;
                string fullPath = (string)t.Path;
                dynamic def = t.Definition;
                bool hidden = (bool)def.Settings.Hidden;
                bool isWin = folderPath.StartsWith(@"\Microsoft\Windows\", StringComparison.OrdinalIgnoreCase);
                if (isWin && !hidden) continue;

                var actionParts = new List<string>();
                string? firstExe = null;
                foreach (dynamic act in def.Actions)
                {
                    try
                    {
                        if ((int)act.Type != 0) continue; // ExecAction
                        string exec = (string)(act.Path ?? "");
                        string args = (string)(act.Arguments ?? "");
                        if (firstExe is null && !string.IsNullOrWhiteSpace(exec))
                            firstExe = CleanupSafetyGuard.TryExtractExecutablePath(exec);
                        var combined = $"{exec} {args}".Trim();
                        if (combined.Length > 0) actionParts.Add(combined);
                    }
                    catch { }
                }

                bool prot = CleanupSafetyGuard.IsProtectedTask(folderPath, name, out var protReason);
                bool? exists = firstExe is not null && Regex.IsMatch(firstExe, @"^[A-Za-z]:\\", RegexOptions.CultureInvariant)
                    ? File.Exists(firstExe)
                    : null;
                bool isOrphan = !prot && exists == false;
                bool isResidual = !prot && (CleanupSafetyGuard.MatchesResidualAppPattern(name) || CleanupSafetyGuard.MatchesResidualAppPattern(folderPath));
                string state = stateCode switch
                {
                    2 => "Queued",
                    3 => "Ready",
                    4 => "Running",
                    _ => stateCode.ToString(System.Globalization.CultureInfo.InvariantCulture),
                };

                report.Tasks.Add(new AuditTaskEntry
                {
                    FullPath = fullPath,
                    TaskPath = folderPath,
                    TaskName = name,
                    State = state,
                    Hidden = hidden,
                    Actions = string.Join(" | ", actionParts),
                    TargetExe = firstExe,
                    TargetExists = exists,
                    IsOrphan = isOrphan,
                    IsResidual = isResidual,
                    Protected = prot,
                    ProtectionReason = protReason,
                });
            }
            catch { }
        }

        dynamic subs = folder.GetFolders(0);
        foreach (dynamic sub in subs)
        {
            try { WalkTaskFolder(sub, report); }
            catch { }
        }
    }

    /// <summary>Lê serviços de terceiros (e drivers não-Windows) via <c>Win32_Service</c>.</summary>
    /// <param name="report">Relatório em construção.</param>
    private static void CollectServices(AuditReport report)
    {
        var objs = Wmi.Query("SELECT Name, DisplayName, StartMode, State, ServiceType, PathName FROM Win32_Service",
            onError: m => report.Notes.Add("Win32_Service: " + m));
        var raw = new List<RawServiceRow>();
        try
        {
            foreach (var o in objs)
            {
                raw.Add(new RawServiceRow(
                    o.S("Name") ?? "",
                    o.S("DisplayName") ?? "",
                    o.S("StartMode") ?? "",
                    o.S("State") ?? "",
                    o.S("ServiceType") ?? "",
                    o.S("PathName") ?? ""));
            }
        }
        finally { Wmi.DisposeAll(objs); }
        report.Services.AddRange(AnalyzeServices(raw));
    }

    /// <summary>Coleta processos sem janela fora de <c>C:\Windows</c> com verificação Authenticode nativa.</summary>
    /// <param name="report">Relatório em construção.</param>
    /// <param name="ct">Cancelamento.</param>
    private static void CollectHiddenProcesses(AuditReport report, CancellationToken ct)
    {
        var winRoot = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\";
        var pathMap = new Dictionary<int, string>();
        var objs = Wmi.Query("SELECT ProcessId, ExecutablePath FROM Win32_Process");
        try
        {
            foreach (var o in objs)
            {
                var pid = o.L("ProcessId");
                var exe = o.S("ExecutablePath");
                if (pid is not null && !string.IsNullOrWhiteSpace(exe))
                    pathMap[(int)pid.Value] = exe;
            }
        }
        finally { Wmi.DisposeAll(objs); }

        var rows = new List<(string Name, string Path, double RamMB)>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    if (p.Id == 0 || p.MainWindowHandle != IntPtr.Zero) continue;
                    string? path = pathMap.TryGetValue(p.Id, out var wmiPath) ? wmiPath : null;
                    if (string.IsNullOrWhiteSpace(path))
                    {
                        try { path = p.MainModule?.FileName; } catch { }
                    }
                    if (string.IsNullOrWhiteSpace(path)) continue;
                    if (path.StartsWith(winRoot, StringComparison.OrdinalIgnoreCase)) continue;
                    rows.Add((p.ProcessName, path, p.WorkingSet64 / 1048576d));
                }
                catch { }
            }
        }

        var sigCache = new Dictionary<string, (SignatureStatus Status, string? Signer)>(StringComparer.OrdinalIgnoreCase);
        foreach (var grp in rows.GroupBy(r => r.Path, StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            if (!sigCache.TryGetValue(grp.Key, out var sig))
            {
                sig = Authenticode.Verify(grp.Key);
                sigCache[grp.Key] = sig;
            }
            var first = grp.First();
            report.HiddenProcesses.Add(new AuditHiddenProcess
            {
                ProcessName = first.Name,
                InstanceCount = grp.Count(),
                RamMB = Math.Round(grp.Sum(x => x.RamMB), 1),
                Signature = sig.Status,
                Signer = sig.Signer,
                ExecutablePath = grp.Key,
            });
        }
        report.HiddenProcesses.Sort((a, b) => b.RamMB.CompareTo(a.RamMB));
    }

    /// <summary>Lê bindings de persistência WMI em <c>root\subscription</c> (somente leitura).</summary>
    /// <param name="report">Relatório em construção.</param>
    private static void CollectWmiPersistence(AuditReport report)
    {
        var objs = Wmi.Query("SELECT Filter, Consumer FROM __FilterToConsumerBinding", @"root\subscription",
            onError: m => report.Notes.Add("WMI subscription: " + m));
        try
        {
            foreach (var o in objs)
            {
                var filter = o.S("Filter") ?? "";
                var consumer = o.S("Consumer") ?? "";
                if (filter.Length > 0 || consumer.Length > 0)
                    report.WmiBindings.Add(new AuditWmiBinding(filter, consumer));
            }
        }
        finally { Wmi.DisposeAll(objs); }
    }

    /// <summary>Lê programas instalados de HKLM (64/32) e HKCU (quando aplicável).</summary>
    /// <param name="report">Relatório em construção.</param>
    /// <param name="otherUser">true se elevado com outra conta de administrador.</param>
    private static void CollectInstalledApps(AuditReport report, bool otherUser)
    {
        var hives = new List<(string Path, bool FromUser)>
        {
            (@"HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", false),
            (@"HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", false),
        };
        if (!otherUser)
            hives.Add((@"HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", true));

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var raw = new List<RawInstalledAppRow>();
        foreach (var h in hives)
        {
            using var root = Reg.Open(h.Path);
            if (root is null) continue;
            foreach (var subName in root.GetSubKeyNames())
            {
                try
                {
                    using var sub = root.OpenSubKey(subName);
                    if (sub is null) continue;
                    var name = (sub.GetValue("DisplayName")?.ToString() ?? "").Trim();
                    if (name.Length == 0) continue;
                    var ver = (sub.GetValue("DisplayVersion")?.ToString() ?? "").Trim();
                    var key = $"{name}|{ver}|{h.FromUser}";
                    if (!seen.Add(key)) continue;
                    var pub = (sub.GetValue("Publisher")?.ToString() ?? "").Trim();
                    var date = (sub.GetValue("InstallDate")?.ToString() ?? "").Trim();
                    var un = (sub.GetValue("UninstallString")?.ToString() ?? "").Trim();
                    var loc = (sub.GetValue("InstallLocation")?.ToString() ?? "").Trim();
                    raw.Add(new RawInstalledAppRow(name, ver, pub, date, un, loc, h.FromUser, false));
                }
                catch { }
            }
        }

        var svcNames = report.Services.Select(s => s.Name).ToList();
        report.InstalledApps.AddRange(AnalyzeInstalledApps(raw, svcNames));
    }

    /// <summary>Normaliza nomes de itens para detecção de duplicidades e redundâncias.</summary>
    /// <param name="name">Nome original.</param>
    private static string NormalizeName(string name) =>
        Regex.Replace(name ?? "", @"[^A-Za-z0-9]+", "").ToLowerInvariant();
}
