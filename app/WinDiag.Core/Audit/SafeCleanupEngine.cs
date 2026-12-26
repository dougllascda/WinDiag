using System.Text;
using System.Text.RegularExpressions;
using WinDiag.Core.Fixes;
using WinDiag.Core.Model;
using WinDiag.Core.Util;
using WinDiag.Core.Work;

namespace WinDiag.Core.Audit;

/// <summary>
/// Motor de limpeza segura com simulação obrigatória (Dry-Run), travas imutáveis (<see cref="CleanupSafetyGuard"/>),
/// snapshots reversíveis no <see cref="SnapshotStore"/> (Nível 1), backups .reg/.xml antes de excluir (Nível 2)
/// e delegação interativa ao <see cref="Uninstaller"/> oficial (Nível 3).
/// </summary>
public sealed class SafeCleanupEngine
{
    /// <summary>Repositório de snapshots e <c>changes.log</c>.</summary>
    public SnapshotStore Store { get; }
    /// <summary>Pasta de backups pré-exclusão (.reg e .xml).</summary>
    public string BackupDir => Path.Combine(Store.DataDir, "backups");

    /// <summary>Cria o motor usando o <see cref="SnapshotStore"/> informado (ou o padrão em %ProgramData%).</summary>
    /// <param name="store">Repositório de snapshots.</param>
    public SafeCleanupEngine(SnapshotStore? store = null)
    {
        Store = store ?? new SnapshotStore();
    }

    /// <summary>Constrói o plano de simulação (Dry-Run) revalidando travas de segurança e permissões em cada item.</summary>
    /// <param name="selected">Candidatos marcados pelo usuário.</param>
    /// <param name="isAdmin">true se o processo roda como administrador.</param>
    /// <param name="elevatedAsOtherUser">true se foi elevado com outra conta de administrador.</param>
    public CleanupPlan BuildPreview(IEnumerable<CleanupCandidate> selected, bool isAdmin, bool elevatedAsOtherUser)
    {
        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        var items = new List<CleanupPlanItem>();
        foreach (var c in selected)
        {
            string? block = ValidateCandidate(c, isAdmin, elevatedAsOtherUser);
            string? backup = c.Kind switch
            {
                CleanupActionKind.DeleteOrphanService => Path.Combine(BackupDir, $"svc_{SafeFileName(c.ServiceName)}_{stamp}.reg"),
                CleanupActionKind.UnregisterScheduledTask => Path.Combine(BackupDir, $"task_{SafeFileName(c.TaskFullPath)}_{stamp}.xml"),
                _ => null,
            };
            string preview = c.Kind switch
            {
                CleanupActionKind.ServiceToManual => $"sc stop \"{c.ServiceName}\" && sc config \"{c.ServiceName}\" start= demand",
                CleanupActionKind.RemoveRegistryValue => $"reg delete \"{c.RegistryPath}\" /v \"{c.RegistryValueName}\"",
                CleanupActionKind.DeleteOrphanService => $"reg export \"HKLM\\SYSTEM\\CurrentControlSet\\Services\\{c.ServiceName}\" \"{backup}\" /y && sc delete \"{c.ServiceName}\"",
                CleanupActionKind.UnregisterScheduledTask => $"schtasks /Query /TN \"{c.TaskFullPath}\" /XML > \"{backup}\" && schtasks /Delete /TN \"{c.TaskFullPath}\" /F",
                CleanupActionKind.LaunchInteractiveUninstall => Loc.T($"Abrir desinstalador oficial interativo: {c.UninstallApp?.Name ?? c.Target}", $"Open official interactive uninstaller: {c.UninstallApp?.Name ?? c.Target}"),
                _ => c.Target,
            };
            string simplePreview = c.Kind switch
            {
                CleanupActionKind.ServiceToManual => Loc.T($"Vai passar o serviço {c.ServiceName} para Manual (reversível).", $"Will set service {c.ServiceName} to Manual (reversible)."),
                CleanupActionKind.RemoveRegistryValue => Loc.T($"Vai remover a entrada de inicialização {c.RegistryValueName} (reversível).", $"Will remove startup entry {c.RegistryValueName} (reversible)."),
                CleanupActionKind.DeleteOrphanService => Loc.T($"Vai remover o serviço {c.ServiceName} depois de salvar um backup .reg.", $"Will remove service {c.ServiceName} after saving a .reg backup."),
                CleanupActionKind.UnregisterScheduledTask => Loc.T($"Vai remover a tarefa agendada {c.TaskFullPath} depois de salvar um backup .xml.", $"Will remove scheduled task {c.TaskFullPath} after saving an .xml backup."),
                CleanupActionKind.LaunchInteractiveUninstall => Loc.T($"Vai abrir o desinstalador oficial de {c.UninstallApp?.Name ?? c.Target}.", $"Will open the official uninstaller for {c.UninstallApp?.Name ?? c.Target}."),
                _ => c.Title,
            };
            items.Add(new CleanupPlanItem
            {
                Candidate = c,
                Allowed = block is null,
                BlockReason = block,
                ActionPreview = preview,
                SimplePreview = simplePreview,
                BackupPath = backup,
            });
        }
        return new CleanupPlan { Items = items };
    }

    /// <summary>Executa (ou simula) um plano gerado por <see cref="BuildPreview"/>.</summary>
    /// <param name="plan">Plano a executar.</param>
    /// <param name="dryRun">true para apenas simular sem alterar nada.</param>
    /// <param name="log">Receptor de progresso opcional.</param>
    /// <param name="ct">Token de cancelamento.</param>
    public Task<OpResult> ExecuteAsync(CleanupPlan plan, bool dryRun, IProgress<string>? log, CancellationToken ct)
        => Task.Run(() =>
        {
            var r = new OpResult();
            string sim = Loc.T("[simulação] ", "[simulation] ");
            void Say(string msg)
            {
                r.Messages.Add(msg);
                log?.Report(msg);
            }

            foreach (var item in plan.Items)
            {
                ct.ThrowIfCancellationRequested();
                var c = item.Candidate;
                if (!item.Allowed)
                {
                    Say(Loc.T($"[BLOQUEADO] {c.Title}: {item.BlockReason}", $"[BLOCKED] {c.Title}: {item.BlockReason}"));
                    continue;
                }

                if (dryRun)
                {
                    Say($"{sim}{c.Title} → {item.ActionPreview}");
                    continue;
                }

                try
                {
                    switch (c.Kind)
                    {
                        case CleanupActionKind.ServiceToManual:
                            ApplyServiceToManual(c, r, Say);
                            break;
                        case CleanupActionKind.RemoveRegistryValue:
                            ApplyRemoveRegistryValue(c, r, Say);
                            break;
                        case CleanupActionKind.DeleteOrphanService:
                            ApplyDeleteOrphanService(c, item.BackupPath!, Say);
                            break;
                        case CleanupActionKind.UnregisterScheduledTask:
                            ApplyUnregisterTask(c, item.BackupPath!, Say);
                            break;
                        case CleanupActionKind.LaunchInteractiveUninstall:
                            ApplyInteractiveUninstall(c, r, Say);
                            break;
                    }
                }
                catch (Exception ex)
                {
                    r.Ok = false;
                    var err = Loc.T($"[ERRO] {c.Title}: {ex.Message}", $"[ERROR] {c.Title}: {ex.Message}");
                    r.Error ??= ex.Message;
                    Say(err);
                    Store.Log($"AUDIT_CLEANUP ERROR: {c.Title} - {ex.Message}");
                }
            }
            return r;
        }, CancellationToken.None);

    /// <summary>Revalida travas imutáveis e permissões para um candidato.</summary>
    /// <param name="c">Candidato.</param>
    /// <param name="isAdmin">true se administrador.</param>
    /// <param name="elevatedAsOtherUser">true se elevado com outra conta de administrador.</param>
    private static string? ValidateCandidate(CleanupCandidate c, bool isAdmin, bool elevatedAsOtherUser)
    {
        if (c.Protected)
            return c.ProtectionReason ?? Loc.T("Item protegido pela trava de segurança.", "Item protected by the safety guard.");
        if (c.PerUser && elevatedAsOtherUser)
            return FixEngine.OtherUserReason;

        switch (c.Kind)
        {
            case CleanupActionKind.ServiceToManual:
            case CleanupActionKind.DeleteOrphanService:
                if (!isAdmin) return Loc.T("Exige executar o WinDiag como administrador.", "Requires running WinDiag as administrator.");
                if (string.IsNullOrWhiteSpace(c.ServiceName)) return Loc.T("Nome do serviço vazio.", "Empty service name.");
                if (CleanupSafetyGuard.IsProtectedService(c.ServiceName, "", c.TargetExe, null, out var svcReason))
                    return svcReason;
                break;

            case CleanupActionKind.RemoveRegistryValue:
                if (string.IsNullOrWhiteSpace(c.RegistryPath) || string.IsNullOrWhiteSpace(c.RegistryValueName))
                    return Loc.T("Caminho de registro incompleto.", "Incomplete registry path.");
                bool isHklm = c.RegistryPath.StartsWith("HKLM", StringComparison.OrdinalIgnoreCase);
                if (isHklm && !isAdmin) return Loc.T("Exige executar o WinDiag como administrador.", "Requires running WinDiag as administrator.");
                if (CleanupSafetyGuard.IsProtectedStartup(c.RegistryValueName, c.TargetExe, out var regReason))
                    return regReason;
                break;

            case CleanupActionKind.UnregisterScheduledTask:
                if (!isAdmin) return Loc.T("Exige executar o WinDiag como administrador.", "Requires running WinDiag as administrator.");
                if (string.IsNullOrWhiteSpace(c.TaskFullPath)) return Loc.T("Caminho da tarefa vazio.", "Empty task path.");
                if (CleanupSafetyGuard.IsProtectedTask(Path.GetDirectoryName(c.TaskFullPath), Path.GetFileName(c.TaskFullPath), out var taskReason))
                    return taskReason;
                break;

            case CleanupActionKind.LaunchInteractiveUninstall:
                if (c.UninstallApp is null) return Loc.T("Programa inválido.", "Invalid program.");
                if (CleanupSafetyGuard.IsProtectedApp(c.UninstallApp.Name, c.UninstallApp.Publisher, out var appReason))
                    return appReason;
                if (c.UninstallApp.FromUserHive && !c.UninstallApp.IsAppx)
                    return Loc.T("Instalado apenas para o usuário atual; remova por Configurações > Aplicativos.", "Installed for the current user only; remove via Settings > Apps.");
                break;
        }
        return null;
    }

    /// <summary>Passa um serviço de terceiros para Manual salvando <see cref="SvcState"/> em snapshot reversível.</summary>
    /// <param name="c">Candidato.</param>
    /// <param name="r">Resultado acumulado.</param>
    /// <param name="say">Callback de log.</param>
    private void ApplyServiceToManual(CleanupCandidate c, OpResult r, Action<string> say)
    {
        var name = c.ServiceName!;
        var regPath = @"HKLM:\SYSTEM\CurrentControlSet\Services\" + name;
        bool running = Proc.Run(Proc.Sys32("sc.exe"), $"query \"{name}\"", 8000).StdOut.Contains("RUNNING", StringComparison.OrdinalIgnoreCase);
        var state = new FixState
        {
            Svc =
            {
                new SvcState
                {
                    Name = name,
                    Running = running,
                    Start = Reg.State(regPath, "Start"),
                    Delayed = Reg.State(regPath, "DelayedAutostart"),
                },
            },
        };
        var snapPath = Store.Save(new Snapshot
        {
            Version = AppInfo.Version,
            Fixes =
            {
                new SnapshotFix
                {
                    Id = "AUDIT_SVC_" + name,
                    Name = c.Title,
                    Reversible = true,
                    Action = SnapshotActions.Apply,
                    State = state,
                },
            },
        });
        r.SnapshotPath = snapPath;

        if (running) _ = Proc.Run(Proc.Sys32("sc.exe"), $"stop \"{name}\"", 20000);
        var cfg = Proc.Run(Proc.Sys32("sc.exe"), $"config \"{name}\" start= demand", 15000);
        if (!cfg.Ok) throw new InvalidOperationException((cfg.StdOut + " " + cfg.StdErr).Trim());
        Store.Log($"AUDIT_CLEANUP: serviço {name} alterado para Manual (snapshot: {snapPath})");
        say(Loc.T($"[OK] Serviço {name} alterado para Manual (reversível no Histórico de snapshots).", $"[OK] Service {name} set to Manual (reversible in Snapshot history)."));
    }

    /// <summary>Remove uma entrada do Registro salvando <see cref="RegState"/> em snapshot reversível.</summary>
    /// <param name="c">Candidato.</param>
    /// <param name="r">Resultado acumulado.</param>
    /// <param name="say">Callback de log.</param>
    private void ApplyRemoveRegistryValue(CleanupCandidate c, OpResult r, Action<string> say)
    {
        var path = c.RegistryPath!;
        var name = c.RegistryValueName!;
        var prev = Reg.State(path, name);
        if (!prev.Exists)
        {
            say(Loc.T($"[IGNORADO] Valor já ausente: {path}\\{name}", $"[SKIPPED] Value already missing: {path}\\{name}"));
            return;
        }
        var snapPath = Store.Save(new Snapshot
        {
            Version = AppInfo.Version,
            Fixes =
            {
                new SnapshotFix
                {
                    Id = "AUDIT_REG_" + SafeFileName(name),
                    Name = c.Title,
                    Reversible = true,
                    Action = SnapshotActions.Apply,
                    State = new FixState { Reg = { prev } },
                },
            },
        });
        r.SnapshotPath = snapPath;
        Reg.Delete(path, name);
        Store.Log($"AUDIT_CLEANUP: removido valor {path}\\{name} (snapshot: {snapPath})");
        say(Loc.T($"[OK] Removido {path}\\{name} (reversível no Histórico de snapshots).", $"[OK] Removed {path}\\{name} (reversible in Snapshot history)."));
    }

    /// <summary>Exporta backup .reg e exclui um serviço Win32 órfão após revalidar que o executável não existe.</summary>
    /// <param name="c">Candidato.</param>
    /// <param name="backupPath">Caminho do backup .reg.</param>
    /// <param name="say">Callback de log.</param>
    private void ApplyDeleteOrphanService(CleanupCandidate c, string backupPath, Action<string> say)
    {
        var name = c.ServiceName!;
        if (!string.IsNullOrWhiteSpace(c.TargetExe) && File.Exists(c.TargetExe))
            throw new InvalidOperationException(Loc.T("O executável do serviço voltou a existir; remoção cancelada por segurança.", "The service executable now exists on disk; removal cancelled for safety."));

        Directory.CreateDirectory(BackupDir);
        var exp = Proc.Run(Proc.Sys32("reg.exe"), $"export \"HKLM\\SYSTEM\\CurrentControlSet\\Services\\{name}\" \"{backupPath}\" /y", 15000);
        if (!exp.Ok || !File.Exists(backupPath))
            throw new InvalidOperationException(Loc.T("Falha ao criar backup .reg antes de remover o serviço.", "Failed to create .reg backup before removing the service."));

        _ = Proc.Run(Proc.Sys32("sc.exe"), $"stop \"{name}\"", 10000);
        var del = Proc.Run(Proc.Sys32("sc.exe"), $"delete \"{name}\"", 15000);
        if (!del.Ok) throw new InvalidOperationException((del.StdOut + " " + del.StdErr).Trim());
        Store.Log($"AUDIT_CLEANUP: serviço órfão {name} removido (backup: {backupPath})");
        say(Loc.T($"[OK] Serviço órfão {name} removido. Backup salvo em {backupPath}", $"[OK] Orphan service {name} removed. Backup saved at {backupPath}"));
    }

    /// <summary>Exporta backup .xml e remove uma tarefa agendada órfã ou residual.</summary>
    /// <param name="c">Candidato.</param>
    /// <param name="backupPath">Caminho do backup .xml.</param>
    /// <param name="say">Callback de log.</param>
    private void ApplyUnregisterTask(CleanupCandidate c, string backupPath, Action<string> say)
    {
        var fullPath = c.TaskFullPath!;
        Directory.CreateDirectory(BackupDir);
        var q = Proc.Run(Proc.Sys32("schtasks.exe"), $"/Query /TN \"{fullPath}\" /XML", 15000);
        if (!q.Ok || string.IsNullOrWhiteSpace(q.StdOut))
            throw new InvalidOperationException(Loc.T("Falha ao exportar backup .xml da tarefa antes de remover.", "Failed to export task .xml backup before removal."));
        File.WriteAllText(backupPath, q.StdOut, new UTF8Encoding(false));

        var del = Proc.Run(Proc.Sys32("schtasks.exe"), $"/Delete /TN \"{fullPath}\" /F", 15000);
        if (!del.Ok) throw new InvalidOperationException((del.StdOut + " " + del.StdErr).Trim());
        Store.Log($"AUDIT_CLEANUP: tarefa {fullPath} removida (backup: {backupPath})");
        say(Loc.T($"[OK] Tarefa {fullPath} removida. Backup salvo em {backupPath}", $"[OK] Task {fullPath} removed. Backup saved at {backupPath}"));
    }

    /// <summary>Abre o desinstalador oficial interativo de um programa redundante.</summary>
    /// <param name="c">Candidato.</param>
    /// <param name="r">Resultado acumulado.</param>
    /// <param name="say">Callback de log.</param>
    private static void ApplyInteractiveUninstall(CleanupCandidate c, OpResult r, Action<string> say)
    {
        var app = c.UninstallApp!;
        var res = Uninstaller.Launch(new BloatItem
        {
            Name = app.Name,
            Publisher = app.Publisher,
            UninstallCommand = app.UninstallString,
            FromUserHive = app.FromUserHive,
            IsAppx = app.IsAppx,
        });
        if (!res.Ok)
        {
            r.Ok = false;
            r.Error ??= res.Error;
            say(Loc.T($"[ERRO] {app.Name}: {res.Error}", $"[ERROR] {app.Name}: {res.Error}"));
            return;
        }
        foreach (var m in res.Messages) say("[OK] " + m);
    }

    /// <summary>Sanitiza um nome para uso seguro em arquivo de backup.</summary>
    /// <param name="raw">Texto original.</param>
    private static string SafeFileName(string? raw)
    {
        var clean = Regex.Replace(raw ?? "item", @"[^A-Za-z0-9_\-]+", "_").Trim('_');
        return clean.Length == 0 ? "item" : (clean.Length > 48 ? clean[..48] : clean);
    }
}
