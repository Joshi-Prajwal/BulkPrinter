# Step 07 end-to-end with the REAL app (Microsoft Print to PDF into %TEMP%, FOLDERTOPAPER_DATA_DIR in %TEMP%).
#   -Scenario printed : 10 files -> all Printed, report CSV/HTML match the outputs, History page, Open report;
#                       then the same folder again (notice "10 ... already printed", Untick them), then one file touched (9).
#   -Scenario kill    : force-kill mid-run, restart, recover, finish: the report holds the whole run once.
#   -Scenario shots   : screenshots of the finished screen, History page, notice and help window.
param([ValidateSet('printed', 'kill', 'shots')][string]$Scenario, [string]$Theme = 'Light', [string]$TextSize = 'Normal',
      [int]$Width = 0, [int]$Height = 0, [string]$Shots = (Join-Path $env:TEMP 'FolderToPaper\e2e\shots07'))
. "$PSScriptRoot\UiAutomation.ps1"
$pdf = 'Microsoft Print to PDF'
New-Item -ItemType Directory -Force $Work, $Shots | Out-Null
function Fixtures($name, $pages) { $d = Join-Path $Work $name; if (-not (Test-Path $d)) { & $Tool make-pages $d $pages | Out-Null }; $d }
function Fresh($name) { $d = Join-Path $Work $name; Remove-Item -Recurse -Force $d -ErrorAction SilentlyContinue; $d }
function Done-Text($root, [int]$timeoutMs = 300000) { (NameLike $root 'Done.*' $timeoutMs).Current.Name }
function Report-Check($data, $in, $out, $expected) {
    $csv = Get-ChildItem (Join-Path $data 'Reports') -Filter *.csv | Sort-Object LastWriteTime | Select-Object -Last 1
    $html = [IO.Path]::ChangeExtension($csv.FullName, '.html')
    $r = Read-ReportCsv $csv.FullName
    "REPORT: $($csv.Name) + $(Split-Path $html -Leaf) (html exists: $(Test-Path $html)); BOM: $(((Get-Content $csv.FullName -Encoding Byte -TotalCount 3) -join ',') -eq '239,187,191')"
    "  facts: Printer=$($r.Facts['Printer']); Saved settings=$($r.Facts['Saved settings']); Printed=$($r.Facts['Printed']); Sent=$($r.Facts['Sent (not confirmed)']); Failed=$($r.Facts['Failed']); Needs checking=$($r.Facts['Needs checking']); Not printed=$($r.Facts['Not printed']); Pages=$($r.Facts['Pages'])"
    "  rows: $($r.Rows.Count); statuses: " + (($r.Rows | Group-Object Status | ForEach-Object { "$($_.Name) $($_.Count)" }) -join ', ')
    # Order and pages against the PDFs Microsoft Print to PDF wrote.
    $outs = @(& $Tool pages $out | ForEach-Object { $f = $_ -split "`t"; [pscustomobject]@{ Name = $f[0]; Pages = [int]$f[1] } })
    $printed = $r.Rows | Where-Object Status -eq 'Printed'
    $sameOrder = (($printed.'File name') -join ',') -eq (($outs.Name) -join ',')
    $pagesOk = @($printed | Where-Object { $o = $outs | Where-Object Name -eq $_.'File name'; -not $o -or $o.Pages -ne [int]$_.Pages }).Count -eq 0
    $dupes = @($r.Rows | Group-Object 'File name' | Where-Object Count -gt 1).Count
    "  printed rows in output order: $sameOrder; pages match the outputs: $pagesOk; files listed twice: $dupes; output PDFs: $($outs.Count) ($(@($outs | Where-Object Name -match ' \(\d+\)\.pdf$').Count) with ' (2)')"
    "  expected rows: $expected"
}

switch ($Scenario) {
'printed' {
    $in = Fixtures 'in10' '5,1,20,3,1,7,2,1,12,4'
    $out = Fresh 'out07'; $data = Fresh 'data07'
    $p = Start-App $data @{ Theme = $Theme; PrinterName = $pdf; LastFolder = $in; PdfOutputFolder = $out }
    try {
        $root = Root $p
        Invoke (NameLike $root 'Open last folder*'); Start-Sleep 2
        "NOTICE BEFORE THE FIRST RUN: $(@(All $root | Where-Object { $_.Current.Name -like '*already printed*' }).Count) (must be 0)"
        Invoke (NameLike $root 'Print * file*')
        "CONFIRM: $(Answer $p 'Print')"
        "SUMMARY: $(Done-Text $root)"
        $rows = List-Rows $root
        "LIST: $($rows.Count) rows, ending Printed: $(@($rows | Where-Object { $_ -like '*, Printed' }).Count)"
        "BUTTONS: Open report=$((ByName $root 'Open report' $CT::Button).Current.IsEnabled); Open reports folder=$((ByName $root 'Open reports folder' $CT::Button).Current.IsEnabled)"
        Report-Check $data $in $out 10 | Out-Host
        Click-Name $root 'Close'; Start-Sleep 1

        Click-Name $root 'History'; Start-Sleep 2
        "HISTORY: " + ((All $root | Where-Object { $_.Current.Name -like '*printed*' -and $_.Current.ControlType -eq $CT::ListItem } | ForEach-Object { $_.Current.Name }) -join ' || ')
        Invoke (NameLike $root 'Open report of *')
        Start-Sleep 2
        "OPEN REPORT LOG: $((Get-Content (Join-Path $data 'logs\app.log') | Select-String 'Opened the report' | Select-Object -Last 1).Line)"
        Click-Name $root 'Back'; Start-Sleep 1

        # (2) the same folder again: Include sub-folders on and off lists it again.
        Toggle-Name $root 'Include sub-folders'; Start-Sleep 2; Toggle-Name $root 'Include sub-folders'; Start-Sleep 3
        "NOTICE: $((NameLike $root '*already printed ?last on*' 15000).Current.Name)"
        "PRINTED BEFORE NOTES: $(@(All $root | Where-Object { $_.Current.Name -eq 'Printed before' }).Count) visible"
        "TICKED BEFORE UNTICK: $(@((ByName $root 'Files' $CT::List).FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, $CT::CheckBox))) | Where-Object { $_.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq 'On' }).Count)"
        Click-Name $root 'Untick the files that were already printed'; Start-Sleep 1
        "AFTER UNTICK: $((NameLike $root 'Tick at least one*').Current.Name)"

        # (3) one file changed since (touched): it no longer counts.
        (Get-Item (Join-Path $in 'doc-04-3p.pdf')).LastWriteTime = Get-Date
        Toggle-Name $root 'Include sub-folders'; Start-Sleep 2; Toggle-Name $root 'Include sub-folders'; Start-Sleep 3
        "NOTICE AFTER TOUCH: $((NameLike $root '*already printed ?last on*' 15000).Current.Name)"
    } finally { Close-App $p }
    "PRINTED-FILES LINES: $((Get-Content (Join-Path $data 'printed-files.jsonl')).Count)"
    $start = Get-Content (Join-Path $data 'journal.last.jsonl') | Where-Object { $_ -like '*ItemConfirmed*' }
    "JOURNAL ItemConfirmed lines: $(@($start).Count)"
}
'kill' {
    $in = Fixtures 'in20' '3,1,6,2,1,4,1,2,5,1,2,3,1,4,2,1,3,2,1,2'
    $out = Fresh 'out07kill'; $data = Fresh 'data07kill'
    $p = Start-App $data @{ Theme = $Theme; PrinterName = $pdf; LastFolder = $in; PdfOutputFolder = $out }
    $root = Root $p
    Invoke (NameLike $root 'Open last folder*'); Start-Sleep 2
    Invoke (NameLike $root 'Print * file*'); "CONFIRM: $(Answer $p 'Print')"
    NameLike $root 'Printed: 6' 180000 | Out-Null
    Start-Sleep -Milliseconds 600
    & taskkill /F /PID $p.Id | Out-Null; $p.WaitForExit(10000) | Out-Null; Start-Sleep 2
    "KILLED: outputs $(@(Get-ChildItem $out -Filter *.pdf).Count); reports so far: $(@(Get-ChildItem (Join-Path $data 'Reports') -Filter *.csv -ErrorAction SilentlyContinue).Count)"
    $p = Start-App $data $null
    try {
        $root = Root $p
        "RECOVERY: $((NameLike $root 'FolderToPaper closed while printing*' 20000).Current.Name)"
        Invoke (NameLike $root 'Continue with the*'); Start-Sleep 3
        Invoke (NameLike $root 'Print * file*'); "CONFIRM: $(Answer $p 'Print')"
        "SUMMARY: $(Done-Text $root)"
        Report-Check $data $in $out '20 (19 Printed, 1 Check the printer)' | Out-Host
    } finally { Close-App $p }
    "HISTORY LINES: $((Get-Content (Join-Path $data 'history.jsonl')).Count)"
}
'shots' {
    $tag = "$Theme-$TextSize" + $(if ($Width) { "-$($Width)x$Height" } else { '' })
    $in = Fixtures 'in10' '5,1,20,3,1,7,2,1,12,4'
    $out = Fresh "out07s-$tag"; $data = Fresh "data07s-$tag"
    $p = Start-App $data @{ Theme = $Theme; TextSize = $TextSize; PrinterName = $pdf; LastFolder = $in; PdfOutputFolder = $out }
    try {
        if ($Width) { Size-Window $p $Width $Height }
        $root = Root $p
        Invoke (NameLike $root 'Open last folder*'); Start-Sleep 2
        Invoke (NameLike $root 'Print * file*'); Answer $p 'Print' | Out-Null
        "SUMMARY: $(Done-Text $root)"
        Scroll-Top $root
        Shot $p "$Shots\finished-$tag.png"
        Click-Name $root 'Close'; Start-Sleep 1
        Toggle-Name $root 'Include sub-folders'; Start-Sleep 2; Toggle-Name $root 'Include sub-folders'; Start-Sleep 3
        "NOTICE: $((NameLike $root '*already printed ?last on*' 15000).Current.Name)"
        Shot $p "$Shots\notice-$tag.png"
        Click-Name $root 'What do these words mean?'
        $w = Dialog $p
        Shot-Window $w "$Shots\help-$tag.png"
        DialogButton $w 'Close'
        Click-Name $root 'History'; Start-Sleep 2
        Shot $p "$Shots\history-$tag.png"
    } finally { Close-App $p }
    "THEME LOG: " + ((Get-Content (Join-Path $data 'logs\app.log') | Select-String 'Theme' | ForEach-Object { $_.Line }) -join ' | ')
}
}
