using System.Text.RegularExpressions;
using WinDiag.Core;
using WinDiag.Core.Audit;
using WinDiag.Core.Fixes;
using WinDiag.Core.Util;

namespace WinDiag.Tests;

/// <summary>Testes unitários da Etapa 1: guardrails, extração de caminhos, auditoria de persistência e motor de limpeza segura.</summary>
[Collection("Loc")]
public class AuditCleanupTests
{
    private static readonly Regex PtLeak = new(@"[ãõçáéíóúâêôà]|\b(não|você|serviço|protegido|simulação|limpeza|exige)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly int[] SampleBinary = { 3, 0, 0, 0 };
    private static readonly string[] ProtonTwoVersions = { @"C:\Program Files\Proton\VPN\v5.1.7", @"C:\Program Files\Proton\VPN\v5.1.8" };
    private static readonly string[] ProtonSingleVersion = { @"C:\Program Files\Proton\VPN\v5.1.7" };
    private static readonly string[] ProtonNewVersionOnly = { @"C:\Program Files\Proton\VPN\v5.1.8" };
    private static readonly string[] DiscordTwoVersions = { @"C:\Users\u\AppData\Local\Discord\app-1.0", @"C:\Users\u\AppData\Local\Discord\app-1.2", @"C:\Users\u\AppData\Local\Discord\packages" };
    private static readonly string[] NonVersionedDirs = { @"C:\Program Files\NewTool" };
    private static readonly string[] RvServiceNames = { "RvControlSvc" };

    [Theory]
    [InlineData("Intel(R) Processor Graphics", "Intel Corporation")]
    [InlineData("NVIDIA Driver de gráficos 621.24", "NVIDIA Corporation")]
    [InlineData("NVIDIA App 11.0.9.603", "NVIDIA Corporation")]
    [InlineData("NVIDIA Software do sistema PhysX 9.26.0904", "NVIDIA Corporation")]
    [InlineData("Realtek Audio Driver", "Realtek Semiconductor Corp.")]
    [InlineData("Microsoft Visual C++ v14 Redistributable (x64)", "Microsoft Corporation")]
    [InlineData("Microsoft .NET SDK 8.0.428 (x64)", "Microsoft Corporation")]
    [InlineData("Microsoft Edge WebView2 Runtime", "Microsoft Corporation")]
    [InlineData("Windows Software Development Kit - Windows 10.0.26100", "Microsoft Corporation")]
    [InlineData("Kaspersky", "Kaspersky")]
    public void SafetyGuard_ProtectsDriversRuntimesAndAntivirus(string name, string publisher)
    {
        Assert.True(CleanupSafetyGuard.IsProtectedApp(name, publisher, out var reason));
        Assert.False(string.IsNullOrWhiteSpace(reason));
    }

    [Fact]
    public void SafetyGuard_ProtectsKernelDriversAndWindowsTasks()
    {
        Assert.True(CleanupSafetyGuard.IsDriverService(@"\??\C:\Program Files\Proton\VPN\v5.1.8\Resources\ProtonVPN.CalloutDriver.sys", "Kernel Driver"));
        Assert.True(CleanupSafetyGuard.IsProtectedService("ProtonVPNCallout", "ProtonVPNCallout", @"\??\C:\Program Files\Proton\VPN\v5.1.8\Resources\ProtonVPN.CalloutDriver.sys", "Kernel Driver", out _));
        Assert.True(CleanupSafetyGuard.IsProtectedService("WinDefend", "Microsoft Defender", @"C:\Windows\System32\svchost.exe", "Own Process", out _));
        Assert.True(CleanupSafetyGuard.IsProtectedService("TrustedInstaller", "Windows Modules Installer", @"C:\Windows\servicing\TrustedInstaller.exe", "Own Process", out _));
        Assert.True(CleanupSafetyGuard.IsProtectedService("AVP21.27", "Kaspersky", @"C:\Program Files (x86)\Kaspersky\avp.exe", "Own Process", out _));
        Assert.True(CleanupSafetyGuard.IsProtectedService("NvContainerLocalSystem", "NVIDIA LocalSystem Container", @"C:\Program Files\NVIDIA Corporation\NvContainer\nvcontainer.exe", "Own Process", out _));
        Assert.True(CleanupSafetyGuard.IsProtectedService("GameInputRedistService", "GameInput Redist Service", @"C:\Program Files\Microsoft GameInput\x64\gameinputsvc.exe", "Own Process", out _));
        Assert.True(CleanupSafetyGuard.IsProtectedTask(@"\Microsoft\Windows\Defrag\", "ScheduledDefrag", out _));
        Assert.False(CleanupSafetyGuard.IsProtectedTask(@"\GoogleSystem\GoogleUpdater\", "GoogleUpdaterTask", out _));
    }

    [Fact]
    public void TryExtractExecutablePath_HandlesQuotedUnquotedAndKernel()
    {
        Assert.Equal(@"C:\Program Files\Everything\Everything.exe",
            CleanupSafetyGuard.TryExtractExecutablePath("\"C:\\Program Files\\Everything\\Everything.exe\" -startup"));
        Assert.Equal(@"C:\Program Files\Proton\VPN\v5.1.7\ProtonVPN.WireGuardService.exe",
            CleanupSafetyGuard.TryExtractExecutablePath(@"C:\Program Files\Proton\VPN\v5.1.7\ProtonVPN.WireGuardService.exe"));
        Assert.Equal(@"C:\Program Files\ExitLag\ExitLagPmService.exe",
            CleanupSafetyGuard.TryExtractExecutablePath(@"C:\Program Files\ExitLag\ExitLagPmService.exe /svc"));
        Assert.Null(CleanupSafetyGuard.TryExtractExecutablePath(@"\??\C:\Program Files\Proton\VPN\v5.1.8\Resources\ProtonVPN.CalloutDriver.sys"));
    }

    [Fact]
    public void AnalyzeStartupEntries_DetectsOrphanDuplicateAndResidual()
    {
        var raw = new[]
        {
            new PersistenceAuditor.RawStartupRow(@"HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "HKCU Run", "Discord", "\"C:\\Discord\\Update.exe\"", true, false, true, false),
            new PersistenceAuditor.RawStartupRow(@"HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "HKLM Run32", "Discord", @"C:\ProgramData\SquirrelMachineInstalls\Discord.exe --checkInstall", false, false, false, false),
            new PersistenceAuditor.RawStartupRow(@"HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "HKLM Run", "OldTool", @"C:\Missing\OldTool.exe", true, false, false, false),
            new PersistenceAuditor.RawStartupRow(@"HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", "StartupApproved", "AF_counter_4126040", "", false, false, true, true),
            new PersistenceAuditor.RawStartupRow(@"HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", "StartupApproved", "AF_uuid_4126040", "", false, false, true, true),
            new PersistenceAuditor.RawStartupRow(@"HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "HKLM Run", "RtkAudUService", @"C:\Windows\System32\RtkAudUService64.exe -background", true, false, false, false),
        };

        var result = PersistenceAuditor.AnalyzeStartupEntries(raw, p => p.Contains("Discord", StringComparison.OrdinalIgnoreCase));
        Assert.True(result.Single(x => x.Name == "Discord" && x.Location == "HKLM Run32").IsDuplicate);
        Assert.True(result.Single(x => x.Name == "OldTool").IsOrphan);
        Assert.True(result.Single(x => x.Name == "AF_counter_4126040").IsResidualApproved);
        Assert.True(result.Single(x => x.Name == "AF_uuid_4126040").IsResidualApproved);
        Assert.True(result.Single(x => x.Name == "RtkAudUService").Protected);
    }

    [Fact]
    public void AnalyzeServices_DistinguishesOrphanDriverAndAuto()
    {
        var raw = new[]
        {
            new PersistenceAuditor.RawServiceRow("ProtonVPN WireGuard", "ProtonVPN WireGuard", "Manual", "Stopped", "Own Process", @"C:\Program Files\Proton\VPN\v5.1.7\ProtonVPN.WireGuardService.exe"),
            new PersistenceAuditor.RawServiceRow("ProtonVPNCallout", "ProtonVPNCallout", "Manual", "Stopped", "Kernel Driver", @"\??\C:\Program Files\Proton\VPN\v5.1.8\Resources\ProtonVPN.CalloutDriver.sys"),
            new PersistenceAuditor.RawServiceRow("RvControlSvc", "Radmin VPN Control Service", "Auto", "Running", "Own Process", "\"C:\\Program Files (x86)\\Radmin VPN\\RvControlSvc.exe\" /service"),
        };

        var result = PersistenceAuditor.AnalyzeServices(raw, p => p.Contains("Radmin", StringComparison.OrdinalIgnoreCase));
        var orphan = result.Single(s => s.Name == "ProtonVPN WireGuard");
        Assert.True(orphan.IsOrphan);
        Assert.False(orphan.Protected);

        var driver = result.Single(s => s.Name == "ProtonVPNCallout");
        Assert.True(driver.IsDriver);
        Assert.True(driver.Protected);
        Assert.False(driver.IsOrphan);

        var rv = result.Single(s => s.Name == "RvControlSvc");
        Assert.False(rv.IsOrphan);
        Assert.Equal("Auto", rv.StartMode);
    }

    [Fact]
    public void AnalyzeInstalledApps_DetectsRedundancyAndSuspiciousEntry()
    {
        var raw = new[]
        {
            new PersistenceAuditor.RawInstalledAppRow("ExitLag version 5.25.0", "5.25.0", "ExitLag", "20261217", @"C:\Program Files\ExitLag\unins000.exe", "", false, false),
            new PersistenceAuditor.RawInstalledAppRow("GearUP", "3.10.0.48", "GearUP Portal Pte. Ltd.", "", @"C:\Program Files\GearUP\unins000.exe", "", false, false),
            new PersistenceAuditor.RawInstalledAppRow("Grand Theft Auto VI", "", "", "20261218", @"F:\Grand Theft Auto VI\unins000.exe", "", false, false),
            new PersistenceAuditor.RawInstalledAppRow("Realtek Audio Driver", "6.0", "Realtek", "", @"C:\Realtek\setup.exe", "", false, false),
        };

        var result = PersistenceAuditor.AnalyzeInstalledApps(raw, Array.Empty<string>(), @"C:\", _ => true);
        Assert.NotNull(result.Single(x => x.Name.Contains("ExitLag", StringComparison.Ordinal)).RedundancyGroup);
        Assert.NotNull(result.Single(x => x.Name == "GearUP").RedundancyGroup);
        Assert.True(result.Single(x => x.Name == "Grand Theft Auto VI").SuspiciousEntry);
        Assert.True(result.Single(x => x.Name == "Realtek Audio Driver").Protected);
    }

    [Fact]
    public async Task SafeCleanupEngine_DryRun_EnforcesGuardsAndDoesNotWrite()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "wdaudit_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SnapshotStore(tempDir);
            var engine = new SafeCleanupEngine(store);
            var candidates = new[]
            {
                new CleanupCandidate { Id = "1", Kind = CleanupActionKind.ServiceToManual, Reversibility = CleanupReversibility.ReversibleSnapshot, Title = "Set RvControlSvc manual", ServiceName = "RvControlSvc" },
                new CleanupCandidate { Id = "2", Kind = CleanupActionKind.DeleteOrphanService, Reversibility = CleanupReversibility.BackupBeforeDelete, Title = "Delete WinDefend", ServiceName = "WinDefend" },
                new CleanupCandidate { Id = "3", Kind = CleanupActionKind.RemoveRegistryValue, Reversibility = CleanupReversibility.ReversibleSnapshot, Title = "Remove HKCU residual", RegistryPath = @"HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", RegistryValueName = "AF_counter_1", PerUser = true },
                new CleanupCandidate { Id = "4", Kind = CleanupActionKind.DeleteOrphanService, Reversibility = CleanupReversibility.BackupBeforeDelete, Title = "Remove orphan", ServiceName = "ProtonVPN WireGuard", TargetExe = @"C:\Missing\pwg.exe" },
            };

            var planAdmin = engine.BuildPreview(candidates, isAdmin: true, elevatedAsOtherUser: true);
            Assert.True(planAdmin.Items[0].Allowed);
            Assert.False(planAdmin.Items[1].Allowed); // WinDefend protegido
            Assert.False(planAdmin.Items[2].Allowed); // PerUser bloqueado com outra conta admin
            Assert.True(planAdmin.Items[3].Allowed);
            Assert.EndsWith(".reg", planAdmin.Items[3].BackupPath, StringComparison.OrdinalIgnoreCase);

            var planNonAdmin = engine.BuildPreview(candidates, isAdmin: false, elevatedAsOtherUser: false);
            Assert.False(planNonAdmin.Items[0].Allowed); // exige admin
            Assert.True(planNonAdmin.Items[2].Allowed); // HKCU ok sem elevação

            var res = await engine.ExecuteAsync(planAdmin, dryRun: true, null, CancellationToken.None);
            Assert.True(res.Ok);
            Assert.Contains(res.Messages, m => m.Contains("[simulação]"));
            Assert.Contains(res.Messages, m => m.Contains("[BLOQUEADO]"));
            Assert.False(Directory.Exists(tempDir));
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public void SnapshotStore_RoundTripsServiceAndRegistryStates_ForAuditCleanupUndo()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "wdaudit_snap_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SnapshotStore(tempDir);
            var snap = new Snapshot
            {
                Version = AppInfo.Version,
                Fixes =
                {
                    new SnapshotFix
                    {
                        Id = "AUDIT_SVC_RvControlSvc",
                        Name = "Passar serviço para Manual: RvControlSvc",
                        Reversible = true,
                        Action = SnapshotActions.Apply,
                        State = new FixState
                        {
                            Svc =
                            {
                                new SvcState
                                {
                                    Name = "RvControlSvc",
                                    Running = true,
                                    Start = new RegState { Path = @"HKLM:\SYSTEM\CurrentControlSet\Services\RvControlSvc", Name = "Start", Exists = true, Kind = "DWord", Value = 2 },
                                    Delayed = new RegState { Path = @"HKLM:\SYSTEM\CurrentControlSet\Services\RvControlSvc", Name = "DelayedAutostart", Exists = false, Kind = "DWord" },
                                },
                            },
                            Reg =
                            {
                                new RegState { Path = @"HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", Name = "AF_counter_1", Exists = true, Kind = "Binary", Value = SampleBinary },
                            },
                        },
                    },
                },
            };
            store.Save(snap);
            var loaded = store.List().Single().Data.Fixes.Single();
            var msgs = new FixEngine(store, dryRun: true).Restore(loaded.State);
            Assert.Contains(msgs, m => m.Contains("RvControlSvc", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(msgs, m => m.Contains("AF_counter_1", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public void FindSiblingAppVersion_DetectsVersionedSiblingsAndIgnoresNonVersionedPaths()
    {
        Assert.Equal("v5.1.8", PersistenceAuditor.FindSiblingAppVersion(
            @"C:\Program Files\Proton\VPN\v5.1.7\ProtonVPN.WireGuardService.exe",
            d => d.Equals(@"C:\Program Files\Proton\VPN", StringComparison.OrdinalIgnoreCase),
            _ => ProtonTwoVersions));

        Assert.Equal("app-1.2", PersistenceAuditor.FindSiblingAppVersion(
            @"C:\Users\u\AppData\Local\Discord\app-1.0\Discord.exe",
            d => d.Equals(@"C:\Users\u\AppData\Local\Discord", StringComparison.OrdinalIgnoreCase),
            _ => DiscordTwoVersions));

        Assert.Null(PersistenceAuditor.FindSiblingAppVersion(
            @"C:\Program Files\Proton\VPN\v5.1.7\ProtonVPN.WireGuardService.exe",
            _ => true,
            _ => ProtonSingleVersion));

        Assert.Null(PersistenceAuditor.FindSiblingAppVersion(
            @"C:\Program Files\OldTool\OldTool.exe",
            _ => true,
            _ => NonVersionedDirs));
    }

    [Fact]
    public void AnalyzeServices_AndBuildCandidates_UseOldVersionWordingWhenSiblingExists()
    {
        var raw = new[]
        {
            new PersistenceAuditor.RawServiceRow("ProtonVPN WireGuard", "ProtonVPN WireGuard", "Manual", "Stopped", "Own Process", @"C:\Program Files\Proton\VPN\v5.1.7\ProtonVPN.WireGuardService.exe"),
        };

        var services = PersistenceAuditor.AnalyzeServices(
            raw,
            fileExists: _ => false,
            dirExists: d => d.Equals(@"C:\Program Files\Proton\VPN", StringComparison.OrdinalIgnoreCase),
            enumDirs: _ => ProtonNewVersionOnly);

        var svc = Assert.Single(services);
        Assert.True(svc.IsOrphan);
        Assert.Equal("v5.1.8", svc.InstalledSiblingVersion);

        var report = new AuditReport();
        report.Services.AddRange(services);
        PersistenceAuditor.BuildCandidates(report);

        var cand = Assert.Single(report.Candidates);
        Assert.Equal("v5.1.8", cand.InstalledSiblingVersion);
        Assert.Contains("v5.1.7", cand.Reason, StringComparison.Ordinal);
        Assert.Contains("v5.1.8", cand.Reason, StringComparison.Ordinal);
        Assert.Contains("versão antiga", cand.Reason, StringComparison.OrdinalIgnoreCase);

        Loc.Set("en");
        try
        {
            var enReport = new AuditReport();
            enReport.Services.AddRange(services);
            PersistenceAuditor.BuildCandidates(enReport);
            var enCand = Assert.Single(enReport.Candidates);
            Assert.Contains("v5.1.7", enCand.Reason, StringComparison.Ordinal);
            Assert.Contains("v5.1.8", enCand.Reason, StringComparison.Ordinal);
            Assert.Contains("old version", enCand.Reason, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotMatch(PtLeak, enCand.Reason);
        }
        finally { Loc.Set("pt-BR"); }
    }

    [Fact]
    public void AnalyzeInstalledApps_SplitsPrivacyAndMeshVpnGroups()
    {
        var privacyAndMesh = new[]
        {
            new PersistenceAuditor.RawInstalledAppRow("Proton VPN", "5.1.8", "Proton AG", "", @"C:\Program Files\Proton\VPN\unins000.exe", "", false, false),
            new PersistenceAuditor.RawInstalledAppRow("Radmin VPN", "1.4", "Famatech", "", @"C:\Program Files (x86)\Radmin VPN\unins000.exe", "", false, false),
        };
        var splitResult = PersistenceAuditor.AnalyzeInstalledApps(privacyAndMesh, RvServiceNames, @"C:\", _ => true);
        Assert.All(splitResult, app => Assert.Null(app.RedundancyGroup));

        var twoPrivacy = new[]
        {
            new PersistenceAuditor.RawInstalledAppRow("Proton VPN", "5.1.8", "Proton AG", "", @"C:\Program Files\Proton\VPN\unins000.exe", "", false, false),
            new PersistenceAuditor.RawInstalledAppRow("NordVPN", "7.30", "Nord Security", "", @"C:\Program Files\NordVPN\unins000.exe", "", false, false),
        };
        var dupResult = PersistenceAuditor.AnalyzeInstalledApps(twoPrivacy, Array.Empty<string>(), @"C:\", _ => true);
        Assert.All(dupResult, app => Assert.NotNull(app.RedundancyGroup));
    }

    [Fact]
    public void SafeCleanupEngine_SimplePreview_OmitsRawCommands()
    {
        var rawCmd = new Regex(@"\b(reg\s+(delete|export)|sc\s+(stop|config|delete)|schtasks)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var engine = new SafeCleanupEngine(new SnapshotStore(Path.Combine(Path.GetTempPath(), "wdaudit_prev_" + Guid.NewGuid().ToString("N"))));
        var candidates = new[]
        {
            new CleanupCandidate { Id = "1", Kind = CleanupActionKind.ServiceToManual, Reversibility = CleanupReversibility.ReversibleSnapshot, Title = "Set manual", ServiceName = "RvControlSvc" },
            new CleanupCandidate { Id = "2", Kind = CleanupActionKind.RemoveRegistryValue, Reversibility = CleanupReversibility.ReversibleSnapshot, Title = "Remove reg", RegistryPath = @"HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run", RegistryValueName = "OldTool", PerUser = true },
            new CleanupCandidate { Id = "3", Kind = CleanupActionKind.DeleteOrphanService, Reversibility = CleanupReversibility.BackupBeforeDelete, Title = "Remove svc", ServiceName = "OldSvc", TargetExe = @"C:\Missing\old.exe" },
            new CleanupCandidate { Id = "4", Kind = CleanupActionKind.UnregisterScheduledTask, Reversibility = CleanupReversibility.BackupBeforeDelete, Title = "Remove task", TaskFullPath = @"\Vendor\OldTask" },
        };

        var plan = engine.BuildPreview(candidates, isAdmin: true, elevatedAsOtherUser: false);
        foreach (var item in plan.Items)
        {
            Assert.False(string.IsNullOrWhiteSpace(item.SimplePreview));
            Assert.DoesNotMatch(rawCmd, item.SimplePreview);
            Assert.Matches(rawCmd, item.ActionPreview);
        }

        Loc.Set("en");
        try
        {
            var enPlan = engine.BuildPreview(candidates, isAdmin: true, elevatedAsOtherUser: false);
            foreach (var item in enPlan.Items)
            {
                Assert.DoesNotMatch(rawCmd, item.SimplePreview);
                Assert.DoesNotMatch(PtLeak, item.SimplePreview);
            }
        }
        finally { Loc.Set("pt-BR"); }
    }

    [Fact]
    public void AuditCleanup_InEnglish_HasNoPortugueseLeak()
    {
        Loc.Set("en");
        try
        {
            CleanupSafetyGuard.IsProtectedApp("Realtek Audio Driver", "Realtek", out var r1);
            CleanupSafetyGuard.IsProtectedService("WinDefend", "Windows Defender", "", "", out var r2);
            CleanupSafetyGuard.IsProtectedTask(@"\Microsoft\Windows\", "Test", out var r3);
            Assert.DoesNotMatch(PtLeak, r1 ?? "");
            Assert.DoesNotMatch(PtLeak, r2 ?? "");
            Assert.DoesNotMatch(PtLeak, r3 ?? "");
        }
        finally { Loc.Set("pt-BR"); }
    }
}
