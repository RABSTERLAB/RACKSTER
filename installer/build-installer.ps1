# Builds the Rackster MSI installer from source.
#
# Prerequisites:
#   - .NET 10 SDK (https://dotnet.microsoft.com/download) - provides both the
#     app publish and the WixToolset.Sdk MSI build (NuGet-restored, no extra tools).
#     The SDK's bundled runtime must be a stable .NET 10 at 10.0.16 or later;
#     the runtime gate below enforces this against the STAGED PAYLOAD (what
#     actually ships), not against whatever SDK happens to be installed.
#   - Python 3 (on PATH) for the .wxs generator
#   - Visual Studio C++ x64 Build Tools (required: native DRAM counter)
#
# The installer version is DERIVED from <Version> in
# src\Rackster.App\Rackster.App.csproj - there is no hard-coded default.
# -Version is optional; when supplied it must match the app version
# (normalized to 4 parts), otherwise the build is rejected before publishing.
#
# Output: <repo>\public-build\Rackster-Setup-<Version>.msi
param(
    [string]$Version = "",
    [string]$Configuration = "Release"
)
$ErrorActionPreference = "Stop"

# Verifies the staged payload's runtime. Requires BOTH Microsoft.NETCore.App
# and Microsoft.WindowsDesktop.App to be present, stable (numeric-only) and a
# .NET 10 version at 10.0.16 or later. Throws with the specific violation.
# Dot-source this script (. .\build-installer.ps1) to load just this function
# for unit tests - the build itself is skipped when dot-sourced.
function Assert-PublishedRuntime {
    param([Parameter(Mandatory = $true)][string]$PayloadDir)

    $rcPath = Join-Path $PayloadDir "Rackster.runtimeconfig.json"
    if (-not (Test-Path -LiteralPath $rcPath)) {
        throw "RUNTIME GATE FAILED: Rackster.runtimeconfig.json not found in the staged payload ($PayloadDir). A self-contained win-x64 publish must stage it; without it the MSI cannot carry a verifiable runtime."
    }

    $rc = $null
    try { $rc = Get-Content -LiteralPath $rcPath -Raw | ConvertFrom-Json }
    catch { throw "RUNTIME GATE FAILED: cannot parse $rcPath - $($_.Exception.Message)" }

    $min = [version]"10.0.16"
    $found = @{}
    if ($rc.runtimeOptions -and $rc.runtimeOptions.includedFrameworks) {
        foreach ($fw in @($rc.runtimeOptions.includedFrameworks)) {
            if ($fw.name) { $found[[string]$fw.name] = [string]$fw.version }
        }
    }

    foreach ($name in @("Microsoft.NETCore.App", "Microsoft.WindowsDesktop.App")) {
        if (-not $found.ContainsKey($name)) {
            $have = if ($found.Count -gt 0) { ($found.Keys | Sort-Object) -join ", " } else { "none" }
            throw "RUNTIME GATE FAILED: $name is missing from the staged Rackster.runtimeconfig.json. The self-contained publish must bundle both Microsoft.NETCore.App and Microsoft.WindowsDesktop.App at $min or later. Found: $have."
        }
        $v = $found[$name]
        if ($v -notmatch '^\d+\.\d+\.\d+(\.\d+)?$') {
            throw "RUNTIME GATE FAILED: $name = '$v' is not a stable release version. Prerelease/preview runtimes are rejected; required is a stable .NET 10 version at $min or later."
        }
        $ver = [version]$v
        if ($ver.Major -ne 10) {
            throw "RUNTIME GATE FAILED: $name = '$v' is not a .NET 10 runtime (major $($ver.Major)). Required is a stable .NET 10 version at $min or later."
        }
        if ($ver -lt $min) {
            throw "RUNTIME GATE FAILED: $name = '$v' is older than the required $min. The SDK used for publish bundles this runtime - rebuild with an SDK whose bundled .NET 10 runtime is $min or later (verify: dotnet --list-runtimes under that SDK root)."
        }
        Write-Host ("    runtime gate OK: " + $name + " = " + $v)
    }
}

# Dot-source guard: ". .\build-installer.ps1" defines the function above and
# returns without running the build (used by the gate unit tests).
if ($MyInvocation.InvocationName -eq ".") { return }

# Fixed product-family GUID. MUST stay constant across versions so
# MajorUpgrade detects and replaces older installs. Never regenerate.
$UpgradeCode = "CFC59FFA-3A71-43CF-A3D9-AFB04DA59A78"

$root    = Split-Path $PSScriptRoot -Parent
$payload = Join-Path $root "public-build\payload"
$icon    = Join-Path $root "src\Rackster.App\assets\app.ico"
$csproj  = Join-Path $root "src\Rackster.App\Rackster.App.csproj"

# --- derive the installer version from the app project ----------------------
if (-not (Test-Path -LiteralPath $csproj)) { throw "installer: cannot find $csproj" }
[xml]$cs = Get-Content -LiteralPath $csproj -Raw
$verNode = $cs.SelectSingleNode("//Version")
if (-not $verNode -or -not $verNode.InnerText.Trim()) {
    throw "installer: no <Version> element in $csproj - cannot derive the installer version. Add <Version>x.y.z</Version> to the app's PropertyGroup."
}
$appVersion = $verNode.InnerText.Trim()
if ($appVersion -notmatch '^\d+(\.\d+)*$') {
    throw "installer: csproj <Version> '$appVersion' is not a numeric version"
}
if ($Version) {
    $a = (($appVersion.Split(".") + @("0", "0", "0", "0"))[0..3] -join ".")
    $b = (($Version.Split(".") + @("0", "0", "0", "0"))[0..3] -join ".")
    if ($a -ne $b) {
        throw "installer: -Version '$Version' does not match the app version '$appVersion' from Rackster.App.csproj. The installer version is derived from the app - omit -Version or pass '$appVersion'."
    }
}
$msiVersion = $appVersion
if ($Version) { Write-Host "==> installer version: $msiVersion (csproj, matches -Version)" }
else          { Write-Host "==> installer version: $msiVersion (derived from csproj <Version>)" }

# Compile from the same checkout on every installer build. Never publish an MSI
# that silently omits the counter or reuses a stale DLL after a failed compile.
Write-Host "==> build native DRAM counter (x64)"
$nativeBuild = Join-Path $root "native\build_native.bat"
& $nativeBuild
if ($LASTEXITCODE -ne 0) { throw "Native DRAM counter build failed" }
$dll = Join-Path $root "native\bin\rackster_dram.dll"
if (-not (Test-Path -LiteralPath $dll -PathType Leaf) -or (Get-Item -LiteralPath $dll).Length -eq 0) {
    throw "Native DRAM counter build did not produce rackster_dram.dll"
}

# Clean staging: a stale payload would be published incrementally and keep
# old binaries (including an old RSDS debug directory) in the new MSI.
if (Test-Path -LiteralPath $payload) {
    $resolvedPayload = (Resolve-Path -LiteralPath $payload).Path
    if ($resolvedPayload -ne (Join-Path $root "public-build\payload") -or
        (Get-Item -LiteralPath $resolvedPayload).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw "Unexpected staging path: $resolvedPayload"
    }
    Remove-Item -LiteralPath $resolvedPayload -Recurse -Force
}

Write-Host "==> publish (self-contained, win-x64)"
# DebugType=none: the PE debug directory (RSDS) would otherwise embed this
# build machine's PDB path into every shipped binary.
dotnet publish (Join-Path $root "src\Rackster.App") -c $Configuration -r win-x64 --self-contained true -p:DebugType=none -o $payload
if ($LASTEXITCODE -ne 0) { throw "publish failed" }

# --- runtime gate: verify what was ACTUALLY published, before any MSI build --
Write-Host "==> runtime gate (staged payload)"
Assert-PublishedRuntime $payload

# Keep the project license and bundled font notices with the installed app.
Copy-Item -LiteralPath (Join-Path $root "LICENSE"), (Join-Path $root "THIRD-PARTY-NOTICES.md") -Destination $payload
Get-ChildItem -LiteralPath (Join-Path $root "src\Rackster.App\Fonts") -Filter "OFL-*.txt" -File |
    ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $payload }

# Symbols never ship.
Get-ChildItem $payload -Recurse -Filter *.pdb | Remove-Item -Force -ErrorAction SilentlyContinue

# Explicitly stage and verify the required native helper, even if MSBuild's
# optional app-only content item did not copy it.
Copy-Item -LiteralPath $dll -Destination $payload -Force
$stagedDll = Join-Path $payload "rackster_dram.dll"
if ((Get-FileHash -LiteralPath $dll).Hash -ne (Get-FileHash -LiteralPath $stagedDll).Hash) {
    throw "Native DRAM counter payload verification failed"
}

Write-Host "==> generate .wxs"
python (Join-Path $PSScriptRoot "generate-wxs.py") $payload (Join-Path $PSScriptRoot "Rackster.wxs") $msiVersion $icon $UpgradeCode
if ($LASTEXITCODE -ne 0) { throw "wxs generation failed" }

Write-Host "==> build MSI (WixToolset.Sdk)"
# Clean stale installer output so the MSI selection can never pick an old build.
$installerBin = Join-Path $PSScriptRoot "bin"
if (Test-Path -LiteralPath $installerBin) {
    $resolvedBin = (Resolve-Path -LiteralPath $installerBin).Path
    if ($resolvedBin -ne $installerBin -or
        (Get-Item -LiteralPath $resolvedBin).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw "Unexpected installer output path: $resolvedBin"
    }
    Remove-Item -LiteralPath $resolvedBin -Recurse -Force
}
dotnet build (Join-Path $PSScriptRoot "Rackster.Installer.wixproj") -c $Configuration -p:Platform=x64
if ($LASTEXITCODE -ne 0) { throw "MSI build failed" }

$built = Get-ChildItem (Join-Path $PSScriptRoot "bin") -Recurse -Filter *.msi |
         Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $built) { throw "no MSI produced" }

$outDir = Join-Path $root "public-build"
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$msi = Join-Path $outDir ("Rackster-Setup-" + $msiVersion + ".msi")
Copy-Item $built.FullName $msi -Force

Write-Host ""
Write-Host ("INSTALLER: " + $msi)
Write-Host ("SHA256:    " + (Get-FileHash $msi -Algorithm SHA256).Hash)
