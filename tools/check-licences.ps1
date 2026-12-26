# Lists every package and native library that ships in FolderToPaper, with its licence, and FAILS on anything that is not
# MIT, BSD or Apache-2.0 or on the owner-approved list (docs/DECISIONS.md, THIRD-PARTY-NOTICES.md). Step 10.
#   tools\check-licences.ps1 [-Publish artifacts\publish]
param([string]$Publish = (Join-Path (Split-Path $PSScriptRoot -Parent) 'artifacts\publish'))
$ErrorActionPreference = 'Stop'
$Repo = Split-Path $PSScriptRoot -Parent
$Allowed = @('MIT', 'BSD-2-Clause', 'BSD-3-Clause', 'Apache-2.0')
# Owner-approved (2026-11-11 for PDFium's parts; step 09 for WiX inside the installers).
$Approved = @('MS-RL', 'AGG', 'FTL', 'IJG', 'Libpng', 'Zlib', 'Unicode-3.0', 'BSL-1.0', 'HPND', 'Apache-2.0 WITH LLVM-exception')
$failed = 0
function Row($kind, $name, $version, $licence, $ok) {
    "{0,-8} {1,-55} {2,-14} {3,-34} {4}" -f $kind, $name, $version, $licence, $(if ($ok) { 'ok' } else { 'NOT ALLOWED' })
    if (-not $ok) { $script:failed++ }
}
function Ok($expr) { ($expr -split '\s+(OR|AND)\s+' | Where-Object { $_ -notin 'OR', 'AND' } | ForEach-Object { $_.Trim('()') }) |
    ForEach-Object { $_ -in $Allowed -or $_ -in $Approved } | Where-Object { $_ } | Select-Object -First 1 }

"Packages shipped (FolderToPaper.App and everything it references, transitive):"
$json = dotnet list (Join-Path $Repo 'src\FolderToPaper.App\FolderToPaper.App.csproj') package --include-transitive --format json | ConvertFrom-Json
$packages = $json.projects.frameworks | ForEach-Object { $_.topLevelPackages + $_.transitivePackages } | Where-Object { $_ } |
    Sort-Object id -Unique
$nuget = Join-Path $env:USERPROFILE '.nuget\packages'
foreach ($p in $packages) {
    $nuspec = Get-ChildItem (Join-Path $nuget "$($p.id.ToLower())\$($p.resolvedVersion)") -Filter *.nuspec -ErrorAction SilentlyContinue | Select-Object -First 1
    $licence = if ($nuspec) { ([xml](Get-Content $nuspec.FullName)).package.metadata.license.'#text' } else { $null }
    Row 'package' $p.id $p.resolvedVersion $(if ($licence) { $licence } else { 'unknown' }) ([bool]($licence -and (Ok $licence)))
}

"Runtime shipped inside the self-contained app:"
Row 'runtime' '.NET 10 runtime and Windows Desktop (WPF)' (dotnet --version) 'MIT' $true

"Native libraries inside pdfium.dll (from its licence files, installer\licenses):"
$native = [ordered]@{
    'PDFium' = 'BSD-3-Clause'; 'abseil' = 'Apache-2.0'; 'AGG 2.3' = 'AGG'; 'dragonbox' = 'Apache-2.0 WITH LLVM-exception OR BSL-1.0'
    'fast_float' = 'MIT OR Apache-2.0 OR BSL-1.0'; 'FreeType' = 'FTL'; 'HarfBuzz' = 'MIT'; 'Highway' = 'Apache-2.0 OR BSD-3-Clause'
    'ICU' = 'Unicode-3.0'; 'Little CMS' = 'MIT'; 'libjpeg-turbo' = 'IJG AND BSD-3-Clause AND Zlib'; 'OpenJPEG' = 'BSD-2-Clause'
    'libpng' = 'Libpng'; 'LLVM libc' = 'Apache-2.0 WITH LLVM-exception'; 'simdutf' = 'MIT OR Apache-2.0'; 'zlib' = 'Zlib'
}
foreach ($k in $native.Keys) {
    $licence = $native[$k]
    $parts = $licence -split '\s+AND\s+'
    $ok = @($parts | Where-Object { -not (Ok $_) }).Count -eq 0
    Row 'native' $k '' $licence $ok
}
$licenceFiles = @(Get-ChildItem (Join-Path $Repo 'installer\licenses') -File).Count
"  licence texts shipped: $licenceFiles files in installer\licenses"

"Native files in the publish folder (every one must be known):"
$knownNative = @('pdfium.dll', 'FolderToPaper.exe', 'FolderToPaper.PdfWorker.exe', 'createdump.exe', 'clretwrc.dll', 'clrgc.dll', 'clrgcexp.dll',
    'clrjit.dll', 'coreclr.dll', 'D3DCompiler_47_cor3.dll', 'hostfxr.dll', 'hostpolicy.dll', 'Microsoft.DiaSymReader.Native.amd64.dll',
    'mscordaccore.dll', 'mscordbi.dll', 'mscorrc.dll', 'msquic.dll', 'PenImc_cor3.dll', 'PresentationNative_cor3.dll',
    'System.IO.Compression.Native.dll', 'vcruntime140_cor3.dll', 'wpfgfx_cor3.dll')
if (Test-Path $Publish) {
    foreach ($f in Get-ChildItem $Publish -File | Where-Object Extension -in '.dll', '.exe') {
        # A .NET assembly has an assembly name; a native file does not (BadImageFormatException).
        $managed = $true
        try { [Reflection.AssemblyName]::GetAssemblyName($f.FullName) | Out-Null } catch { $managed = $false }
        if ($managed -and $f.Name -notin 'FolderToPaper.exe', 'FolderToPaper.PdfWorker.exe') { continue }
        $isKnown = $f.Name -in $knownNative -or $f.Name -like 'mscordaccore_*.dll'
        Row 'file' $f.Name '' $(if ($isKnown) { 'see above (.NET: MIT; pdfium.dll: PDFium)' } else { 'UNKNOWN native file' }) $isKnown
    }
} else { "  (no publish folder at $Publish; build with tools\build-release.ps1 first)" }

""
if ($failed) { "FAILED: $failed item(s) are not MIT, BSD, Apache-2.0 or owner-approved."; exit 1 } else { 'All shipped parts have allowed licences.' }
