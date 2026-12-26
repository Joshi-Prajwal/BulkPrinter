# Step 08 end-to-end with the REAL app (Microsoft Print to PDF into %TEMP%, FOLDERTOPAPER_DATA_DIR in %TEMP%).
#   -Scenario pictures   : 12 pictures + 5 PDFs. Unticked boxes list the PDFs only; tick pictures, check order and columns,
#                          print, check every output's pages and order, report Type column.
#   -Scenario fakeoffice : FOLDERTOPAPER_FAKE_OFFICE=none -> Office box disabled with its reason;
#                          =present -> a mixed folder prints and Office files show "Preparing...".
#   -Scenario realoffice : 6 Office files with the real Microsoft Office (Word, Excel, PowerPoint must be closed).
#   -Scenario kill       : force-kill while (pretend) Office prepares a file, restart: the file is Waiting, not Check the printer.
#   -Scenario shots      : screenshots (step 1 card, mixed list, Office disabled, "Word is open" message, Preparing).
param([ValidateSet('pictures', 'fakeoffice', 'realoffice', 'kill', 'shots')][string]$Scenario, [string]$Theme = 'Light',
      [string]$TextSize = 'Normal', [int]$Width = 0, [int]$Height = 0, [string]$Shots = (Join-Path $env:TEMP 'FolderToPaper\e2e\shots08'))
. "$PSScriptRoot\UiAutomation.ps1"
$pdf = 'Microsoft Print to PDF'
$PicturesBox = 'Also print pictures (JPG, PNG, TIFF, BMP, GIF)'
$OfficeBox = 'Also print Word, Excel and PowerPoint files'
New-Item -ItemType Directory -Force $Work, $Shots | Out-Null
function Fresh($name) { $d = Join-Path $Work $name; Remove-Item -Recurse -Force $d -ErrorAction SilentlyContinue; $d }
function Done-Text($root, [int]$timeoutMs = 300000) { (NameLike $root 'Done.*' $timeoutMs).Current.Name }
function Mixed($name, [int]$n = 17) {
    $d = Fresh $name
    $list = & $Tool make-mixed $d $n
    $list | ForEach-Object { $f = $_ -split "`t"; [pscustomobject]@{ Name = $f[0]; Pages = [int]$f[1] } }
}
function Outputs($out) { @(& $Tool pages $out | ForEach-Object { $f = $_ -split "`t"; [pscustomobject]@{ Name = $f[0]; Pages = [int]$f[1] } }) }
function Box($root, $name) { ByName $root $name $CT::CheckBox }
function Ticked($box) { $box.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq 'On' }
function OfficeRunning { @(Get-Process WINWORD, EXCEL, POWERPNT -ErrorAction SilentlyContinue).Count }
function Check-Outputs($expected, $out) {
    # Microsoft Print to PDF writes "<name>.pdf" per file, in print order.
    $outs = Outputs $out
    $order = (($outs.Name) -join ',') -eq ((($expected.Name) | ForEach-Object { [IO.Path]::GetFileNameWithoutExtension($_) + '.pdf' }) -join ',')
    $bad = @($expected | Where-Object { $e = $_; $o = $outs | Where-Object Name -eq ([IO.Path]::GetFileNameWithoutExtension($e.Name) + '.pdf'); -not $o -or $o.Pages -ne $e.Pages })
    "OUTPUTS: $($outs.Count) PDFs; same order as the list: $order; pages right: $($bad.Count -eq 0) $(if ($bad.Count) { 'wrong: ' + (($bad.Name) -join ',') })"
}
function Report-Types($data) {
    $csv = Get-ChildItem (Join-Path $data 'Reports') -Filter *.csv | Sort-Object LastWriteTime | Select-Object -Last 1
    $r = Read-ReportCsv $csv.FullName
    "REPORT: $($csv.Name); columns: $(($r.Rows[0].PSObject.Properties.Name) -join ','); types: " +
        (($r.Rows | Group-Object Type | ForEach-Object { "$($_.Name) $($_.Count)" }) -join ', ') +
        "; statuses: " + (($r.Rows | Group-Object Status | ForEach-Object { "$($_.Name) $($_.Count)" }) -join ', ')
}

switch ($Scenario) {
'pictures' {
    $expected = Mixed 'in08mix'
    $in = Join-Path $Work 'in08mix'; $out = Fresh 'out08mix'; $data = Fresh 'data08mix'
    $p = Start-App $data @{ Theme = $Theme; PrinterName = $pdf; LastFolder = $in; PdfOutputFolder = $out }
    try {
        $root = Root $p
        Invoke (NameLike $root 'Open last folder*'); Start-Sleep 2
        "BOXES: pictures ticked=$(Ticked (Box $root $PicturesBox)); office ticked=$(Ticked (Box $root $OfficeBox)), enabled=$((Box $root $OfficeBox).Current.IsEnabled)"
        $rows = @(List-Rows $root)
        "(2) UNTICKED: $($rows.Count) rows, all PDF: $(@($rows | Where-Object { $_ -notlike '*.pdf,*' }).Count -eq 0)"
        Toggle-Name $root $PicturesBox; Start-Sleep 3
        $rows = @(List-Rows $root)
        # The list only creates the rows on screen, so compare those with the start of the expected order.
        $shown = @($rows | ForEach-Object { ($_ -split ', ')[0] })
        "(1) TICKED: $($rows.Count) rows on screen of $($expected.Count); order right: $(($shown -join ',') -eq ((@($expected.Name)[0..($shown.Count - 1)]) -join ','))"
        $rows | Select-Object -First 6 | ForEach-Object { "  ROW: $_" }
        "TOTALS: $((NameLike $root '17 files*').Current.Name)"
        Invoke (NameLike $root 'Print 17 files*')
        "CONFIRM: $(Answer $p 'Print')"
        "SUMMARY: $(Done-Text $root)"
        "PRINTED ROWS: $(@(List-Rows $root | Where-Object { $_ -like '*, Printed' }).Count)"
        Check-Outputs $expected $out
        Report-Types $data
    } finally { Close-App $p }
    "SETTINGS SAVED: IncludePictures=$((Get-Content (Join-Path $data 'settings.json') | ConvertFrom-Json).IncludePictures)"
}
'fakeoffice' {
    $in = Fresh 'in08off'; New-Item -ItemType Directory -Force $in | Out-Null
    & $Tool make-pages (Join-Path $Work 'in08off-pdf') '2,1' | Out-Null
    Copy-Item (Join-Path $Work 'in08off-pdf\doc-01-2p.pdf') (Join-Path $in 'file-01.pdf')
    Copy-Item (Join-Path $Work 'in08off-pdf\doc-02-1p.pdf') (Join-Path $in 'file-06.pdf')
    'x' | Set-Content (Join-Path $in 'file-02-3p.docx'); 'x' | Set-Content (Join-Path $in 'file-04-2p.xlsx'); 'x' | Set-Content (Join-Path $in 'file-05-1p.pptx')
    & $Tool make-pictures (Join-Path $Work 'in08off-pic') | Out-Null
    Copy-Item (Join-Path $Work 'in08off-pic\photo.jpg') (Join-Path $in 'file-03.jpg')
    $expected = @([pscustomobject]@{ Name = 'file-01.pdf'; Pages = 2 }, [pscustomobject]@{ Name = 'file-02-3p.docx'; Pages = 3 },
                  [pscustomobject]@{ Name = 'file-03.jpg'; Pages = 1 }, [pscustomobject]@{ Name = 'file-04-2p.xlsx'; Pages = 2 },
                  [pscustomobject]@{ Name = 'file-05-1p.pptx'; Pages = 1 }, [pscustomobject]@{ Name = 'file-06.pdf'; Pages = 1 })

    $data = Fresh 'data08none'
    $p = Start-App $data @{ Theme = $Theme; PrinterName = $pdf; LastFolder = $in; IncludeOffice = $true } -Env @{ FOLDERTOPAPER_FAKE_OFFICE = 'none' }
    try {
        $root = Root $p
        $box = Box $root $OfficeBox
        "(3a) NONE: office box enabled=$($box.Current.IsEnabled), ticked=$(Ticked $box); reason shown: $((ByName $root 'Needs Microsoft Office on this PC.' $CT::Text 3000).Current.Name)"
        Invoke (NameLike $root 'Open last folder*'); Start-Sleep 2
        "  rows: $((@(List-Rows $root)) -join ' || ')"
    } finally { Close-App $p }

    $out = Fresh 'out08off'; $data = Fresh 'data08off'
    $p = Start-App $data @{ Theme = $Theme; PrinterName = $pdf; LastFolder = $in; PdfOutputFolder = $out } -Env @{ FOLDERTOPAPER_FAKE_OFFICE = 'present' }
    try {
        $root = Root $p
        Invoke (NameLike $root 'Open last folder*'); Start-Sleep 2
        Toggle-Name $root $OfficeBox; Start-Sleep 2; Toggle-Name $root $PicturesBox; Start-Sleep 3
        $rows = @(List-Rows $root)
        "(3b) PRESENT: $($rows.Count) rows"; $rows | ForEach-Object { "  ROW: $_" }
        "TOTALS: $((NameLike $root '6 files*').Current.Name)"
        Invoke (NameLike $root 'Print 6 files*')
        "CONFIRM: $(Answer $p 'Print')"
        $seen = $null; $sw = [Diagnostics.Stopwatch]::StartNew()
        while (-not $seen -and $sw.ElapsedMilliseconds -lt 30000) { $seen = @(List-Rows $root | Where-Object { $_ -like '*Preparing...*' }) | Select-Object -First 1; Start-Sleep -Milliseconds 100 }
        "PREPARING SEEN: $seen"
        "SUMMARY: $(Done-Text $root)"
        @(List-Rows $root) | ForEach-Object { "  AFTER: $_" }
        Check-Outputs $expected $out
        Report-Types $data
    } finally { Close-App $p }
    "TEMP PDFS LEFT: $(@(Get-ChildItem (Join-Path $env:TEMP 'FolderToPaper\convert') -Filter 'bp-*.pdf' -ErrorAction SilentlyContinue).Count)"
}
'realoffice' {
    if (OfficeRunning) { throw 'Word, Excel or PowerPoint is open; close them first.' }
    $src = Fresh 'in08real-src'; & $Tool make-office $src --with-office | Out-Null
    $in = Fresh 'in08real'; New-Item -ItemType Directory -Force $in | Out-Null
    $names = 'letter.docx', 'figures.xlsx', 'slides.pptx', 'letter.doc', 'figures.xls', 'slides.ppt'
    for ($i = 0; $i -lt 6; $i++) { Copy-Item (Join-Path $src $names[$i]) (Join-Path $in ("office-{0:00}-{1}" -f ($i + 1), $names[$i])) }
    $expected = @(0..5 | ForEach-Object { [pscustomobject]@{ Name = ("office-{0:00}-{1}" -f ($_ + 1), $names[$_]); Pages = @(3, 2, 4, 3, 2, 4)[$_] } })
    $out = Fresh 'out08real'; $data = Fresh 'data08real'
    "OFFICE BEFORE: $(OfficeRunning) processes"
    $p = Start-App $data @{ Theme = $Theme; PrinterName = $pdf; LastFolder = $in; PdfOutputFolder = $out; IncludeOffice = $true }
    try {
        $root = Root $p
        "OFFICE BOX: enabled=$((Box $root $OfficeBox).Current.IsEnabled), ticked=$(Ticked (Box $root $OfficeBox))"
        Invoke (NameLike $root 'Open last folder*'); Start-Sleep 2
        @(List-Rows $root) | ForEach-Object { "  ROW: $_" }
        Invoke (NameLike $root 'Print 6 files*')
        "CONFIRM: $(Answer $p 'Print')"
        $sw = [Diagnostics.Stopwatch]::StartNew()
        "SUMMARY: $(Done-Text $root) ($([int]$sw.Elapsed.TotalSeconds) s)"
        @(List-Rows $root) | ForEach-Object { "  AFTER: $_" }
        "OFFICE WHILE THE APP IS OPEN AFTER THE RUN: $(OfficeRunning) processes"
        Check-Outputs $expected $out
        Report-Types $data
        $p.Refresh(); "APP MEMORY: $([int]($p.PrivateMemorySize64 / 1MB)) MB"
    } finally { Close-App $p }
    Start-Sleep 3
    "OFFICE AFTER: $(OfficeRunning) processes"
    (Get-Content (Join-Path $data 'logs\app.log') | Select-String 'Office prepared|hidden|Office programs started') | ForEach-Object { "  LOG: $($_.Line)" }
}
'kill' {
    $in = Fresh 'in08kill'; New-Item -ItemType Directory -Force $in | Out-Null; & $Tool make-pages (Join-Path $Work 'in08kill-pdf') '1,2,1' | Out-Null
    Copy-Item (Join-Path $Work 'in08kill-pdf\doc-01-1p.pdf') (Join-Path $in 'file-01.pdf')
    Copy-Item (Join-Path $Work 'in08kill-pdf\doc-02-2p.pdf') (Join-Path $in 'file-02.pdf')
    'x' | Set-Content (Join-Path $in 'file-03-slow.docx')
    Copy-Item (Join-Path $Work 'in08kill-pdf\doc-03-1p.pdf') (Join-Path $in 'file-04.pdf')
    'x' | Set-Content (Join-Path $in 'file-05-2p.docx')
    $out = Fresh 'out08kill'; $data = Fresh 'data08kill'
    $envs = @{ FOLDERTOPAPER_FAKE_OFFICE = 'present' }
    $p = Start-App $data @{ Theme = $Theme; PrinterName = $pdf; LastFolder = $in; PdfOutputFolder = $out; IncludeOffice = $true } -Env $envs
    $root = Root $p
    Invoke (NameLike $root 'Open last folder*'); Start-Sleep 2
    Invoke (NameLike $root 'Print 5 files*'); "CONFIRM: $(Answer $p 'Print')"
    "PREPARING: $((NameLike $root 'file-03-slow.docx*Preparing...*' 60000).Current.Name)"
    Start-Sleep -Milliseconds 800
    & taskkill /F /PID $p.Id | Out-Null; $p.WaitForExit(10000) | Out-Null; Start-Sleep 2
    "KILLED: outputs $(@(Get-ChildItem $out -Filter *.pdf).Count); journal: " + ((Get-Content (Join-Path $data 'journal.jsonl') | ForEach-Object { ($_ | ConvertFrom-Json) } | ForEach-Object { "$($_.type)$($_.index)" }) -join ' ')
    $p = Start-App $data $null -Env $envs
    try {
        $root = Root $p
        "RECOVERY: $((NameLike $root 'FolderToPaper closed while printing*' 20000).Current.Name)"
        "NEEDS CHECKING SHOWN: $(@(All $root | Where-Object { $_.Current.Name -like 'Check the printer for this file*' }).Count)"
        Invoke (NameLike $root 'Continue with the*'); Start-Sleep 3
        @(List-Rows $root) | ForEach-Object { "  ROW: $_" }
        Invoke (NameLike $root 'Print * file*'); "CONFIRM: $(Answer $p 'Print')"
        "SUMMARY: $(Done-Text $root 180000)"
        Report-Types $data
    } finally { Close-App $p }
    "OUTPUTS: " + ((Outputs $out | ForEach-Object { "$($_.Name)=$($_.Pages)" }) -join ', ')
}
'shots' {
    $tag = "$Theme-$TextSize" + $(if ($Width) { "-$($Width)x$Height" } else { '' })
    $null = Mixed 'in08shot' 9
    $in = Join-Path $Work 'in08shot'
    'x' | Set-Content (Join-Path $in 'file-02-report-3p.docx'); 'x' | Set-Content (Join-Path $in 'file-05-budget-2p.xlsx'); 'x' | Set-Content (Join-Path $in 'file-08-talk-1p.pptx')
    $base = @{ Theme = $Theme; TextSize = $TextSize; PrinterName = $pdf; LastFolder = $in }

    # Office not on this PC: the box is off with its reason.
    $data = Fresh "data08s-none-$tag"
    $p = Start-App $data ($base + @{ IncludePictures = $true }) -Env @{ FOLDERTOPAPER_FAKE_OFFICE = 'none' }
    try {
        if ($Width) { Size-Window $p $Width $Height }
        $root = Root $p
        Invoke (NameLike $root 'Open last folder*'); Start-Sleep 3
        Shot $p "$Shots\office-disabled-$tag.png"
    } finally { Close-App $p }

    # Office present: both boxes ticked, the mixed list; then "Word is open".
    $data = Fresh "data08s-mixed-$tag"; $out = Fresh "out08s-$tag"
    $p = Start-App $data ($base + @{ IncludePictures = $true; IncludeOffice = $true; PdfOutputFolder = $out }) -Env @{ FOLDERTOPAPER_FAKE_OFFICE = 'present'; FOLDERTOPAPER_FAKE_OFFICE_OPEN = 'Word' }
    try {
        if ($Width) { Size-Window $p $Width $Height }
        $root = Root $p
        Invoke (NameLike $root 'Open last folder*'); Start-Sleep 3
        Shot $p "$Shots\mixed-$tag.png"
        Invoke (NameLike $root 'Print 12 files*')
        $w = Dialog $p
        "WORD OPEN DIALOG: $(DialogTexts $w)"
        Shot-Window $w "$Shots\office-open-$tag.png"
        DialogButton $w 'OK'
    } finally { Close-App $p }

    # Printing: an Office file shows "Preparing...".
    $data = Fresh "data08s-prep-$tag"; $out = Fresh "out08s-prep-$tag"
    $p = Start-App $data ($base + @{ IncludePictures = $true; IncludeOffice = $true; PdfOutputFolder = $out }) -Env @{ FOLDERTOPAPER_FAKE_OFFICE = 'present' }
    try {
        if ($Width) { Size-Window $p $Width $Height }
        $root = Root $p
        Invoke (NameLike $root 'Open last folder*'); Start-Sleep 3
        Invoke (NameLike $root 'Print 12 files*'); Answer $p 'Print' | Out-Null
        NameLike $root '*Preparing...*' 30000 | Out-Null
        Shot $p "$Shots\preparing-$tag.png"
        "SUMMARY: $(Done-Text $root)"
    } finally { Close-App $p }
    "THEME LOG: " + ((Get-Content (Join-Path $data 'logs\app.log') | Select-String 'Theme' | ForEach-Object { $_.Line }) -join ' | ')
}
}
