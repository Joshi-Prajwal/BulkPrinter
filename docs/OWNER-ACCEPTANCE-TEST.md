# Owner acceptance test, FolderToPaper 0.10.0 (release candidate)

One list, most important first. It gathers every manual and "NOT TESTED" item of steps 00 to 10 (docs/TEST_PLAN.md).
For each item: do what it says, compare with "Good", tick the box, and write what you saw after **Result:** (date,
printer or PC, and anything odd). If something is not good, write it down exactly (what you pressed, what the screen
said) and keep the FolderToPaper logs: Printers page > **Open logs folder**, copy the folder.

Before you start: install 0.10.0 with the setup EXE on the PC you use for printing (section 3 explains the screens), or
unpack the portable ZIP. Have these ready: the test PDFs from `tools\FolderToPaper.Tools.exe make-fixtures` (pages-5,
numbered-20, mixed-a4-then-a3, colour), a folder of 20 real PDFs, a few real Word, Excel and PowerPoint files, phone
photos and a scanned multi-page TIFF.

## 1. Real printers (Canon, HP, Konica Minolta, a network printer)
Do every item on each printer you have.

- [ ] **The list.** Printers page: the same printers as Windows Settings > Bluetooth & devices > Printers & scanners,
      same default. Status "Ready" when on, "Offline" when off or unplugged (a network printer may not tell; write it down).
      "Can print on both sides" / "in colour" match the machine. Black-and-white models say so.
      **Result:**
- [ ] **Test page.** "Print a test page": one Windows test page comes out. "Open Windows printer settings" opens the right printer.
      **Result:**
- [ ] **20 real PDFs.** Choose the folder, check the list (pages and paper match what you know), press Print, confirm.
      Good: all 20 come out complete, in the order of the list, none twice, nothing on the back of another file; each row
      ends "Printed"; "Done. 20 files printed."; the report (Open report) lists 20 rows.
      **Result:**
- [ ] **Pages and order.** numbered-20.pdf: pages 1 to 20 in order, nothing missing or extra; pages-5: 5 sheets.
      Text sharp; the thin border near the edge visible on all four sides ("Fit to page").
      **Result:**
- [ ] **Both sides.** Sides: both (long edge) with pages-5: pages 1/2 and 3/4 on the same sheets, page 5 alone, back not upside down.
      Short edge once as well.
      **Result:**
- [ ] **Copies.** Copies 2: two complete sets 1-5, 1-5 (not 1,1,2,2). On a printer that cannot make copies itself the note shows and 2 sets still come out.
      **Result:**
- [ ] **Colour and black and white.** colour.pdf in Colour: red, green, blue boxes in colour. Black and white: no colour at all.
      **Result:**
- [ ] **Paper and trays.** mixed-a4-then-a3.pdf: page 1 on A4, page 2 on A3 from the right trays. A printer without A3:
      before printing the confirmation warns "1 file needs A3 paper..."; that file ends Failed with the plain reason.
      A fixed paper (Paper: A4) prints everything on A4.
      **Result:**
- [ ] **Pictures.** Phone photos (portrait and landscape) and a scanned multi-page TIFF with "Also print pictures":
      upright, one page per photo or TIFF page, centred, not cut off. HEIC copies are not listed.
      **Result:**
- [ ] **Word, Excel, PowerPoint.** 20 mixed real files with "Also print Word, Excel and PowerPoint files": each shows
      "Printing, Preparing..." then prints complete, in list order; pages and paper appear in the list; slides fitted on the paper.
      After the run and after closing: no WINWORD, EXCEL or POWERPNT in Task Manager; %TEMP%\FolderToPaper\convert empty.
      **Result:**
- [ ] **Saved settings.** On each printer make "Invoices" (2 copies, both sides, black and white) and "Letters" (1 copy,
      colour); make one the default; switch printers: each shows only its own. On a printer that cannot do both sides,
      choose settings made on one that can: one plain sentence explains the change. Export on one PC, Import on another.
      **Result:**
- [ ] **Queue confirmation.** On a printer whose job stays in the Windows queue while it prints: each file shows Sent
      while printing and Printed after; the next file starts only then. A printer with "Keep printed documents": files still become Printed.
      **Result:**

## 2. When things go wrong at the printer
- [ ] **Paper out.** Pull the paper tray (or let it run out) mid-run. Good: the banner "<printer> needs attention: Out of
      paper. Fix it and printing will carry on by itself."; put paper back: it carries on; nothing printed twice.
      **Result:**
- [ ] **Printer off.** Switch the printer off mid-run, and once right after Windows accepted a job. Write down what the
      file shows (needs attention, "FolderToPaper cannot reach ...", or "Check the printer" after 30 minutes) and what came
      out when the printer was on again. Nothing may print twice by itself.
      **Result:**
- [ ] **USB cable / network cable** pulled mid-run: same notes.
      **Result:**
- [ ] **Cancel in Windows.** Open the Windows print queue mid-run and cancel FolderToPaper's job there. Good: "A print job
      was cancelled in Windows." banner; that file Failed with the plain reason; Continue goes on with the next.
      **Result:**
- [ ] **Someone else's job** in the same queue during a run: FolderToPaper waits only for its own job.
      **Result:**
- [ ] **A file open in another program** (Acrobat, Word) when the run reaches it: tried 3 times, 3 s apart, then a plain message.
      **Result:**
- [ ] **Closing during a run.** Close the window: "Printing is in progress." Keep printing goes on; Stop after this file and close stops cleanly.
      **Result:**
- [ ] **Crash.** End FolderToPaper in Task Manager mid-run, start it again. Good: the recovery screen says how many were
      printed or sent, which file needs checking, how many wait; Continue prints only the waiting ones.
      **Result:**
- [ ] **Sleep.** Leave a run going with Windows set to sleep after 1 minute: the PC stays awake until the run ends, and
      sleeps normally afterwards. Put the PC to sleep by hand mid-run, wake it: write down what happened.
      **Result:**
- [ ] **Reports.** Open the run report CSV in Excel: accents and non-Latin names right, columns split right, a name
      starting with = shows as text. Print the HTML report from Edge: readable, works with the network unplugged.
      **Result:**

## 3. Installing on a second PC (by MSI and by EXE)
- [ ] **Setup EXE** on a PC that never had FolderToPaper: "Windows protected your PC" > More info > "Unknown publisher",
      Run anyway > Yes. The window shows the logo, "Install FolderToPaper", only Install and Close; progress; "FolderToPaper is
      ready" with Start FolderToPaper. Text readable, nothing cut off at 100 % and 200 % display scale.
      **Result:**
- [ ] **MSI** on another PC (or after uninstalling): welcome picture with one Install button, progress, Finish with
      "Start FolderToPaper" ticked; FolderToPaper starts (not as administrator).
      **Result:**
- [ ] **Shortcuts and Add/Remove.** Desktop and Start menu "FolderToPaper" with the icon (sharp at 100/150/200 %, also on
      the taskbar and in Alt+Tab). Settings > Apps: one "FolderToPaper", version 0.10.0, the publisher, the icon, Uninstall
      (and Repair for the MSI).
      **Result:**
- [ ] **First run.** The window opens within about 2 seconds. In a Command Prompt:
      `"C:\Program Files\FolderToPaper\FolderToPaper.exe" --selftest` says OK.
      **Result:**
- [ ] **Upgrade.** Install an older build first, then 0.10.0: one entry, new version, settings and history kept. Then
      try the older MSI again: "A newer version of FolderToPaper is already installed."
      **Result:**
- [ ] **Install while open / while printing.** The installer asks to close FolderToPaper; during a run FolderToPaper does
      not close and the run is not cut off.
      **Result:**
- [ ] **Uninstall.** Program and shortcuts gone; %APPDATA%\FolderToPaper, Documents\FolderToPaper Reports and PDFs kept.
      **Result:**
- [ ] **Silent install** as administrator: `msiexec /i FolderToPaper-0.10.0-x64.msi /qn /l*v install.log`, and
      `FolderToPaper-0.10.0-Setup.exe /quiet /log setup.log`; then the same with /x and /uninstall.
      **Result:**
- [ ] **Antivirus** on the customer PC (Defender and any other): none of the three files is blocked (if one is: docs/RELEASE.md).
      **Result:**
- [ ] **Windows Sandbox** (on a PC that has it): `installer\tests\sandbox\Start-SandboxTest.ps1`; copy the results
      folder to docs\installer-test-logs\ and read summary.txt.
      **Result:**
- [ ] **Portable ZIP** on a PC where you are not administrator: unpack, start, print 5 files; everything is in the Data folder.
      **Result:**

## 4. Windows 10
- [ ] On Windows 10 22H2 (and one older 1607+ build if you have it): install, sections 1 (one printer, 20 files) and 2 (paper out, crash), the theme following Windows, text size 150 %.
      **Result:**

## 5. Office: a PC without Office, and a PC with older Office
- [ ] **No Office.** The Office tick box is off and says "Needs Microsoft Office on this PC."; PDFs and pictures print.
      **Result:**
- [ ] **Older Office** (2016, 2019 or 365): 10 mixed Word, Excel, PowerPoint files print; a password file says "Needs a
      password" with no password window; a file with macros prints without running them; a huge Excel sheet prints as
      Excel's page setup says, or ends "Office took too long..." after 2 minutes with no Excel left in Task Manager.
      **Result:**
- [ ] **Word already open.** Open Word, press Print with Word files ticked: "Word is open. Close Word, then press Print."
      Open Word during a run: the run waits with "Word is open... press Continue" and goes on after Continue. Your own
      Word document is never closed or changed.
      **Result:**

## 6. Narrator, keyboard only, text sizes, high contrast
- [ ] **Keyboard only** (no mouse): Tab to Choose folder, choose it, Tab to the list (arrows move, Space ticks), to the
      printer, Print, Enter on the confirmation, Pause, Resume, Stop, Close, Open report. Focus ring always visible.
      **Result:**
- [ ] **Narrator** reads: each row "name, pages, paper, status", the tick boxes and the reason of the disabled one, the
      Print button, banners, the recovery text, "Printing file 37 of 498", the History rows, the help window.
      **Result:**
- [ ] **Long run with Narrator on** (300+ files): in Task Manager, Details, note FolderToPaper's "Memory (private working
      set)" at the start and at the end. More than about 50 MB extra means the screen reader is holding memory (see
      docs/KNOWN-ISSUES.md, "Memory while a program reads the screen"); write the numbers here.
      **Result:**
- [ ] **Text size** Windows 150 % and 200 % plus the app's Extra large, at 1366 x 768: nothing cut off; the window scrolls.
      **Result:**
- [ ] **High contrast** (Settings > Accessibility > Contrast themes > Aquatic or Desert): all text readable, icons next
      to their words visible, focus visible (see docs/KNOWN-ISSUES.md: the app keeps its own colours).
      **Result:**
- [ ] **Theme** "Same as Windows": change Windows app mode while FolderToPaper is open: it follows at once. Start it twice: one window comes to the front.
      **Result:**

## 7. Large real folders, network shares and OneDrive
- [ ] **500+ real files** in one folder: listed within a few seconds; scrolling smooth; Select all, Select none and Sort answer at once.
      **Result:**
- [ ] **Network share** (`\\server\share\folder`): the list appears, the window never freezes; if the network drops, a plain message.
      Documents on a network drive printed (also Office files), and once with the drive unplugged mid-run.
      **Result:**
- [ ] **OneDrive** with Files On-Demand: files that are only in the cloud show "Not on this PC yet (OneDrive)", unticked,
      and are NOT downloaded by listing; "Always keep on this device" files list and print normally.
      **Result:**
- [ ] **History after a week** of use: opens quickly, newest first, Open report works, a deleted report shows "The report file is no longer there."
      **Result:**
- [ ] **"Already printed"**: print 10 files, list the folder again: "10 of these files were already printed (last on ...)"; Untick them; change one file and list again: 9.
      **Result:**
- [ ] **Damaged settings.** Delete half of %APPDATA%\FolderToPaper\presets.json in Notepad: next start says your saved
      settings could not be read and keeps a copy; make presets.json read-only and save a setting: one plain message.
      **Result:**
