# Runs a damaged-file corpus through FolderToPaper's readers in a CHILD process, so a crash or a hang cannot stop the run.
# The child writes {"start":name} before and {"done":...} after each file. If it exits abnormally, the file that started
# but never finished crashed it; if no line arrives for $HangSeconds, the child is killed and that file is a hang.
# Either way the harness records it and starts the child again from the next file. Developer tool (step 10).
#   tools\Run-Corpus.ps1 -Folder <corpus> -Results <file.jsonl> [-Mode inspect|inspect-files|print -List <files.txt> -Out <dir>]
param([Parameter(Mandatory)][string]$Results, [string]$Folder, [ValidateSet('inspect', 'inspect-isolated', 'inspect-files', 'print', 'convert')][string]$Mode = 'inspect',
      [string]$List, [string]$Out, [int]$HangSeconds = 30)
$ErrorActionPreference = 'Stop'
$tool = Join-Path $PSScriptRoot 'FolderToPaper.Tools\bin\Debug\net10.0-windows\FolderToPaper.Tools.exe'
$events = "$Results.events.txt"
$crashes = 0; $hangs = 0; $restarts = 0
while ($true) {
    $args = switch ($Mode) {
        'inspect' { @('corpus-inspect', $Folder, $Results) }
        'inspect-isolated' { @('corpus-inspect-isolated', $Folder, $Results) }
        'inspect-files' { @('corpus-inspect-files', $Folder, $Results) }
        'print' { @('corpus-print', $List, $Out, $Results) }
        'convert' { @('corpus-convert', $Folder, $Out, $Results) }
    }
    $p = Start-Process $tool -ArgumentList ($args | ForEach-Object { "`"$_`"" }) -PassThru -WindowStyle Hidden
    $lastSize = -1; $quiet = [Diagnostics.Stopwatch]::StartNew()
    while (-not $p.HasExited) {
        Start-Sleep -Milliseconds 500
        $size = if (Test-Path $Results) { (Get-Item $Results).Length } else { 0 }
        if ($size -ne $lastSize) { $lastSize = $size; $quiet.Restart() }
        elseif ($quiet.Elapsed.TotalSeconds -gt $HangSeconds) {
            $last = (Get-Content $Results -Tail 1)
            "HANG ($HangSeconds s with no progress) at $last" | Add-Content $events
            $hangs++
            $p.Kill(); $p.WaitForExit()
            break
        }
    }
    $p.WaitForExit()
    $last = if (Test-Path $Results) { Get-Content $Results -Tail 1 } else { '' }
    if ($last -like '{"start"*') {
        if ($p.ExitCode -ne -1 -and $quiet.Elapsed.TotalSeconds -le $HangSeconds) {
            "CRASH (exit code $($p.ExitCode)) at $last" | Add-Content $events
            $crashes++
        }
        $restarts++
        if ($restarts -gt 500) { 'Too many restarts; stopping.' | Add-Content $events; break }
        continue   # the child skips files that started but never finished
    }
    break
}
$lines = Get-Content $Results | Where-Object { $_ -like '{"done"*' }
"files done: $($lines.Count); crashes: $crashes; hangs: $hangs; restarts: $restarts"
