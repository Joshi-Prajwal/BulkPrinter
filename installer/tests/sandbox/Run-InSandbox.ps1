# Runs INSIDE Windows Sandbox only (started by Start-SandboxTest.ps1). Never run this on a real PC: it installs and
# uninstalls FolderToPaper. C:\dist = release files (read-only), C:\results = logs (read-write).
$ErrorActionPreference = 'Continue'
if ($env:USERNAME -ne 'WDAGUtilityAccount') { throw 'This script runs only inside Windows Sandbox.' }
$R = 'C:\results'
$summary = Join-Path $R 'summary.txt'
function Say($t) { $line = "$(Get-Date -Format 'HH:mm:ss') $t"; Add-Content $summary $line; $line }
function Check([bool]$ok, $what) { Say ("{0} {1}" -f $(if ($ok) { 'ok  ' } else { 'FAIL' }), $what) }
$msi = (Get-ChildItem C:\dist -Filter 'FolderToPaper-*-x64.msi' | Select-Object -First 1).FullName
$exe = (Get-ChildItem C:\dist -Filter 'FolderToPaper-*-Setup.exe' | Select-Object -First 1).FullName
$msiNext = (Get-ChildItem C:\dist\upgrade-test -Filter '*.msi' | Select-Object -First 1).FullName
$app = 'C:\Program Files\FolderToPaper\FolderToPaper.exe'
$data = Join-Path $env:APPDATA 'FolderToPaper'

function Arp { @(Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*' -ErrorAction SilentlyContinue | Where-Object DisplayName -eq 'FolderToPaper') }
function Msi([string[]]$a, $log) { (Start-Process msiexec.exe -ArgumentList ($a + @('/l*v', "`"$R\$log`"")) -Wait -PassThru).ExitCode }
function SelfTest($name) {
    $p = Start-Process $app -ArgumentList '--selftest' -Wait -PassThru
    Copy-Item (Join-Path $data 'logs\selftest.json') "$R\selftest-$name.json" -ErrorAction SilentlyContinue
    Check ($p.ExitCode -eq 0) "self-test ($name) exit code $($p.ExitCode)"
}
function WindowOpens($name) {
    $p = Start-Process $app -PassThru
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($p.MainWindowHandle -eq 0 -and $sw.ElapsedMilliseconds -lt 30000) { Start-Sleep -Milliseconds 200; $p.Refresh() }
    Check ($p.MainWindowHandle -ne 0) "window opens ($name) in $($sw.ElapsedMilliseconds) ms, title '$($p.MainWindowTitle)'"
    $p.CloseMainWindow() | Out-Null; $p.WaitForExit(15000) | Out-Null
}
function Installed($name) {
    Check (Test-Path $app) "$name : program files present"
    Check (Test-Path 'C:\Program Files\FolderToPaper\licenses\pdfium.txt') "$name : licence texts present"
    Check (Test-Path 'C:\Program Files\FolderToPaper\FolderToPaper.PdfWorker.exe') "$name : PDF reader worker present"
    Check (Test-Path "$env:ProgramData\Microsoft\Windows\Start Menu\Programs\FolderToPaper.lnk") "$name : Start menu shortcut"
    Check (Test-Path "$env:PUBLIC\Desktop\FolderToPaper.lnk") "$name : desktop shortcut"
    $arp = Arp
    Check ($arp.Count -eq 1) "$name : one Add/Remove entry ($($arp.Count)): $($arp.DisplayVersion) by $($arp.Publisher)"
}
function Removed($name) {
    Check (-not (Test-Path $app)) "$name : program files removed"
    Check (-not (Test-Path "$env:PUBLIC\Desktop\FolderToPaper.lnk")) "$name : desktop shortcut removed"
    Check ((Arp).Count -eq 0) "$name : Add/Remove entry removed"
    Check (Test-Path (Join-Path $data "logs")) "$name : user data kept (the data folder is still there)"
}

Say "Sandbox: $((Get-CimInstance Win32_OperatingSystem).Caption) $((Get-CimInstance Win32_OperatingSystem).Version)"
Say "Printers: $((Get-Printer | Select-Object -ExpandProperty Name) -join ', ')"

# (1) MSI silent install, checks, self-test, window, uninstall.
Check ((Msi @('/i', "`"$msi`"", '/qn') 'msi-install.log') -eq 0) 'MSI silent install'
Installed 'MSI'
SelfTest 'msi'
WindowOpens 'msi'
Check ((Msi @('/x', "`"$msi`"", '/qn') 'msi-uninstall.log') -eq 0) 'MSI silent uninstall'
Removed 'MSI'

# (2) EXE silent install and uninstall.
$p = Start-Process $exe -ArgumentList @('/quiet', '/log', "$R\exe-install.log") -Wait -PassThru
Check ($p.ExitCode -eq 0) "EXE silent install exit code $($p.ExitCode)"
Installed 'EXE'
SelfTest 'exe'
$p = Start-Process $exe -ArgumentList @('/uninstall', '/quiet', '/log', "$R\exe-uninstall.log") -Wait -PassThru
Check ($p.ExitCode -eq 0) "EXE silent uninstall exit code $($p.ExitCode)"
Removed 'EXE'

# (3) Upgrade to the next version, then try the older one again (refused).
Msi @('/i', "`"$msi`"", '/qn') 'upgrade-1-old.log' | Out-Null
$before = (Get-Item $app).VersionInfo.FileVersion
Check ((Msi @('/i', "`"$msiNext`"", '/qn') 'upgrade-2-new.log') -eq 0) 'install the newer MSI over the older one'
$arp = Arp
Check ($arp.Count -eq 1 -and $arp[0].DisplayVersion -like '0.9.1*') "one entry after the upgrade: $($arp.DisplayVersion -join ', ') (file version before $before)"
Check (Test-Path (Join-Path $data "logs")) "user data kept after the upgrade"
$code = Msi @('/i', "`"$msi`"", '/qn') 'upgrade-3-older-refused.log'
Check ($code -ne 0) "the older MSI is refused (exit code $code)"
Check ((Select-String "$R\upgrade-3-older-refused.log" -Pattern 'A newer version of FolderToPaper is already installed.' -Quiet)) 'refusal message in the log'
Msi @('/x', "`"$msiNext`"", '/qn') 'upgrade-4-uninstall.log' | Out-Null

# (4) Repair: delete a program file, repair, it is back.
Msi @('/i', "`"$msi`"", '/qn') 'repair-1-install.log' | Out-Null
Remove-Item 'C:\Program Files\FolderToPaper\THIRD-PARTY-NOTICES.md' -Force
Check ((Msi @('/fa', "`"$msi`"", '/qn') 'repair-2-repair.log') -eq 0) 'repair'
Check (Test-Path 'C:\Program Files\FolderToPaper\THIRD-PARTY-NOTICES.md') 'repair put the deleted file back'

# (5) Install while FolderToPaper is running (same version over itself): Restart Manager asks it to close; never killed.
$running = Start-Process $app -PassThru; Start-Sleep 5
$code = Msi @('/i', "`"$msi`"", '/qn', 'REINSTALL=ALL', 'REINSTALLMODE=vomus') 'files-in-use.log'
Say "install while running: exit code $code (0 = done, 3010 = done after restart); app still running: $(-not $running.HasExited)"
Check ((Select-String "$R\files-in-use.log" -Pattern 'RESTART MANAGER|RmShutdown|in use' -Quiet)) 'Restart Manager handled the files in use (see files-in-use.log)'
if (-not $running.HasExited) { $running.CloseMainWindow() | Out-Null }

Say 'DONE'
Stop-Computer -Force
