# Changelog

What changed in each version, newest first. The downloads are on the [Releases page](../../releases).

## 0.10.0 (pre-release, 2026-12-26)
First open-source version, under the MIT licence.

- **New name: FolderToPaper.** It was called BulkPrinter, but another Windows program already uses that name. The
  program, the installers, the folders and the environment variables all have the new name.
- The new installers are made to replace BulkPrinter 0.9.0 (not tested on a real PC yet).
- Settings, saved settings and history now live in `%APPDATA%\FolderToPaper`. They are not copied from
  `%APPDATA%\BulkPrinter`: before you update, use Manage > Export to keep your saved settings, then import them again.
- Fixed: the portable ZIP stored its folders in a way that some unzip programs could not read.
- New for contributors: contributing guide, code of conduct, security page, issue forms, and an automatic build and test
  for every change.

Known issues: [docs/KNOWN-ISSUES.md](docs/KNOWN-ISSUES.md).

## 0.9.0 (release candidate, 2026-11-13)
First version with installers. It was called BulkPrinter.

- Prints every PDF in a folder, one file at a time, in the order on the screen; pictures (JPG, PNG, TIFF, BMP, GIF) and,
  with Microsoft Office on the PC, Word, Excel and PowerPoint files too.
- Copies, one or both sides, colour or black and white, the paper of each file or one chosen paper, fit to page.
- Saved settings per printer, with a default; export and import.
- Shows "Printed" only when the Windows print queue confirmed it; waits when the printer needs attention; never prints a
  file twice by itself; after a crash or power cut it shows what was printed and continues with the rest.
- A report (HTML and CSV) after every run, the History page, and a notice when files were printed before.
- Damaged or password-protected files are shown and left out. PDFs are read in a separate small process, so a damaged
  PDF cannot freeze or close BulkPrinter.
- Light and true-black themes, three text sizes, keyboard use.
- MSI installer, setup EXE and a portable ZIP; `BulkPrinter.exe --selftest` for support.

Fixed before this release candidate: the Paper box was blank on start (it now shows "Match each file"); Tab now
moves through the screen in reading order.

## 0.1.0 (development, 2026-11-11 to 2026-11-13)
The app was built step by step. The version number stayed at 0.1.0 and there were no installers.

| Date | What was added |
|---|---|
| 2026-11-11 | The first window, light and dark themes, and the list of installed printers |
| 2026-11-11 | Choosing a folder and reading PDFs: pages, paper sizes, damaged and password-protected files |
| 2026-11-12 | Printing: copies, both sides, colour, and mixed paper sizes |
| 2026-11-12 | Printing one file after another, pause and stop, and continuing after a crash |
| 2026-11-12 | The app icon, and the three-step screen: choose, check, print |
| 2026-11-12 | Saved settings for each printer |
| 2026-11-13 | "Printed" confirmed by the Windows print queue, reports, and History |
| 2026-11-13 | Pictures, and Word, Excel and PowerPoint files |
