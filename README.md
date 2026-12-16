# RACKSTER — Advanced Windows Task Manager

A Windows-native system monitor and task manager with a dense, fully customizable
cockpit UI. One application, zero telemetry, zero accounts, zero paywall — every
reading comes from your hardware, and every number stays on your machine.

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
  Full sensor access — ETW per-process flow, DRAM counters, SMART, motherboard
  EC chips — requires administrator rights. Un-elevated runs degrade gracefully
  with honest badges instead of silent gaps.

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
2. Double-click it and accept the UAC prompt.
3. Launch Rackster from the Start Menu.

## Build from source

Prerequisites: [.NET 10 SDK](https://dotnet.microsoft.com/download) on Windows,
plus Visual Studio Build Tools (only for the native DRAM probe — the app runs
without it and the DRAM card reports unavailable).

```powershell
git clone <this repo> && cd RACKSTER

# App (self-contained) + installer in one shot:
powershell -ExecutionPolicy Bypass -File installer\build-installer.ps1 -Version 1.0.0

# Or just the app:
dotnet publish src\Rackster.App -c Release -r win-x64 --self-contained true -o out\payload

# Native DRAM probe (optional):
native\build_native.bat
```

The self-test runs headless telemetry checks and writes a plain-text report:

```powershell
dotnet out\payload\Rackster.dll --self-test   # report: %LocalAppData%\Rackster\self-test.txt
```

## Privacy

Zero telemetry. Zero accounts. Zero network calls except the **optional** web
dashboard (off by default): when you enable it, it binds a LAN port behind a
per-launch token and serves read-only telemetry to devices you pair. The local
CA it installs exists solely to make that dashboard's HTTPS trusted on your own
PC — everything is generated locally and is removable via `certmgr.msc`.

## License

See [LICENSE](LICENSE).

## Credits & third-party software

Built by **Rabster Lab**. Bundled fonts (all SIL Open Font License 1.1, texts in
`src/Rackster.App/Fonts/OFL-*.txt`): Rajdhani (Indian Type Foundry), Orbitron
(The Orbitron Project Authors), JetBrains Mono (The JetBrains Mono Project
Authors), Share Tech Mono (Carrois Type Design, Ralph du Carrois).

Dependencies: LibreHardwareMonitorLib (MPL-2.0), Microsoft.Diagnostics.Tracing.TraceEvent
(MIT), QRCoder (MIT), System.Management (MIT). The native DRAM probe's design is
derived from dramtop (MIT). Full list: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
