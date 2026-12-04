<#
.SYNOPSIS
  Builds SchoolManagementSystem_Portable.zip from an existing publish folder.
.DESCRIPTION
  The portable package contains the self-contained application plus a "portable.flag" file. When that file is present
  the app stores all data in a "Data" folder next to the executable and never touches %ProgramData%, so it cannot
  overwrite an installed copy's database.
#>
[CmdletBinding()]
param(
    [string]$PublishDir,
    [string]$OutputDir,
    [string]$Version = "1.0.0"
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
if (-not $PublishDir) { $PublishDir = Join-Path $root "artifacts\publish" }
if (-not $OutputDir)  { $OutputDir  = Join-Path $root "release" }
if (-not (Test-Path (Join-Path $PublishDir "SchoolManagementSystem.exe"))) {
    throw "Publish folder '$PublishDir' does not contain SchoolManagementSystem.exe. Run Build-Release.ps1 first."
}

$stage = Join-Path $root "artifacts\portable\SchoolManagementSystem_Portable"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Path $stage -Force | Out-Null
Copy-Item (Join-Path $PublishDir "*") $stage -Recurse -Force

# Marker that switches the app to portable mode.
Set-Content -Path (Join-Path $stage "portable.flag") -Value "This file makes the application store its data in the .\Data folder. Do not delete it." -Encoding UTF8

@"
School Management System $Version - Portable edition

Run SchoolManagementSystem.exe. No installation or administrator rights are needed.

Where your data is stored
  .\Data\Database     the school database (sms.db)
  .\Data\Backups      backups
  .\Data\Logs         log files
  .\Data\Reports      generated reports
  .\Data\Exports      exported files
  .\Data\Attachments  logo and attached files

This data folder is SEPARATE from an installed copy (which uses C:\ProgramData\SchoolManagementSystem).
The two never overwrite each other and can run at the same time.

To move the school to another computer: close the program, copy the whole folder, and run it there.
To back up: close the program and copy the Data folder to a safe place (a USB drive kept off-site).
Keep the folder on a normal disk with write access; do not run it from inside the ZIP file.
"@ | Set-Content -Path (Join-Path $stage "README_PORTABLE.txt") -Encoding UTF8

New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null
$zip = Join-Path $OutputDir "SchoolManagementSystem_Portable.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path $stage -DestinationPath $zip -CompressionLevel Optimal
Write-Host "Portable package: $zip"
