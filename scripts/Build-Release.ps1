<#
.SYNOPSIS
  Builds, tests, publishes and packages the School Management System on Windows 10/11 x64.
.DESCRIPTION
  Steps: prerequisites -> migrations -> restore -> build -> automated tests -> self-contained publish (win-x64)
         -> Inno Setup installer -> portable ZIP -> documentation -> checksums.
  The script stops at the first failure and never reports a step it did not run.
  Requirements on the BUILD machine only: .NET 10 SDK, Inno Setup 6, internet access for the first NuGet restore.
  The built installer and the application need no internet and no .NET installation.
.EXAMPLE
  .\scripts\Build-Release.ps1
.EXAMPLE
  .\scripts\Build-Release.ps1 -Version 1.0.1 -SkipTests
#>
[CmdletBinding()]
param(
    [string]$Version = "1.0.0",
    [switch]$SkipTests,
    [switch]$SkipInstaller,
    [switch]$NoReadyToRun
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$sln = Join-Path $root "SchoolManagementSystem.sln"
$publish = Join-Path $root "artifacts\publish"
$release = Join-Path $root "release"
$summary = [ordered]@{}

function Step($text) { Write-Host ""; Write-Host "=== $text ===" -ForegroundColor Cyan }
function Run($file, [string[]]$arguments) {
    & $file @arguments
    if ($LASTEXITCODE -ne 0) { throw "'$file $($arguments -join ' ')' failed with exit code $LASTEXITCODE." }
}

# ---- 1. prerequisites --------------------------------------------------------
Step "Checking prerequisites"
if ($env:OS -ne "Windows_NT") { throw "This script must run on Windows (the WPF application and Inno Setup are Windows-only)." }
if (-not [Environment]::Is64BitOperatingSystem) { throw "A 64-bit version of Windows is required." }
$sdk = (& dotnet --version) 2>$null
if (-not $sdk) { throw ".NET SDK not found. Install the .NET 10 SDK from https://dotnet.microsoft.com/download" }
if ([int]($sdk.Split('.')[0]) -lt 10) { throw ".NET SDK $sdk found, but version 10 or later is required." }
Write-Host ".NET SDK $sdk"

$iscc = $null
if (-not $SkipInstaller) {
    $candidates = @(
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    )
    $iscc = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $iscc) { $iscc = (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source }
    if (-not $iscc) { throw "Inno Setup 6 not found. Install it from https://jrsoftware.org/isdl.php or run with -SkipInstaller." }
    Write-Host "Inno Setup: $iscc"
}

# ---- 2. migrations -------------------------------------------------------------
Step "Ensuring database migrations exist"
& "$PSScriptRoot\Add-Migration.ps1"
$summary["Migrations"] = "present"

# ---- 3. restore + build ----------------------------------------------------------
Step "Restore"
Run dotnet @("restore", $sln)
Step "Build (Release)"
Run dotnet @("build", $sln, "-c", "Release", "--no-restore", "-p:Version=$Version")
$summary["Build"] = "succeeded"

# ---- 4. tests -------------------------------------------------------------------
if ($SkipTests) {
    Write-Warning "Tests skipped by request. This build is NOT verified."
    $summary["Tests"] = "SKIPPED"
} else {
    Step "Automated tests"
    Run dotnet @("test", $sln, "-c", "Release", "--no-build", "--logger", "trx;LogFileName=results.trx", "--results-directory", (Join-Path $root "artifacts\test-results"))
    $summary["Tests"] = "passed (see artifacts\test-results)"
}

# ---- 5. publish -------------------------------------------------------------------
Step "Publishing self-contained win-x64"
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
$pubArgs = @("publish", (Join-Path $root "src\SMS.Presentation\SMS.Presentation.csproj"),
    "-c", "Release", "-r", "win-x64", "--self-contained", "true", "-o", $publish,
    "-p:Version=$Version", "-p:DebugType=none", "-p:DebugSymbols=false", "-p:PublishTrimmed=false", "-p:PublishSingleFile=false")
if (-not $NoReadyToRun) { $pubArgs += "-p:PublishReadyToRun=true" }
Run dotnet $pubArgs

foreach ($required in @("SchoolManagementSystem.exe", "coreclr.dll", "hostfxr.dll")) {
    if (-not (Test-Path (Join-Path $publish $required))) { throw "Publish output is missing '$required'; the package would not be self-contained." }
}
if (Test-Path (Join-Path $publish "portable.flag")) { throw "portable.flag must not be in the installer payload." }
$summary["Publish"] = $publish

# ---- 6. installer ------------------------------------------------------------------
New-Item -ItemType Directory -Path $release -Force | Out-Null
if ($SkipInstaller) {
    $summary["Installer"] = "SKIPPED"
} else {
    Step "Building installer (Inno Setup)"
    $setup = Join-Path $release "SchoolManagementSystem_Setup.exe"
    if (Test-Path $setup) { Remove-Item $setup -Force }
    Run $iscc @("/Qp", "/DAppVersion=$Version", "/DPublishDir=$publish", (Join-Path $root "installer\SchoolManagementSystem.iss"))
    if (-not (Test-Path $setup)) { throw "ISCC finished but $setup was not created." }
    $summary["Installer"] = $setup
}

# ---- 7. portable zip -----------------------------------------------------------------
Step "Building portable package"
& "$PSScriptRoot\Package-Portable.ps1" -PublishDir $publish -OutputDir $release -Version $Version
$summary["Portable"] = Join-Path $release "SchoolManagementSystem_Portable.zip"

# ---- 8. documentation ------------------------------------------------------------------
Step "Documentation"
& "$PSScriptRoot\Build-Docs.ps1" -Version $Version
$summary["Docs"] = "see release folder"

# ---- 9. checksums -----------------------------------------------------------------------
Step "Checksums"
Get-ChildItem $release -File | Where-Object { $_.Name -ne "SHA256SUMS.txt" } |
    ForEach-Object { "{0}  {1}" -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash, $_.Name } |
    Set-Content (Join-Path $release "SHA256SUMS.txt") -Encoding ASCII

Step "Summary"
$summary.GetEnumerator() | ForEach-Object { "{0,-12} {1}" -f $_.Key, $_.Value }
Write-Host ""
Write-Host "Automated tests cover the data/security layers only. Installation, UI, Arabic printing, backup/restore and uninstall"
Write-Host "must still be verified on a clean Windows machine: see documentation\INSTALL_TEST_CHECKLIST.md" -ForegroundColor Yellow
