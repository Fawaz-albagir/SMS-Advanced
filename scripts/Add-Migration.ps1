<#
.SYNOPSIS
  Creates EF Core migrations for the SQLite schema. Run on a developer machine (needs internet once to install dotnet-ef).
.DESCRIPTION
  With no parameters it creates the "InitialCreate" migration only if no migrations exist yet.
  After any entity/configuration change, run:  .\scripts\Add-Migration.ps1 -Name DescribeTheChange
  Production databases are always created through migrations (the app falls back to EnsureCreated only when none exist).
#>
[CmdletBinding()]
param(
    [string]$Name = "InitialCreate"
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root "src\SMS.Persistence\SMS.Persistence.csproj"
$migrations = Join-Path $root "src\SMS.Persistence\Migrations"

if ((Test-Path $migrations) -and ($Name -eq "InitialCreate") -and (Get-ChildItem $migrations -Filter "*.cs" -ErrorAction SilentlyContinue)) {
    Write-Host "Migrations already exist; nothing to do. Use -Name <Description> to add a new one."
    return
}

$tool = dotnet tool list --global 2>$null | Select-String -Pattern "^dotnet-ef\s"
if (-not $tool) {
    Write-Host "Installing dotnet-ef (one-time)..."
    dotnet tool install --global dotnet-ef --version "10.*"
    if ($LASTEXITCODE -ne 0) { throw "Could not install dotnet-ef. Check the internet connection." }
}

dotnet ef migrations add $Name --project $project --startup-project $project --output-dir Migrations
if ($LASTEXITCODE -ne 0) { throw "dotnet ef migrations add failed." }
Write-Host "Migration '$Name' created in src\SMS.Persistence\Migrations. Commit these files."
