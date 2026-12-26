# Known issues, FolderToPaper 0.10.0

Things we know about and have not fixed (or cannot fix), in plain words. Each says what you would notice.

## Printing
- **A damaged PDF that hangs PDFium while it is being drawn.** Reading files (the list) happens in a separate small
  program that is stopped after 10 seconds, so such a file only shows "Cannot open this file". Drawing the pages for the
  printer happens inside FolderToPaper. The 2,054 damaged PDFs we tried that could still be opened all printed or failed
  plainly (200 printed to Microsoft Print to PDF), but a file that opens and then hangs while drawing would stop the run
  at that file. Stop now, or closing FolderToPaper, ends it; that file shows "Check the printer".
- **"Printed" does not mean "paper came out".** It means Windows finished sending the file and the print job left the
  queue with no error. A printer can still jam afterwards. This is written in the help window and in every report.
- **Microsoft Print to PDF and other "save as file" printers** show a file as Sent only for a moment.
- **Real printers are not yet tested by us** (no physical printer was used in development). See OWNER-ACCEPTANCE-TEST.md.

## Office files
- Hidden Excel sheets are not printed; very wide sheets print across several pages as Excel's page setup says; comments
  and PowerPoint speaker notes are not printed (as Office prints by default).
- A document that shows its own window when opened (for example asking for a write password) waits 2 minutes and then
  ends "Office took too long...". Our hidden Office program is then ended; yours is never touched.
- If you start Word yourself while FolderToPaper's hidden Word is converting a file, Windows may connect you to that hidden
  Word; it is closed when the run ends. Not seen in tests; avoid starting Office during a run.
- Only Office 2024 was tested. Older Office (2016, 2019) should work the same way but is not tested.

## Pictures
- HEIC, WebP and camera RAW pictures are not listed. Convert them to JPG first.
- A cut-off GIF or TIFF that Windows can still partly read may print with a grey part (cut-off JPG, PNG and BMP files are
  found and shown as "Cannot open this file").

## OneDrive and network folders
- Files that OneDrive keeps only online are shown as "Not on this PC yet (OneDrive)" and left out, so listing never
  downloads them. Open them once, or choose "Always keep on this device", then choose the folder again. Tested with the
  file attribute only, not with a real OneDrive account.
- Network folders are not tested by us.

## Screen
- **Windows high contrast**: FolderToPaper keeps its own light or dark colours instead of the high-contrast colours you chose.
  All its text has at least 4.5:1 contrast, icons and the focus ring 3:1, so everything stays readable, but it will not
  look like your other high-contrast windows.
- When a very large folder (20,000 files) is first shown, the screen can pause for about a quarter of a second once.
- **Memory while a program reads the screen through UI Automation.** Programs that read the whole window again and
  again (some screen readers, test or automation tools) make FolderToPaper use more memory while they do it: about 3 MB a
  minute with a list of 1,000 files when the whole window is read every 2 seconds. It is given back within a few
  minutes after that program stops. Printing itself does not grow memory. Evidence (step 10, all on this PC):
  - The print engine alone, 1,000 files to Microsoft Print to PDF (`FolderToPaper.Tools leak-probe print`): private memory
    17.8 MB at 200 files, 18.7 MB at 1,000; managed 0.5 MB throughout. PDFium alone, 2,000 files: 15.4 MB flat.
  - The real app, 1,000 files, with nothing reading the screen while printing (`Step10Soak.ps1 run1000quiet`, twice):
    96.6 MB at 100 files and 96.5 MB at 1,000; then 93.7 MB and 99.1 MB (it swings between about 92 and 103 MB).
  - The same run with the test script reading the whole window every 2 s (`run1000ui`): 106.5 MB at 100 files, 148.2 MB
    at 1,000; the managed part stayed 5 to 7.5 MB (full collection every minute), so all of the growth is native memory
    held for the reading program. The 2,000-file run (230 MB at the end) was read the same way.
  - No printing at all, 1,000 files listed, read every 2 s by a separate program for 10 minutes (`Step10UiaHold.ps1`):
    84.5 MB to 115.6 MB, then 86.8 MB 3 minutes after that program ended.
  This happens in Windows' UI Automation support inside WPF, not in our code, so we did not change it. Narrator reading
  normally (what has focus) is not this pattern; a long run with a screen reader is in OWNER-ACCEPTANCE-TEST.md.

## Installing
- The installers are not signed: Windows SmartScreen says "Unknown publisher" (More info, Run anyway). Some antivirus
  programs may be cautious with new unsigned programs.
- Installing was only checked without installing (on the development PC); a real install, upgrade, repair and uninstall
  are in OWNER-ACCEPTANCE-TEST.md and in the Windows Sandbox scripts, which have not been run yet.
- If FolderToPaper was installed with the setup EXE and a later version is installed with the MSI (or the other way round),
  Add/Remove Programs may show the old entry until it is removed by hand. Use the same kind of installer every time.

## Older Windows 10
- On Windows 10 a file named like a device ("CON.pdf", "NUL.jpg") is opened through a special path so the real file is
  read; this was only tested on Windows 11, where such names are ordinary.
