# Making a release (for the owner)

## What you get
`tools\build-release.ps1` builds everything into `dist\` (not in git):

| File | What it is |
|---|---|
| `FolderToPaper-<version>-x64.msi` | The installer for IT departments (per machine, needs administrator). |
| `FolderToPaper-<version>-Setup.exe` | The same installer as one EXE for normal users. It contains the MSI above and installs exactly the same. |
| `FolderToPaper-<version>-portable-x64.zip` | No installation, no administrator: unpack and start. Keeps all its data in a "Data" folder next to it. |
| `SHA256SUMS.txt` | The SHA-256 of each file above, so a customer can check a download. |
| `release-manifest.json` | Version, file names, sizes, hashes, git commit, build date, .NET SDK and WiX versions, signed or not. |

## How to build
1. Commit everything first (the manifest records the commit and says if there were uncommitted changes).
2. In PowerShell in the repository folder:
   ```
   tools\build-release.ps1 -Spooler
   ```
   It cleans, builds with warnings as errors, runs all tests (with `-Spooler` also the Microsoft Print to PDF tests;
   `-Office` also the real Office tests on a PC with Office), publishes the self-contained app, runs its self-test,
   builds the MSI, the EXE and the ZIP, and writes the hashes. It stops with "FAILED: ..." at the first problem.
   It refuses to start when git has uncommitted changes (the manifest must name exactly what was built); `-AllowDirty`
   is only for trying the packaging. It also runs `tools\check-licences.ps1`, which fails on any shipped part whose
   licence is not MIT, BSD, Apache-2.0 or on the owner-approved list.
3. Check the release without installing it on your PC: `installer\tests\Verify-Release.ps1`, the portable ZIP with
   `tools\ui\Step09.ps1`, and the performance budget with `tools\check-budgets.ps1`.
4. Tag the commit that was built: `git tag v0.11.0-rc1` for a release candidate, `git tag v1.0.0` for a release.
5. If Windows Sandbox is available: `tools\build-release.ps1 -UpgradeTest`, then `installer\tests\sandbox\Start-SandboxTest.ps1`
   (installs, upgrades, repairs and uninstalls inside the throw-away Sandbox; results in `installer\tests\results\`).

Needs: the .NET 10 SDK (global.json). WiX Toolset 5.0.2 is fetched by the build (NuGet packages `WixToolset.Sdk`,
`WixToolset.UI.wixext`, `WixToolset.Util.wixext`, `WixToolset.Bal.wixext`, all 5.0.2). Do not move to WiX 6 or newer
without reading its licence: WiX 6 added the "Open Source Maintenance Fee" agreement for its binaries.

## Client package
What you give a client: one folder and the same folder as one ZIP, made from the release files in `dist\`:
```
dist\client\FolderToPaper <version>\
  README.pdf                    the guide with pictures (about 13 pages, A4, 12 pt and larger)
  README.txt                    the short version (install in 5 lines, use in 8 lines, help)
  1 - Install (recommended)\FolderToPaper-<version>-Setup.exe
  2 - For IT departments\FolderToPaper-<version>-x64.msi
  3 - No-install version\FolderToPaper-<version>-portable-x64.zip
  Licences\                     THIRD-PARTY-NOTICES.md and every licence text
  SHA256SUMS.txt                the SHA-256 of every file in the folder
dist\client\FolderToPaper-<version>-Client-Package.zip
```
1. Fill in `release\client-info.txt` (SupportName, SupportPhone, SupportEmail: who the client calls for help). Empty
   values are allowed: the build then prints one WARNING and the guide says "Please contact the person who gave you
   FolderToPaper." Never put made-up details there.
2. Build the release first (`tools\build-release.ps1`, see above), then:
   ```
   tools\build-client-package.ps1
   ```
   It checks that the installers in `dist\` match `SHA256SUMS.txt` and `release-manifest.json` and that the program has
   not changed since they were built (only docs, `release\` and `tools\` may have), makes README.pdf with Microsoft Edge
   (headless, nothing is shown), copies everything, writes the checksums, makes the ZIP and prints the sizes. It stops
   with "FAILED: ..." at the first problem. It installs nothing.
3. The guide's text is `release\README-source.html` and `release\README-source.txt` (the version, the support details
   and the pictures are filled in by the build). Its pictures are in `release\screenshots`, made by
   `tools\ui\ClientScreenshots.ps1` (demo mode with pretend printers, sample files in `C:\Demo\Invoices\March`, which it
   makes and deletes; it refuses to run if `C:\Demo` already exists). Run it again only when the screens change, and look
   at every picture before committing it: no names, paths or printers of a real PC may be in them.
4. Before giving it to a client: install it from the package on a second PC (not the development PC) and follow the
   guide once.

## How to change the version
One place: `<Version>` in `Directory.Build.props` (for example 0.10.0 -> 1.0.0). The app, the MSI, the EXE and the ZIP
all take it from there. A higher version installs over a lower one; a lower one is refused ("A newer version of
FolderToPaper is already installed."); the same version installs over itself as a repair.
Never change `installer\upgrade-codes.props`: those codes tie every version together.
The publisher name shown in Add/Remove Programs is in `installer\branding.props`.

## Signing (not set up yet)
Without a code-signing certificate the files are unsigned and the build says so:
"Not signed: Windows SmartScreen will show "Unknown publisher" when the setup is started".
To sign, buy a code-signing certificate (an OV certificate on a hardware token, or an EV certificate, from a
certificate authority), install the Windows SDK (for signtool.exe), then before running the build set ONE of:
- `FOLDERTOPAPER_SIGN_THUMBPRINT` = the certificate's thumbprint (the certificate is in the Windows certificate store or on its token), or
- `FOLDERTOPAPER_SIGN_PFX` = the path of a .pfx file, and `FOLDERTOPAPER_SIGN_PFX_PASSWORD` = its password,
- optionally `FOLDERTOPAPER_SIGN_TIMESTAMP` (default http://timestamp.digicert.com).

The build then signs FolderToPaper.exe before it goes into the MSI, the MSI, and the setup EXE (its engine first, with
`wix burn detach` / `reattach`, then the whole EXE), all with a timestamp, and checks each signature. Never put the
password or the .pfx into the repository or a script; set them in the PowerShell window only for the build.

## SmartScreen
Windows SmartScreen warns about downloaded programs it does not know yet. Unsigned: "Windows protected your PC" with
"Unknown publisher" every time, until enough people have run that exact file. Signed: the publisher's name is shown;
with a new certificate a warning can still appear until the certificate has some reputation (EV certificates are
trusted sooner). Customers press "More info" then "Run anyway" (see docs/INSTALLING.md). Files given on a USB stick or
a network share instead of a download usually do not get this warning.

## Antivirus false positives
New, unsigned installers are sometimes flagged by antivirus programs. Before sending a release:
1. The build output can be scanned with Microsoft Defender without changing any settings (`Verify-Release.ps1` does it).
2. If a customer's antivirus blocks a file, check the file's SHA-256 against `SHA256SUMS.txt` first (to rule out a
   damaged download), then submit the file as a false positive to that vendor (Microsoft:
   https://www.microsoft.com/wdsi/filesubmission). Signing the files makes false positives much rarer.
3. Never tell a customer to turn their antivirus off.

## What is in the installation
Program Files\FolderToPaper: the self-contained app (the .NET 10 runtime and WPF are inside; nothing else to install),
pdfium.dll, FolderToPaper.PdfWorker.exe (reads PDFs in its own small process, so a damaged PDF cannot stop FolderToPaper),
`THIRD-PARTY-NOTICES.md` and `licenses\` (the full licence texts of PDFium and every library inside it,
CommunityToolkit.Mvvm, and WiX). Shortcuts "FolderToPaper" in the Start menu and on the desktop. Uninstall removes all of
that and keeps the user's data (settings, saved settings, history, logs) and the reports and PDFs in Documents.
