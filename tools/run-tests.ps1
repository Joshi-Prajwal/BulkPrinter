# Builds with warnings as errors, then runs all tests. Stops at the first failure.
#   -Spooler  also runs the spooler tests: they print ONLY to "Microsoft Print to PDF", ONLY to files in %TEMP%.
#   -Office   also runs the real Office tests (Word, Excel, PowerPoint must be installed and closed). They start their own
#             hidden Office, convert files in %TEMP% and check that no Office program is left running.
param([switch]$Spooler, [switch]$Office)
# Exit codes decide; dotnet's error output must not abort the script (PowerShell 5.1 treats it as an error record).
$ErrorActionPreference = 'Continue'
Set-Location (Split-Path $PSScriptRoot -Parent)

dotnet build BulkPrinter.sln -warnaserror
if ($LASTEXITCODE -ne 0) { Write-Host "Build failed." -ForegroundColor Red; exit $LASTEXITCODE }

dotnet test BulkPrinter.sln --no-build
if ($LASTEXITCODE -ne 0) { Write-Host "Tests failed." -ForegroundColor Red; exit $LASTEXITCODE }

if ($Spooler) {
    $env:BULKPRINTER_SPOOLER_TESTS = '1'
    try {
        dotnet test tests/BulkPrinter.Printing.Tests --no-build --filter "Category=Spooler" --logger "console;verbosity=normal"
        if ($LASTEXITCODE -ne 0) { Write-Host "Spooler tests failed." -ForegroundColor Red; exit $LASTEXITCODE }
    }
    finally { Remove-Item Env:BULKPRINTER_SPOOLER_TESTS -ErrorAction SilentlyContinue }
}

if ($Office) {
    $env:BULKPRINTER_OFFICE_TESTS = '1'
    try {
        dotnet test tests/BulkPrinter.Convert.Tests --no-build --filter "Category=Office" --logger "console;verbosity=normal"
        if ($LASTEXITCODE -ne 0) { Write-Host "Office tests failed." -ForegroundColor Red; exit $LASTEXITCODE }
    }
    finally { Remove-Item Env:BULKPRINTER_OFFICE_TESTS -ErrorAction SilentlyContinue }
}

Write-Host "Build and tests passed." -ForegroundColor Green
