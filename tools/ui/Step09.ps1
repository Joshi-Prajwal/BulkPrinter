# Step 09: the portable ZIP, end to end, WITHOUT FOLDERTOPAPER_DATA_DIR (the marker file decides).
# Unpacks dist\*portable*.zip into %TEMP%, runs --selftest, starts the real app with UI Automation, prints 5 PDFs to
# Microsoft Print to PDF, and checks that everything went into the Data folder next to the exe and that nothing was
# written to %APPDATA%\FolderToPaper or the FolderToPaper folders in Documents.
. "$PSScriptRoot\UiAutomation.ps1"
$Zip = Get-ChildItem (Join-Path $Repo 'dist') -Filter '*portable*.zip' | Select-Object -First 1
$root = Join-Path $env:TEMP ("FolderToPaper\portable-" + [guid]::NewGuid().ToString('N').Substring(0, 8))
$docs = [Environment]::GetFolderPath('MyDocuments')
$watched = @((Join-Path $env:APPDATA 'FolderToPaper'), (Join-Path $docs 'FolderToPaper Reports'), (Join-Path $docs 'FolderToPaper PDFs'))
function Snapshot {
    foreach ($w in $watched) {
        if (Test-Path $w) { Get-ChildItem $w -Recurse -Force -File | ForEach-Object { "$($_.FullName)|$($_.Length)|$($_.LastWriteTimeUtc.Ticks)" } }
        else { "$w|absent" }
    }
}
$before = @(Snapshot)

Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::ExtractToDirectory($Zip.FullName, $root)
$app = (Get-ChildItem $root -Recurse -Filter FolderToPaper.exe | Select-Object -First 1).DirectoryName
"ZIP: $($Zip.Name) -> $app; top level: $((Get-ChildItem $app -File | Where-Object { $_.Extension -in '.txt', '.md' }).Name -join ', '); licenses: $(@(Get-ChildItem (Join-Path $app 'licenses')).Count) files"

# --selftest without the variable: the marker makes it use Data.
$psi = New-Object System.Diagnostics.ProcessStartInfo -ArgumentList (Join-Path $app 'FolderToPaper.exe'), '--selftest'
$psi.UseShellExecute = $false
$psi.Environment.Remove('FOLDERTOPAPER_DATA_DIR') | Out-Null
$p = [Diagnostics.Process]::Start($psi); $p.WaitForExit(120000) | Out-Null
$st = Get-Content (Join-Path $app 'Data\logs\selftest.json') -Raw | ConvertFrom-Json
"SELFTEST: exit $($p.ExitCode); ok=$($st.Ok); portable=$($st.Portable); data=$($st.DataFolder); printers=$($st.Printers.Count); office=$($st.OfficeInstalled -join ',')"

# 5 PDFs, settings in Data (Microsoft Print to PDF, no PDF folder set: the default is Data\PDFs).
$in = Join-Path $root 'in5'
& $Tool make-pages $in '2,1,3,1,2' | Out-Null
@{ Theme = 'Light'; PrinterName = 'Microsoft Print to PDF'; LastFolder = $in } | ConvertTo-Json | Set-Content (Join-Path $app 'Data\settings.json') -Encoding utf8
$psi = New-Object System.Diagnostics.ProcessStartInfo (Join-Path $app 'FolderToPaper.exe')
$psi.UseShellExecute = $false
$psi.Environment.Remove('FOLDERTOPAPER_DATA_DIR') | Out-Null
$p = [Diagnostics.Process]::Start($psi)
for ($i = 0; $i -lt 300 -and -not ($p.MainWindowHandle -ne 0 -and [BpWin]::IsWindowVisible($p.MainWindowHandle)); $i++) { Start-Sleep -Milliseconds 50; $p.Refresh() }
Start-Sleep 2
try {
    $r = Root $p
    Invoke (NameLike $r 'Open last folder*'); Start-Sleep 2
    Invoke (NameLike $r 'Print 5 files*')
    "CONFIRM: $(Answer $p 'Print')"
    "SUMMARY: $((NameLike $r 'Done.*' 180000).Current.Name)"
} finally { Close-App $p }
Start-Sleep 2
$pdfs = @(Get-ChildItem (Join-Path $app 'Data\PDFs') -Filter *.pdf -ErrorAction SilentlyContinue)
"DATA FOLDER: $((Get-ChildItem (Join-Path $app 'Data') | ForEach-Object Name) -join ', ')"
"PDFS IN Data\PDFs: $($pdfs.Count); pages: $((& $Tool pages (Join-Path $app 'Data\PDFs') | ForEach-Object { ($_ -split "`t")[1] }) -join ',')"
"REPORTS IN Data\Reports: $(@(Get-ChildItem (Join-Path $app 'Data\Reports') -ErrorAction SilentlyContinue).Count)"
"LOG SAYS: $((Get-Content (Join-Path $app 'Data\logs\app.log') | Select-String 'Portable mode' | Select-Object -First 1).Line)"
$after = @(Snapshot)
$changed = Compare-Object $before $after
"APPDATA AND DOCUMENTS UNTOUCHED: $(-not $changed) $(if ($changed) { ($changed | ForEach-Object { $_.InputObject }) -join ' ; ' })"
Remove-Item -Recurse -Force $root -ErrorAction SilentlyContinue
