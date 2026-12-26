<p align="center">
  <img src="branding/app-icon/png/BulkPrinter-128.png" width="96" alt="BulkPrinter icon">
</p>

<h1 align="center">BulkPrinter</h1>

<p align="center">
  Choose a folder. Press Print. Every file prints, one by one, without opening anything.<br>
  A free, open-source app for Windows 10 and 11 (64-bit).
</p>

<p align="center">
  <a href="https://github.com/Joshi-Prajwal/BulkPrinter/actions/workflows/build.yml"><img src="https://github.com/Joshi-Prajwal/BulkPrinter/actions/workflows/build.yml/badge.svg?branch=main" alt="Build and test"></a>
  <a href="../../releases/latest">Latest release</a> · <a href="CHANGELOG.md">All versions</a> · <a href="LICENSE">MIT licence</a>
</p>

<h3 align="center">Download BulkPrinter 0.10.1</h3>

<p align="center">
  <a href="https://github.com/Joshi-Prajwal/BulkPrinter/releases/download/v0.10.1/BulkPrinter-0.10.1-Setup.exe"><b>Setup (.exe)</b></a>, for most people ·
  <a href="https://github.com/Joshi-Prajwal/BulkPrinter/releases/download/v0.10.1/BulkPrinter-0.10.1-x64.msi"><b>Installer (.msi)</b></a>, for IT departments ·
  <a href="https://github.com/Joshi-Prajwal/BulkPrinter/releases/download/v0.10.1/BulkPrinter-0.10.1-portable-x64.zip"><b>Portable (.zip)</b></a>, no installation
</p>

<p align="center">
  New: not yet tested on a real printer. Please try a few pages first. <a href="#what-is-not-tested-yet">Details</a>
</p>

![BulkPrinter with a folder of 12 invoices ready to print](screenshots/02-folder-chosen.png)

BulkPrinter is for anyone who has a folder full of documents and wants all of them on paper: offices, shops,
accountants, schools and print shops. If one file has 5 pages, the next 20 and the next 1, each prints completely and in
the order you see on the screen.

**Contents:** [How it works](#how-it-works) · [Features](#features) · [Download and install](#download-and-install) ·
[Privacy and safety](#privacy-and-safety) · [What is not tested yet](#what-is-not-tested-yet) ·
[Versions](#versions) · [Contribute](#contribute) · [Build from source](#build-from-source) ·
[Documentation](#documentation) · [Licence](#licence)

## How it works

The pictures were made in demo mode, with sample invoices and example printers. They are all in the
[screenshots](screenshots) folder.

### 1. Open BulkPrinter

The three steps are always on one screen: choose, check, print.

![The start screen, before a folder is chosen](screenshots/01-start.png)

### 2. Choose a folder and check the list

Click **Choose folder**. BulkPrinter lists every PDF with its pages and paper size. Untick any file you do not want.
A damaged or password-protected file is shown and left out by itself.

![The list of files with pages, paper and status](screenshots/02-folder-chosen.png)

### 3. Choose the printer and settings

Pick a printer, the number of copies, one or both sides, and colour or black and white. If you use the same settings
often, save them under a name such as "Monthly invoices".

![Saved settings called Monthly invoices](screenshots/03-saved-settings.png)

### 4. Press Print and confirm

Nothing prints until you have seen a summary and pressed **Print**.

![The summary shown before printing](screenshots/04-confirmation.png)

### 5. Watch it print

One file prints at a time. You can pause, or stop, whenever you like.

![Files printing one after another](screenshots/05-printing.png)

If the printer is off or out of paper, BulkPrinter waits and tells you what to do.

![The message shown when the printer cannot be reached](screenshots/06-printer-problem.png)

### 6. Done

Printed files are unticked, so they cannot print again by accident.

![The finished screen](screenshots/07-finished.png)

Every run has a report, and **History** lists the earlier runs.

| Report | History |
|---|---|
| ![A printed report](screenshots/08-report.png) | ![The History page](screenshots/09-history.png) |

If you open the same folder again, BulkPrinter reminds you that those files were already printed.

![The notice for files that were already printed](screenshots/10-already-printed.png)

### Printers

**Printers** shows every printer installed in Windows, whether it is ready, and what it can do.

![The Printers page](screenshots/11-printers.png)

### Dark theme

| Check | Print |
|---|---|
| ![The file list in the dark theme](screenshots/12-dark-folder-chosen.png) | ![Printing in the dark theme](screenshots/13-dark-printing.png) |

## Features

- **Files:** PDF, pictures (JPG, PNG, TIFF, BMP, GIF) and, if Microsoft Office is on the PC, Word, Excel and PowerPoint.
- **Print options:** copies, one or both sides, colour or black and white, fit to page, and the paper size of each file
  or one paper size for all.
- **Saved settings** for each printer, with export and import.
- **Pause, stop and continue.** After a crash or power cut, BulkPrinter shows what was already printed and continues
  with the rest.
- **Clear results:** a file shows **Printed** only when the Windows print queue has confirmed it. If the result is not
  known, it says **Check the printer** and does not print the file again by itself.
- **Reports** for every run, as a web page and as CSV for Excel.
- **Easy to read:** light and dark themes, three text sizes, and full keyboard use.

## Download and install

Click a file to download it. All files are also on the [Releases page](../../releases). You do not need to install
anything else first.

| File | Choose it when |
|---|---|
| [`BulkPrinter-0.10.1-Setup.exe`](https://github.com/Joshi-Prajwal/BulkPrinter/releases/download/v0.10.1/BulkPrinter-0.10.1-Setup.exe) | You install it yourself. This is the easiest. |
| [`BulkPrinter-0.10.1-x64.msi`](https://github.com/Joshi-Prajwal/BulkPrinter/releases/download/v0.10.1/BulkPrinter-0.10.1-x64.msi) | Your IT department installs programs for you. |
| [`BulkPrinter-0.10.1-portable-x64.zip`](https://github.com/Joshi-Prajwal/BulkPrinter/releases/download/v0.10.1/BulkPrinter-0.10.1-portable-x64.zip) | You may not install programs, or you want it on a USB stick. |

1. Double-click **BulkPrinter-0.10.1-Setup.exe**.
2. The installer is not signed yet, so Windows may say **"Windows protected your PC"**. First check that you downloaded
   the file from this project. Then click **More info** and **Run anyway**.
3. Click **Yes** when Windows asks for permission, then **Install**.

For the portable version, unpack the ZIP and start `BulkPrinter.exe`. It keeps all its data in its own folder.

To check a download, compare its SHA-256 with `SHA256SUMS.txt` on the Releases page:

```powershell
Get-FileHash .\BulkPrinter-0.10.1-Setup.exe -Algorithm SHA256
```

Silent installation, uninstalling and the self-test are described in [Installing BulkPrinter](docs/INSTALLING.md).

## Privacy and safety

- Your original files are never changed or deleted.
- The app makes no network calls of its own: no accounts, no tracking, no cloud. Files go only to the printer you choose.
- Closing the window ends the app. Nothing stays running in the background or starts with Windows.
- PDFs are first read in a separate small process, so a damaged file cannot freeze the list.

## What is not tested yet

The automated tests print only to "Microsoft Print to PDF". These still have to be
checked by a person:

- printing on real printers, including both sides, trays and network printers
- installing, upgrading, repairing and uninstalling on a clean PC
- Windows 10, network folders, Narrator, and Office versions older than 2024

"Printed" means that Windows finished sending the file without an error. No program can prove that the paper came out.
See [Known issues](docs/KNOWN-ISSUES.md) for the full list.

## Versions

| Version | Date | What it is |
|---|---|---|
| **0.10.1** | 26 December 2026 | The newest version, under the name BulkPrinter. |
| 0.10.0 (withdrawn) | 26 December 2026 | First open-source version. For a short time the app was called FolderToPaper. |
| 0.9.0 (release candidate) | 13 November 2026 | First version with installers. |
| 0.1.0 (development) | 11 to 13 November 2026 | Built step by step, from the printer list to Office files. No installers. |

The [changelog](CHANGELOG.md) says what each one added.

## Contribute

Help is welcome, and you do not have to write code. The most useful thing right now is a **test on a real printer**:
try a few pages and [tell us what happened](../../issues/new/choose).

For code, start with [Contributing](CONTRIBUTING.md). Please follow the [code of conduct](CODE_OF_CONDUCT.md), and
report security problems [privately](SECURITY.md).

## Build from source

You need 64-bit Windows 10 or 11, Git, and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
dotnet build BulkPrinter.sln -warnaserror
dotnet test BulkPrinter.sln
dotnet run --project src/BulkPrinter.App
```

| Command | What it does |
|---|---|
| `tools\run-tests.ps1` | Builds and runs all normal tests. |
| `tools\run-tests.ps1 -Spooler -Office` | Also prints test files to "Microsoft Print to PDF", and tests real Office files (Office must be installed and closed). |
| `tools\build-release.ps1` | Builds the MSI, the setup EXE and the portable ZIP into `dist\`. |
| `tools\build-client-package.ps1` | Makes the package for customers, with a PDF guide. |

To try the app without a printer, use demo mode. It shows pretend printers and prints nothing:

```powershell
$env:BULKPRINTER_FAKE_PRINTERS = '1'; dotnet run --project src/BulkPrinter.App
```

Set `BULKPRINTER_DATA_DIR` to a folder to keep test data away from your own settings and history.

### Project layout

| Folder | What is in it |
|---|---|
| `src/BulkPrinter.App` | The WPF screens |
| `src/BulkPrinter.Core` | Print run, recovery, settings and history; no Windows code |
| `src/BulkPrinter.Pdf`, `src/BulkPrinter.PdfWorker` | Reading PDFs with PDFium, in a separate process |
| `src/BulkPrinter.Printing` | Printers, the print engine and the Windows print queue |
| `src/BulkPrinter.Convert` | Word, Excel and PowerPoint files, through Microsoft Office |
| `tests` | Automated tests |
| `installer` | MSI, setup EXE and portable ZIP |
| `tools` | Build, test and screenshot scripts |

Built with C#, .NET 10, WPF, CommunityToolkit.Mvvm, PDFium and WiX.

## Documentation

- [Quick start](docs/QUICK-START.md) and [Installing](docs/INSTALLING.md)
- [Known issues](docs/KNOWN-ISSUES.md) and [Changelog](CHANGELOG.md)
- [Architecture](docs/ARCHITECTURE.md), [Decisions](docs/DECISIONS.md) and [Test plan](docs/TEST_PLAN.md)
- [Making a release](docs/RELEASE.md) and [Acceptance test on a real printer](docs/OWNER-ACCEPTANCE-TEST.md)
- [Going back to an earlier version](docs/RESTORE.md)

## Licence

BulkPrinter is open source under the [MIT licence](LICENSE): you may use, change and share it, also in commercial
work, if you keep the copyright and licence notice. The libraries inside it have their own licences: see
[Third-party notices](THIRD-PARTY-NOTICES.md).
