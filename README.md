<p align="center">
  <img src="docs/assets/logo.png" alt="WinDiag logo" width="96">
</p>

<h1 align="center">WinDiag</h1>

<p align="center">
  Hardware inventory, explained diagnostics, one-click repair tools and reversible optimizations<br>
  for gaming and office PCs. Windows 10/11.
</p>

<p align="center">
  <b>English</b> | <a href="docs/pt-BR/README.pt-BR.md">Português (Brasil)</a>
</p>

<p align="center">
  <a href="https://github.com/dougllascda/WinDiag/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/dougllascda/WinDiag"></a>
  <a href="https://github.com/dougllascda/WinDiag/releases"><img alt="Downloads" src="https://img.shields.io/github/downloads/dougllascda/WinDiag/total"></a>
  <a href="https://github.com/dougllascda/WinDiag/actions/workflows/ci.yml"><img alt="CI" src="https://github.com/dougllascda/WinDiag/actions/workflows/ci.yml/badge.svg"></a>
  <a href="LICENSE"><img alt="License" src="https://img.shields.io/badge/license-source--available-orange"></a>
  <img alt="Platform: Windows 10 | 11" src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D4">
  <img alt=".NET 8" src="https://img.shields.io/badge/.NET-8-512BD4">
  <a href="https://dougllascda.github.io/WinDiag/"><img alt="Documentation" src="https://img.shields.io/badge/docs-online-1f6feb"></a>
</p>

<p align="center">
  <img src="docs/assets/overview-dark.png" alt="WinDiag overview tab with the gaming configuration score and hardware cards" width="860">
</p>

<table>
  <tr>
    <td align="center"><img src="docs/assets/tools.png" alt="Tools tab with one-click repair tools" width="420"><br><sub>Tools</sub></td>
    <td align="center"><img src="docs/assets/optimizations.png" alt="Optimizations" width="420"><br><sub>Optimizations</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/assets/analysis.png" alt="Platform analysis" width="420"><br><sub>Platform analysis</sub></td>
    <td align="center"><img src="docs/assets/sensors.png" alt="Sensors" width="420"><br><sub>Sensors</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/assets/overview-work.png" alt="Overview in the Work profile" width="420"><br><sub>Work profile: overview</sub></td>
    <td align="center"><img src="docs/assets/work.png" alt="Work tab with printers and factory-installed programs" width="420"><br><sub>Work profile: printers and factory programs</sub></td>
  </tr>
  <tr>
    <td align="center" colspan="2"><img src="docs/assets/overview-light.png" alt="Overview, light theme" width="420"><br><sub>Overview, light theme</sub></td>
  </tr>
</table>

WinDiag opens already reading everything, with no "detect" button: processor, motherboard, memory, graphics card, monitors, disks (with S.M.A.R.T.), virtualization, antivirus, startup and events. Each finding comes with **what it means** and **what to do**, and points to the tool or switch that resolves it.

Pick how you use the PC and the analysis follows:

- **Gaming:** the summary ranks the likely gaming bottlenecks by impact, with a game session mode and a capture of what happens while you play.
- **Work:** printers and the print queue, factory-installed programs, laptop battery, Windows Update, boot time, 5/10 min slowdown capture with markers, and stability diagnostics.

When something needs fixing, the **Tools** tab does it in one click (a stuck print queue, a network that will not connect, a full disk, damaged system files), always showing the exact commands first.

## Highlights

- CPU-Z/GPU-Z-style inventory, read automatically on launch, with live values every second.
- Platform analysis: where the limit is and what can be improved, based on measured readings only.
- Explained diagnostics: every finding says what it means and what to do.
- Reversible optimizations: one switch per item, a snapshot before every change, and undo for that item alone.
- One-click tools: printing, network, cleanup and system repair, with the exact commands shown before you confirm.
- HWiNFO-style sensors tab (current, min, max, average) with temperature, fan, VRM and disk alerts.
- Power supply estimate with a warning if the PSU you declare looks undersized.
- Usage profile **Gaming | Work**: the Work profile covers printers, factory-installed programs (with a recommendation and removal through the official uninstaller), laptop battery and power, Windows Update, boot time, and 5/10 min slowdown capture with markers and Before/After comparison; the game tabs are hidden in the Work profile.
- Read-only persistence audit and 3-level guarded cleanup under **Tools** (startup, scheduled tasks, third-party/orphan/old-version services, hidden processes with offline Authenticode, WMI subscriptions and redundant apps) with Simple/Detailed preview.
- Stability and hardware diagnostics: boot-cycle BSOD/crash timeline (`0x000001CA` decoding, safe dump folder shortcut without reading dump contents), S.M.A.R.T. reallocation history series, USB Code 43 / 0-byte drive diagnostics (no format suggestions), RAM upgrade guidance, and action plan confidence/risk indicators.
- Business summary JSON (B01): strict allowlist `net8.0` contract export with preview modal and zero personal or raw data, compatible with WinDiag Business.
- Simple mode (plain language) and Detailed mode; interface and reports in English and Brazilian Portuguese.
- Self-update with SHA-256 verification, on a schedule you choose (including Manually).
- No telemetry, no third-party code downloaded or run, and no runtime-generated code. Internet use is limited to the update check (official repository only) and to the network tools and DISM when you run them.

Documentation site: <https://dougllascda.github.io/WinDiag/>

## Download

Get the latest build from the [Releases page](https://github.com/dougllascda/WinDiag/releases/latest).

| File | Who it is for |
|---|---|
| `WinDiag-Setup-<version>.exe` (**recommended**) | Installer: Start menu entry, optional desktop icon, uninstall from Windows |
| `WinDiag-Portable-<version>.exe` | Portable, nothing to install (runtime embedded) |
| `WinDiag-<version>-fx.exe` | Small download; requires the [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) |

## Verify your download

Compare the hash with `SHA256SUMS.txt` from the release:

```powershell
Get-FileHash .\WinDiag-Setup-<version>.exe -Algorithm SHA256
```

Confirm where the build came from with the [GitHub CLI](https://cli.github.com/):

```powershell
gh attestation verify .\WinDiag-Setup-<version>.exe --repo dougllascda/WinDiag
```

More details in [docs/SIGNING.md](docs/SIGNING.md).

## Features

- **Platform analysis:** shows where the limit of the system is and what can be improved, without claiming causes that were not measured.
- **Summary:** OK / INFO / WARNING / ATTENTION counts, likely bottlenecks and every check.
- **CPU, Motherboard, Memory, Graphics, Monitors, Storage, System and security:** inventory with live readings (per-thread clock, load, RAM, temperature, power, GPU clocks and PCIe link).
- **Sensors:** current, min, max and average values. Reads from HWiNFO (with Shared Memory Support enabled) and from the bundled LibreHardwareMonitor library.
- **Optimizations:** one switch per item. Turning it on takes a snapshot first; turning it off restores only that item. Items already set outside WinDiag (for example by AtlasOS) are shown as locked. A snapshot history can restore a whole snapshot.
- **Usage profile (Gaming | Work):** Gaming keeps the game-focused analysis, Game session and Capture. Work shows printers, factory-installed programs (recommendation and removal through each program's official uninstaller), laptop battery and power, Windows Update and boot time, adds slowdown investigation capture, and hides the game tabs.
- **Action plan & stability:** prioritized steps with confidence and risk indicators. Includes a boot-cycle BSOD/crash timeline (`0x000001CA` decoding and a safe dump folder shortcut without reading dump contents), S.M.A.R.T. reallocation history series, USB Code 43 / 0-byte drive diagnostics (without format suggestions), and RAM upgrade guidance.
- **Updates:** Settings > Updates sets how often WinDiag checks (On app start, Daily, Weekly, Monthly, Manually). When a version is newer, a banner offers Update now, What's new, Skip this version and Later. "Update now" asks for confirmation, downloads the file for your install type, verifies its SHA-256, closes the app, installs and reopens it.
- **Tools:** one-click maintenance (see [Tools](#tools)), plus **Audit and safe cleanup**. Each tool shows the exact commands, asks for confirmation and keeps a history.
- **Game session:** lists heavy background apps and closes only the ones you select.
- **Capture & Before/After:** in Gaming, samples CPU, GPU, DPC, disk, paging and RAM every second while you play, identifies the game process by 3D GPU load and summarizes with percentiles (P50/P95/P99). In Work, runs a 5/10 min slowdown capture with **Slowed down now** / **-5 s** markers and ±15 s analysis windows, saves local session history in `%LocalAppData%\WinDiag\sessions\` (configurable retention: 10 / 30 / 60 / 100 sessions), and compares Before/After sessions.
- **Settings:** neutral Light/Dark theme (**Carbon & Alabaster**, Automatic / Light / Dark, WCAG 2.1 contrast-checked), Simple/Detailed mode, language, configurable session retention, your power supply, sensor status, data folders and licenses.
- **Export report:** a single HTML (self-contained, light/dark, print-ready) or TXT file with user name and serial numbers masked, or **Export report > Business summary JSON (*.json)** — a strict allowlist `net8.0` contract export with a preview modal and zero personal or raw data, compatible with WinDiag Business.

## WinDiag Free vs WinDiag Business

| Capability | WinDiag Free (this repository) | WinDiag Business (commercial edition) |
|---|---|---|
| Scope | Single PC, interactive desktop app | Multi-unit / fleet management |
| Operation | 100% offline, zero telemetry | Central dashboard with scheduled HTTPS ingestion |
| Collector & security | Runs locally on demand | Least-privilege agent with DPAPI credentials and TLS |
| Monitoring & governance | Local reports, configurable session retention, persistence audit | Alert engine, RBAC, audit trail |
| Reporting | HTML / TXT / allowlist JSON (`B01`) | Fleet PDF and Excel reports |

WinDiag Business is a separate commercial edition; this repository remains the standalone Free desktop application with no telemetry or cloud dependency.

## Tools

The Tools tab is available in both profiles. Commands are fixed in the code: WinDiag does not write `.bat` files, does not download third-party code and does not generate scripts. Each tool shows exactly what it will run. Tools that change something or need administrator rights ask for confirmation first; read-only ones without administrator (connection test, battery report, memory diagnostic, shortcuts) run directly. Output is shown live, with a Cancel button. WinDiag never restarts the PC.

| Category | Tool | What it does | Admin | Restart |
|---|---|---|---|---|
| Printing | Unstick print queue | Stops the Spooler, deletes pending jobs, starts it again | Yes | No |
| Printing | Restart Spooler / Test page | Restarts the service / prints the Windows test page | Yes / No | No |
| Network | Network test | Pings the gateway of the adapter that reaches the internet, 1.1.1.1 and 8.8.8.8, plus one name lookup; shows latency, jitter, loss and a verdict. Changes nothing | No | No |
| Network | Flush DNS / Renew IP / Sync time | `ipconfig /flushdns`, `ipconfig /release` then `/renew`, `w32tm /resync` | Yes | No |
| Network | Reset network stack | `netsh winsock reset` and `netsh int ip reset`. The confirmation lists any static IPs that would be erased and requires ticking "I understand" | Yes | Yes |
| Cleanup | Disk cleanup | Temporary files older than 24 hours, Windows Update and Delivery Optimization caches, thumbnails, error reports, Recycle Bin. You pick the items and see their sizes. Three of the items are only cleaned with administrator rights | No | No |
| Gaming | Shader cache | Clears the DirectX, NVIDIA and AMD shader caches | No | No |
| Repair | SFC / DISM / CHKDSK | `sfc /scannow`, `DISM /Online /Cleanup-Image /RestoreHealth`, `chkdsk /scan` (read-only) | Yes | No |
| Repair | Reset Windows Update | Stops the services, renames `SoftwareDistribution` and `catroot2`, starts them again | Yes | No |
| Repair | Restart Explorer / Memory diagnostic | Restarts the shell / opens the Windows Memory Diagnostic (Windows asks about the restart) | No | No |
| Repair | Restore point | Creates a restore point | Yes | No |
| Reports | Battery report | `powercfg /batteryreport`, opened in the browser | No | No |
| Shortcuts | Device Manager, printers, apps, Windows Update, Disk Management, Reliability Monitor | Open the matching Windows tool | No | No |

The Tools tab also includes **Audit and safe cleanup**: a read-only persistence audit (startup entries, scheduled tasks, third-party/orphan/old-version services, hidden processes checked with offline Authenticode, WMI subscriptions and redundant apps) paired with 3-level guarded cleanup and a mandatory Simple/Detailed preview — level 1 saves a reversible snapshot, level 2 exports `.reg`/`.xml` backups before removing orphan services or tasks, and level 3 delegates apps to their official interactive uninstaller.

Tools are not reversible, except through a restore point, which WinDiag offers before every tool whose risk is not low (unstick printing, reset network stack, DISM, reset Windows Update). Details: [docs/modules/tools.md](docs/modules/tools.md).

## Safety

**Reads, without changing anything:** WMI/CIM, the registry, performance counters, `nvidia-smi --query`, `powercfg /query`, `bcdedit /enum`, `fltmc filters`, `fsutil behavior query` and event logs.

**Optimizations change something only when you turn a switch on and confirm:**

| Item | Change |
|---|---|
| Game DVR | `GameDVR_Enabled` / `AppCaptureEnabled` = 0 |
| HAGS | `HwSchMode` = 2 |
| Memory compression | `Enable-MMAgent` / `Disable-MMAgent -MemoryCompression` |
| Windowed game optimizations | `SwapEffectUpgradeEnable=1` in `DirectXUserGlobalSettings` (other options preserved) |
| USB selective suspend / ASPM | `powercfg /setacvalueindex` (plugged in) |
| Game Mode | `AutoGameModeEnabled` = 1 |
| Startup apps | `StartupApproved` (same mechanism as Task Manager) |
| SysMain / Windows Search | service startup type |
| Hibernation | `powercfg /hibernate off` |
| Memory Integrity (HVCI) | `HypervisorEnforcedCodeIntegrity\Enabled` = 0 |
| Hypervisor (high risk) | `bcdedit /set hypervisorlaunchtype off` |
| Forced HPET | `bcdedit /deletevalue useplatformclock` |
| MPO (experimental) | `Dwm\OverlayTestMode` = 5 |
| Mouse acceleration | turns off "Enhance pointer precision" (Gaming) |
| Sticky/Filter/Toggle Keys | turns off the keyboard shortcuts that open them (Gaming) |
| Power plan (Gaming, desktop only) | switches to High performance, if that plan exists |
| Default printer lock (Work profile) | stops Windows from changing the default printer |
| Power plan (Work profile) | desktop on Power saver → High performance; laptop on High/Ultimate performance → Balanced (reversible; only if the target plan exists) |
| Uninstall factory-installed programs | opens the program's own official uninstaller; never silent, never automatic (not reversible) |

- High-risk items ask you to type `CONFIRM` before they are applied.
- Optimizations save a JSON snapshot of the previous state in `%ProgramData%\WinDiagMaint\snapshots\` before they are applied; the history is in `changes.log`. Turning the switch off, or restoring a snapshot, goes back to the saved value.
- Tools have no snapshot. They show the commands they will run, ask for confirmation when they change something or need administrator rights, record each run in `changes.log` and `%ProgramData%\WinDiagMaint\tools-history.json`, and offer a restore point before every tool whose risk is not low. Uninstalling factory-installed programs is also not reversible and always asks for confirmation.
- No telemetry. WinDiag does not download or run third-party code.
- Internet use is limited to three things: the update check (weekly by default, set in Settings > Updates, can be Manually), which only queries the official repository; the update download, which happens only on your click; and the network tools (connection test, clock sync) and DISM when you run them.
- An update is downloaded only from the official releases and checked against the `SHA256SUMS.txt` of the same release before it runs. The executables are not code-signed yet, so this check proves integrity, not authorship (see [docs/modules/updates.md](docs/modules/updates.md)).
- If WinDiag is opened with the credentials of another administrator account, per-user adjustments and cleanups are disabled, because they would change that account's profile instead of yours.
- No obfuscation, packer or runtime-generated code. Native calls are limited to documented Win32 APIs.
- Gains vary by PC and game; optimizations are optional. Read more in [SECURITY.md](.github/SECURITY.md).

## FAQ

**Windows SmartScreen warns me about the file.**
The executables are not code-signed yet, so SmartScreen may show a warning. Choose "More info" > "Run anyway" after checking the SHA256 hash and the build attestation (see [Verify your download](#verify-your-download)).

**Why does it ask for administrator rights?**
S.M.A.R.T., BCD, file system minifilters, the optimizations and most tools need that access. Without it, the app still opens and marks affected readings as partial ("requires administrator").

**How do updates work?**
WinDiag checks the official repository on the schedule you choose in Settings > Updates (weekly by default, or never if you pick Manually). When there is a newer version it shows a banner; nothing is downloaded until you click **Update now**. The file is then verified by SHA-256, the app closes, installs the update and opens again.

**Can I undo what a tool did?**
Optimizations can always be undone, one by one. Tools cannot: a cleaned cache or a cleared print queue does not come back. That is why each tool shows what it will run, asks for confirmation, and WinDiag offers a restore point before the riskier ones.

**My print queue is stuck. What do I run?**
Open **Tools** and run **Unstick printing (clear the queue)**. It stops the print service, deletes the stuck jobs and starts the service again. The documents that were in the queue need to be sent again.

**My antivirus flagged it.**
The executable is unsigned and, when you turn optimizations on, changes system settings (registry, BCD, power) and runs maintenance commands. Some antivirus products may be suspicious of that. Please open an issue with the detection name and the version.

**The CPU temperature is missing.**
Windows does not expose the core sensor without a third-party driver. Either open HWiNFO with **Shared Memory Support** enabled, or install the PawnIO driver from its official website so the bundled LibreHardwareMonitor library can read it. WinDiag does not include, download or install that driver.

**The power supply is not detected.**
Software cannot detect a PSU on most systems. Enter it in **Settings** and the app will compare it with the estimated peak consumption. Digital Corsair/NZXT units can be detected over USB.

**Which languages are supported?**
English and Brazilian Portuguese. The automatic option follows Windows and can be changed in Settings; numbers and dates follow the language.

WinDiag does not measure frame time or point to the driver responsible for DPC latency; use PresentMon/CapFrameX and LatencyMon for that.

## Build from source

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

Building from source is allowed only to evaluate the software and to prepare contributions (see [LICENSE](LICENSE)); the binaries you build must not be distributed.

```powershell
dotnet build app\WinDiag.sln -c Debug
dotnet test app\WinDiag.sln
pwsh -File tools\publish.ps1 -Scan   # builds dist\ and, if Kaspersky is installed, scans it
```

- `app\WinDiag.Core`: collectors, rules, the optimization engine and the report.
- `app\WinDiag.App`: WPF interface.
- `app\WinDiag.Cli`: headless test tool (`--dump`, `--live`, `--replay-session`, `--fixes`, `--dry-enable`, `--dry-disable`, `--tools`, `--dry-tool`, `--audit`, `--dry-cleanup`, `--business-json`, `--validate-business-json`, `--check-update`, `--download-update`).
- `app\WinDiag.Tests`: xUnit tests.
- `docs\ARCHITECTURE.md`: architecture overview.

## Contributing

Issues and suggestions are welcome, in English or Portuguese. Pull requests are accepted only under the Contributor License Agreement (CLA) described in [.github/CONTRIBUTING.md](.github/CONTRIBUTING.md). To report a vulnerability, see [.github/SECURITY.md](.github/SECURITY.md).

## License

Source-available, not open source: you may use the official releases for free on computers you own or are authorized to administer, including when giving technical support to others, as long as you do not redistribute, resell or charge for the software itself; copying, modifying, redistributing or selling the code or binaries is not allowed without written permission. © 2026 dougllascda. See [LICENSE](LICENSE). Third-party components and their licenses: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
