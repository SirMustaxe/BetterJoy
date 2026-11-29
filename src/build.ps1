# BetterJoy build script (offline: uses only the local .NET SDK, the .NET Framework csc and the Windows SDK).
#
#   .\build.ps1             build + deploy into the app folder (skipped with a warning while BetterJoy is running)
#   .\build.ps1 -Test       also build and run the test suite (src\Tests); fails the build on any failed test
#   .\build.ps1 -Package    also create a clean release in dist\BetterJoy_v<version> plus a .zip (no logs/user data)
param(
    [switch]$Test,
    [switch]$Package
)

$ErrorActionPreference = "Stop"
$srcDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$outRoot = Split-Path -Parent $srcDir
$scratch = Join-Path $srcDir ".build_home"
New-Item -ItemType Directory -Force -Path $scratch | Out-Null

$env:APPDATA = $scratch
$env:LOCALAPPDATA = $scratch
$env:DOTNET_CLI_HOME = $scratch

$proj = Join-Path $srcDir "BetterJoyForCemu.csproj"
$nugetCfg = Join-Path $srcDir "NuGet.Config"
$binDir = Join-Path $srcDir "bin\Release"
$appFiles = @("BetterJoyForCemu.exe", "BetterJoyForCemu.dll", "BetterJoyForCemu.deps.json", "BetterJoyForCemu.runtimeconfig.json")

dotnet build $proj -c Release "-p:RestoreConfigFile=$nugetCfg"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

# ---- BtPairHelper: native WinRT pairing helper ----
# Compiled with the .NET Framework csc that ships with Windows (it projects WinRT natively), so the offline build
# does not need the Microsoft.Windows.SDK.NET NuGet package.
$fw = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319"
$csc = Join-Path $fw "csc.exe"
$winmd = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\UnionMetadata\*\Windows.winmd" -ErrorAction SilentlyContinue |
    Where-Object { $_.Directory.Name -match '^\d+(\.\d+){3}$' } |
    Sort-Object { [version]$_.Directory.Name } -Descending | Select-Object -First 1
$helperOut = Join-Path $binDir "BtPairHelper.exe"
if ((Test-Path $csc) -and $winmd) {
    $cscArgs = @(
        "/nologo", "/target:exe", "/platform:x64", "/optimize+", "/out:$helperOut",
        "/r:$($winmd.FullName)",
        "/r:$fw\System.Runtime.dll", "/r:$fw\System.Runtime.WindowsRuntime.dll",
        "/r:$fw\System.Threading.Tasks.dll", "/r:$fw\System.Runtime.InteropServices.WindowsRuntime.dll",
        (Join-Path $srcDir "Tools\BtPairHelper.cs")
    )
    & $csc @cscArgs
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    Write-Host "BtPairHelper built against $($winmd.FullName)"
} else {
    Write-Warning "Windows SDK (UnionMetadata\Windows.winmd) not found: BtPairHelper skipped; pairing falls back to Win32/PowerShell."
}

# ---- Tests ----
if ($Test) {
    $testProj = Join-Path $srcDir "Tests\BetterJoy.Tests.csproj"
    dotnet build $testProj -c Release "-p:RestoreConfigFile=$nugetCfg"
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    & (Join-Path $srcDir "Tests\bin\Release\BetterJoy.Tests.exe")
    if ($LASTEXITCODE -ne 0) {
        Write-Error "$LASTEXITCODE test(s) failed."
        exit 1
    }
}

# ---- Deploy into the app folder ----
if (Get-Process BetterJoyForCemu -ErrorAction SilentlyContinue) {
    Write-Warning "BetterJoy is running: build is in $binDir but was NOT copied to $outRoot. Close BetterJoy and run again."
} else {
    foreach ($file in $appFiles) {
        Copy-Item (Join-Path $binDir $file) (Join-Path $outRoot $file) -Force
    }
    if (Test-Path $helperOut) { Copy-Item $helperOut (Join-Path $outRoot "BtPairHelper.exe") -Force }
    Write-Host "Build and deployment to $outRoot succeeded."
}

# ---- Clean release package ----
if ($Package) {
    [xml]$csproj = Get-Content $proj
    $version = ($csproj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
    $distRoot = Join-Path $outRoot "dist"
    $pkgDir = Join-Path $distRoot "BetterJoy_v$version"
    if (Test-Path $pkgDir) { Remove-Item -LiteralPath $pkgDir -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $pkgDir | Out-Null

    # Program files come from the fresh build; dependencies and drivers from the app folder.
    foreach ($file in $appFiles) { Copy-Item (Join-Path $binDir $file) $pkgDir }
    if (Test-Path $helperOut) { Copy-Item $helperOut $pkgDir }
    foreach ($dep in @("Nefarius.ViGEm.Client.dll", "WindowsInput.dll", "Crc32.NET.dll", "LICENSE", "! Install the drivers in the Drivers folder")) {
        $path = Join-Path $outRoot $dep
        if (Test-Path -LiteralPath $path) { Copy-Item -LiteralPath $path $pkgDir }
    }
    foreach ($dir in @("x64", "x86", "Drivers", "profiles")) {
        $path = Join-Path $outRoot $dir
        if (Test-Path $path) { Copy-Item $path (Join-Path $pkgDir $dir) -Recurse }
    }

    # Clean default config (the app folder's config holds this PC's settings and per-controller assignments).
    $cleanConfig = Join-Path $srcDir "Defaults\BetterJoyForCemu.exe.config"
    if (Test-Path $cleanConfig) { Copy-Item $cleanConfig $pkgDir }

    $zip = Join-Path $distRoot "BetterJoy_v$version.zip"
    if (Test-Path $zip) { Remove-Item -LiteralPath $zip -Force }
    Compress-Archive -Path (Join-Path $pkgDir "*") -DestinationPath $zip
    Write-Host "Release package: $pkgDir"
    Write-Host "Release zip:     $zip"
    Write-Host "Excluded on purpose: src, logs, settings, calibration.json, 3rdPartyControllers, backups."
}
