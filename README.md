# RACKSTER — Advanced Windows Task Manager

A Windows-native system monitor and task manager with a dense, fully customizable
cockpit UI. No account, paywall, or usage telemetry. Monitoring data stays local
unless you enable the optional LAN dashboard.

## Features

- **Live telemetry** — per-core CPU matrix, RAM, DRAM read bandwidth (ETW PMC
  counters), disk SMART health, GPU load/clocks/VRAM/power, per-process network
  flow, fan RPM (GPU + motherboard super-I/O), thermal gauges with session peaks.
- **Honest by design** — a sensor that cannot be read shows an em-dash or a
  status badge, never a fabricated number. No random idle values, no fake data.
- **Your layout** — every Overview card is draggable (corner grip), resizable,
  tear-off-able into its own independent window, and closable; arrangements and
  presets persist. 10+ visualization styles per card.
- **Your look** — 7 skins, accent colors, per-role color fine-tuning, display
  faces, card frames; everything applies live from the APPEARANCE window.
- **Task control** — process manager (flat/tree, search, priority control with
  critical-process guards) and service manager.
- **Operations** — threshold alert toasts, session logging with CSV export,
  mini HUD overlay (Ctrl+Alt+H), start-with-Windows toggle, optional LAN web
  dashboard with local CA (HTTPS, token-gated, **off by default**).
- **Settings export/import** — move your whole setup to another PC or keep a backup.

## Requirements

- Windows 10/11, x64. No runtime prerequisites — the app ships self-contained.
- **Elevation:** Rackster runs elevated by default (one UAC prompt at launch).
  Some sensors and counters need administrator rights, a compatible driver, or
  hardware support. Rackster marks readings it cannot access as unavailable.
- The MSI does not install PawnIO. Some hardware sensors need that driver
  installed separately. The standard MSI bundles the native DRAM probe. Live readings still require
  supported CPU performance counters and administrator elevation.

## Sensor stack (what talks to the hardware)

| Data | Source |
|---|---|
| CPU/GPU temps, clocks, power, VRAM | LibreHardwareMonitorLib 0.9.6 (MPL-2.0) and its PawnIO signed driver (Microsoft-signed, HVCI/Secure Boot compatible, accepted by anti-cheats) |
| DRAM read bandwidth | Custom ETW PMC probe — `native/rackster_dram.c` (design derived from the MIT-licensed dramtop Windows backend) |
| Disk health | WMI `MSFT_PhysicalDisk` + SMART failure-prediction counters, multi-source matched |
| Motherboard fans/temps | LPC super-I/O EC chips via the sensor library (board-dependent; many boards expose nothing → honest badge) |
| Network flow | Windows ETW kernel-network session + IP Helper adapter totals |

Everything is detected at runtime — there are no board- or vendor-specific names
anywhere in the code. If a machine doesn't expose a sensor, Rackster says so.

## Install

1. Download `Rackster-Setup-<version>.msi` from [Releases](../../releases).
2. Run the MSI and review the Apache 2.0 license in the setup wizard.
3. Launch Rackster from the Start Menu.

## Build from source

To build the MSI on Windows, install a [.NET 10 SDK](https://dotnet.microsoft.com/download)
that publishes both the .NET and Windows Desktop runtimes at stable 10.0.16 or
later within .NET 10, and make sure Python 3 is on your PATH. Install Visual Studio C++ x64 Build
Tools (the Desktop development with C++ workload). The installer
script checks both runtimes in the published payload. It uses the app project's
version automatically; if you pass `-Version`, it must match.

```powershell
git clone https://github.com/RABSTERLAB/RACKSTER.git
Set-Location RACKSTER

# App (self-contained) + installer in one shot:
powershell -ExecutionPolicy Bypass -File installer\build-installer.ps1

# Or just the app:
dotnet publish src\Rackster.App -c Release -r win-x64 --self-contained true -o out\payload
```

The MSI is written to `public-build\Rackster-Setup-<version>.msi`. The installer
build compiles the native DRAM probe from source and refuses to package an MSI
without it. For an app-only publish with DRAM support, run
`native\build_native.bat` before `dotnet publish`.

The self-test runs headless telemetry checks and writes a plain-text report:

```powershell
dotnet out\payload\Rackster.dll --self-test   # report: %LocalAppData%\Rackster\self-test.txt
```

## Privacy

Rackster does not require an account or send usage telemetry. On the Network
page, **Resolve names** is on by default. It uses Windows' DNS resolver to look
up hostnames for remote IP addresses, which can generate DNS queries. Turn it
off to show IP addresses without those lookups.

The **optional** web dashboard is off by default. When enabled, it serves
read-only monitoring data over HTTPS on your LAN, protected by a per-launch
token. Its locally generated certificate authority can be removed via
`certmgr.msc`.

## License

Rackster is licensed under the [Apache License 2.0](LICENSE). The MSI shows the
license in setup and installs it alongside the [third-party notices](THIRD-PARTY-NOTICES.md)
and bundled font licenses.

## Credits & third-party software

Built by **Rabster Lab**. Bundled fonts (all SIL Open Font License 1.1, texts in
`src/Rackster.App/Fonts/OFL-*.txt`): Rajdhani (Indian Type Foundry), Orbitron
(The Orbitron Project Authors), JetBrains Mono (The JetBrains Mono Project
Authors), Share Tech Mono (Carrois Type Design, Ralph du Carrois).

Dependencies: LibreHardwareMonitorLib (MPL-2.0), Microsoft.Diagnostics.Tracing.TraceEvent
(MIT), QRCoder (MIT), System.Management (MIT). The native DRAM probe's design is
derived from dramtop (MIT). Full list: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
