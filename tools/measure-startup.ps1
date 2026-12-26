# Measures FolderToPaper start-up from a published folder (developer tool, never shipped).
# Start-up = from Process.Start until the main window is visible. Each launch uses a fresh data folder in %TEMP%
# (FOLDERTOPAPER_DATA_DIR), so the real %APPDATA%\FolderToPaper is never touched. Also reports memory and CPU after
# the window has been idle for 10 seconds. The first launch after publishing has the files not yet in the disk cache
# ("first"); the later ones are warm. A true cold start needs a restart of the PC and is not measured here.
param([Parameter(Mandatory)][string]$Folder, [int]$Runs = 6, [int]$IdleSeconds = 10)
$ErrorActionPreference = 'Stop'
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class MsWin { [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h); }
"@
$exe = Join-Path $Folder 'FolderToPaper.exe'
$times = @(); $memory = @(); $cpu = @()
for ($i = 0; $i -lt $Runs; $i++) {
    $data = Join-Path $env:TEMP ("FolderToPaper\startup-" + [guid]::NewGuid().ToString('N').Substring(0, 8))
    $psi = New-Object System.Diagnostics.ProcessStartInfo $exe
    $psi.UseShellExecute = $false
    $psi.Environment['FOLDERTOPAPER_DATA_DIR'] = $data
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $p = [System.Diagnostics.Process]::Start($psi)
    while (-not ($p.MainWindowHandle -ne 0 -and [MsWin]::IsWindowVisible($p.MainWindowHandle))) {
        if ($sw.ElapsedMilliseconds -gt 30000) { throw "No window after 30 s" }
        Start-Sleep -Milliseconds 10; $p.Refresh()
    }
    $times += $sw.ElapsedMilliseconds
    Start-Sleep -Seconds $IdleSeconds
    $p.Refresh(); $c1 = $p.TotalProcessorTime; Start-Sleep -Seconds 5; $p.Refresh(); $c2 = $p.TotalProcessorTime
    $memory += [math]::Round($p.PrivateMemorySize64 / 1MB, 1)
    $cpu += [math]::Round(($c2 - $c1).TotalMilliseconds / 5000 * 100 / [Environment]::ProcessorCount, 2)
    $p.CloseMainWindow() | Out-Null; $p.WaitForExit(15000) | Out-Null
    if (-not $p.HasExited) { $p.Kill() }
    Remove-Item -Recurse -Force $data -ErrorAction SilentlyContinue
}
$sorted = $times | Sort-Object
"Start-up ms per launch: $($times -join ', '); first $($times[0]); median of the rest $(($times[1..($Runs-1)] | Sort-Object)[[int](($Runs-1)/2)])"
"Private memory after $IdleSeconds s idle (MB): $($memory -join ', ')"
"CPU while idle (% of all cores, over 5 s): $($cpu -join ', ')"
