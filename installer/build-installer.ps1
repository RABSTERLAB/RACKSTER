# Builds the Rackster MSI installer from source.
#
# Prerequisites:
#   - .NET 10 SDK (https://dotnet.microsoft.com/download) - provides both the
#     app publish and the WixToolset.Sdk MSI build (NuGet-restored, no extra tools)
#   - Python 3 (on PATH) for the .wxs generator
#   - VS Build Tools only if you also want the native DRAM probe in the payload
#
# Output: <repo>\public-build\Rackster-Setup-<Version>.msi
param(
    [string]$Version = "1.0.0",
    [string]$Configuration = "Release"
)
$ErrorActionPreference = "Stop"

# Fixed product-family GUID. MUST stay constant across versions so
# MajorUpgrade detects and replaces older installs. Never regenerate.
$UpgradeCode = "CFC59FFA-3A71-43CF-A3D9-AFB04DA59A78"

$root    = Split-Path $PSScriptRoot -Parent
$payload = Join-Path $root "public-build\payload"
$icon    = Join-Path $root "src\Rackster.App\assets\app.ico"

# Clean staging: a stale payload would be published incrementally and keep
# old binaries (including an old RSDS debug directory) in the new MSI.
if (Test-Path $payload) { Remove-Item -Recurse -Force $payload }

Write-Host "==> publish (self-contained, win-x64)"
# DebugType=none: the PE debug directory (RSDS) would otherwise embed this
# build machine's PDB path into every shipped binary.
dotnet publish (Join-Path $root "src\Rackster.App") -c $Configuration -r win-x64 --self-contained true -p:DebugType=none -o $payload
if ($LASTEXITCODE -ne 0) { throw "publish failed" }

# Keep the project license and bundled font notices with the installed app.
Copy-Item -LiteralPath (Join-Path $root "LICENSE"), (Join-Path $root "THIRD-PARTY-NOTICES.md") -Destination $payload
Get-ChildItem -LiteralPath (Join-Path $root "src\Rackster.App\Fonts") -Filter "OFL-*.txt" -File |
    ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $payload }

# Symbols never ship.
Get-ChildItem $payload -Recurse -Filter *.pdb | Remove-Item -Force -ErrorAction SilentlyContinue

# The native DRAM probe rides along when it has been built (native\build_native.bat).
$dll = Join-Path $root "native\bin\rackster_dram.dll"
if (Test-Path $dll) { Copy-Item $dll $payload -Force }

Write-Host "==> generate .wxs"
python (Join-Path $PSScriptRoot "generate-wxs.py") $payload (Join-Path $PSScriptRoot "Rackster.wxs") $Version $icon $UpgradeCode
if ($LASTEXITCODE -ne 0) { throw "wxs generation failed" }

Write-Host "==> build MSI (WixToolset.Sdk)"
dotnet build (Join-Path $PSScriptRoot "Rackster.Installer.wixproj") -c $Configuration -p:Platform=x64
if ($LASTEXITCODE -ne 0) { throw "MSI build failed" }

$built = Get-ChildItem (Join-Path $PSScriptRoot "bin") -Recurse -Filter *.msi |
         Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $built) { throw "no MSI produced" }

$outDir = Join-Path $root "public-build"
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$msi = Join-Path $outDir ("Rackster-Setup-" + $Version + ".msi")
Copy-Item $built.FullName $msi -Force

Write-Host ""
Write-Host ("INSTALLER: " + $msi)
Write-Host ("SHA256:    " + (Get-FileHash $msi -Algorithm SHA256).Hash)
