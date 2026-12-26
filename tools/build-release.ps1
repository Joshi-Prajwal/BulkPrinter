# Builds a FolderToPaper release into dist\ and fails loudly at the first problem. See docs/RELEASE.md.
#   tools\build-release.ps1                 clean, build (warnings as errors), tests, publish, MSI, EXE setup, portable ZIP, hashes
#   tools\build-release.ps1 -Spooler        also the spooler tests (Microsoft Print to PDF, files only)
#   tools\build-release.ps1 -Office         also the real Office tests (Word, Excel, PowerPoint installed and closed)
#   tools\build-release.ps1 -SkipTests      no tests (only for trying the packaging; never for a real release)
#   tools\build-release.ps1 -AllowDirty     build even with uncommitted changes (the manifest says so); a real release needs a clean tree
#   tools\build-release.ps1 -UpgradeTest    also a second MSI with the next patch version in dist\upgrade-test\ (Sandbox upgrade test only)
# Signing (optional, nothing secret is stored anywhere): set ONE of
#   FOLDERTOPAPER_SIGN_THUMBPRINT   thumbprint of a code-signing certificate in the Windows certificate store, or
#   FOLDERTOPAPER_SIGN_PFX          path to a .pfx file (its password in FOLDERTOPAPER_SIGN_PFX_PASSWORD)
# and optionally FOLDERTOPAPER_SIGN_TIMESTAMP (default http://timestamp.digicert.com).
# Never installs anything on this PC.
param([switch]$Spooler, [switch]$Office, [switch]$SkipTests, [switch]$UpgradeTest, [switch]$AllowDirty)
$ErrorActionPreference = 'Stop'
$Repo = Split-Path $PSScriptRoot -Parent
Set-Location $Repo
$timer = [Diagnostics.Stopwatch]::StartNew()

function Step($text) { Write-Host ""; Write-Host "== $text" -ForegroundColor Cyan }
function Fail($text) { Write-Host "FAILED: $text" -ForegroundColor Red; exit 1 }
function Run([string]$what, [scriptblock]$block) {
    & $block
    if ($LASTEXITCODE -ne 0) { Fail "$what (exit code $LASTEXITCODE)" }
}

# A release is built from committed code only, so the manifest's commit is exactly what was built.
$changes = git status --porcelain
if ($changes -and -not $AllowDirty) {
    Write-Host ($changes -join "`n")
    Fail 'The git working tree has uncommitted changes. Commit them first (or use -AllowDirty for a test build).'
}

# Version: Directory.Build.props is the one place.
$Version = ([xml](Get-Content (Join-Path $Repo 'Directory.Build.props'))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $Version) { Fail 'No <Version> in Directory.Build.props.' }
$WixVersion = ([xml](Get-Content (Join-Path $Repo 'installer\wix\FolderToPaper.wixproj'))).Project.Sdk -replace '^WixToolset\.Sdk/', ''
$Dist = Join-Path $Repo 'dist'
$Publish = Join-Path $Repo 'artifacts\publish'
$PortableName = "FolderToPaper-$Version-portable-x64"
Write-Host "FolderToPaper $Version, WiX $WixVersion, .NET SDK $(dotnet --version)"

# ---------------------------------------------------------------- signing
$Thumb = $env:FOLDERTOPAPER_SIGN_THUMBPRINT
$Pfx = $env:FOLDERTOPAPER_SIGN_PFX
$Signing = [bool]($Thumb -or $Pfx)
$SignTool = $null
if ($Signing) {
    $SignTool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue |
        Sort-Object FullName | Select-Object -Last 1 -ExpandProperty FullName
    if (-not $SignTool) { Fail 'Signing was asked for, but signtool.exe (Windows SDK) was not found.' }
}
function Sign($file) {
    if (-not $Signing) { return }
    $ts = if ($env:FOLDERTOPAPER_SIGN_TIMESTAMP) { $env:FOLDERTOPAPER_SIGN_TIMESTAMP } else { 'http://timestamp.digicert.com' }
    $args = @('sign', '/fd', 'SHA256', '/tr', $ts, '/td', 'SHA256', '/d', 'FolderToPaper')
    if ($Thumb) { $args += @('/sha1', $Thumb) } else { $args += @('/f', $Pfx); if ($env:FOLDERTOPAPER_SIGN_PFX_PASSWORD) { $args += @('/p', $env:FOLDERTOPAPER_SIGN_PFX_PASSWORD) } }
    & $SignTool @args $file
    if ($LASTEXITCODE -ne 0) { Fail "signing $file" }
    & $SignTool verify /pa $file | Out-Null
    if ($LASTEXITCODE -ne 0) { Fail "the signature of $file does not verify" }
}

# ---------------------------------------------------------------- clean, build, test
Step 'Clean'
foreach ($d in @($Dist, (Join-Path $Repo 'artifacts'), 'installer\wix\bin', 'installer\wix\obj', 'installer\setup-exe\bin', 'installer\setup-exe\obj')) {
    if (Test-Path $d) { Remove-Item -Recurse -Force $d }
}
Run 'dotnet clean' { dotnet clean FolderToPaper.sln -c Release --nologo -v q }
Run 'dotnet clean (Debug)' { dotnet clean FolderToPaper.sln -c Debug --nologo -v q }

Step 'Restore and build (warnings as errors)'
Run 'restore' { dotnet restore FolderToPaper.sln --nologo }
Run 'build' { dotnet build FolderToPaper.sln --no-restore -warnaserror --nologo }

if ($SkipTests) { Write-Host 'Tests SKIPPED (-SkipTests): not for a real release.' -ForegroundColor Yellow }
else {
    Step 'Tests'
    $testArgs = @(); if ($Spooler) { $testArgs += '-Spooler' }; if ($Office) { $testArgs += '-Office' }
    Run 'tests' { powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'run-tests.ps1') @testArgs }
}

# ---------------------------------------------------------------- publish
Step 'Publish self-contained win-x64 (ReadyToRun, no single file, no trimming, no .pdb)'
Run 'publish' { dotnet publish src\FolderToPaper.App -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=true `
                    -p:DebugType=None -p:DebugSymbols=false -warnaserror -o $Publish --nologo }
$pdbs = @(Get-ChildItem $Publish -Recurse -Filter *.pdb)
if ($pdbs.Count) { Fail "the publish folder has .pdb files: $($pdbs.Name -join ', ')" }
if (-not (Test-Path (Join-Path $Publish 'pdfium.dll'))) { Fail 'pdfium.dll is missing from the publish folder.' }
if (-not (Test-Path (Join-Path $Publish 'FolderToPaper.PdfWorker.exe'))) { Fail 'FolderToPaper.PdfWorker.exe (the PDF reader worker) is missing from the publish folder.' }
Sign (Join-Path $Publish 'FolderToPaper.exe')
Sign (Join-Path $Publish 'FolderToPaper.PdfWorker.exe')

Step 'Licence check of everything shipped'
Run 'licence check' { powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'check-licences.ps1') -Publish $Publish | Out-Host }

Step 'Self-test of the published app (data in %TEMP%)'
$stData = Join-Path $env:TEMP ("FolderToPaper\release-selftest-" + [guid]::NewGuid().ToString('N').Substring(0, 8))
$psi = New-Object System.Diagnostics.ProcessStartInfo -ArgumentList (Join-Path $Publish 'FolderToPaper.exe'), '--selftest'
$psi.UseShellExecute = $false
$psi.Environment['FOLDERTOPAPER_DATA_DIR'] = $stData
$p = [Diagnostics.Process]::Start($psi)
if (-not $p.WaitForExit(120000)) { $p.Kill(); Fail 'the self-test did not finish in 2 minutes' }
if ($p.ExitCode -ne 0) { Fail "the self-test failed (exit code $($p.ExitCode)); see $stData\logs\selftest.json" }
Remove-Item -Recurse -Force $stData -ErrorAction SilentlyContinue
Write-Host 'Self-test passed.'

# ---------------------------------------------------------------- installers
New-Item -ItemType Directory -Force $Dist | Out-Null
$publishArg = "-p:PublishDir=$Publish\"

Step 'MSI'
Run 'MSI build' { dotnet build installer\wix\FolderToPaper.wixproj -c Release $publishArg --nologo }
$msiBuilt = Join-Path $Repo "installer\wix\bin\Release\en-US\FolderToPaper-$Version-x64.msi"
$msi = Join-Path $Dist (Split-Path $msiBuilt -Leaf)
Copy-Item $msiBuilt $msi
Sign $msi

Step 'EXE setup (WiX Burn bundle around the same MSI)'
Run 'bundle build' { dotnet build installer\setup-exe\FolderToPaper.Setup.wixproj -c Release "-p:MsiPath=$msi" --nologo }
$exe = Join-Path $Dist "FolderToPaper-$Version-Setup.exe"
Copy-Item (Join-Path $Repo "installer\setup-exe\bin\Release\FolderToPaper-$Version-Setup.exe") $exe
if ($Signing) {
    # A bundle is signed in two steps: its engine first (detach, sign, reattach), then the whole file.
    $engine = Join-Path $env:TEMP "bp-engine-$([guid]::NewGuid().ToString('N')).exe"
    Run 'wix burn detach' { wix burn detach $exe -engine $engine }
    Sign $engine
    Run 'wix burn reattach' { wix burn reattach $exe -engine $engine -o $exe }
    Remove-Item $engine
    Sign $exe
}

Step 'Portable ZIP'
$stage = Join-Path $env:TEMP "FolderToPaper\stage-$([guid]::NewGuid().ToString('N').Substring(0, 8))\$PortableName"
New-Item -ItemType Directory -Force $stage | Out-Null
Copy-Item "$Publish\*" $stage -Recurse
Copy-Item (Join-Path $Repo 'installer\portable\portable.txt') $stage
Copy-Item (Join-Path $Repo 'installer\portable\README.txt') $stage
Copy-Item (Join-Path $Repo 'THIRD-PARTY-NOTICES.md') $stage
Copy-Item (Join-Path $Repo 'installer\licenses') (Join-Path $stage 'licenses') -Recurse
$zip = Join-Path $Dist "$PortableName.zip"
# Entry by entry with forward slashes: CreateFromDirectory in Windows PowerShell 5.1 writes backslashes, which the ZIP format does not allow.
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($f in Get-ChildItem $stage -Recurse -File | Sort-Object FullName) {
        $entry = "$PortableName/" + $f.FullName.Substring($stage.Length + 1).Replace('\', '/')
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $f.FullName, $entry, [IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
} finally { $archive.Dispose() }
Remove-Item -Recurse -Force (Split-Path $stage -Parent)

if ($UpgradeTest) {
    Step 'Upgrade-test MSI (next patch version; for the Sandbox test only, not a release file)'
    $parts = $Version.Split('.'); $next = "$($parts[0]).$($parts[1]).$([int]$parts[2] + 1)"
    Run 'upgrade-test MSI' { dotnet build installer\wix\FolderToPaper.wixproj -t:Rebuild -c Release $publishArg "-p:Version=$next" --nologo }
    New-Item -ItemType Directory -Force (Join-Path $Dist 'upgrade-test') | Out-Null
    Copy-Item (Join-Path $Repo "installer\wix\bin\Release\en-US\FolderToPaper-$next-x64.msi") (Join-Path $Dist 'upgrade-test')
}

# ---------------------------------------------------------------- hashes and manifest
Step 'Hashes and manifest'
$files = @($msi, $exe, $zip) | ForEach-Object { Get-Item $_ }
$sums = $files | ForEach-Object { "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower())  $($_.Name)" }
[IO.File]::WriteAllText((Join-Path $Dist 'SHA256SUMS.txt'), (($sums -join "`n") + "`n"))
$commit = (git rev-parse HEAD).Trim()
$dirty = [bool](git status --porcelain)
$publishBytes = (Get-ChildItem $Publish -Recurse -File | Measure-Object Length -Sum).Sum
$manifest = [ordered]@{
    product = 'FolderToPaper'; version = $Version; gitCommit = $commit; gitWorkingTreeHadChanges = $dirty
    buildDateUtc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ'); dotnetSdk = (dotnet --version).Trim()
    wixToolset = $WixVersion; signed = $Signing; installedSizeBytes = $publishBytes
    files = @($files | ForEach-Object { [ordered]@{ name = $_.Name; bytes = $_.Length; sha256 = (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower() } })
}
[IO.File]::WriteAllText((Join-Path $Dist 'release-manifest.json'), ($manifest | ConvertTo-Json -Depth 5))

Step 'Summary'
foreach ($f in $files) { Write-Host ("{0,-40} {1,8:N1} MB" -f $f.Name, ($f.Length / 1MB)) }
Write-Host ("Installed size {0:N1} MB; commit {1}{2}; {3:N0} s" -f ($publishBytes / 1MB), $commit.Substring(0, 7), $(if ($dirty) { ' (with uncommitted changes)' } else { '' }), $timer.Elapsed.TotalSeconds)
if (-not $Signing) {
    Write-Host 'Not signed: Windows SmartScreen will show "Unknown publisher" when the setup is started (see docs/INSTALLING.md).' -ForegroundColor Yellow
}
Write-Host "Release files are in $Dist" -ForegroundColor Green
