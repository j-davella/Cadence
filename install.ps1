# Installs Cadence for the current user (no admin needed):
#   %LOCALAPPDATA%\Programs\Cadence  + Start Menu shortcut (+ optional desktop shortcut)
# Your own commands live in %APPDATA%\Cadence\commands.txt and are never overwritten.
param([switch]$Desktop, [switch]$NoLaunch)
$ErrorActionPreference = 'Stop'
$src = $PSScriptRoot
if (-not (Test-Path "$src\Cadence.exe")) { & cmd /c "`"$src\build.bat`""; if ($LASTEXITCODE) { throw 'build failed' } }

$dest = Join-Path $env:LOCALAPPDATA 'Programs\Cadence'
Get-Process Cadence -ErrorAction SilentlyContinue | ForEach-Object { $_.Kill(); $_.WaitForExit(5000) | Out-Null }
New-Item -ItemType Directory -Force $dest | Out-Null
Copy-Item "$src\Cadence.exe", "$src\commands.txt", "$src\README.md", "$src\app.ico" $dest -Force

$ws = New-Object -ComObject WScript.Shell
function New-Link($path) {
  $l = $ws.CreateShortcut($path)
  $l.TargetPath = "$dest\Cadence.exe"; $l.WorkingDirectory = $dest
  $l.IconLocation = "$dest\Cadence.exe,0"; $l.Description = 'Voice commands for SolidWorks'
  $l.Save()
}
New-Link (Join-Path ([Environment]::GetFolderPath('Programs')) 'Cadence.lnk')
if ($Desktop) { New-Link (Join-Path ([Environment]::GetFolderPath('Desktop')) 'Cadence.lnk') }

Write-Host "Installed to $dest (Start Menu: Cadence)"
if (-not $NoLaunch) { Start-Process "$dest\Cadence.exe" }
