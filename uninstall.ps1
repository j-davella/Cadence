# Removes the Cadence install and shortcuts. Keeps %APPDATA%\Cadence (your commands) unless -Purge.
param([switch]$Purge)
Get-Process Cadence -ErrorAction SilentlyContinue | Stop-Process -Force
Remove-Item (Join-Path $env:LOCALAPPDATA 'Programs\Cadence') -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item (Join-Path ([Environment]::GetFolderPath('Programs')) 'Cadence.lnk') -Force -ErrorAction SilentlyContinue
Remove-Item (Join-Path ([Environment]::GetFolderPath('Desktop')) 'Cadence.lnk') -Force -ErrorAction SilentlyContinue
Remove-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name Cadence -ErrorAction SilentlyContinue
if ($Purge) { Remove-Item (Join-Path $env:APPDATA 'Cadence') -Recurse -Force -ErrorAction SilentlyContinue }
Write-Host 'Cadence removed.'
