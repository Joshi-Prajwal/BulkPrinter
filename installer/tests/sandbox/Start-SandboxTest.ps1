# Clean-PC installer tests in Windows Sandbox (a throw-away Windows; nothing is installed on this PC).
# Needs the Windows feature "Windows Sandbox" (Windows 10/11 Pro or Enterprise). Build first:
#   tools\build-release.ps1 -UpgradeTest
# then run this script. It writes FolderToPaper-Tests.wsb (dist\ read-only, a results folder read-write, these scripts
# read-only) and starts the Sandbox, which runs Run-InSandbox.ps1 by itself and shuts down when done.
# Results: installer\tests\results\<time>\ (copy the logs to docs\installer-test-logs\ afterwards).
param([string]$Repo = (Split-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) -Parent))
$ErrorActionPreference = 'Stop'
$sandbox = Join-Path $env:windir 'System32\WindowsSandbox.exe'
if (-not (Test-Path $sandbox)) { throw 'Windows Sandbox is not turned on on this PC (Windows features: "Windows Sandbox").' }
$dist = Join-Path $Repo 'dist'
if (-not (Test-Path (Join-Path $dist 'upgrade-test'))) { throw 'Build with tools\build-release.ps1 -UpgradeTest first.' }
$results = Join-Path $Repo ("installer\tests\results\" + (Get-Date -Format 'yyyy-MM-dd_HH-mm'))
New-Item -ItemType Directory -Force $results | Out-Null
$wsb = @"
<Configuration>
  <Networking>Disable</Networking>
  <MappedFolders>
    <MappedFolder><HostFolder>$dist</HostFolder><SandboxFolder>C:\dist</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
    <MappedFolder><HostFolder>$PSScriptRoot</HostFolder><SandboxFolder>C:\tests</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
    <MappedFolder><HostFolder>$results</HostFolder><SandboxFolder>C:\results</SandboxFolder><ReadOnly>false</ReadOnly></MappedFolder>
  </MappedFolders>
  <LogonCommand>
    <Command>powershell.exe -NoProfile -ExecutionPolicy Bypass -File C:\tests\Run-InSandbox.ps1</Command>
  </LogonCommand>
</Configuration>
"@
$file = Join-Path $results 'FolderToPaper-Tests.wsb'
Set-Content $file $wsb -Encoding utf8
Start-Process $sandbox $file
"Sandbox started; results will appear in $results (summary.txt when finished)."
