<p align="center">
  <img src="docs/assets/logo.png" alt="WinDiag logo" width="96">
</p>

<h1 align="center">WinDiag</h1>

<p align="center">
  Hardware inventory, evidence-based diagnostics, fixed-command repair tools, and reversible optimizations<br>
  for Windows 10/11 gaming and work PCs. Offline by design. Zero telemetry.
</p>

<p align="center">
  <b>English</b> | <a href="docs/pt-BR/README.pt-BR.md">Português (Brasil)</a>
</p>

<p align="center">
  <a href="https://github.com/dougllascda/WinDiag/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/dougllascda/WinDiag"></a>
  <a href="https://github.com/dougllascda/WinDiag/releases"><img alt="Downloads" src="https://img.shields.io/github/downloads/dougllascda/WinDiag/total"></a>
  <a href="https://github.com/dougllascda/WinDiag/actions/workflows/ci.yml"><img alt="CI" src="https://img.shields.io/github/actions/workflow/status/dougllascda/WinDiag/ci.yml?label=CI"></a>
  <a href="LICENSE"><img alt="License" src="https://img.shields.io/badge/license-source--available-orange"></a>
  <a href="https://windiag.dougllascda.workers.dev/"><img alt="Website" src="https://img.shields.io/badge/site-windiag-18181b"></a>
  <a href="https://dougllascda.github.io/WinDiag/"><img alt="Documentation" src="https://img.shields.io/badge/docs-online-1f6feb"></a>
</p>

<p align="center">
  Website: <a href="https://windiag.dougllascda.workers.dev/">windiag.dougllascda.workers.dev</a> ·
  Docs: <a href="https://dougllascda.github.io/WinDiag/">dougllascda.github.io/WinDiag</a>
</p>

<p align="center">
  <img src="docs/assets/overview-dark.png" alt="WinDiag overview tab with score gauge and hardware cards" width="860">
</p>

<table>
  <tr>
    <td align="center"><img src="docs/assets/tools.png" alt="Tools tab" width="420"><br><sub>Tools</sub></td>
    <td align="center"><img src="docs/assets/optimizations.png" alt="Optimizations tab" width="420"><br><sub>Optimizations</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/assets/analysis.png" alt="Platform analysis" width="420"><br><sub>Platform analysis</sub></td>
    <td align="center"><img src="docs/assets/sensors.png" alt="Sensors tab" width="420"><br><sub>Sensors</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/assets/overview-work.png" alt="Work profile overview" width="420"><br><sub>Work profile: overview</sub></td>
    <td align="center"><img src="docs/assets/work.png" alt="Work tab with printers and factory programs" width="420"><br><sub>Work profile: printers &amp; factory apps</sub></td>
  </tr>
  <tr>
    <td align="center" colspan="2"><img src="docs/assets/overview-light.png" alt="Overview, light theme" width="420"><br><sub>Overview, light theme</sub></td>
  </tr>
</table>

WinDiag scans automatically on launch—CPU, motherboard, RAM, GPU, displays, disks (S.M.A.R.T.), virtualization, antivirus, startup, and event logs. Every finding states **what it means** and **what to do**, linking directly to the relevant optimization toggle or repair tool.

## Capabilities

- **Inventory & live telemetry:** parallel CPU-Z/GPU-Z-style scan with 1 Hz live readings (per-thread clocks, load, RAM, GPU clocks, PCIe link) and HWiNFO/LibreHardwareMonitor sensors (current/min/max/avg, thermal/fan/VRM/disk alerts, PSU headroom estimate).
- **Platform analysis & diagnostics:** separates measured bottlenecks from unmeasured assumptions, with OK/INFO/WARNING/ATTENTION counts, RAM upgrade guidance, and a prioritized action plan with confidence and risk indicators.
- **Usage profiles (`Gaming | Work`):**
  - *Gaming:* bottleneck ranking, background-app **Game session** trimmer, and live capture (CPU, GPU, DPC, disk, paging, RAM, P50/P95/P99 percentiles).
  - *Work:* printers and spooler status, factory-installed app removal (official interactive uninstallers only), laptop battery/power, Windows Update, boot time, and 5/10 min slowdown capture with markers (`Froze now` / `-5 s`), ±15 s windows, and Before/After comparison. Game tabs stay hidden.
- **Stability & hardware triage:** boot-cycle BSOD/crash timeline (`0x000001CA` decoding, safe dump-folder shortcut without reading dump contents), S.M.A.R.T. reallocation history series, and USB Code 43 / 0-byte drive diagnostics (no format suggestions).
- **Reversible optimizations:** one toggle per item; snapshots prior state to `%ProgramData%\WinDiagMaint\snapshots\` before applying, supports single-item or full-snapshot rollback, and locks tweaks managed externally (e.g., AtlasOS). High-risk items require typing `CONFIRM`.
- **Fixed-command repair tools & safe audit:** one-click printing, network, cleanup, and system repair with exact commands previewed first, live output, cancel support, and restore-point prompt for non-low-risk actions. Includes a read-only persistence audit (startup, tasks, orphan/third-party services, hidden processes via offline Authenticode, WMI subscriptions, redundant apps) with 3-level guarded cleanup and Simple/Detailed preview.
- **Reports & Business contract (`B01`):** self-contained HTML/TXT exports with usernames and serial numbers masked, plus strict allowlist `net8.0` **Business summary JSON** export with a preview modal and zero personal or raw data.
- **UX, themes & updates:** **Carbon & Alabaster** neutral Light/Dark themes (WCAG 2.1 contrast-tested), Simple/Detailed modes, EN/PT-BR localization, configurable session retention (`10/30/60/100`) and clear-sessions control in Settings, and SHA-256-verified self-updates on a configurable schedule (including Manually).

## Download

Get the latest build from [Releases](https://github.com/dougllascda/WinDiag/releases/latest):

| File | Notes |
|---|---|
| `WinDiag-Setup-<version>.exe` (**recommended**) | Installer: Start Menu entry, optional desktop shortcut, standard uninstall |
| `WinDiag-Portable-<version>.exe` | Single-file portable build (self-contained runtime) |
| `WinDiag-<version>-fx.exe` | Lightweight build; requires [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) |

Verify integrity (`SHA256SUMS.txt`) and build provenance ([`docs/SIGNING.md`](docs/SIGNING.md)):

```powershell
Get-FileHash .\WinDiag-Setup-<version>.exe -Algorithm SHA256
gh attestation verify .\WinDiag-Setup-<version>.exe --repo dougllascda/WinDiag
```

## WinDiag Free vs WinDiag Business

| Aspect | WinDiag Free (this repo) | WinDiag Business (commercial) |
|---|---|---|
| Scope | Single PC, interactive desktop app | Multi-unit / fleet management |
| Operation | 100% offline, zero telemetry | Central dashboard with scheduled HTTPS ingestion |
| Collector & security | Local, on-demand execution | Least-privilege agent, DPAPI credentials, TLS |
| Governance | Local reports, session retention, persistence audit | Alert engine, RBAC, audit trail |
| Reporting | HTML / TXT / allowlist JSON (`B01`) | Fleet PDF and Excel reports |

WinDiag Business is a separate commercial edition; this repository remains the standalone Free desktop app with no telemetry or cloud dependency. Learn more at [windiag.dougllascda.workers.dev](https://windiag.dougllascda.workers.dev/).

## Tools Overview

Commands are hardcoded—WinDiag never writes `.bat` files, downloads third-party executables, or generates scripts. It never reboots the PC.

| Category | Tools | Admin | Reboot |
|---|---|---|---|
| Printing | Unstick queue, restart Spooler / test page | Yes / No | No |
| Network | Connection test (gateway, 1.1.1.1, 8.8.8.8, DNS), flush DNS, renew IP, sync time | No / Yes | No |
| Network | Reset network stack (`winsock` / `int ip`; lists static IPs to confirm) | Yes | Yes |
| Cleanup | Disk cleanup (temp >24 h, WU/DO caches, thumbnails, WER, Recycle Bin), shader cache | Partial / No | No |
| Repair | SFC, DISM, CHKDSK (`/scan`), reset Windows Update, restore point | Yes | No |
| Repair | Restart Explorer, Windows Memory Diagnostic | No | No |
| Reports & shortcuts | Battery report, Device Manager, printers, apps, WU, Disk Mgmt, Reliability Monitor | No | No |

*Audit & safe cleanup:* level 1 writes a reversible snapshot; level 2 exports `.reg`/`.xml` backups before removing orphan services or tasks; level 3 delegates apps to their official interactive uninstaller. See [`docs/modules/tools.md`](docs/modules/tools.md).

## Safety & Privacy

- **Read-only by default:** collects via WMI/CIM, registry, perf counters, `nvidia-smi --query`, `powercfg /query`, `bcdedit /enum`, `fltmc filters`, `fsutil behavior query`, and event logs.
- **Controlled writes:** optimizations change settings only on confirmation, record history in `%ProgramData%\WinDiagMaint\changes.log`, and store reversible snapshots. Tool runs log to `tools-history.json` and offer a restore point before non-low-risk commands.
- **Minimal network surface:** limited to checking the official GitHub release for updates (configurable, can be Manually), downloading an update after you click **Update now** (verified against `SHA256SUMS.txt`), and user-triggered network tools / DISM.
- **Other guardrails:** per-user tweaks and cleanups are disabled when launched under a different admin account; no obfuscation, packers, or runtime codegen; binaries are currently unsigned (SmartScreen warning expected until code-signing is enabled). See [SECURITY.md](.github/SECURITY.md).

## CLI Quick Reference

`app\WinDiag.Cli` provides headless inspection, dry-run checks, and contract validation:

```text
--dump                    Full inventory & findings output
--live                    Live 1 Hz telemetry stream
--replay-session <path>   Replay a saved capture session
--fixes                   List optimizations and current state
--dry-enable <id>         Preview enabling an optimization
--dry-disable <id>        Preview disabling an optimization
--tools                   List available repair tools
--dry-tool <id>           Print exact commands for a tool without running it
--audit                   Run read-only persistence audit
--dry-cleanup             Preview 3-level safe cleanup plan
--business-json           Emit B01 allowlist Business summary JSON
--validate-business-json  Validate a B01 JSON file against the contract
--check-update            Check official releases for a newer version
--download-update         Download and SHA-256 verify update without installing
```

## Build from Source

Requires [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0). Source builds are permitted solely for evaluation and contributions (see [LICENSE](LICENSE)); do not redistribute self-built binaries.

```powershell
dotnet build app\WinDiag.sln -c Release
dotnet test app\WinDiag.sln -c Release
pwsh -File tools\publish.ps1 -Scan   # outputs dist\ and scans with Kaspersky if installed
```

Layout: `WinDiag.Core` (collectors, rules, fixes, reports), `WinDiag.App` (WPF UI), `WinDiag.Business.Contracts` (`net8.0` B01 contract), `WinDiag.Cli` (headless tool), `WinDiag.Tests` (xUnit). See [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md).

## FAQ

- **SmartScreen warns on launch:** binaries are unsigned; click *More info > Run anyway* after verifying `SHA256SUMS.txt` and `gh attestation verify`.
- **Why admin rights?** S.M.A.R.T., BCD, minifilters, optimizations, and most tools require elevation; without it, affected readings are marked partial.
- **CPU temperature missing:** Windows exposes no core temp driver by default. Enable HWiNFO *Shared Memory Support*, or install PawnIO from its official site for LibreHardwareMonitor (WinDiag does not bundle or download it).
- **PSU not detected:** most PSUs cannot be read by software (Corsair/NZXT digital USB units excluded). Set wattage manually in **Settings**.
- **Antivirus false positive:** unsigned executable performing system tweaks/commands can trigger heuristics; open an issue with the detection name and version.
- **Frame time / DPC driver tracing:** out of scope; use PresentMon/CapFrameX and LatencyMon.

## Support, Contact & Contributing

- Website & Business inquiries: [windiag.dougllascda.workers.dev](https://windiag.dougllascda.workers.dev/) · `dougllasdca@gmail.com`
- Issues & PRs (EN/PT-BR): PRs require the CLA in [.github/CONTRIBUTING.md](.github/CONTRIBUTING.md). Security reports: [.github/SECURITY.md](.github/SECURITY.md).

## License

Source-available, not open source. Official releases are free for use on PCs you own or are authorized to administer (including client support), provided you do not redistribute, resell, or charge for the software itself. Copying, modifying, redistributing, or selling source/binaries requires written permission. © 2026 dougllascda. See [LICENSE](LICENSE) and [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
