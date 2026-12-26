# Step 10, B: is the memory growth seen in the long soak runs caused by the UI Automation client (the test script)?
# Lists 1,000 tiny PDFs (nothing is printed), then a SEPARATE PowerShell process reads the whole UI Automation tree every
# 2 s for $Minutes minutes, as Step10Soak.ps1 does while printing. Samples before, during, after that process ends.
# Memory log: FOLDERTOPAPER_MEASURE_MEMORY=1 (full collection every 60 s, so managed garbage does not count).
param([int]$Minutes = 10, [int]$AfterMinutes = 3)
. "$PSScriptRoot\UiAutomation.ps1"
$Exe = Join-Path $Repo 'artifacts\soak\FolderToPaper.exe'
$in = Join-Path $Work 'soak-1000'; if (@(Get-ChildItem $in -Filter *.pdf -ErrorAction SilentlyContinue).Count -ne 1000) { & $Tool make-many $in 1000 --tiny | Out-Null }
$data = Join-Path $Work 'soak-data-uiahold'; Remove-Item -Recurse -Force $data -ErrorAction SilentlyContinue
$p = Start-App $data @{ Theme = 'Light'; PrinterName = 'Microsoft Print to PDF'; LastFolder = $in } -Env @{ FOLDERTOPAPER_MEASURE_MEMORY = '1' }
function Mb { $p.Refresh(); '{0:N1} MB private' -f ($p.PrivateMemorySize64 / 1MB) }
try {
    Invoke (NameLike (Root $p) 'Open last folder*'); NameLike (Root $p) '1,000 files,*' 120000 | Out-Null
    Start-Sleep 70; "listed, before polling: $(Mb)"
    $poll = @"
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
`$r = [System.Windows.Automation.AutomationElement]::FromHandle([IntPtr]$($p.MainWindowHandle))
`$end = (Get-Date).AddMinutes($Minutes)
while ((Get-Date) -lt `$end) { `$null = `$r.FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition); Start-Sleep 2 }
"@
    $file = Join-Path $Work 'uiahold-poll.ps1'; Set-Content $file $poll
    $child = Start-Process powershell -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $file -PassThru -WindowStyle Hidden
    for ($m = 2; $m -le $Minutes; $m += 2) { Start-Sleep 120; "polling $m min: $(Mb)" }
    $child.WaitForExit(120000) | Out-Null; if (-not $child.HasExited) { $child.Kill() }
    "polling process ended (exit $($child.ExitCode))"
    for ($m = 1; $m -le $AfterMinutes; $m++) { Start-Sleep 60; "after it ended, $m min: $(Mb)" }
} finally { Close-App $p }
Get-Content (Join-Path $data 'logs\app.log') | Select-String 'Memory: ' | ForEach-Object { $_.Line.Substring(11) }
