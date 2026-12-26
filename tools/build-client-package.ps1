# Builds the client delivery package from the release files in dist\ (tools\build-release.ps1 makes those):
#   dist\client\FolderToPaper <version>\   README.pdf, README.txt, the three installers in numbered folders, Licences\,
#                                        SHA256SUMS.txt
#   dist\client\FolderToPaper-<version>-Client-Package.zip   the same folder, zipped
# README.pdf is made from release\README-source.html (pictures from release\screenshots, made by
# tools\ui\ClientScreenshots.ps1) with Microsoft Edge headless; README.txt from release\README-source.txt.
# Support details come from release\client-info.txt (never invented: empty values give one WARNING and a neutral line).
# The version comes from Directory.Build.props. Stops with "FAILED: ..." at the first problem. Installs nothing.
$ErrorActionPreference = 'Stop'
$Repo = Split-Path $PSScriptRoot -Parent
Set-Location $Repo
function Fail($message) { Write-Host "FAILED: $message" -ForegroundColor Red; exit 1 }
function Sha($path) { (Get-FileHash -Algorithm SHA256 -LiteralPath $path).Hash.ToLowerInvariant() }
function Mb($bytes) { '{0:N1} MB' -f ($bytes / 1MB) }

# 1. Version and the release files.
$version = ([xml](Get-Content (Join-Path $Repo 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { Fail 'No <Version> in Directory.Build.props.' }
$dist = Join-Path $Repo 'dist'
$names = @{ Exe = "FolderToPaper-$version-Setup.exe"; Msi = "FolderToPaper-$version-x64.msi"; Zip = "FolderToPaper-$version-portable-x64.zip" }
foreach ($n in $names.Values) { if (-not (Test-Path (Join-Path $dist $n))) { Fail "dist\$n is missing. Run tools\build-release.ps1 first." } }
$manifestPath = Join-Path $dist 'release-manifest.json'
if (-not (Test-Path $manifestPath)) { Fail 'dist\release-manifest.json is missing. Run tools\build-release.ps1 first.' }
$manifest = Get-Content $manifestPath -Raw | ConvertFrom-Json
if ($manifest.version -ne $version) { Fail "dist\ holds version $($manifest.version), Directory.Build.props says $version. Run tools\build-release.ps1." }
$sums = @{}
foreach ($line in Get-Content (Join-Path $dist 'SHA256SUMS.txt')) { if ($line -match '^([0-9a-fA-F]{64})\s+\*?(.+)$') { $sums[$Matches[2].Trim()] = $Matches[1].ToLowerInvariant() } }
foreach ($n in $names.Values) {
    $h = Sha (Join-Path $dist $n)
    $m = ($manifest.files | Where-Object name -eq $n).sha256
    if ($sums[$n] -ne $h -or $m -ne $h) { Fail "dist\$n does not match SHA256SUMS.txt or release-manifest.json. Run tools\build-release.ps1." }
}
# The release files must have been built from the program as it is now: after the built commit only docs, release\ and
# tools\ may have changed.
$built = $manifest.gitCommit
if ($manifest.gitWorkingTreeHadChanges) { Write-Host "WARNING: dist\ was built from a tree with uncommitted changes (-AllowDirty)." -ForegroundColor Yellow }
$changed = @(git diff --name-only $built HEAD 2>$null)
if ($LASTEXITCODE -ne 0) { Fail "Cannot compare the built commit $built with HEAD." }
$program = @($changed | Where-Object { $_ -notmatch '^(docs/|release/|tools/|tests/|screenshots/|\.github/|README|CHANGELOG|CONTRIBUTING|CODE_OF_CONDUCT|SECURITY|CLAUDE\.md|\.gitignore|\.gitattributes)' })
if ($program) { Fail "The program changed after dist\ was built ($($program -join ', ')). Run tools\build-release.ps1." }
Write-Host "Release files: version $version, built from commit $($built.Substring(0, 7)); hashes match."

# 2. Support details (never invented).
$info = @{}
$infoPath = Join-Path $Repo 'release\client-info.txt'
if (-not (Test-Path $infoPath)) { Fail 'release\client-info.txt is missing.' }
foreach ($line in Get-Content $infoPath -Encoding UTF8) {
    if ($line -match '^\s*#' -or $line -notmatch '=') { continue }
    $k, $v = $line -split '=', 2; $info[$k.Trim()] = $v.Trim()
}
$contact = @(@('SupportName', 'Name'), @('SupportPhone', 'Phone'), @('SupportEmail', 'Email') | Where-Object { $info[$_[0]] })
function Html($s) { [System.Net.WebUtility]::HtmlEncode($s) }
if ($contact.Count -eq 0) {
    Write-Host 'WARNING: release\client-info.txt has no support details. The README says "Please contact the person who gave you FolderToPaper." Fill in SupportName, SupportPhone and SupportEmail and run this again before giving the package to a client.' -ForegroundColor Yellow
    $supportHtml = '<p class="note"><b>Please contact the person who gave you FolderToPaper.</b></p>'
    $supportText = 'Please contact the person who gave you FolderToPaper.'
} else {
    $supportHtml = '<table>' + (($contact | ForEach-Object { "<tr><th style=""width:30%"">$($_[1])</th><td>$(Html $info[$_[0]])</td></tr>" }) -join '') + '</table>'
    $supportText = ($contact | ForEach-Object { "$($_[1]): $($info[$_[0]])" }) -join "`r`n"
}

# 3. README.html (pictures embedded) and README.pdf with Microsoft Edge.
$work = Join-Path $Repo 'artifacts\client'
Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $work | Out-Null
$html = Get-Content (Join-Path $Repo 'release\README-source.html') -Raw -Encoding UTF8
# {{IMG:name.png}} or {{IMG:name.png|x,y,w,h}} (a part of the picture, in its pixels) or {{IMG:name.png|x,y,w,h|scale}}.
# Scale 80 (the default) shows a full window at 80 % of the text width; a cut-out with important words can be shown
# larger (for example 130). Never wider than the text.
Add-Type -AssemblyName System.Drawing
$html = [regex]::Replace($html, '\{\{IMG:([^}|]+)(?:\|(\d+),(\d+),(\d+),(\d+))?(?:\|(\d+))?\}\}', {
    param($m)
    $png = Join-Path $Repo "release\screenshots\$($m.Groups[1].Value)"
    if (-not (Test-Path $png)) { throw "Picture missing: release\screenshots\$($m.Groups[1].Value) (tools\ui\ClientScreenshots.ps1 makes them)." }
    $image = [System.Drawing.Image]::FromFile($png)
    try {
        $full = $image.Width
        if ($m.Groups[2].Success) {
            $r = New-Object System.Drawing.Rectangle ([int]$m.Groups[2].Value), ([int]$m.Groups[3].Value), ([int]$m.Groups[4].Value), ([int]$m.Groups[5].Value)
            if ($r.Right -gt $image.Width -or $r.Bottom -gt $image.Height) { throw "Cut-out outside the picture: $($m.Value)" }
            $part = New-Object System.Drawing.Bitmap $r.Width, $r.Height
            $g = [System.Drawing.Graphics]::FromImage($part); $g.DrawImage($image, (New-Object System.Drawing.Rectangle 0, 0, $r.Width, $r.Height), $r, [System.Drawing.GraphicsUnit]::Pixel); $g.Dispose()
            $ms = New-Object IO.MemoryStream; $part.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $part.Dispose()
            $bytes = $ms.ToArray(); $width = $r.Width
        } else { $bytes = [IO.File]::ReadAllBytes($png); $width = $full }
    } finally { $image.Dispose() }
    $scale = if ($m.Groups[6].Success) { [int]$m.Groups[6].Value } else { 80 }
    $pct = [Math]::Round([Math]::Min(100, $scale * $width / [Math]::Max($full, 1266)), 1).ToString([Globalization.CultureInfo]::InvariantCulture)
    "<img alt="""" style=""width:$pct%"" src=""data:image/png;base64," + [Convert]::ToBase64String($bytes) + '">'
})
$html = $html.Replace('{{VERSION}}', $version).Replace('{{SUPPORT_HTML}}', $supportHtml)
if ($html -match '\{\{') { Fail 'README-source.html has a placeholder that was not filled.' }
$readmeHtml = Join-Path $work 'README.html'
[IO.File]::WriteAllText($readmeHtml, $html, (New-Object Text.UTF8Encoding $false))

$edge = @("${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe", "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $edge) { Fail 'Microsoft Edge was not found; it makes README.pdf.' }
$pdf = Join-Path $work 'README.pdf'
$edgeProfile = Join-Path $work 'edge-profile'
$url = ([Uri]$readmeHtml).AbsoluteUri
$p = Start-Process $edge -PassThru -Wait -ArgumentList '--headless', '--disable-gpu', '--no-first-run', '--disable-extensions',
    "--user-data-dir=`"$edgeProfile`"", '--no-pdf-header-footer', '--print-to-pdf-no-header', "--print-to-pdf=`"$pdf`"", $url
if (-not (Test-Path $pdf) -or (Get-Item $pdf).Length -lt 10000) { Fail "Edge did not make README.pdf (exit code $($p.ExitCode))." }
Remove-Item -Recurse -Force $edgeProfile -ErrorAction SilentlyContinue

$text = (Get-Content (Join-Path $Repo 'release\README-source.txt') -Raw -Encoding UTF8).Replace('{{VERSION}}', $version).Replace('{{SUPPORT_TEXT}}', $supportText)
if ($text -match '\{\{') { Fail 'README-source.txt has a placeholder that was not filled.' }
$text = ($text -replace "`r?`n", "`r`n")

# 4. The package folder.
$clientRoot = Join-Path $dist 'client'
$folder = Join-Path $clientRoot "FolderToPaper $version"
$zip = Join-Path $clientRoot "FolderToPaper-$version-Client-Package.zip"
Remove-Item -Recurse -Force $folder -ErrorAction SilentlyContinue
Remove-Item -Force $zip -ErrorAction SilentlyContinue
$parts = @{ Exe = '1 - Install (recommended)'; Msi = '2 - For IT departments'; Zip = '3 - No-install version' }
foreach ($k in $parts.Keys) {
    $to = Join-Path $folder $parts[$k]; New-Item -ItemType Directory -Force $to | Out-Null
    Copy-Item (Join-Path $dist $names[$k]) $to
}
Copy-Item $pdf (Join-Path $folder 'README.pdf')
[IO.File]::WriteAllText((Join-Path $folder 'README.txt'), $text, (New-Object Text.UTF8Encoding $false))
$lic = Join-Path $folder 'Licences'; New-Item -ItemType Directory -Force $lic | Out-Null
Copy-Item (Join-Path $Repo 'THIRD-PARTY-NOTICES.md') $lic
Copy-Item (Join-Path $Repo 'installer\licenses\*') $lic

# Checksums of every file inside (paths relative to the package folder).
$lines = Get-ChildItem $folder -Recurse -File | Sort-Object FullName | ForEach-Object {
    "$(Sha $_.FullName)  $($_.FullName.Substring($folder.Length + 1))"
}
[IO.File]::WriteAllLines((Join-Path $folder 'SHA256SUMS.txt'), [string[]]$lines, (New-Object Text.UTF8Encoding $false))
foreach ($k in $names.Keys) {
    if ((Sha (Join-Path (Join-Path $folder $parts[$k]) $names[$k])) -ne (Sha (Join-Path $dist $names[$k]))) { Fail "The copy of $($names[$k]) differs from dist\." }
}

# 5. The ZIP (entries with forward slashes, the folder "FolderToPaper <version>" at the top).
# (ZipFile.CreateFromDirectory in Windows PowerShell 5.1 writes backslashes, which the ZIP format does not allow.)
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$archive = [System.IO.Compression.ZipFile]::Open($zip, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($f in Get-ChildItem $folder -Recurse -File | Sort-Object FullName) {
        $entry = "FolderToPaper $version/" + $f.FullName.Substring($folder.Length + 1).Replace('\', '/')
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $f.FullName, $entry, [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
} finally { $archive.Dispose() }

# 6. Summary.
Write-Host ''
Write-Host "Client package $version" -ForegroundColor Green
Write-Host "  Folder: $folder ($(Mb ((Get-ChildItem $folder -Recurse -File | Measure-Object Length -Sum).Sum)) in $(@(Get-ChildItem $folder -Recurse -File).Count) files)"
Write-Host "  ZIP:    $zip ($(Mb (Get-Item $zip).Length))"
Get-ChildItem $folder -Recurse -File | Where-Object { $_.DirectoryName -notlike '*\Licences' } | Sort-Object FullName | ForEach-Object {
    Write-Host ('    {0,-70} {1,10}' -f $_.FullName.Substring($folder.Length + 1), (Mb $_.Length))
}
Write-Host ('    {0,-70} {1,10}' -f "Licences\ ($(@(Get-ChildItem $lic -File).Count) files)", (Mb ((Get-ChildItem $lic -File | Measure-Object Length -Sum).Sum)))
if ($contact.Count -eq 0) { Write-Host 'WARNING: no support details in release\client-info.txt (see above).' -ForegroundColor Yellow }
