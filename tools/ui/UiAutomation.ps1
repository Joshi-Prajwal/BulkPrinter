# Shared helpers for driving the REAL FolderToPaper app with Windows UI Automation (developer tool, never shipped).
# Dot-source this file. Every script runs the app with FOLDERTOPAPER_DATA_DIR in %TEMP%, so the real
# %APPDATA%\FolderToPaper is never touched, and prints only to Microsoft Print to PDF into %TEMP%.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
if (-not ('BpWin' -as [type])) {
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class BpWin {
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int hh, bool repaint);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
}
"@
}
$A = [System.Windows.Automation.AutomationElement]; $T = [System.Windows.Automation.TreeScope]; $CT = [System.Windows.Automation.ControlType]
$Repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$Exe = Join-Path $Repo 'src\FolderToPaper.App\bin\Debug\net10.0-windows\FolderToPaper.exe'
$Tool = Join-Path $Repo 'tools\FolderToPaper.Tools\bin\Debug\net10.0-windows\FolderToPaper.Tools.exe'
$Work = Join-Path $env:TEMP 'FolderToPaper\e2e'

function Start-App($DataDir, [hashtable]$Settings, [switch]$Fake, [hashtable]$Env) {
    New-Item -ItemType Directory -Force $DataDir | Out-Null
    if ($Settings) { $Settings | ConvertTo-Json | Set-Content (Join-Path $DataDir 'settings.json') -Encoding utf8 }
    $psi = New-Object System.Diagnostics.ProcessStartInfo $Exe
    $psi.UseShellExecute = $false
    $psi.Environment['FOLDERTOPAPER_DATA_DIR'] = $DataDir
    if ($Fake) { $psi.Environment['FOLDERTOPAPER_FAKE_PRINTERS'] = '1' }
    if ($Env) { foreach ($k in $Env.Keys) { $psi.Environment[$k] = $Env[$k] } }
    $p = [System.Diagnostics.Process]::Start($psi)
    for ($i = 0; $i -lt 300 -and -not ($p.MainWindowHandle -ne 0 -and [BpWin]::IsWindowVisible($p.MainWindowHandle)); $i++) { Start-Sleep -Milliseconds 50; $p.Refresh() }
    Start-Sleep -Milliseconds 1500
    [BpWin]::SetCursorPos(0, 0) | Out-Null
    return $p
}
function Close-App($p) {
    if (-not $p.HasExited) { $p.CloseMainWindow() | Out-Null; $p.WaitForExit(20000) | Out-Null }
    if (-not $p.HasExited) { 'WARNING: the app did not close; killed'; $p.Kill() }
}
function Root($p) { $A::FromHandle($p.MainWindowHandle) }
function All($root) { $root.FindAll($T::Descendants, [System.Windows.Automation.Condition]::TrueCondition) }
function ByName($root, $name, $type, [int]$timeoutMs = 10000) {
    $c = New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, $name)
    if ($type) { $c = New-Object System.Windows.Automation.AndCondition($c, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, $type))) }
    $sw = [Diagnostics.Stopwatch]::StartNew()
    do {
        $e = $root.FindFirst($T::Descendants, $c)
        if ($e) { return $e }
        Start-Sleep -Milliseconds 100
    } while ($sw.ElapsedMilliseconds -lt $timeoutMs)
    throw "Not found: $name"
}
function NameLike($root, $pattern, [int]$timeoutMs = 10000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    do {
        $e = All $root | Where-Object { $_.Current.Name -like $pattern -and -not $_.Current.IsOffscreen } | Select-Object -First 1
        if ($e) { return $e }
        Start-Sleep -Milliseconds 250
    } while ($sw.ElapsedMilliseconds -lt $timeoutMs)
    throw "Not found like: $pattern"
}
function Invoke($e) { $e.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
function Click-Name($root, $name) { Invoke (ByName $root $name $CT::Button) }
function Toggle-Name($root, $name) { (ByName $root $name $CT::CheckBox).GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle() }
function Shot($p, $path) {
    # Bring the app to the front first: the capture copies whatever is on screen there.
    [BpWin]::SetForegroundWindow($p.MainWindowHandle) | Out-Null
    Start-Sleep -Milliseconds 700
    [BpWin]::SetCursorPos(0, 0) | Out-Null
    $r = New-Object BpWin+RECT; [BpWin]::GetWindowRect($p.MainWindowHandle, [ref]$r) | Out-Null
    $bmp = New-Object System.Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T)
    $g = [System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($r.L, $r.T, 0, 0, $bmp.Size); $g.Dispose()
    $bmp.Save($path); $bmp.Dispose()
}
function Shot-Window($w, $path) {
    Start-Sleep -Milliseconds 500
    $r = $w.Current.BoundingRectangle
    $bmp = New-Object System.Drawing.Bitmap ([int]$r.Width), ([int]$r.Height)
    $g = [System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen([int]$r.X, [int]$r.Y, 0, 0, $bmp.Size); $g.Dispose()
    $bmp.Save($path); $bmp.Dispose()
}
function Size-Window($p, $w, $h) { [BpWin]::MoveWindow($p.MainWindowHandle, 0, 0, $w, $h, $true) | Out-Null; Start-Sleep -Milliseconds 800 }

# The app's second window (question window, name box), or a Windows file dialog.
function Dialog($p, [int]$timeoutMs = 10000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    do {
        $wins = @((Root $p).FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, $CT::Window))))
        if ($wins.Count -gt 0) { return $wins[0] }
        Start-Sleep -Milliseconds 150
    } while ($sw.ElapsedMilliseconds -lt $timeoutMs)
    throw "No dialog"
}
function DialogTexts($w) { ($w.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, $CT::Text))) | ForEach-Object { $_.Current.Name }) -join ' | ' }
function DialogButton($w, $name) {
    # The window can be shown a moment before its buttons exist: wait up to 5 s.
    $sw = [Diagnostics.Stopwatch]::StartNew()
    do {
        $b = $w.FindFirst($T::Descendants, (New-Object System.Windows.Automation.AndCondition(
            (New-Object System.Windows.Automation.PropertyCondition($A::NameProperty, $name)),
            (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, $CT::Button)))))
        if (-not $b) { Start-Sleep -Milliseconds 100 }
    } while (-not $b -and $sw.ElapsedMilliseconds -lt 5000)
    if (-not $b) { throw "No button $name" }
    Invoke $b
    Start-Sleep -Milliseconds 300
}
# Presses a button in the question window and returns what the window said.
function Answer($p, $button) { $w = Dialog $p; $texts = DialogTexts $w; DialogButton $w $button; return $texts }

# Rows of the file list: "name, N pages, paper, status".
function List-Rows($root) {
    $list = ByName $root 'Files' $CT::List
    $list.FindAll($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, $CT::ListItem))) | ForEach-Object { $_.Current.Name }
}
# Scrolls the scrollable panes (not lists) to the top, so the top of the step 3 panel is in a screenshot.
function Scroll-Top($root) {
    $all = $root.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::IsScrollPatternAvailableProperty, $true)))
    foreach ($e in $all) {
        if ($e.Current.ControlType -eq $CT::List) { continue }
        try { $sp = $e.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern); if ($sp.Current.VerticallyScrollable) { $sp.SetScrollPercent(-1, 0) } } catch {}
    }
    Start-Sleep -Milliseconds 300
}
# Reads a FolderToPaper report CSV: the facts at the top and the file rows (from the header line on).
function Read-ReportCsv($path) {
    $lines = Get-Content $path -Encoding UTF8
    $header = [Array]::IndexOf($lines, ($lines | Where-Object { $_ -like 'Number,File name,*' } | Select-Object -First 1))
    $facts = @{}; $lines[0..($header - 2)] | ForEach-Object { $k, $v = $_ -split ',', 2; $facts[$k] = $v.Trim('"') }
    $rows = $lines[$header..($lines.Count - 1)] | ConvertFrom-Csv
    [pscustomobject]@{ Facts = $facts; Rows = @($rows) }
}
