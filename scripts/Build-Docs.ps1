<#
.SYNOPSIS
  Copies release text files and converts the guides to PDF into the release folder.
.DESCRIPTION
  PDF conversion uses pandoc + a PDF engine if installed (pandoc with xelatex). If no converter is available the
  Markdown guides are copied instead and a warning is shown; PDFs are never faked.
  Arabic content needs a converter that supports right-to-left text.
#>
[CmdletBinding()]
param([string]$Version = "1.0.0")
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$docs = Join-Path $root "documentation"
$release = Join-Path $root "release"
New-Item -ItemType Directory -Path $release -Force | Out-Null

foreach ($name in @("README.txt", "Release_Notes.txt")) {
    (Get-Content (Join-Path $docs "release\$name") -Raw).Replace("{VERSION}", $Version) |
        Set-Content (Join-Path $release $name) -Encoding UTF8
}

$guides = @{
    "INSTALLATION_GUIDE.md"   = "Installation_Guide"
    "USER_GUIDE.md"           = "User_Manual"
    "BACKUP_RESTORE_GUIDE.md" = "Backup_Restore_Guide"
}
$pandoc = Get-Command pandoc -ErrorAction SilentlyContinue
foreach ($kv in $guides.GetEnumerator()) {
    $src = Join-Path $docs $kv.Key
    $pdf = Join-Path $release ($kv.Value + ".pdf")
    if ($pandoc) {
        & pandoc $src -o $pdf --pdf-engine=xelatex -V mainfont="Segoe UI" -V geometry:margin=2cm 2>$null
        if ($LASTEXITCODE -eq 0 -and (Test-Path $pdf)) { Write-Host "Created $pdf"; continue }
        Write-Warning "pandoc could not create $($kv.Value).pdf (no PDF engine installed?)."
    }
    Copy-Item $src (Join-Path $release ($kv.Value + ".md")) -Force
    Write-Warning "$($kv.Value).pdf was NOT created; copied the Markdown version instead. Open it in Word or a browser and print to PDF, or install pandoc + MiKTeX."
}
