# Installs VaultHawk Server as a Windows service that starts with Windows.
# Right-click → Run with PowerShell (it asks for administrator rights). Data: C:\ProgramData\VaultHawk Server
$ErrorActionPreference = 'Stop'
if (-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Start-Process powershell -Verb RunAs -ArgumentList "-ExecutionPolicy Bypass -File `"$PSCommandPath`""
    exit
}
$dest = Join-Path $env:ProgramFiles 'VaultHawk Server'
$data = Join-Path $env:ProgramData 'VaultHawk Server'
New-Item -ItemType Directory -Force $dest, $data | Out-Null
if (Get-Service VaultHawkServer -ErrorAction SilentlyContinue) { Stop-Service VaultHawkServer -Force; Start-Sleep 2 }
Copy-Item (Join-Path $PSScriptRoot 'VaultHawkServer.exe') $dest -Force
Copy-Item (Join-Path $PSScriptRoot 'wwwroot') $dest -Recurse -Force
$settings = Join-Path $dest 'appsettings.json'
if (-not (Test-Path $settings)) {
    @{ VaultHawk = @{ Port = 8590; DataFolder = $data } } | ConvertTo-Json | Set-Content $settings -Encoding UTF8
}
if (-not (Get-Service VaultHawkServer -ErrorAction SilentlyContinue)) {
    sc.exe create VaultHawkServer binPath= "`"$dest\VaultHawkServer.exe`"" start= delayed-auto DisplayName= "VaultHawk Server" | Out-Null
    sc.exe description VaultHawkServer "Sync and sharing server for the VaultHawk password manager (web panel on port 8590)." | Out-Null
}
# Restart it if it stops unexpectedly (and when restarted from the web panel)
sc.exe failure VaultHawkServer reset= 86400 actions= restart/3000/restart/3000/restart/10000 | Out-Null
sc.exe failureflag VaultHawkServer 1 | Out-Null
if (-not (Get-NetFirewallRule -DisplayName 'VaultHawk Server' -ErrorAction SilentlyContinue)) {
    New-NetFirewallRule -DisplayName 'VaultHawk Server' -Direction Inbound -Protocol TCP -LocalPort 8590 -Action Allow -Profile Private,Domain | Out-Null
}
Start-Service VaultHawkServer
Write-Host "VaultHawk Server is installed and running. Opening the web panel..."
Start-Process 'http://localhost:8590'
