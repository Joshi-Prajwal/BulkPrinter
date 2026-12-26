# Installer test logs (step 09, 2026-11-13)

| File | What it is |
|---|---|
| build-release.txt | `tools\build-release.ps1 -Spooler -UpgradeTest`: build, all tests, spooler tests, publish, self-test, MSI, EXE, ZIP, hashes |
| verify-release.txt | `installer\tests\Verify-Release.ps1`: MSI tables (read-only), `msiexec /a` extraction compared by SHA-256, native imports, Defender scan |
| portable-zip-test.txt | `tools\ui\Step09.ps1`: the portable ZIP unpacked to %TEMP%, --selftest, a 5-file print, data only in Data |

Not here yet: the clean-PC tests in Windows Sandbox (install, uninstall, upgrade, repair, files in use). Windows Sandbox is
turned off on the development PC and turning it on needs administrator rights and a restart, which step 09 does not
allow. Run `installer\tests\sandbox\Start-SandboxTest.ps1` on a PC with Sandbox and copy its results folder here.
