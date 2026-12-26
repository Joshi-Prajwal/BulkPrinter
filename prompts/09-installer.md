# Step 09: Installers (MSI, EXE setup, portable ZIP)

Read CLAUDE.md and docs/ARCHITECTURE.md (Packaging, Storage).

## Goal
Customers install FolderToPaper on Windows 10/11 with either an MSI (for IT people) or an EXE setup (for normal users), plus a portable ZIP. Upgrade and uninstall work. No admin rights needed for the EXE per-user install if that is practical; the MSI may be per-machine.

## Do
1. Publish the app self-contained for win-x64 (single folder). Try ReadyToRun and check that it really starts faster; keep it only if it does. Do not enable trimming unless you prove the app still works. Report the folder size.
2. MSI with WiX (use the current WiX Toolset version; check its current documentation and licence terms before choosing; if the licence is not suitable for distributing to customers, choose an alternative and write the reason in docs/DECISIONS.md). Features: install folder, Start menu shortcut, optional desktop shortcut, proper uninstall entry, stable upgrade code so newer versions upgrade older ones, version from `Directory.Build.props`, closes or asks to close a running copy, never deletes user data on uninstall.
3. EXE setup: a small setup program that wraps the MSI (WiX bootstrapper) or a separate tool such as Inno Setup if simpler and licence-safe. It must look clean, install per-user without admin if possible, offer "Open FolderToPaper" at the end, and write a log to `%APPDATA%\FolderToPaper\logs\install.log`.
4. Portable ZIP: unzip and run, settings still go to %APPDATA%.
5. `installer/build.ps1` builds all three into `artifacts/` and writes SHA-256 sums and a `release-manifest.json` (version, files, hashes, build date, what was tested).
6. Code signing is not available yet: make the build script ready for a signing step (a place to plug a certificate) and say that Windows SmartScreen will warn for unsigned files.
7. Test on this PC as far as possible with a clean user (or Windows Sandbox if available): install by MSI, install by EXE, start, upgrade from a previous build while the app is running, uninstall, check data kept and no leftover processes. Use silent install flags too (`msiexec /i ... /qn` and the EXE's silent switch) and write them in README.

## Acceptance
Show real command output for each install/upgrade/uninstall you ran. Anything not run (Windows 10 vs 11, standard user) goes to the manual list as NOT TESTED.

## Report
Update docs/STATUS.md. Commit locally. Stop and wait.
