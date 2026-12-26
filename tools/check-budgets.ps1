# Step 10: measures FolderToPaper against the performance budget in CLAUDE.md and prints one table (PASS or FAIL).
#   tools\check-budgets.ps1 [-App artifacts\publish] [-Soak <folder of Step10Soak results>] [-Dist dist]
# Measures here: start-up (10 launches, median), idle CPU and memory, listing 500 PDFs and the longest UI stall while
# listing. Reads from the soak results (tools\ui\Step10Soak.ps1): longest UI stall while printing and memory growth per
# 100 files. Reads the installer sizes from dist\. Data always in %TEMP% (FOLDERTOPAPER_DATA_DIR). Prints nothing.
param([string]$App = (Join-Path (Split-Path $PSScriptRoot -Parent) 'artifacts\publish'),
      [string]$Soak = (Join-Path $env:TEMP 'FolderToPaper\soak-results'),
      [string]$Dist = (Join-Path (Split-Path $PSScriptRoot -Parent) 'dist'))
$ErrorActionPreference = 'Stop'
$Repo = Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'ui\UiAutomation.ps1')
$Exe = Join-Path $App 'FolderToPaper.exe'
$rows = New-Object System.Collections.Generic.List[object]
function Budget($what, $value, $budget, [bool]$pass, $how) { $rows.Add([pscustomobject]@{ What = $what; Measured = $value; Budget = $budget; Result = $(if ($pass) { 'PASS' } else { 'FAIL' }); How = $how }) }

# 1. Start-up: median of 10, and idle CPU / memory (tools\measure-startup.ps1, 10 s idle per launch).
$m = & (Join-Path $PSScriptRoot 'measure-startup.ps1') -Folder $App -Runs 10 -IdleSeconds 10
$times = [int[]](($m[0] -replace '^Start-up ms per launch: ([^;]+);.*$', '$1') -split ',\s*')
$median = ($times | Sort-Object)[4..5] | Measure-Object -Average | ForEach-Object { [int]$_.Average }
$mem = [double[]](($m[1] -replace '^.*\): ', '') -split ',\s*'); $cpu = [double[]](($m[2] -replace '^.*\): ', '') -split ',\s*')
Budget 'Start-up (window visible), median of 10' "$median ms (first $($times[0]) ms)" 'about 2 s' ($median -le 2200) 'Process.Start to visible main window, published folder, warm disk cache'
Budget 'CPU while idle' "$(($cpu | Measure-Object -Maximum).Maximum) % (max of 10)" 'about 0 %' ((($cpu | Measure-Object -Maximum).Maximum) -le 0.5) 'TotalProcessorTime over 5 s, after 10 s idle'
Budget 'Memory while idle' "$(($mem | Measure-Object -Average).Average.ToString('0')) MB private" 'small and flat' ((($mem | Measure-Object -Maximum).Maximum) -le 150) 'private bytes after 10 s idle (no folder listed)'

# 2. Listing 500 PDFs (1-20 pages) and the longest UI stall meanwhile.
$in = Join-Path $Work 'budget-500'
if (@(Get-ChildItem $in -Filter *.pdf -ErrorAction SilentlyContinue).Count -ne 500) { & $Tool make-many $in 500 | Out-Null }
$data = Join-Path $Work ('budget-data-' + [guid]::NewGuid().ToString('N').Substring(0, 6))
$p = Start-App $data @{ Theme = 'Light'; LastFolder = $in; PrinterName = 'Microsoft Print to PDF' } -Env @{ FOLDERTOPAPER_MEASURE_UI = '1' }
try {
    Start-Sleep 11 # one clean 10 s stall window before listing
    Invoke (NameLike (Root $p) 'Open last folder*')
    NameLike (Root $p) '500 files,*' 120000 | Out-Null
    Start-Sleep 12
} finally { Close-App $p }
$log = Get-Content (Join-Path $data 'logs\app.log')
$listed = ($log | Select-String 'Listed 500 file\(s\).* in (\d+) ms').Matches[0].Groups[1].Value
$stall = ($log | Select-String 'UI stall: longest (\d+) ms in the last 10 s' | ForEach-Object { [int]$_.Matches[0].Groups[1].Value } | Measure-Object -Maximum).Maximum
Budget 'Folder of 500 PDFs listed with pages' "$listed ms" 'a few seconds' ([int]$listed -le 5000) 'app log "Listed 500 file(s) in N ms" (scan + reading every PDF in the worker processes)'
Budget 'Longest UI stall while listing 500' "$stall ms" 'no freezing (under 250 ms)' ($stall -lt 250) 'FOLDERTOPAPER_MEASURE_UI heartbeat, longest late beat'
Remove-Item -Recurse -Force $data -ErrorAction SilentlyContinue

# 3. From the soak runs: UI stall while printing, memory growth per 100 files.
# run1000quiet reads nothing by UI Automation while printing, so it is the one that judges memory growth. The other runs
# are read by the test script every 2 s; that grows native memory in FolderToPaper while it happens (tools\ui\Step10UiaHold.ps1,
# docs/KNOWN-ISSUES.md), so their growth is shown as INFO only.
foreach ($run in 'run1000quiet', 'run500', 'run2000') {
    $file = Join-Path $Soak "$run.txt"
    if (-not (Test-Path $file)) { Budget "Soak $run" 'not run' '-' $false 'tools\ui\Step10Soak.ps1'; continue }
    $text = Get-Content $file
    $samples = $text | Select-String '^(\d+) files\s+private\s+([\d.]+) MB' | ForEach-Object { [pscustomobject]@{ N = [int]$_.Matches[0].Groups[1].Value; Mb = [double]$_.Matches[0].Groups[2].Value } }
    if ($samples.Count -ge 3) {
        # Growth from the 200-file sample on (the first 100-200 warm up caches), per 100 files.
        $from = $samples | Where-Object N -ge 200 | Select-Object -First 1; $to = $samples | Select-Object -Last 1
        $per100 = if ($to.N -gt $from.N) { ($to.Mb - $from.Mb) / (($to.N - $from.N) / 100) } else { 0 }
        Budget "Memory growth per 100 files ($run)" ("{0:+0.0;-0.0;0.0} MB" -f $per100) 'flat (under 1 MB)' ([math]::Abs($per100) -lt 1) "private bytes, from $($from.N) to $($to.N) files"
        if ($run -ne 'run1000quiet') { $rows[$rows.Count - 1].Result = 'INFO'; $rows[$rows.Count - 1].How += ' (read by UI Automation every 2 s)' }
    }
    $st = ($text | Select-String 'UI stall: longest of the session (\d+) ms').Matches | ForEach-Object { [int]$_.Groups[1].Value }
    if ($st) { Budget "Longest UI stall while printing ($run)" "$st ms" 'no freezing (under 250 ms)' ($st -lt 250) 'whole session, including listing' }
}

# 4. Installer sizes.
foreach ($f in Get-ChildItem $Dist -File -ErrorAction SilentlyContinue | Where-Object Extension -in '.msi', '.exe', '.zip') {
    Budget "Size of $($f.Name)" ('{0:N1} MB' -f ($f.Length / 1MB)) 'reasonable (under 80 MB)' ($f.Length -lt 80MB) 'file size'
}

$rows | Format-Table -AutoSize -Wrap | Out-String -Width 220
$failed = @($rows | Where-Object Result -eq 'FAIL').Count
if ($failed) { "FAIL: $failed item(s)"; exit 1 } else { 'All budgets PASS.' }
