# UX and design

## Goal
A 60-year-old who has never used batch printing can print a folder correctly on the first try, without help.

## Principles
1. One screen, three steps, always visible: 1 Choose folder, 2 Check, 3 Print.
2. One big primary button at a time.
3. Words, not icons alone. Every button has a text label.
4. Calm, light-blue, high contrast. No animations that distract. No gimmicks (no zoom button, no sounds, no mascots).
5. Tell the truth: Sent is not Printed.
6. Nothing disappears by itself: messages stay until dismissed.
7. Safe by default: nothing prints until the user presses Print, after seeing a summary.
8. Everything works with keyboard only, and with Windows text scaling up to 200%.

## Look
- Light theme: background #F4F8FE, cards #FFFFFF, primary blue #0B63CE, text #0F1B2D, secondary text #44546A, border #C9D6E8.
- Dark theme (true black, neutral greys, no blue tint in any background, border or scroll bar; changed 2026-11-11):
  window background #000000; surface (cards, panels, list) #0D0D0D; raised surface (hover, text boxes, tooltips) #1A1A1A;
  border/divider #2E2E2E; primary text #F2F2F2; secondary text #B8B8B8; disabled text #7A7A7A;
  accent (links, focus ring, primary button fill) #6AB0FF with black #000000 text on it, accent hover #94C7FF;
  selected row = accent at 25% opacity (#406AB0FF, about #24364A over the list); scroll bar thumb #6E6E6E (hover #B8B8B8);
  title bar black on Windows 11 (Windows 10 uses its own dark grey).
  A test fails if the window background is not #000000 or if a neutral colour's blue is more than 8 above its red or green.
- Status: success #1E7B3A (dark theme #5FD38D), warning #8A5A00 (dark #FFC857), error #B3261E (dark #FF7B72). Never use colour alone: every status also has a word and an icon.
- Check every text/background pair for contrast of at least 4.5:1 (7:1 for body text if easy). Prove it with a small script or tool and record the result. Adjust colours if a pair fails.
- Font: Segoe UI. Base size 16 px, buttons 18 px, window title 24 px. Follows Windows text scaling.
- Buttons: at least 48 px high. Primary button 56 px high, full width of its panel. Rounded corners 8 px. Visible keyboard focus ring (3 px).
- Spacing in multiples of 8 px. No dense tables: row height at least 44 px.

## Main window (step 05: 1280 x 800, or the whole work area on smaller screens; minimum 1000 x 600)

```
+---------------------------------------------------------------------------------------+
| FolderToPaper                    Theme [Same as Windows v]  Text size [Normal v]  [Printers] |
+---------------------------------------------------------------------------------------+
| (pause banner, only while the run waits for the user: text + big buttons)              |
| +-------------------------------------------------------+  +------------------------+ |
| | (1) [Choose folder] [Choose files] [ ] Include sub-folders  C:\Invoices\March | | (3) Print              | |
| +-------------------------------------------------------+  | Printer                | |
| (2) Check            [Select all] [Select none] Sort [Name] [Date] | [Canon (default), Ready v] | |
| 500 files, 4,213 pages to print (ticked files only), 3 paper sizes, 2 problems |  Copies [-] [1] [+]     | |
| +-------------------------------------------------------+  | Sides  (o) One side      | |
| | [x] Name                    Pages  Paper   Status      |  |        ( ) Both sides... | |
| | [x] invoice-001.pdf             5  A4      (clock) Waiting |  | Colour (o) Colour     | |
| | [x] invoice-002.pdf            20  A4      (clock) Waiting |  | Paper [Match each file v] | |
| | [ ] broken.pdf                  -  -       (x) Cannot open this file | [More options v] | |
| +-------------------------------------------------------+  | [ Print 498 files (4,213 pages) ] | |
|                                                            +------------------------+ |
+---------------------------------------------------------------------------------------+
```

- The three steps stay visible: the numbers 1, 2 and 3 sit on the folder card, the list heading and the print panel.
- Step 3 is a panel on the right, so the list keeps its height: at 1366 x 768 with Normal text at least 8 rows show.
  The Print button (and, during a run, Pause / Stop) sits at the bottom of the panel, outside the part that scrolls,
  so it is always reachable, also at Extra large text.
- Theme and Text size are drop-downs in the header (three choices each). Text size: Normal, Large, Extra large
  (100 %, 125 %, 150 % of the base sizes, on top of the Windows text size); the font size resources are scaled, so the
  layout reflows; buttons stay at least 48 px high; the step 3 panel grows with the text.

### Step 3: print settings
- Printer: drop-down of every installed printer, "Name (default), Ready" / "Offline" / "Needs attention" /
  "Status unknown". Preselected: the last printer used in FolderToPaper, else the Windows default. The confirmation
  always names the printer, so nothing ever prints to a printer the user did not see and confirm.
  Offline: "This printer is offline. Check that it is on and connected."
- Copies: [-] [number] [+], 1 up to the printer's maximum (99 when the driver cannot make copies). If the printer
  cannot make copies: "This printer cannot make copies by itself. FolderToPaper will send the pages again for each copy."
- Sides: One side / Both sides, flip on long edge / Both sides, flip on short edge (only the ones the printer can do;
  otherwise "This printer prints on one side only.").
- Colour: Colour / Black and white (Colour disabled with "This printer prints in black and white only.").
- Paper: "Match each file" (default) or a paper from the printer's list.
- More options (closed at first): Page fit: "Fit to page" (default) - "Pages that are too big are made smaller to fit
  the paper. Pages are never made bigger." / "Actual size" - "Pages print at their real size. Edges may be cut off if a
  page is bigger than the paper." If printing looks wrong: "Compatibility mode" - "Sends each page as a picture.
  Slower, but works with more printers."
- Microsoft Print to PDF: "Save the PDFs in:" the folder, and [Choose folder]. Default Documents\FolderToPaper PDFs.
  Each file is saved as <original name>.pdf, never overwriting ("invoice (2).pdf"). Any other virtual printer:
  "This printer may ask where to save every file." (allowed).
- Print button: "Print 498 files (4,213 pages)" (ticked files only). When it cannot be pressed, one line above it says
  why: "Choose a printer first.", "Choose a folder first.", "Wait until all files have been read.",
  "Reading what the printer can do...", "Tick at least one file to print.", "Printing is in progress."
- The last printer and options are remembered (settings.json) until saved settings per printer come in step 06.

### Saved settings (step 06)
Right under the printer drop-down: "Saved settings" [None / Invoices (default) / Photos v], then [Save these settings]
and [Save as new...] [Manage...]. Users who never use saved settings see "None" and print with the same clicks as before.
A saved setting holds copies, sides, colour, paper, page fit, compatibility mode and (Microsoft Print to PDF only) the
PDF folder; never the files, ticks or folder. Manage opens the big-button question window (no new screen):
Rename / Delete / Use as default for this printer (or Remove default) / Export all saved settings... / Import saved
settings... / Cancel. Import first shows a plain summary ("12 saved settings for 3 printers. 2 already exist.") with
Keep both (adds " (2)") / Replace / Skip / Cancel, and changes nothing before that. Messages next to the settings:
"Saved.", "Renamed to 'Bills'.", "'Invoices' was deleted.", "'Invoices' is now used whenever you choose Canon.",
"3 saved settings were exported.", "3 saved settings were imported.", "Your saved settings file could not be read.
A copy was kept. Starting with no saved settings.", "FolderToPaper could not save your saved settings. The disk may be
full or the folder may be read-only. They stay in use until you close FolderToPaper."

| Rule | Behaviour |
|---|---|
| B1 | Each printer has its own list of saved settings, matched by exact printer name ignoring case. Saved settings of printers that are not installed on this PC are kept, hidden and never deleted. |
| B2 | One saved setting per printer can be the default. Choosing a printer applies its default. With no default: that printer's last used options (remembered per printer; the single step 05 "last options" were moved to their printer once, settings.json keeps them). With neither: factory defaults (1 copy, one side, colour, Match each file, Fit to page). |
| B3 | Applying saved options is always checked against what the printer can do now. Anything it cannot do becomes the nearest safe value, with one plain sentence each next to the settings, for example "These saved settings asked for both sides, but this printer cannot do that. One side will be used." / "The paper 'A3' is not in this printer. Match each file will be used." Nothing differs silently, nothing unsupported reaches the driver, a stale value never crashes. |
| B4 | Changing any option after choosing a saved setting shows "<name> (changed)" in the drop-down. Nothing is saved until Save is pressed. |
| B5 | "Save these settings" saves into the chosen name ("Saved.") or asks for a name; "Save as new..." asks for a name; "Manage..." offers Rename, Delete (asks "Delete saved settings 'Invoices'?"), Use as default for this printer / Remove default, Export all saved settings..., Import saved settings.... |
| B6 | Names: trimmed, 1 to 40 characters, no control characters, unique per printer ignoring case, at most 50 per printer. The name box shows a plain error and stays open. |
| B7 | The confirmation ("..., using 'Invoices', ...") and the run summary ("Saved settings used: 'Invoices'.") name the saved setting ("Invoices (changed)" when changed). The journal RunStarted line and the history line record the name and the settings snapshot. |
| B8 | A run uses the immutable snapshot taken when it starts; changing or deleting a saved setting during a run does not affect it. |

### Confirmation (before anything prints)
"Print 498 files (4,213 pages) on Canon iR-ADV 4525, both sides, flip on long edge, colour, 1 copy?" with warnings:
- "3 files need A3 paper. This printer does not have it. Those 3 files will be marked Failed and skipped."
  (1 file: "1 file needs A3 paper. This printer does not have it. That file will be marked Failed and skipped.")
- "The printer shows as offline. Check that it is on and connected before printing."
- "This printer may ask where to save every file." / "The PDFs will be saved in <folder>."
Buttons [Print] [Cancel]. Enter = Print, Esc = Cancel. Big buttons, keyboard only works.

### Run panel (replaces the settings while printing)
"Printing file 37 of 498", the file name, "Page 3 of 20", a progress bar, "About 12 minutes left" (only after 5 files),
"Sent: 36", "Failed: 1", "Check the printer: 1" (only when there is one), "Waiting: 461" (each with its icon).
Buttons: Pause (Resume while paused), Stop after this file (the normal stop), Stop now (asks: "The file being printed
may come out incomplete. Stop now?" [Stop now] [Keep printing]). State lines: "Pausing after this file...",
"Printing is paused. Press Resume to print the next file.", "Stopping after this file...".
While printing: choosing another folder, ticking, sorting, Printers and the print options are disabled. The list keeps
its columns, updates live and keeps the file being printed in view ("Follow printing", ticked at the start; it turns off
when the user scrolls the list).
Taskbar: progress on the taskbar button; paused state while paused; error state when the run stopped or had problems.
The window flashes once when the run pauses or ends while FolderToPaper is not in front.

### Pause banners (across the top, warning border and icon, big buttons)
- Printer not available: "FolderToPaper cannot reach <printer>. Check that it is on and connected, then press Continue."
  [Continue] [Stop]
- Not sure it printed: "FolderToPaper is not sure that <file> was printed. Look at the printer."
  [Continue with the next file] [Print this file again] [Stop]. Print this file again asks once:
  "Print <file> again? Only do this if it did not come out of the printer." [Print it again] [Go back].
- Needs attention (from the Windows queue): "<printer> needs attention: Out of paper. Fix it and printing will carry on
  by itself." [Stop] (no Continue: it goes on by itself when the problem clears).
- Cancelled in Windows: "A print job was cancelled in Windows." [Continue with the next file] [Stop].

### Finished
"Done. 498 files sent. 2 failed." / "Done. 10 files sent. 1 failed. 1 needs checking." / "Stopped. 37 files sent.
461 not printed." then "Sent files are unticked, so they do not print again by accident." and "Files that did not
print:" (name and plain reason; a failed file has the failed icon, a file that needs checking the warning icon).
Sent files and files that need checking are unticked after a run; a file ticked again later starts as Waiting. Buttons: Show problems
(the list shows only those files; "Show all files" undoes it), Choose another folder, Close (back to the settings).
The saved report file comes in step 07.

### Closing the window during a run
"Printing is in progress." [Keep printing] [Stop after this file and close]. Any other way of closing (power cut,
Task Manager) is handled by the recovery screen.

### Recovery screen (at start, before anything else)
"Printing was interrupted" / "FolderToPaper closed while printing. 37 files were sent. 1 file needs checking.
462 files are waiting." / "Check the printer for this file before printing it again: <name>." / "Continue shows the
files again. Files that were sent are not printed again. A file that needs checking is not printed again unless you
tick it. Nothing prints until you press Print."
Buttons: [Continue with the 462 files] [Start over] [Close]. Continue shows the list (Sent and "Check the printer"
files unticked) with the old settings; printing starts after the normal confirmation. Start over puts the old record
aside and shows the empty main screen. Close closes FolderToPaper; the question comes again next time.

### Printed, Sent and the other words (step 07)
**Printed** means: Windows finished sending this file to the printer and the print job left the queue with no error.
It does NOT prove that paper came out (a printer can still jam or run out of paper after it has accepted the data).
FolderToPaper never claims more than that, on screen or in reports. A file shows **Sent** only while its job is in the
queue, or when the queue could not be read ("FolderToPaper could not confirm the printing. Files show Sent.", once).
"What do these words mean?" (Help icon, next to the totals) opens the question window with one sentence per word:
Waiting, Printing, Sent, Printed, Skipped, Failed, Check the printer, Cannot open this file, Needs a password, each with
the same icon as in the list.

| Windows queue result | The file shows |
|---|---|
| Left the queue normally (or stays there marked done) | Printed (tick icon) |
| Still in the queue, printer needs attention | Sent, with the "needs attention" banner (Stop only) |
| Disappeared after being deleted | Failed, "The print job was cancelled in Windows." |
| Still there after 30 minutes | Check the printer (never printed again by itself) |
| Queue could not be read | Sent, with the one-time note |
| Queue not checked (developer tools) | Sent |

Summary sentences: "Done. 498 files printed." / "Done. 490 files printed, 8 sent (not confirmed)." / "Stopped. 37
files printed. 461 not printed." plus "2 failed." and "1 needs checking." as before. The run panel counts Printed,
Sent (only when there are some), Failed, Check the printer and Waiting. Recovery: "37 files were printed or sent."

### Run report (step 07)
Saved after every run that ends normally, after Stop, and after a resumed run (the earlier part of the run is
included): Documents\FolderToPaper Reports\"2026-11-12 14-05 Canon office.html" and ".csv" (never overwritten:
" (2)"). The finished screen has [Open report] and [Open reports folder]. If the report cannot be saved: "FolderToPaper
could not save the report of this run. The printing itself was not affected." (once). The report shows the date and
time, how long it took, the printer, the saved settings and their options, the totals and one row per file
(number, file name, folder, pages, paper, status word with a symbol, the plain reason, time), plus the page counts the
Windows queue showed, only when it showed any (information only). The HTML repeats the meaning of Printed.

### History page (step 07)
"History" in the header (beside Printers): past runs, newest first, at most 500: "13 Nov 2026 00:47", printer,
"498 printed, 2 failed" (and "8 sent (not confirmed)", "1 needs checking", "5 not printed", "stopped" when they apply),
"Saved settings: 'Invoices'" and [Open report]. When the report is gone: "The report file is no longer there."
(button disabled). Empty: "Nothing printed yet." [Back] returns to the main screen.

### "Already printed" notice (step 07)
When a folder is listed and some files ended Printed before (same full path, size and modified time): one line above
the list "120 of these files were already printed (last on 12 Nov 2026)." with [Untick them]. Nothing is unticked by
itself. While such a file is Waiting, its status shows "Printed before" with the History icon (it moves under the word
at large text sizes). A file changed since (other size or time) does not count.

### Pictures and Office files (step 08)
Step 1 card, under the folder buttons, two tick boxes (both remembered):
- [ ] Also print pictures (JPG, PNG, TIFF, BMP, GIF)
- [ ] Also print Word, Excel and PowerPoint files. Off and disabled when Office is not on this PC, with the info icon and
  "Needs Microsoft Office on this PC." beside it.

PDF is always included. Ticking or unticking a box lists the folder again. HEIC, WebP and camera RAW pictures are not
listed. Every kind is in the one sorted order (natural name order, or date).

| Kind | Pages | Paper | Status before printing |
|---|---|---|---|
| PDF | its pages | A4, Letter, Mixed... | Waiting |
| Picture | its frames (a TIFF can have several; a GIF prints its first frame) | Picture | Waiting |
| Office file | ? | Set when printing | Waiting |

The totals line adds "40 Office files: pages known when printing". With Office files ticked, the Print button says only
"Print 45 files" (no page count) and the confirmation says "(230 pages and 40 Office files)". Its points add "The paper
of the 40 Office files cannot be checked before printing. Pages on paper this printer does not have are fitted onto its
own paper." and, with pictures and "Match each file", "Pictures print on this printer's own paper, one page per picture."

If Word, Excel or PowerPoint is open and the ticked files need it, Print does not start. The question window instead says
"Word is open. Close Word, then press Print." ("Word and Excel are open. Close them, then press Print.") with [OK].
If the user opens it during the run, the run waits with the banner "Word is open. Close Word, then press Continue."
[Continue] [Stop].

While Office turns a file into a PDF, its row shows "Printing" with "Preparing..." beside it (also read by screen
readers). Afterwards the row shows the real page count and paper from that PDF.

Pictures: one page per frame on the printer's own (default) paper, or the paper chosen; each page turned to the
picture's shape; "Fit to page" fills the printable area and centres it (small pictures are enlarged too, unlike PDFs);
"Actual size" uses the picture's own DPI (96 if it has none) and shrinks only what would be cut off. Phone photos are
turned upright (EXIF), transparent parts print white.

Problems, in plain words: a damaged, cut-off, empty or wrongly named picture is "Cannot open this file"; a picture over
about 250 megapixels is "Cannot open this file" with "This picture is too large to print."; a protected Office file is
"Needs a password"; a file Office cannot open is "Cannot open this file" with "Office could not open this file. Open it
in Office yourself to check it."; Office taking more than 2 minutes is Failed with "Office took too long to prepare this
file, so it was not printed. Try printing it again." The report and the CSV have a Type column: PDF, Picture or Office.
"What do these words mean?" ends with one line about pictures and Office files.

## Other screens
- Printers page: every printer with status, default mark, "Print a test page", "Open Windows printer settings".
- History (later): list of runs; open one to see each file and result; "Export CSV".
- Settings (later): include sub-folders default, ask before printing (default on).

## Wording
- Sentence case. Short. Active voice. "Print 498 files", not "Submit".
- Errors say what happened and what to do: "The printer is not responding. Check that it is on and has paper, then press Continue."
- Never show exception text, error codes or file paths in error messages (put them in the log).
- Same word for the same thing everywhere: "Saved settings", "Print", "Stop", "Folder".

## Accessibility checklist (all must pass before release)
- Full keyboard use: Tab order follows the visual order. Enter presses the default button. Esc closes dialogs.
- Screen reader: every control has an automation name; progress changes are announced; list rows read "name, pages, paper, status".
- High contrast: the app is usable in the Windows High Contrast theme (use system colours when it is on).
- Text scaling 100% to 200% and display scaling up to 200%: nothing is cut off; the window scrolls instead of clipping.
- Touch: targets at least 48 px.
- No time limits on any message.
