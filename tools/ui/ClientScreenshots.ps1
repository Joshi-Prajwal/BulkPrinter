# Screenshots for the client README (release\screenshots) and, with -Out, for the GitHub README (screenshots).
# Light theme unless -Theme Dark; Normal text, demo mode only:
# FOLDERTOPAPER_FAKE_PRINTERS=1 (pretend printers, nothing is printed), data in %TEMP% (FOLDERTOPAPER_DATA_DIR), sample PDFs
# with neutral names in C:\Demo\Invoices\March (made here, deleted at the end). Uses the published app (artifacts\publish).
# Each picture is the window's visible frame only (DWM bounds), so nothing behind the window is captured.
# The report picture (7) is the report page rendered by Microsoft Edge headless (no address bar, so no file path).
param([string]$Out = (Join-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) 'release\screenshots'),
      [int]$Width = 1280, [int]$Height = 800,
      [ValidateSet('Light', 'Dark')][string]$Theme = 'Light')
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\UiAutomation.ps1"
$Exe = Join-Path $Repo 'artifacts\publish\FolderToPaper.exe'
if (-not (Test-Path $Exe)) { throw "Build first: $Exe is missing (tools\build-release.ps1)." }
$Edge = @("${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe", "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $Edge) { throw 'Microsoft Edge was not found (needed for the report picture).' }
if (-not ('DwmShot' -as [type])) {
    Add-Type @'
using System; using System.Runtime.InteropServices;
public static class DwmShot {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT r, int size);
}
'@
}
function Frame($hwnd) { $r = New-Object DwmShot+RECT; [DwmShot]::DwmGetWindowAttribute([IntPtr]$hwnd, 9, [ref]$r, 16) | Out-Null; $r }
function Picture($p, $name) {
    [BpWin]::SetForegroundWindow($p.MainWindowHandle) | Out-Null
    Start-Sleep -Milliseconds 900
    [BpWin]::SetCursorPos(0, 0) | Out-Null
    $r = Frame $p.MainWindowHandle
    $bmp = New-Object System.Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T)
    $g = [System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($r.L, $r.T, 0, 0, $bmp.Size); $g.Dispose()
    $file = Join-Path $Out $name; $bmp.Save($file, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
    "  saved $name"
}
function Prepare($p) { Size-Window $p $Width $Height; [BpWin]::SetForegroundWindow($p.MainWindowHandle) | Out-Null; Start-Sleep 1 }

New-Item -ItemType Directory -Force $Out | Out-Null
Get-ChildItem $Out -Filter *.png -ErrorAction SilentlyContinue | Remove-Item
$folder = 'C:\Demo\Invoices\March'
# C:\Demo is deleted at the end, so it must not hold anything of the user's.
if (Test-Path 'C:\Demo') { throw 'C:\Demo already exists. Move it away first; this script deletes C:\Demo when it ends.' }
$work = Join-Path $env:TEMP ('FolderToPaper\client-shots-' + [guid]::NewGuid().ToString('N').Substring(0, 6))
$data = Join-Path $work 'data'
try {
    # 12 sample PDFs, 1 to 5 pages, named Invoice-001.pdf ... Invoice-012.pdf.
    New-Item -ItemType Directory -Force $folder | Out-Null
    $made = Join-Path $work 'made'
    & $Tool make-pages $made '2,1,3,1,2,4,1,2,5,1,3,2' | Out-Null
    $i = 0
    foreach ($f in Get-ChildItem $made -Filter *.pdf | Sort-Object Name) { $i++; Copy-Item $f.FullName (Join-Path $folder ('Invoice-{0:000}.pdf' -f $i)) }
    "sample files: $(@(Get-ChildItem $folder -Filter *.pdf).Count) in $folder"
    $printer = 'Canon colour both sides (test)'

    # (1) Empty start screen (no folder chosen before).
    $p = Start-App $data @{ Theme = $Theme; TextSize = 'Normal' } -Fake
    try { Prepare $p; Picture $p '01-start.png' } finally { Close-App $p }

    # (2), (9), (3), (4), (6), (8), (10): one session with the sample folder.
    $settings = @{ Theme = $Theme; TextSize = 'Normal'; PrinterName = $printer; LastFolder = $folder }
    $settings | ConvertTo-Json | Set-Content (Join-Path $data 'settings.json') -Encoding utf8
    $p = Start-App $data $null -Fake
    try {
        Prepare $p; $root = Root $p
        Invoke (NameLike $root 'Open last folder*'); NameLike $root '12 files,*' 30000 | Out-Null; Start-Sleep 1
        Scroll-Top $root
        Picture $p '02-folder-chosen.png'

        Click-Name $root 'Save as new'
        $w = Dialog $p
        $box = $w.FindFirst($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, $CT::Edit)))
        $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('Monthly invoices')
        DialogButton $w 'Save'
        Start-Sleep 1; Scroll-Top $root
        Picture $p '09-saved-settings.png'

        Invoke (NameLike $root 'Print 12 files*')
        Dialog $p | Out-Null; Start-Sleep 1
        Picture $p '03-confirmation.png'
        Answer $p 'Print' | Out-Null
        NameLike $root 'Printing file*' 10000 | Out-Null; Start-Sleep -Milliseconds 2500
        Picture $p '04-printing.png'
        NameLike $root 'Done.*' 120000 | Out-Null; Start-Sleep 2
        Picture $p '06-finished.png'

        Click-Name $root 'History'; Start-Sleep 2
        Picture $p '08-history.png'
        Click-Name $root 'Back'; Start-Sleep 1
        Click-Name $root 'Printers'; Start-Sleep 2
        Picture $p '10-printers.png'
    } finally { Close-App $p }

    # (5) The pause banner: the pretend network printer is offline.
    $settings.PrinterName = 'Office network printer (test)'
    $settings | ConvertTo-Json | Set-Content (Join-Path $data 'settings.json') -Encoding utf8
    $p = Start-App $data $null -Fake
    try {
        Prepare $p; $root = Root $p
        Invoke (NameLike $root 'Open last folder*'); NameLike $root '12 files,*' 30000 | Out-Null; Start-Sleep 1
        Picture $p '11-already-printed.png'
        Invoke (NameLike $root 'Print 12 files*'); Answer $p 'Print' | Out-Null
        NameLike $root 'FolderToPaper cannot reach*' 30000 | Out-Null; Start-Sleep 1
        Picture $p '05-pause-banner.png'
        Click-Name $root 'Stop'; Start-Sleep 2
    } finally { Close-App $p }

    # (7) The report of the first run, as Edge shows the page (headless, 1280 x 1000).
    $report = Get-ChildItem (Join-Path $data 'Reports') -Filter *.html | Sort-Object LastWriteTime | Select-Object -First 1
    if (-not $report) { throw 'No report was written.' }
    $shot = Join-Path $Out '07-report.png'
    $edgeData = Join-Path $work 'edge'
    $e = Start-Process $Edge -ArgumentList '--headless', '--disable-gpu', '--no-first-run', "--user-data-dir=`"$edgeData`"",
        '--hide-scrollbars', '--window-size=1280,1000', "--screenshot=`"$shot`"", "`"$($report.FullName)`"" -PassThru -Wait
    if (-not (Test-Path $shot)) { throw "Edge did not write the report picture (exit $($e.ExitCode))." }
    '  saved 07-report.png'
} finally {
    Remove-Item -Recurse -Force 'C:\Demo' -ErrorAction SilentlyContinue
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
    "C:\Demo removed: $(-not (Test-Path 'C:\Demo')); temp removed: $(-not (Test-Path $work))"
}
Get-ChildItem $Out -Filter *.png | ForEach-Object { '{0,-24} {1,5} KB' -f $_.Name, [int]($_.Length / 1KB) }
