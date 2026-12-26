# Step 10 scale and soak with the REAL published app (artifacts\soak; data, inputs and outputs in %TEMP%; Microsoft
# Print to PDF only). Scenarios run one after another (only one FolderToPaper may run):
#   scan20k   list 20,000 tiny PDFs: time, memory, longest UI stall (FOLDERTOPAPER_MEASURE_UI=1)
#   run500    500 mixed files (PDFs, pictures, 20 Office files with the real Office if present)
#   run2000   2,000 tiny PDFs
#   run1000ui, run1000quiet  1,000 tiny PDFs with the memory log; "quiet" reads nothing by UI Automation while printing
#   idle      30 minutes idle with the window open, then 10 minutes paused mid-run
# During runs: every 100 printed files private and working-set memory, GDI and USER objects, handles, threads, and the
# size of %TEMP%\FolderToPaper. Results in $Out (one text file per scenario).
param([string]$Scenarios = 'scan20k,run500,run2000,idle', [string]$Out = (Join-Path $env:TEMP 'FolderToPaper\soak-results'),
      [int]$IdleMinutes = 30, [int]$PausedMinutes = 10)
. "$PSScriptRoot\UiAutomation.ps1"
$Exe = Join-Path $Repo 'artifacts\soak\FolderToPaper.exe'
if (-not ('Gui' -as [type])) { Add-Type 'using System; using System.Runtime.InteropServices; public static class Gui { [DllImport("user32.dll")] public static extern uint GetGuiResources(IntPtr p, uint f); }' }
New-Item -ItemType Directory -Force $Out | Out-Null
$pdf = 'Microsoft Print to PDF'
function TempMb { [math]::Round(((Get-ChildItem (Join-Path $env:TEMP 'FolderToPaper') -Recurse -File -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -notmatch '\\(e2e|soak|corpus|publish|pdfium-release|soak-results)' } | Measure-Object Length -Sum).Sum) / 1MB, 1) }
function Sample($p, $label) {
    $p.Refresh()
    $workers = @(Get-Process FolderToPaper.PdfWorker -ErrorAction SilentlyContinue)
    "{0,-10} private {1,6:N1} MB  working {2,6:N1} MB  GDI {3,4}  USER {4,4}  handles {5,5}  threads {6,3}  workers {7}  temp {8} MB  cpu {9:N1} s" -f $label,
        ($p.PrivateMemorySize64 / 1MB), ($p.WorkingSet64 / 1MB), [Gui]::GetGuiResources($p.Handle, 0), [Gui]::GetGuiResources($p.Handle, 1),
        $p.HandleCount, $p.Threads.Count, $workers.Count, (TempMb), $p.TotalProcessorTime.TotalSeconds
}
# -Quiet: while printing, no UI Automation at all (only the output files are counted), to tell growth in the app from
# growth caused by a UI Automation client reading the 2,000-row list every 2 s. -Memory: FOLDERTOPAPER_MEASURE_MEMORY=1.
function Run-Folder($name, $in, $count, [hashtable]$extra = @{}, [switch]$Quiet, [switch]$Memory) {
    $out = Join-Path $Work "soak-out-$name"; Remove-Item -Recurse -Force $out -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force $out | Out-Null
    $data = Join-Path $Work "soak-data-$name"; Remove-Item -Recurse -Force $data -ErrorAction SilentlyContinue
    $settings = @{ Theme = 'Light'; PrinterName = $pdf; LastFolder = $in; PdfOutputFolder = $out } + $extra
    $envs = @{ FOLDERTOPAPER_MEASURE_UI = '1' }; if ($Memory) { $envs.FOLDERTOPAPER_MEASURE_MEMORY = '1' }
    $p = Start-App $data $settings -Env $envs
    $lines = @()
    try {
        $root = Root $p
        Invoke (NameLike $root 'Open last folder*'); NameLike $root "$('{0:N0}' -f $count) files,*" 600000 | Out-Null; Start-Sleep 3
        $lines += Sample $p 'listed'
        Invoke (NameLike $root 'Print * file*'); Answer $p 'Print' | Out-Null
        $sw = [Diagnostics.Stopwatch]::StartNew(); $next = 100
        while ($true) {
            $done = @(Get-ChildItem $out -Filter *.pdf -ErrorAction SilentlyContinue).Count
            if ($done -ge $next) { $lines += Sample $p "$next files"; $next += 100 }
            if ($Quiet) { if ($done -ge $count) { Start-Sleep 10; break } }
            elseif (@(All $root | Where-Object { $_.Current.Name -like 'Done.*' -or $_.Current.Name -like 'Stopped.*' }).Count) { break }
            if ($sw.Elapsed.TotalHours -gt 3) { $lines += 'GAVE UP after 3 hours'; break }
            Start-Sleep -Seconds 2
        }
        $lines += Sample $p 'finished'
        $lines += "summary: $((NameLike $root 'Done.*' 5000).Current.Name); $([int]$sw.Elapsed.TotalSeconds) s; outputs $(@(Get-ChildItem $out -Filter *.pdf).Count)"
        Start-Sleep 30; $lines += Sample $p 'after 30 s'
    } finally { Close-App $p }
    $lines += (Get-Content (Join-Path $data 'logs\app.log') | Select-String 'UI stall: longest of the session|Listed |Memory: ' | ForEach-Object { $_.Line })
    $lines
}

foreach ($s in ($Scenarios -split ',' | ForEach-Object { $_.Trim() })) {
    $file = Join-Path $Out "$s.txt"
    "== $s $(Get-Date -Format 'HH:mm:ss')" | Set-Content $file
    switch ($s) {
        'scan20k' {
            $in = Join-Path $Work 'soak-20k'; if (@(Get-ChildItem $in -Filter *.pdf -ErrorAction SilentlyContinue).Count -ne 20000) { & $Tool make-many $in 20000 --tiny | Out-Null }
            $data = Join-Path $Work 'soak-data-scan'; Remove-Item -Recurse -Force $data -ErrorAction SilentlyContinue
            $p = Start-App $data @{ Theme = 'Light'; PrinterName = $pdf; LastFolder = $in } -Env @{ FOLDERTOPAPER_MEASURE_UI = '1' }
            try {
                $root = Root $p
                Sample $p 'before' | Add-Content $file
                $sw = [Diagnostics.Stopwatch]::StartNew()
                Invoke (NameLike $root 'Open last folder*')
                $peak = 0
                while ($sw.Elapsed.TotalMinutes -lt 10) {
                    $p.Refresh(); $peak = [math]::Max($peak, $p.PrivateMemorySize64)
                    if ((Get-Content (Join-Path $data 'logs\app.log') | Select-String 'Listed 20000 file')) { break }
                    Start-Sleep -Milliseconds 250
                }
                "listed in $([int]$sw.Elapsed.TotalMilliseconds) ms (seen from outside); peak private $([math]::Round($peak / 1MB, 1)) MB" | Add-Content $file
                # Scroll the list while idle to check it stays smooth (the stall monitor measures it).
                $list = ByName $root 'Files' $CT::List
                $scroll = $list.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
                foreach ($v in 10, 30, 50, 70, 90, 100, 0) { $scroll.SetScrollPercent(-1, $v); Start-Sleep -Milliseconds 400 }
                Start-Sleep 11
                Sample $p 'after' | Add-Content $file
            } finally { Close-App $p }
            Get-Content (Join-Path $data 'logs\app.log') | Select-String 'Listed |UI stall' | ForEach-Object { $_.Line } | Add-Content $file
        }
        'run500' {
            $in = Join-Path $Work 'soak-500'
            if (-not (Test-Path $in)) {
                & $Tool make-mixed $in 480 | Out-Null
                if (@(Get-Process WINWORD, EXCEL, POWERPNT -ErrorAction SilentlyContinue).Count -eq 0 -and (Test-Path 'HKLM:\SOFTWARE\Microsoft\Office\ClickToRun')) {
                    $src = Join-Path $Work 'soak-office-src'; & $Tool make-office $src --with-office | Out-Null
                    $names = 'letter.docx', 'figures.xlsx', 'slides.pptx', 'letter.doc'
                    for ($i = 0; $i -lt 20; $i++) { Copy-Item (Join-Path $src $names[$i % 4]) (Join-Path $in ("file-{0:000}-office{1}" -f (1000 + $i), [IO.Path]::GetExtension($names[$i % 4]))) }
                }
            }
            $count = @(Get-ChildItem $in -File).Count
            Run-Folder 'run500' $in $count @{ IncludePictures = $true; IncludeOffice = $true } | Add-Content $file
        }
        { $_ -in 'run1000ui', 'run1000quiet' } {
            $in = Join-Path $Work 'soak-1000'; if (@(Get-ChildItem $in -Filter *.pdf -ErrorAction SilentlyContinue).Count -ne 1000) { & $Tool make-many $in 1000 --tiny | Out-Null }
            Run-Folder $s $in 1000 -Memory -Quiet:($s -eq 'run1000quiet') | Add-Content $file
        }
        'run2000' {
            $in = Join-Path $Work 'soak-2000'; if (@(Get-ChildItem $in -Filter *.pdf -ErrorAction SilentlyContinue).Count -ne 2000) { & $Tool make-many $in 2000 --tiny | Out-Null }
            Run-Folder 'run2000' $in 2000 | Add-Content $file
        }
        'idle' {
            $in = Join-Path $Work 'in10crash'
            $data = Join-Path $Work 'soak-data-idle'; Remove-Item -Recurse -Force $data -ErrorAction SilentlyContinue
            $out = Join-Path $Work 'soak-out-idle'; Remove-Item -Recurse -Force $out -ErrorAction SilentlyContinue
            $p = Start-App $data @{ Theme = 'Light'; PrinterName = $pdf; LastFolder = $in; PdfOutputFolder = $out }
            try {
                $root = Root $p
                Invoke (NameLike $root 'Open last folder*'); Start-Sleep 5
                for ($m = 0; $m -le $IdleMinutes; $m += 5) { Sample $p "idle $m min" | Add-Content $file; if ($m -lt $IdleMinutes) { Start-Sleep -Seconds 300 } }
                Invoke (NameLike $root 'Print * file*'); Answer $p 'Print' | Out-Null
                Start-Sleep -Milliseconds 1500; Click-Name $root 'Pause'
                NameLike $root 'Printing is paused*' 60000 | Out-Null
                for ($m = 0; $m -le $PausedMinutes; $m += 2) { Sample $p "paused $m min" | Add-Content $file; if ($m -lt $PausedMinutes) { Start-Sleep -Seconds 120 } }
                Click-Name $root 'Resume'; NameLike $root 'Done.*' 180000 | Out-Null
                "after resume: $((NameLike $root 'Done.*').Current.Name)" | Add-Content $file
            } finally { Close-App $p }
        }
    }
    "== end $(Get-Date -Format 'HH:mm:ss')" | Add-Content $file
}
