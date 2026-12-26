# Checks the release files WITHOUT installing anything on this PC (developer tool; see docs/RELEASE.md):
#  - reads the MSI database read-only (version, UpgradeCode, shortcuts, Add/Remove properties, folder, launch conditions)
#  - administrative extraction (msiexec /a: unpacks the files into a temp folder, registers nothing) and compares every
#    file with the publish folder by SHA-256; nothing extra may be shipped
#  - lists what the native files need from Windows
#  - a Microsoft Defender custom scan of dist\ (no settings are changed)
param([string]$Dist = (Join-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) 'dist'),
      [string]$Publish = (Join-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) 'artifacts\publish'),
      [string]$ExpectedUpgradeCode = '{AB9C3E9C-F29D-4BDB-9E8D-DDF259E3166E}')
$ErrorActionPreference = 'Stop'
$Repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$problems = New-Object System.Collections.Generic.List[string]
function Check([bool]$ok, [string]$what) { if ($ok) { "  ok    $what" } else { "  FAIL  $what"; $problems.Add($what) } }

$msi = Get-ChildItem $Dist -Filter 'FolderToPaper-*-x64.msi' | Select-Object -First 1
$version = $msi.Name -replace '^FolderToPaper-(.+)-x64\.msi$', '$1'
"MSI: $($msi.Name) ($([math]::Round($msi.Length / 1MB, 1)) MB)"

# ---------------------------------------------------------------- F2: tables, read-only
$installer = New-Object -ComObject WindowsInstaller.Installer
function Query($sql) {
    $db = $installer.GetType().InvokeMember('OpenDatabase', 'InvokeMethod', $null, $installer, @($msi.FullName, 0)) # 0 = read-only
    $view = $db.GetType().InvokeMember('OpenView', 'InvokeMethod', $null, $db, @($sql))
    $view.GetType().InvokeMember('Execute', 'InvokeMethod', $null, $view, $null) | Out-Null
    $rows = @()
    while ($rec = $view.GetType().InvokeMember('Fetch', 'InvokeMethod', $null, $view, $null)) {
        $n = $rec.GetType().InvokeMember('FieldCount', 'GetProperty', $null, $rec, $null)
        $rows += , @(1..$n | ForEach-Object { $rec.GetType().InvokeMember('StringData', 'GetProperty', $null, $rec, @([int]$_)) })
    }
    $view.GetType().InvokeMember('Close', 'InvokeMethod', $null, $view, $null) | Out-Null
    [Runtime.InteropServices.Marshal]::ReleaseComObject($db) | Out-Null
    return , $rows
}
function Prop($name) { (Query "SELECT Value FROM Property WHERE Property = '$name'") | ForEach-Object { $_[0] } }

"F2 MSI tables (read-only):"
Check ((Prop 'ProductVersion') -eq $version) "ProductVersion = $(Prop 'ProductVersion')"
Check ((Prop 'UpgradeCode') -eq $ExpectedUpgradeCode) "UpgradeCode = $(Prop 'UpgradeCode')"
Check ((Prop 'ProductName') -eq 'FolderToPaper') "ProductName = $(Prop 'ProductName')"
Check ((Prop 'Manufacturer') -ne $null) "Manufacturer = $(Prop 'Manufacturer')"
Check ((Prop 'ALLUSERS') -eq '1') "ALLUSERS = $(Prop 'ALLUSERS') (per machine)"
Check ((Prop 'ARPPRODUCTICON') -eq 'FolderToPaper.ico') "ARPPRODUCTICON = $(Prop 'ARPPRODUCTICON')"
Check ((Prop 'ARPNOMODIFY') -eq '1') "ARPNOMODIFY = 1 (Repair and Uninstall only)"
Check ((Prop 'MSIRMSHUTDOWN') -eq '0') "MSIRMSHUTDOWN = 0 (Restart Manager asks; never forced)"
$dir = Query "SELECT Directory, Directory_Parent, DefaultDir FROM Directory WHERE Directory = 'INSTALLFOLDER'"
$dirName = ($dir[0][2] -split '\|')[-1] # "short|long" name
Check ($dir[0][1] -eq 'ProgramFiles64Folder' -and $dirName -eq 'FolderToPaper') "install folder = [$($dir[0][1])]\$dirName"
$shortcuts = Query 'SELECT Shortcut, Directory_, Name, Icon_ FROM Shortcut'
foreach ($s in $shortcuts) { "        shortcut $($s[0]): folder $($s[1]), name $($s[2]), icon $($s[3])" }
Check (@($shortcuts | Where-Object { $_[1] -eq 'ProgramMenuFolder' -and $_[2] -match 'FolderToPaper' }).Count -eq 1) 'Start menu shortcut "FolderToPaper"'
Check (@($shortcuts | Where-Object { $_[1] -eq 'DesktopFolder' -and $_[2] -match 'FolderToPaper' }).Count -eq 1) 'Desktop shortcut "FolderToPaper"'
$launch = Query 'SELECT Condition, Description FROM LaunchCondition'
foreach ($l in $launch) { "        launch condition: $($l[0])  ->  $($l[1])" }
Check (@($launch | Where-Object { $_[0] -match '14393' }).Count -eq 1) 'launch condition Windows 10 build 14393 or newer'
Check (@($launch | Where-Object { $_[0] -match 'VersionNT64' }).Count -eq 1) 'launch condition 64-bit'
$upgrade = Query 'SELECT UpgradeCode, VersionMin, VersionMax, Attributes, ActionProperty FROM Upgrade'
foreach ($u in $upgrade) { "        upgrade row: $($u -join ' | ')" }
Check (@($upgrade | Where-Object { $_[4] -eq 'WIX_DOWNGRADE_DETECTED' }).Count -eq 1) 'downgrade is detected (refused with a message)'
$downgradeMsg = Query "SELECT Description FROM LaunchCondition WHERE Condition = 'NOT WIX_DOWNGRADE_DETECTED'"
Check ($downgradeMsg[0][0] -eq 'A newer version of FolderToPaper is already installed.') "downgrade message: $($downgradeMsg[0][0])"
$shellExec = Query "SELECT Value FROM Property WHERE Property = 'WIXUI_EXITDIALOGOPTIONALCHECKBOX'"
Check ($shellExec[0][0] -eq '1') '"Start FolderToPaper" tick box on by default'
$template = $installer.GetType().InvokeMember('SummaryInformation', 'GetProperty', $null, $installer, @($msi.FullName, 0))
$platform = $template.GetType().InvokeMember('Property', 'GetProperty', $null, $template, @([int]7))
Check ($platform -like 'x64;*') "platform (summary template) = $platform"
$fileCount = (Query 'SELECT File FROM File').Count
"        File table: $fileCount files"

# ---------------------------------------------------------------- F3: administrative extraction
"F3 administrative extraction (msiexec /a into %TEMP%; nothing is installed or registered):"
$admin = Join-Path $env:TEMP ("FolderToPaper\admin-" + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force $admin | Out-Null
$log = Join-Path $admin '..\admin-extract.log'
$p = Start-Process msiexec.exe -ArgumentList @('/a', "`"$($msi.FullName)`"", '/qn', "TARGETDIR=`"$admin`"", '/l*v', "`"$log`"") -Wait -PassThru
Check ($p.ExitCode -eq 0) "msiexec /a exit code $($p.ExitCode)"
$installed = Join-Path $admin 'ProgramFiles64Folder\FolderToPaper'
if (-not (Test-Path $installed)) { $installed = (Get-ChildItem $admin -Recurse -Filter FolderToPaper.exe | Select-Object -First 1).DirectoryName }
$pub = Get-ChildItem $Publish -Recurse -File
$mismatch = @(); $missing = @()
foreach ($f in $pub) {
    $rel = $f.FullName.Substring($Publish.TrimEnd('\').Length + 1)
    $there = Join-Path $installed $rel
    if (-not (Test-Path $there)) { $missing += $rel; continue }
    if ((Get-FileHash $f.FullName -Algorithm SHA256).Hash -ne (Get-FileHash $there -Algorithm SHA256).Hash) { $mismatch += $rel }
}
Check ($missing.Count -eq 0) "all $($pub.Count) published files are in the MSI $(if ($missing) { 'missing: ' + ($missing -join ', ') })"
Check ($mismatch.Count -eq 0) "every file has the same SHA-256 as the publish folder $(if ($mismatch) { 'different: ' + ($mismatch -join ', ') })"
$extracted = Get-ChildItem $installed -Recurse -File | ForEach-Object { $_.FullName.Substring($installed.TrimEnd('\').Length + 1) }
$expectedExtra = @('THIRD-PARTY-NOTICES.md') + @(Get-ChildItem (Join-Path $Repo 'installer\licenses') -File | ForEach-Object { "licenses\$($_.Name)" })
$pubRel = $pub | ForEach-Object { $_.FullName.Substring($Publish.TrimEnd('\').Length + 1) }
$extra = @($extracted | Where-Object { $_ -notin $pubRel -and $_ -notin $expectedExtra })
Check ($extra.Count -eq 0) "nothing extra is shipped $(if ($extra) { ': ' + ($extra -join ', ') })"
Check (@($extracted | Where-Object { $_ -match '\.pdb$|\.wixpdb$|fixtures|\.Tests\.|xunit|PDFsharp|OpenXml' }).Count -eq 0) 'no .pdb, test, fixture or tool files'
Check (@($expectedExtra | Where-Object { $_ -notin $extracted }).Count -eq 0) "notices and $(@($expectedExtra).Count - 1) licence texts present"
$sameNotices = @($expectedExtra | Where-Object {
    $src = if ($_ -eq 'THIRD-PARTY-NOTICES.md') { Join-Path $Repo $_ } else { Join-Path $Repo ('installer\' + $_) }
    (Test-Path (Join-Path $installed $_)) -and (Get-FileHash $src).Hash -eq (Get-FileHash (Join-Path $installed $_)).Hash })
Check ($sameNotices.Count -eq @($expectedExtra).Count) "notices and licence texts are the current ones from the repository ($($sameNotices.Count) of $(@($expectedExtra).Count))"
$installedBytes =(Get-ChildItem $installed -Recurse -File | Measure-Object Length -Sum).Sum
"        installed size: $([math]::Round($installedBytes / 1MB, 1)) MB in $(@($extracted).Count) files"

# ---------------------------------------------------------------- F4: what native files need from Windows
"F4 native files and the DLLs they need that are not shipped next to them:"
$tool = Join-Path $Repo 'tools\FolderToPaper.Tools\bin\Debug\net10.0-windows\FolderToPaper.Tools.exe'
$imports = @(& $tool pe-imports $installed | Where-Object { ($_ -split "`t")[1] })
$imports | ForEach-Object { "        $_" }
$vc = @($imports | Where-Object { (($_ -split "`t")[1]) -match 'VCRUNTIME|MSVCP|MSVCR|ucrtbase' })
Check ($vc.Count -eq 0) "no file needs the Visual C++ runtime from Windows $(if ($vc) { ': ' + ($vc -join ' ; ') })"
$other = @($imports | ForEach-Object { (($_ -split "`t")[1]) -split ',' } | Where-Object { $_ } | Sort-Object -Unique |
    Where-Object { $_ -notmatch '^api-ms-win-' -and $_ -notin @('ADVAPI32.dll','KERNEL32.dll','USER32.dll','GDI32.dll','SHELL32.dll','ole32.dll','OLEAUT32.dll','RPCRT4.dll','VERSION.dll','ntdll.dll','WS2_32.dll','dbghelp.dll','bcrypt.dll','CRYPT32.dll','IPHLPAPI.DLL','Secur32.dll','SspiCli.dll','WINMM.dll') })
"        other Windows DLLs needed: $($other -join ', ')"

# ---------------------------------------------------------------- F6: Defender
"F6 Microsoft Defender custom scan of dist\ (no settings changed):"
$mp = Join-Path $env:ProgramFiles 'Windows Defender\MpCmdRun.exe'
if (Test-Path $mp) {
    $out = & $mp -Scan -ScanType 3 -File $Dist -DisableRemediation 2>&1
    "        exit code $LASTEXITCODE; " + (($out | Where-Object { $_ -match '\S' }) -join ' / ')
} else { '        MpCmdRun.exe not found: not run' }

Remove-Item -Recurse -Force $admin -ErrorAction SilentlyContinue
""
if ($problems.Count) { "PROBLEMS: $($problems.Count)"; exit 1 } else { 'All checks passed.' }
