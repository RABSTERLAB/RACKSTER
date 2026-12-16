# Third-Party Notices

Rackster bundles or references the following third-party software. License
texts are available at the referenced URLs; the font licenses are bundled in
`src/Rackster.App/Fonts/OFL-*.txt`.

## NuGet dependencies

| Package | Version | License | Source |
|---|---|---|---|
| LibreHardwareMonitorLib | 0.9.6 | Mozilla Public License 2.0 | https://github.com/LibreHardwareMonitor/LibreHardwareMonitor |
| Microsoft.Diagnostics.Tracing.TraceEvent | 4.0.2 | MIT | https://github.com/Microsoft/perfview |
| QRCoder | 1.9.0 | MIT | https://github.com/Shane32/QRCoder |
| System.Management | 11.0.1 | MIT | https://github.com/dotnet/runtime |

LibreHardwareMonitorLib 0.9.5+ uses the **PawnIO** driver (Microsoft-signed,
sandboxed module host) for ring-0 sensor access; it replaces the legacy
WinRing0 driver and is compatible with HVCI/Memory Integrity, Secure Boot and
anti-cheat software. PawnIO is fetched/installed by the sensor library at
runtime, not redistributed here.

## Bundled fonts (SIL Open Font License 1.1)

| Family | Copyright | License text |
|---|---|---|
| Rajdhani | Copyright (c) 2014, Indian Type Foundry | `src/Rackster.App/Fonts/OFL-rajdhani.txt` |
| Orbitron | Copyright 2018 The Orbitron Project Authors | `src/Rackster.App/Fonts/OFL-orbitron.txt` |
| JetBrains Mono | Copyright 2020 The JetBrains Mono Project Authors | `src/Rackster.App/Fonts/OFL-jetbrainsmono.txt` |
| Share Tech Mono | Copyright (c) 2012, Carrois Type Design, Ralph du Carrois | `src/Rackster.App/Fonts/OFL-sharetechmono.txt` |

The fonts are embedded as WPF resources; the OFL permits bundling and embedding
provided the license text and copyright notices accompany the distribution.

## Native code

`native/rackster_dram.c` — the DRAM read-bandwidth ETW/PMC probe — is original
work whose design is derived from the **dramtop** Windows backend (MIT License,
https://github.com/medns/dramtop — attribution noted in the file header).

## Build tooling

- The MSI installer is authored with the **WiX Toolset v6** (MIT,
  https://github.com/wixtoolset/wix). The generator (`installer/generate-wxs.py`)
  and build script (`installer/build-installer.ps1`) are part of this repository.
