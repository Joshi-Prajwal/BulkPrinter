# Step 10, D1: a keyboard-only run of the real app (SendKeys only; UI Automation only READS what has focus).
# Records the Tab order of the main screen, then: open the last folder, untick one file with Space, choose the printer
# with the keyboard, Print, Esc on the confirmation (cancels), Print again, Enter (prints), Pause, Resume, Stop after
# this file, the finished screen, and Tab to "Open report" (not pressed: it would open the browser).
# Data in %TEMP%, Microsoft Print to PDF into %TEMP%. Screenshots of the focus ring in $Shots.
param([string]$Shots = (Join-Path $env:TEMP 'FolderToPaper\e2e\shots10'))
. "$PSScriptRoot\UiAutomation.ps1"
New-Item -ItemType Directory -Force $Shots | Out-Null
$in = Join-Path $Work 'in10kbd'; if (-not (Test-Path $in)) { & $Tool make-pages $in '3,2,4,1,5,2,3,1,2,4,1,3' | Out-Null }
$out = Join-Path $Work 'out10kbd'; Remove-Item -Recurse -Force $out -ErrorAction SilentlyContinue
$data = Join-Path $Work 'data10kbd'; Remove-Item -Recurse -Force $data -ErrorAction SilentlyContinue
function Focused { $f = $A::FocusedElement; if ($f) { "$($f.Current.ControlType.ProgrammaticName -replace 'ControlType.', '') '$($f.Current.Name)'" } }
function Key($keys, [int]$wait = 250) { [System.Windows.Forms.SendKeys]::SendWait($keys); Start-Sleep -Milliseconds $wait }
function TabTo($p, $like, [int]$max = 60) {
    for ($i = 0; $i -lt $max; $i++) { if ($A::FocusedElement.Current.Name -like $like) { return $true }; Key '{TAB}' 120 }
    return $false
}
$p = Start-App $data @{ Theme = 'Light'; PrinterName = 'Microsoft Print to PDF'; LastFolder = $in; PdfOutputFolder = $out }
try {
    [BpWin]::SetForegroundWindow($p.MainWindowHandle) | Out-Null; Start-Sleep 1
    $root = Root $p
    "OPEN LAST FOLDER BY KEYBOARD: $(TabTo $p 'Open last folder*')"; Key '{ENTER}' 2500
    "TAB ORDER (40 presses):"
    $seen = @()
    for ($i = 0; $i -lt 40; $i++) {
        Key '{TAB}' 150
        $f = $A::FocusedElement
        $r = $f.Current.BoundingRectangle
        $off = $r.IsEmpty -or [double]::IsInfinity($r.X) # no place on screen (scrolled out)
        $seen += [pscustomobject]@{ N = $i + 1; What = (Focused); X = $(if ($off) { 'off' } else { [int]$r.X }); Y = $(if ($off) { '-' } else { [int]$r.Y }) }
    }
    $seen | ForEach-Object { "  {0,2} {1,-60} at {2},{3}" -f $_.N, $_.What, $_.X, $_.Y }
    Shot $p "$Shots\focus-ring-Light.png"
    # Tick: in the list, arrow down to the 2nd file and press Space (unticks it).
    "LIST: $(TabTo $p 'doc-01*')"; Key '{DOWN}'; Key ' ' 400
    $rows = @(List-Rows $root)
    "UNTICKED BY SPACE: $(@((ByName $root 'Files' $CT::List).FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, $CT::CheckBox))) | Where-Object { $_.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq 'Off' }).Count) of $($rows.Count)"
    # Printer by keyboard: focus the printer box, Alt+Down, Enter.
    "PRINTER BOX: $(TabTo $p 'Printer')"; Key '%{DOWN}' 600; Key '{ENTER}' 600
    $paperBox = ByName $root 'Paper' $CT::ComboBox
    "PAPER BOX SHOWS: [$(($paperBox.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection() | ForEach-Object { $_.Current.Name }) -join ', ')] (must not be empty)"
    "PRINTER CHOSEN: $(((ByName $root 'Printer' $CT::ComboBox).GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection() | ForEach-Object { $_.Current.Name }) -join ', ')"
    "PRINT BUTTON: $(TabTo $p 'Print 11 files*')"; Key '{ENTER}' 1200
    $w = Dialog $p 5000; "CONFIRMATION OPEN: $([bool]$w) default button: $(Focused)"; Key '{ESC}' 800
    "AFTER ESC: dialog closed $(-not (@((Root $p).FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, $CT::Window)))).Count)); printing started: $(@(All $root | Where-Object { $_.Current.Name -like 'Printing file*' }).Count -gt 0)"
    "PRINT AGAIN: $(TabTo $p 'Print 11 files*')"; Key '{ENTER}' 1200; Key '{ENTER}' 2000
    "PAUSE: $(TabTo $p 'Pause')"; Key '{ENTER}' 500
    "PAUSED: $((NameLike $root 'Printing is paused*' 60000).Current.Name)"
    "RESUME: $(TabTo $p 'Resume')"; Key '{ENTER}' 1500
    "STOP AFTER THIS FILE: $(TabTo $p 'Stop after this file')"; Key '{ENTER}' 500
    "FINISHED: $((NameLike $root 'Stopped.*' 120000).Current.Name)"
    "OPEN REPORT REACHABLE: $(TabTo $p 'Open report')"
    Shot $p "$Shots\finished-keyboard-Light.png"
} finally { Close-App $p }
"OUTPUTS: $(@(Get-ChildItem $out -Filter *.pdf -ErrorAction SilentlyContinue).Count)"
