# Test plan

Claude Code runs the automated tests. A human runs the manual tests on real hardware. Record real results in docs/TEST_RESULTS.md (create it). Never write a result that was not observed.

## Automated (Claude Code runs these)

1. Unit tests: natural sort, paper-size matching (mm, tolerance, rotated), option rules per printer capability, state machine, journal read/write after a simulated crash, presets save/load, history, CSV escaping (cells starting with = + - @ are made safe).
2. PDF tests with generated fixtures (tools/make-fixtures.ps1): 5, 20 and 1 page files; A4, A3, Letter, mixed sizes inside one file; landscape; damaged file; encrypted file; 0-byte file; very long name; Unicode name; read-only file.
3. Printing round trip: print fixtures to "Microsoft Print to PDF" as a file (set the print-to-file name in code so no dialog appears; verify this works on Windows 10/11 in prompt 03). Then open each output PDF and check page count and page size equal the input. This proves pages, order and paper size without paper.
4. Job runner with FakePrintEngine: 500 items, one fails, one hangs; check order, that failures do not stop the run, that Stop works, that nothing runs in parallel, that memory does not grow.
5. Crash recovery: kill the process mid-run in a test, restart, check the resume offer and that sent files are not reprinted.
6. UI smoke (optional, FlaUI or similar if it stays light): app starts, choose folder with a test path, list shows, Print button enabled, theme switch works.

Commands: `dotnet build -warnaserror` then `dotnet test`. Both must pass.

## Manual (the owner runs these; Claude Code only prepares the checklist)

Use 3 to 5 small PDFs first. Never start with 500.

A. Real printers: Canon, Konica Minolta, HP, and one network printer if available.
- Printer list shows every printer that Windows Settings shows, with the right default.
- A 5-page, a 20-page and a 1-page file print completely and in order.
- Both sides works (check the paper). Black and white works. Copies works.
- A3 and A4 mixed: each prints on its own paper (check the tray). Say what the printer did if a size is missing.
- Printer switched off during a run: the app pauses and says so; Continue works.
- Paper jam or out of paper during a run: note what the app shows and what Windows does.
- Stop after this file, and Stop right now: check what finished.
- Close the app mid-run, reopen: resume offer is correct.
- 100-file run: time it, watch memory in Task Manager.
- 500-file run: finishes, no freezing, memory flat.

B. Windows: Windows 10 22H2 and Windows 11, with a standard (non-admin) user.
- Install by EXE and by MSI. Start from the Start menu. Upgrade over an older version while it is running. Uninstall. User data kept.
- Dark and light theme follow Windows when changed while the app is open.
- Display scaling 100%, 150%, 200%; text size 150%.
- Keyboard-only run from start to finish. Screen reader (Narrator) reads the list and progress.

C. People: ask one person aged 55+ who has never seen the app to print a folder of 5 PDFs without help. Write down where they hesitated. Fix those places.

## Acceptance per milestone
Milestone 1 is accepted when: all automated tests pass, manual A, B and C pass on at least two real printers, the 500-file run finishes, and docs/TEST_RESULTS.md contains real results.

## Manual checks added in step 00-01 (NOT TESTED until the owner confirms)

Printers page and `dotnet run --project tools/FolderToPaper.Tools -- printers`:
- [ ] The list matches Windows Settings > Bluetooth & devices > Printers & scanners: same names, same default printer.
- [ ] Canon: status word is right (Ready when on, Offline when switched off or unplugged). "Can print on both sides" and "Can print in colour" match the real machine. Paper sizes include A4 and A3 if the machine has them. Trays look like the real trays.
- [ ] Konica Minolta: same checks. If it is a black-and-white model, the page says "This printer prints in black and white only."
- [ ] HP: same checks.
- [ ] A network printer: list appears without the window freezing; switch the printer off and press Refresh: it should show Offline (some network ports cannot tell; write down what it shows).
- [ ] "Print a test page" on each real printer: one Windows test page comes out. The app only says the page is being sent; it never says printed.
- [ ] "Open Windows printer settings" opens the right printer's properties window.
- [ ] With no printers installed (or all removed): "No printers found. Add a printer in Windows, then press Refresh." and Refresh works after adding one.

App shell:
- [ ] Change Windows Settings > Personalisation > Colours > app mode while the app is open with Theme "Same as Windows": the app follows at once.
- [ ] Windows Settings > Accessibility > Text size 150% and 200%: text in the app grows, nothing is cut off (window scrolls).
- [ ] Start FolderToPaper twice from the Start menu or Explorer: only one window, and it comes to the front.
- [ ] Display scaling 150% and 200%: sharp text, nothing cut off.
- [ ] Keyboard only: Tab reaches Printers, theme buttons, Back, Refresh and every printer button, with a visible focus ring.

## Manual checks added in step 02 (NOT TESTED until the owner confirms)

Choose folder and Check:
- [ ] Choose a real folder of your own PDFs. Compare the number of files, the total pages and the paper sizes with what you know (or with Adobe Reader's File > Properties for a few files).
- [ ] A folder on a network share (for example `\\server\share\folder`): the list appears, the window never freezes, and if the network drops the app says the folder could not be read.
- [ ] A folder with 500 or more real files: listed within a few seconds; scrolling stays smooth; Select none / Select all and the Sort buttons respond at once.
- [ ] A folder in OneDrive with "Files On-Demand": the files are listed (they may download while being read).
- [ ] A password-protected PDF from real life shows "Needs a password" and cannot be ticked; a PDF that only restricts editing (owner password) lists normally.
- [ ] Keyboard only: Tab reaches Choose folder, Choose files, Include sub-folders, the list, Select all, Select none and Sort; in the list, arrow keys move and Space ticks.
- [ ] Narrator reads each row as "name, pages, paper, status".
- [ ] Text size 200%: the list still shows rows and nothing important is cut off.
- [ ] Close and reopen: "Open last folder: <name>" appears and works; the folder is not read until you press it.


## Automated spooler tests (step 03)

`tools\run-tests.ps1 -Spooler` runs the spooler tests. They print ONLY to the printer whose driver is
"Microsoft Print To PDF" (found by driver name, so other Windows languages work), ALWAYS to a file in %TEMP%.
Without `-Spooler` they are reported as skipped. If Microsoft Print to PDF is not installed they are skipped with that reason.
Dev commands for the same checks: `dotnet run --project tools/FolderToPaper.Tools -- roundtrip` (and `--bitmap`),
`render-compare`, `soak 200`.

## Manual REAL-PRINTER test, step 03 (owner; NOT TESTED until done)

Use only a few sheets. Make the test files first: `dotnet run --project tools/FolderToPaper.Tools -- make-fixtures`.
For each real printer (Canon, HP, Konica Minolta, and one network printer), run:

```
dotnet run --project tools/FolderToPaper.Tools -- print-one tests/fixtures/generated/pages-5.pdf --printer "<exact name>" --confirm-real
dotnet run --project tools/FolderToPaper.Tools -- print-one tests/fixtures/generated/mixed-a4-then-a3.pdf --printer "<exact name>" --confirm-real
```

Then, if the printer has these features, one at a time:
`--duplex long` (pages-5), `--copies 2` (pages-5), `--mono` (tests/fixtures/generated/colour.pdf),
`--render bitmap` (numbered-20.pdf), `--scale actual` (a4.pdf).

Check and write down in docs/TEST_RESULTS.md:
- [ ] All pages came out, none missing, none extra (pages-5: 5 sheets; numbered-20: 1 to 20).
- [ ] Order is right (numbered-20: big numbers 1, 2, 3 ... 20; the small bar moves right page by page).
- [ ] Text is sharp, not blurry or jagged (compare default and `--render bitmap`).
- [ ] Edges are not cut: the thin border near the paper edge is visible on all four sides (default "fit" mode).
      With `--scale actual`, write down which edges are cut, if any.
- [ ] Mixed paper: page 1 on A4 and page 2 on A3, from the right trays. If the printer has no A3, the tool must say
      "This printer does not have A3 paper." and print nothing.
- [ ] Both sides (`--duplex long`): pages 1/2 and 3/4 on the same sheets, page 5 alone; back side not upside down.
- [ ] Copies (`--copies 2`): two complete sets 1-5, 1-5 (collated), not 1,1,2,2.
- [ ] Black and white (`--mono`): no colour at all on the colour test page.
- [ ] Colour (no `--mono`): red, green and blue boxes in colour.
- [ ] The Windows print queue shows the job with the file name (for example "pages-5.pdf") and is empty afterwards.
- [ ] Switch the printer off, run print-one again: the tool must say the printer is not responding and print nothing
      (if Windows still reports the printer as Ready, write down what happens).

## Automated spooler tests (step 04)

Also run by `tools\run-tests.ps1 -Spooler`, Microsoft Print to PDF as files only:
- 30 files (1, 5 and 20 pages) through the real JobRunner: every output exists, in order, page counts match, total right.
- Crash recovery with a real process, 3 times: `FolderToPaper.Tools.exe run-folder` is force-killed (taskkill /F) after
  2, 5 and 8 files; RecoveryService reads the real journal; then `run-folder --resume` finishes the rest. Checks: Sent
  files have complete outputs, at most one file in doubt, the rest Waiting, outputs from before the kill unchanged
  (nothing printed twice), every Waiting file printed (nothing skipped), the file in doubt not printed again.
- Printer reported offline after 2 files (through the real engine's printer check): the run pauses, the file stays
  Waiting, Continue finishes all 4.

## Manual checks added in step 04 (owner; NOT TESTED until done)

Use `dotnet run --project tools/FolderToPaper.Tools -- run-folder <folder of 5-10 small PDFs> --printer "<exact name>" --confirm-real`
(with a real printer there is no --out-dir: it prints on paper). Use only a few sheets.
- [ ] Pull the USB cable (or switch the printer off) after 2 files. Write down what the tool shows: "PAUSED
      PrinterNotAvailable" (the file stays Waiting), or that Windows still accepted the job (then the file says Sent
      although nothing came out: that is for step 07). Plug back in, press Enter if asked; check that nothing printed twice.
- [ ] Network printer: unplug its network cable mid-run. Same notes.
- [ ] Put the PC to sleep mid-run (Start > Power > Sleep). Wake it. Write down: did the run go on, pause, or fail?
      Did any file print twice or not at all? (While printing, FolderToPaper asks Windows not to sleep by itself; a
      sleep you choose still happens.)
- [ ] Leave a run going with the screen off and Windows set to sleep after 1 minute: the PC must stay awake until the
      run ends, then sleep normally.
- [ ] Open one of the PDFs in Adobe Reader or Word while the run reaches it: the tool tries 3 times, 3 s apart, then
      says the file is open in another program; the run goes on with the next file.
- [ ] Once the recovery screen exists (step 05): start a run of 20 files in the app, kill FolderToPaper in Task Manager
      after about 5 files, reopen it. The screen must say how many were sent, which file needs checking and how many
      are waiting. Check the printer's output against it. Choose "Continue with the N files": nothing printed twice,
      nothing missing.
- [ ] Start FolderToPaper twice (also from a second Remote Desktop session of the same user, if available): only one
      copy runs.

## Manual checks added for the icon pack (owner; NOT TESTED until done)
- [ ] Taskbar, Alt+Tab and title bar icon at Windows scale 100 %, 150 % and 200 % (Settings > System > Display > Scale): sharp, not blurry, not the blank default.
- [ ] Explorer: the published FolderToPaper.exe in "Extra large icons" view shows the 256 px icon sharply.
- [ ] Pin FolderToPaper to the taskbar and make a desktop shortcut: both show the icon.
- [ ] High contrast theme (Settings > Accessibility > Contrast themes): icons stay visible next to their words.
- [ ] Windows 10: same checks.
- [ ] Step 09: MSI and EXE wizard screens show the banner, dialog and wizard pictures uncut at 100 % and 200 %.

## Automated checks added in step 05
- `dotnet test`: App.Tests (view models with fakes: Print button rules and reasons, confirmation text and paper
  warnings, live statuses, every pause banner and button, stop modes, closing during a run, finished summary, options by
  printer capabilities, Print to PDF folder and names, settings remembered, text size; recovery screen Continue, Start
  over, Close, changed and deleted files). Core.Tests: QueueWatchGate with a fake queue (every job state, timeout,
  cancel, only our jobs, several jobs per file, unreadable queue), the runner with the gate (a second file is never sent
  before the first job left the queue), carried-over files across two crashes, PdfOutputNames, FOLDERTOPAPER_DATA_DIR.
- `tools\run-tests.ps1 -Spooler`: also QueueGateSpoolerTests (the real queue wait with the real engine on Microsoft
  Print to PDF, as files).
- End-to-end with the real app (UI Automation scripts, FOLDERTOPAPER_DATA_DIR and output under %TEMP%): 10 files print
  with the right pages and order; Pause/Resume; Stop after this file; force-kill mid-run, recovery screen, Continue,
  nothing printed twice or skipped; 100 files with the UI-stall probe and memory readings; screenshots.

## Manual real-printer end-to-end checks, step 05 (owner; NOT TESTED until done)
Use a folder of 20 mixed PDFs (1, 5 and 20 pages; A4 and one A3 file; one damaged file; one with a password).
- [ ] On EACH real printer (Canon, Konica Minolta, HP, network printer): choose it in step 3, press Print, check the
      confirmation text (printer, sides, colour, copies, A3 warning if it has no A3). Let it finish. Count the paper:
      every file once, in list order, every page; the A3 file Failed and skipped if the printer has no A3; the damaged
      and password files never sent. The list shows Sent for each; the summary says "Done. N files sent. M failed."
- [ ] Both sides and Black and white on a printer that can do them: check the paper.
- [ ] Copies 2 on a printer that makes copies itself, and on one that cannot (the note shows; 2 copies come out).
- [ ] Pull the paper tray (or let it run out) mid-run: the banner "<printer> needs attention: Out of paper. Fix it and
      printing will carry on by itself." appears with only Stop. Put paper back: printing carries on by itself, no file
      twice, none missing. Write down the exact reason words the driver gave.
- [ ] Switch the printer off mid-run: write down what happens (needs attention, "cannot reach", or nothing until 30 min).
      Switch it on again: printing goes on; nothing printed twice.
- [ ] Open the Windows print queue mid-run and cancel FolderToPaper's job there: the banner "A print job was cancelled in
      Windows." appears; that file shows Failed; Continue with the next file goes on.
- [ ] Another user's or another program's job in the same queue during a run: FolderToPaper waits only for its own job and
      never touches the other one.
- [ ] Close the window during a run: "Printing is in progress." Keep printing keeps going; Stop after this file and close
      finishes the current file, then closes. Start again: no recovery screen after a normal stop.
- [ ] Kill FolderToPaper in Task Manager mid-run, start it again: the recovery screen says how many were sent, which file
      needs checking and how many are waiting. Compare with the paper. Continue: only the waiting files print.
- [ ] Text size Extra large at 1366 x 768 (or the smallest screen available): nothing cut off, Print / Pause / Stop
      reachable; then Windows text size 150 % and 200 % on top.
- [ ] Narrator: Print button, banner text, recovery text and the "Printing file 37 of 498" line are read out.
- [ ] Keyboard only: Tab to the printer, change options, Print, Enter on the confirmation, Pause, Resume, Stop.
- [ ] Windows 10: all of the above once.

## Manual checks added in step 06 (owner; NOT TESTED until done)
- [ ] For EACH real printer: make two saved settings (for example "Invoices" = 2 copies, both sides, black and white;
      "Photos" = colour, one side, Actual size). Make one the default. Close and reopen FolderToPaper: the default is chosen.
      Print 3 files with each and check the paper matches the settings.
- [ ] Switch between printers: each shows only its own saved settings and its own default or last options.
- [ ] On a printer that cannot print on both sides (or not in colour), choose saved settings made on one that can
      (for example imported): the plain message appears, and the paper comes out one-sided / black and white.
- [ ] Change an option after choosing saved settings: the list shows "(changed)"; close FolderToPaper without Save:
      the saved settings are unchanged next time.
- [ ] Export on one PC, copy the file to another PC (e.g. by email), Import there: the summary is right; printers with
      the same name get the settings; printers that do not exist there keep them hidden (they appear once that printer is
      installed with the same name).
- [ ] File permissions: make %APPDATA%\FolderToPaper\presets.json read-only, then save a setting: one plain message,
      FolderToPaper keeps working; remove read-only again.
- [ ] Damage presets.json on purpose (open it in Notepad and delete half): next start says "Your saved settings file
      could not be read. A copy was kept..." and a presets.bad-... file is there.
- [ ] Narrator reads the Saved settings drop-down, the buttons and the messages; keyboard only works in the name box
      (Enter = Save, Esc = Cancel) and in the Manage window.

## Manual checks added in step 07 (owner; NOT TESTED until done)
- [ ] Open the run report CSV in Excel (double-click): accents and non-Latin file names look right, columns are split
      correctly, a file name starting with = or + shows as text (with an apostrophe), nothing is calculated.
- [ ] Open the HTML report in Edge/Chrome and print it from the browser: readable, nothing cut off, status words with
      symbols, no requests to the internet (works with the network unplugged).
- [ ] On a real printer whose job stays in the queue until the paper is out (most printers): each file shows Sent
      while it prints and Printed after; the next file starts only then. Write down how long Sent shows.
- [ ] Switch the printer off after Windows accepted a job: write down what the file shows (Sent with "needs
      attention", Printed, or Check the printer after 30 minutes) and what came out when the printer is on again.
- [ ] A printer that keeps finished jobs in the queue ("Keep printed documents"): files still become Printed.
- [ ] The "already printed" notice on a real folder: print 10 files, list the folder again: "10 of these files were
      already printed (last on ...)"; Untick them; change one file in Word or Acrobat and list again: 9.
- [ ] History page with many runs (after a week of use): opens quickly, newest first, Open report works, a deleted
      report shows "The report file is no longer there."
- [ ] Open reports folder opens Explorer in Documents\FolderToPaper Reports.
- [ ] Narrator reads the notice, the Help window and the History rows; keyboard only works on the History page.

## Automated checks added in step 08
- Core: file kinds and the two tick boxes, a mixed folder in one natural order (hidden, "~$" lock files, HEIC, WebP,
  RAW and .txt not listed), list columns per kind, "40 Office files: pages known when printing", picture placement
  enlarges only when asked (PDF placement unchanged), the Office path in the job runner with a fake converter (success,
  password, cannot open, too long, crash, no Office, Word opened during the run, Stop now while preparing, temporary PDF
  deleted, stale ones removed), journal ItemPrinting order, recovery (ItemStarting only = Waiting, ItemPrinting = Check
  the printer, older journals unchanged), the report Type column.
- Printing: picture headers (frames, empty, wrong content, 900-megapixel claim refused in under 2 s without decoding,
  cut-off JPEG and PNG refused), the eight EXIF orientations, decode size limit, transparency on white, grey for black
  and white, the file inspector per kind, the engine refusing bad pictures before any job.
- Printing, Category=Spooler (Microsoft Print to PDF as files only): every test picture round-trips with the right page
  count, paper and placement (score against the expected picture, a blank page and the wrong picture); cut-off and
  corrupt pictures are not sent; fixed paper and actual size; black and white; copies of a 3-frame TIFF; memory over
  100 twelve-megapixel photos in a row.
- Convert: Office rules with pretend processes (the user's Word is never used, missing program, encrypted package found
  without Office). Category=Office (tools\run-tests.ps1 -Office, real Office, all three programs closed): every kind
  including .doc/.xls/.ppt, password and corrupt files; 20 files in a row (time, memory, no Office left); too long ends
  only our Office; Stop now; the user's own Word is never used or closed; killing FolderToPaper ends our hidden Word.
- App: the tick boxes (remembered, relist, disabled with its reason without Office), the mixed list, the confirmation
  warning, "Word is open. Close Word, then press Print.", "Preparing..." during a mixed run, the "Word is open" banner.
- End-to-end with the real app: tools\ui\Step08.ps1 -Scenario pictures | fakeoffice | realoffice | kill | shots.

## Manual checks added in step 08 (owner, on a PC with Office; NOT TESTED until done)
- [ ] 20 mixed Word, Excel and PowerPoint files from real work, printed to paper: each comes out complete, in the list
      order, nothing on the back of another file; pages and paper in the list after each one look right.
- [ ] Open Word, then press Print with Word files ticked: "Word is open. Close Word, then press Print." Close Word,
      press Print: it prints. Open Word during a run: the run waits with "Word is open..." and goes on after Continue.
      Your own Word document stays open and is never closed or changed by FolderToPaper.
- [ ] A password-protected Word, Excel and PowerPoint file: "Needs a password", no password window appears.
- [ ] A Word or Excel file with macros (.doc/.xls saved with a macro that shows a message on opening): no message,
      nothing runs, it prints.
- [ ] A huge Excel sheet (tens of thousands of rows, very wide): it prints as Excel's own page setup says, or becomes
      Failed "Office took too long..." after 2 minutes, and no Excel stays in Task Manager.
- [ ] Documents on a network drive (and one on a drive that is unplugged during the run).
- [ ] Pictures from a phone (portrait and landscape, HEIC copies are not listed) and from a scanner (multi-page TIFF):
      upright, one page per picture or frame, centred, not cut off.
- [ ] After any of these runs and after closing FolderToPaper: no WINWORD, EXCEL or POWERPNT left in Task Manager, and
      %TEMP%\FolderToPaper\convert is empty.
- [ ] Narrator reads the two tick boxes, the reason next to the disabled one, and "Printing, Preparing..." in a row.

## Automated checks added in step 09
- Core: the portable marker moves all data into Data (and the variable still wins; without either nothing changes).
- App: the Printers page shows "FolderToPaper version 0.10.0" and "Open logs folder"; the real FolderToPaper.exe --selftest
  (data in %TEMP%) exits 0 without a window and writes only logs\app.log and logs\selftest.json.
- tools\build-release.ps1: build with warnings as errors, all tests, self-test of the published app, MSI (ICE
  validation), setup EXE, portable ZIP, SHA256SUMS.txt, release-manifest.json.
- installer\tests\Verify-Release.ps1 (nothing installed): MSI tables, msiexec /a extraction compared file by file with the
  publish folder by SHA-256, nothing extra shipped, native dependencies, Defender scan.
- tools\ui\Step09.ps1: the portable ZIP unpacked to %TEMP%, --selftest, a real 5-file print to Microsoft Print to PDF,
  everything in Data, %APPDATA%\FolderToPaper and Documents untouched.
- installer\tests\sandbox\ (Windows Sandbox only; NOT RUN on the development PC, Sandbox is turned off there).

## Manual checks added in step 09 (owner, on a second PC and a customer-like PC; NOT TESTED until done)
- [ ] Run installer\tests\sandbox\Start-SandboxTest.ps1 on a PC with Windows Sandbox; copy installer\tests\results\<time>\
      to docs\installer-test-logs\ and check summary.txt (MSI, EXE, upgrade 0.10.0 -> 0.9.1, downgrade refused, repair,
      files in use).
- [ ] Install with the setup EXE on a PC that never had FolderToPaper: SmartScreen shows "Windows protected your PC"; "More
      info" shows "Unknown publisher" and "Run anyway"; the setup window shows the logo, "Install FolderToPaper", Install /
      Close only, then progress, then "FolderToPaper is ready" with Start FolderToPaper. Text readable, nothing cut off.
- [ ] Install with the MSI: welcome page with the picture and one Install button, progress, Finish with "Start
      FolderToPaper" ticked; FolderToPaper starts (not as administrator).
- [ ] Desktop and Start menu shortcuts "FolderToPaper" with the right icon; Add/Remove Programs: one entry "FolderToPaper",
      version 0.10.0, publisher, icon, Repair and Uninstall only.
- [ ] First run after install: the window opens within about 2 seconds; --selftest from a Command Prompt says OK.
- [ ] 20 files to a real printer from the installed app.
- [ ] Upgrade: install an older build, then this one: one entry, new version, settings and history kept. Then try the
      older MSI again: "A newer version of FolderToPaper is already installed."
- [ ] Install a new version while FolderToPaper is open (and once while it is printing): the installer asks to close it;
      during a run FolderToPaper does not close and the run is not cut off.
- [ ] Uninstall: program and shortcuts gone; %APPDATA%\FolderToPaper, Documents\FolderToPaper Reports and PDFs kept.
- [ ] Silent: msiexec /i ... /qn and Setup.exe /quiet as administrator, with /l*v and /log logs.
- [ ] Antivirus on the customer PC (Defender and any other): the three files are not blocked; if they are, follow docs/RELEASE.md.
- [ ] Windows 10 22H2 and Windows 11 24H2/25H2; a PC with a display at 150 % or 200 %.

## Automated checks added in step 10
- Corpora (tools\Run-Corpus.ps1, child process, crash and 30 s hang detection, restart from the next file):
  2,054 damaged PDFs (tools corpus-pdf) through the reader in-process and through the worker processes; 200 of the ones
  that open printed to Microsoft Print to PDF; 500 damaged pictures (corpus-pictures); 100 damaged Office files
  (corpus-office, real Office, corpus-convert).
- Pdf: IsolatedInspectorTests (same results as in-process; the real hanging file ends only its worker; three callers at
  once; no worker file; disposing ends workers), with tests\fixtures\hostile\hangs-pdfium.pdf.
- Core: HaltTests, FailureInjectionTests (temp and data folders not writable, reports folder not writable, damaged
  settings/presets/journal in many ways, long Unicode output paths, locked output, files deleted/renamed/replaced while
  queued, a folder that disappears), PathSafetyTests (device names, \?\, alternate data streams, long paths),
  Step10ItemTests (OneDrive attribute, too-slow reason, slide paper), theme contrast 4.5:1 for text and 3:1 for icons and
  focus on every surface.
- App: international names (Kannada, Hindi, Arabic, emoji, mixed, spaces) through list, confirmation, CSV, HTML and
  History; saved files keep ISO dates and invariant numbers.
- All tests in five cultures: FOLDERTOPAPER_TEST_CULTURE=en-US, en-IN, de-DE, tr-TR, ar-SA dotnet test.
- Real app: tools\ui\Step10Crash.ps1 (crash on the screen thread, a background thread, an unobserved task; recovery; no
  duplicates), tools\ui\Step10Soak.ps1 (20,000 listed; 500 mixed and 2,000 tiny printed with memory, GDI/USER objects,
  handles, threads and temp size every 100 files; 30 min idle; 10 min paused; run1000quiet and run1000ui with the
  memory log FOLDERTOPAPER_MEASURE_MEMORY=1), tools\ui\Step10Keyboard.ps1.
- Memory growth: `FolderToPaper.Tools leak-probe print|pdfium|open <folder> <n>` (one part of printing, managed and native
  every 100 files) and tools\ui\Step10UiaHold.ps1 (UI Automation reading with no printing, then after the reader ends).
- Extreme files: `FolderToPaper.Tools make-big` (2,000 pages; a 200 x 200 inch page) read through the worker and printed.
- tools\check-licences.ps1, tools\check-budgets.ps1, `dotnet list package --vulnerable --include-transitive`,
  `dotnet format --verify-no-changes`.

## Manual checks added in step 10 (owner)
All manual and NOT TESTED items of every step are gathered, in order of importance, in docs/OWNER-ACCEPTANCE-TEST.md.
