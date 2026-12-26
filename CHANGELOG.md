# Changelog

## 0.9.0 (release candidate, 2026-11-13)
First version for customers to try.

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

Known issues: docs/KNOWN-ISSUES.md.
