# Step 10: an injected crash during a real run (Microsoft Print to PDF into %TEMP%, data in %TEMP%), for each place a
# crash can happen (screen thread, background thread, unobserved task). Checks: the one plain message, exit, the journal
# kept, the recovery screen on restart, the run finished, and no file printed twice.
param([string[]]$Modes = @('ui', 'thread', 'task'))
. "$PSScriptRoot\UiAutomation.ps1"
$pdf = 'Microsoft Print to PDF'
Add-Type 'using System; using System.Runtime.InteropServices; public static class Btn { [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, IntPtr l); }'
# The crash message is a standard Windows message box (class #32770) owned by the main window. UI Automation shows its
# text and its OK button as "Pane" elements, so search names on every element and click OK with the mouse.
function CrashWindow($p, [int]$timeoutMs = 120000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    do {
        try {
            $cond = New-Object System.Windows.Automation.PropertyCondition($A::ProcessIdProperty, $p.Id)
            foreach ($top in $A::RootElement.FindAll($T::Children, $cond)) {
                # The box is either its own top-level window or a child of the main window.
                $boxes = @($top) + @($top.FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ClassNameProperty, '#32770'))))
                $boxes = @($boxes | Where-Object { $_.Current.ClassName -eq '#32770' })
                foreach ($b in $boxes) {
                    $names = ($b.FindAll($T::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name }) -join ' | '
                    if ($names -like '*needs to close*') { return $b }
                }
            }
        } catch { } # a window that is closing
        Start-Sleep -Milliseconds 200
    } while ($sw.ElapsedMilliseconds -lt $timeoutMs -and -not $p.HasExited)
    return $null
}
function PressOk($box) {
    # BM_CLICK on the OK button's own window: needs no focus and no mouse.
    $ok = $box.FindFirst($T::Descendants, (New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, 'OK')),
        (New-Object System.Windows.Automation.PropertyCondition($A::ClassNameProperty, 'Button')))))
    [Btn]::SendMessage([IntPtr]$ok.Current.NativeWindowHandle, 0x00F5, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null
}
foreach ($mode in $Modes) {
    "=== crash on $mode after 3 files"
    $in = Join-Path $Work "in10crash"; if (-not (Test-Path $in)) { & $Tool make-pages $in '1,2,1,3,1,2,1,1' | Out-Null }
    $out = Join-Path $Work "out10crash-$mode"; Remove-Item -Recurse -Force $out -ErrorAction SilentlyContinue
    $data = Join-Path $Work "data10crash-$mode"; Remove-Item -Recurse -Force $data -ErrorAction SilentlyContinue
    $p = Start-App $data @{ Theme = 'Light'; PrinterName = $pdf; LastFolder = $in; PdfOutputFolder = $out } -Env @{ FOLDERTOPAPER_INJECT_CRASH = "$($mode):3" }
    $root = Root $p
    Invoke (NameLike $root 'Open last folder*'); Start-Sleep 2
    Invoke (NameLike $root 'Print 8 files*'); Answer $p 'Print' | Out-Null
    $w = CrashWindow $p
    if ($w) {
        "MESSAGE: $((($w.FindAll($T::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name }) | Where-Object { $_ -like '*close*' }) -join ' ')"
        PressOk $w
    } else { 'MESSAGE: none seen'; if (-not $p.HasExited) { $p.Kill() } }
    $p.WaitForExit(30000) | Out-Null
    "EXIT: exited=$($p.HasExited) code=$($p.ExitCode)"
    "LOG: $((Get-Content (Join-Path $data 'logs\app.log') | Select-String 'Unhandled exception on' | Select-Object -First 1).Line)"
    "JOURNAL: " + ((Get-Content (Join-Path $data 'journal.jsonl') | ForEach-Object { $j = $_ | ConvertFrom-Json; "$($j.type)$($j.index)" }) -join ' ')
    "OUTPUTS BEFORE RESTART: $(@(Get-ChildItem $out -Filter *.pdf -ErrorAction SilentlyContinue).Count)"
    $p = Start-App $data $null
    try {
        $root = Root $p
        "RECOVERY: $((NameLike $root 'FolderToPaper closed while printing*' 20000).Current.Name)"
        Invoke (NameLike $root 'Continue with the*'); Start-Sleep 3
        Invoke (NameLike $root 'Print * file*'); Answer $p 'Print' | Out-Null
        "SUMMARY: $((NameLike $root 'Done.*' 180000).Current.Name)"
    } finally { Close-App $p }
    $outs = @(& $Tool pages $out)
    "OUTPUTS: $($outs.Count) files; printed twice: $(@($outs | Where-Object { $_ -match ' \(\d+\)\.pdf' }).Count); names: $((($outs | ForEach-Object { ($_ -split "`t")[0] }) -join ','))"
}
