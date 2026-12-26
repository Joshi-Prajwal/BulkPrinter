# Architecture

## Principles
Small, native, boring. Core logic has no UI and no Windows printing code, so it can be unit-tested. Everything that touches Windows (printers, spooler, registry, dialogs) sits behind a small interface with a fake for tests.

## Folder structure (create exactly this)

```
FolderToPaper/
  CLAUDE.md
  README.md
  THIRD-PARTY-NOTICES.md
  FolderToPaper.sln
  global.json                 pins the .NET 10 SDK
  Directory.Build.props       nullable on, warnings as errors, shared version
  .editorconfig
  .gitignore
  docs/                       PRODUCT, ARCHITECTURE, UX, TEST_PLAN, DECISIONS, STATUS
  prompts/                    build steps
  branding/                   icon pack: app icon (ico, png, mono), SVG masters, UI icons (Icons.xaml + svg),
                              empty-state pictures, tiles, contact sheet; tools/build_assets.py regenerates it
  src/
    FolderToPaper.Core/         models, job queue, state machine, settings, history. No UI, no Windows printing.
    FolderToPaper.Pdf/          PDF page count, page sizes, validation, PDFium wrapper
    FolderToPaper.Printing/     printer catalog, capabilities, print engine, spooler monitor (Windows only)
    FolderToPaper.Convert/      Word, Excel, PowerPoint -> temporary PDF with the user's own Office (late-bound COM, step 08)
    FolderToPaper.App/          WPF app: Views, ViewModels, Themes, Assets (app icon, empty-state pictures),
                              Resources/Icons.xaml (copy of branding/ui-icons/Icons.xaml), App.xaml
  tests/
    FolderToPaper.Core.Tests/
    FolderToPaper.Pdf.Tests/
    FolderToPaper.Printing.Tests/   includes tests that print to "Microsoft Print to PDF" as a file
    FolderToPaper.App.Tests/        WPF-side tests (branding files now; view models from step 05)
    FolderToPaper.Convert.Tests/    Office rules with fakes; Category=Office uses the real Office (run-tests.ps1 -Office)
    fixtures/                     generated test PDFs (script creates them, not committed if large)
  installer/
    assets/                   icon and wizard pictures for step 09 (see installer/assets/README.md)
    wix/                      MSI definition
    setup-exe/                EXE setup definition
    build.ps1                 builds MSI, EXE, portable ZIP into artifacts/
  tools/
    make-fixtures.ps1         creates test PDFs (5, 20, 1 pages; A4, A3, Letter; damaged; encrypted)
    collect-diagnostics.ps1   zips logs and system info for bug reports
  artifacts/                  build output (git-ignored)
```

Dependencies point one way: App -> Printing, Convert, Pdf, Core. Printing -> Pdf -> Core (the print engine draws pages with PDFium; pictures are decoded in Printing with WPF imaging). Convert -> Core. Pdf -> Core. Core depends on nothing of ours.

## Key types (names are suggestions; keep them small)

Core:
- `PrintJobItem`: path, name, pages, paper size (mm), status, error text.
- `PrintOptions`: printer name, copies, duplex (None, LongEdge, ShortEdge), colour (Colour, BlackAndWhite), paper mode (MatchEachFile, Fixed(name)), orientation (Auto, Portrait, Landscape).
- `RunState` machine: Idle, Checking, Ready, Running, Paused, Stopping, Finished.
- `JobRunner`: runs items strictly one at a time, reports progress through events, honours pause/stop, writes the journal after each item.
- `Journal` (JSON lines): crash-safe record of run id, items, status per item.
- `SettingsStore`, `HistoryStore`, `Presets`: files in %APPDATA%\FolderToPaper, written atomically (write temp file, then replace).

Pdf:
- `IPdfInspector`: `Inspect(path)` returns pages, page sizes, encrypted flag, damaged flag. Must never throw to the UI; returns a result object.

Printing:
- `IPrinterCatalog`: list installed printers, default printer, status (Ready, Offline, Error), and `GetCapabilities(printer)`: duplex yes/no, colour yes/no, paper sizes (name and mm), trays, max copies.
- `IPrintEngine`: `PrintAsync(item, options, cancellationToken)` returns Sent, Failed(reason), or Unknown.
- `ISpoolerMonitor`: after sending, watch the Windows print queue for that job and report Printed, Stuck or Error.
- Fakes: `FakePrinterCatalog`, `FakePrintEngine`, `FakeSpoolerMonitor` for tests.

## Print engine (built and proven in step 03)

Dependencies: Printing -> Pdf -> Core (the engine draws pages with PDFium). Still one-way, no cycles.

- Core (pure, unit-tested): `IPrintEngine.PrintFileAsync(PrintRequest, IProgress<PrintProgress>, CancellationToken)` returns
  `PrintFileResult` (Outcome NotSent / Sent / Unknown, ErrorCode, plain message, pages sent, scaled pages, paper changes,
  jobs, document name, submitted time, timings, adjustments). Helpers: `PaperMatcher` (3 mm, either orientation, exact
  beats near, printer order breaks ties), `PagePlacement` (device pixels; centred on the sheet; respects hardware
  margins; Fit only shrinks; turns a page 90 degrees if the driver gave the other orientation), `PrintPlanner`
  (validates copies, uses OptionRules so unsupported options are never sent, picks paper per page, decides driver copies
  or repeated copies, inserts a blank side between repeated duplex copies of odd-length files, can split paper runs).
  `FakePrintEngine` (scripted results, records requests, optional delay) for step 04.
- Pdf: `PdfFile` opens read-only (same .NET-stream loader as the inspector), renders a page straight to a device
  context (`FPDF_RenderPage` with FPDF_PRINTING and FPDF_ANNOT, plus FPDF_GRAYSCALE for black and white) or to a
  bitmap. One process-wide PDFium lock, taken per call, so inspection can run between pages.
- Printing: `WindowsPrintEngine`
  1. Checks, with no driver call: copies 1-999, printer name not empty and installed (never the default printer by
     accident), printer not offline, file opens, every page has paper (or "fit to default paper" was chosen).
  2. `PrintDocument` + `StandardPrintController` (no dialog, no progress window), `DocumentName` = file name.
     Copies, collate, duplex and colour set on `PrinterSettings`/`PageSettings`; per page, `QueryPageSettings` sets the
     paper and orientation; `PrintPage` gets the HDC, reads GetDeviceCaps (physical size, offset, printable area,
     DPI), places the page and renders it.
  3. Runs on its own background STA thread. Checks cancellation before every page (cancel = AbortDoc).
  4. Every exception becomes a result.
  5. Test mode only: `OutputFile` -> `PrintToFile = true` and `PrintFileName = full path` (DOCINFO.lpszOutput).
     With Microsoft Print to PDF this writes the file with no "Save as" dialog (verified).
- Outcome rules: NotSent only if no spooler job started (all checks above fail before StartDoc). Sent only after
  EndDoc returned without error. Anything wrong after the job started (exception, render failure, cancel) is Unknown,
  with the message "We are not sure whether this file printed. Check the printer before printing it again." and must
  never be retried automatically. Sent is not Printed: confirming with the queue is step 07.
- Render mode: DirectToPrinter by default; Bitmap300 (300 DPI picture of each page) is the compatibility mode a
  printer setting can switch to later (step 06). Evidence in docs/DECISIONS.md.
- Dev tool (`tools/FolderToPaper.Tools`): `print-one` (Microsoft Print to PDF with --out only, unless --confirm-real),
  `roundtrip`, `render-compare`, `soak`, `compare`, `render-png`. Spooler tests: `tools\run-tests.ps1 -Spooler`.

## Job runner (built in step 04)

All in Core, tested with fakes. `JobRunner.RunAsync(RunPlan, IProgress<RunProgress>, ct)`.

- `RunPlan.FromTicked(items, RunSettings)`: only the TICKED items, in the order shown, plus a `RunFile` snapshot of
  each (path, name, size, modified time, pages) and a `RunSettings` record (printer, copies, collate, duplex, colour,
  paper mode, fixed paper, scaling, missing-paper action, render mode, copies mode). Records cannot change, and the
  list of files is copied, so ticking, unticking or changing settings on screen never affects a run in progress.
- Strictly one file at a time: the next file goes to the engine only after the previous result is back (tested with a
  counter in the fake engine: never more than 1). Before each file `IPrinterQueueGate.WaitUntilReadyAsync`, after each
  Sent file `IPrinterQueueGate.ConfirmAsync`, which returns a `QueueWaitResult`. The app uses `QueueWatchGate` (see
  "Queue wait" below); `OpenQueueGate` lets everything through (tests). Dev tools use `PrintToFileGate` (the queue wait,
  then waits until the output PDF is written).
- States: Idle, Running, Pausing, Paused, Stopping, Finished (End = Completed, Stopped or Interrupted). Starting while a
  run is active returns the active run and starts nothing.
- Controls: `Pause()` finishes the current file, then waits (Pausing -> Paused). `Resume(decision)`: Continue,
  PrintAgain (only after "Check the printer"), Stop. `StopAfterThisFile()` (the normal stop) finishes the current file,
  then ends; the rest stay Waiting and ticked. `StopNow()` cancels the current file; if it had started printing the
  engine says Unknown and the file shows "Check the printer". Waiting uses a TaskCompletionSource: no polling.
- Before each file: the file must still exist (else Failed "This file was moved or deleted."); if its size or
  modified time changed (2 s tolerance) it is inspected again and the new page count and paper are used.
- Statuses used: Waiting, Printing, Sent, Failed, Check the printer, Cannot open this file, Needs a password.
  "Printed" is reserved for step 07. Sent files are unticked at once.
- Progress: files done and total, current file, page progress from the engine, elapsed time, and time left
  ("about 12 minutes left", never seconds) shown only after 5 files, from the average of the last 10 files.
- Keep awake: `IPowerRequest` is held while the run prints and released while paused and at the end in every case
  (finally block). Windows: `WindowsPowerRequest` = SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED) on a
  small dedicated thread (the flag belongs to a thread); never ES_DISPLAY_REQUIRED.
- Single instance: `SingleInstance` = named mutex `Global\FolderToPaper.<hash of DOMAIN\user>`, held open (not owned),
  so one copy per Windows user across all sessions. A second copy wakes the first and exits.
- Storage problems never stop printing: a failed journal or history write is logged and the user is told once per
  run through the `Warning` event (`RunWarning`, plain words).

### What the runner does with each result

| Result from the engine | File status | Run |
|---|---|---|
| Sent | Sent, unticked | Next file (after `ConfirmAsync`) |
| NotSent, CannotOpenFile | Cannot open this file | Next file |
| NotSent, NeedsPassword | Needs a password | Next file |
| NotSent, PaperNotAvailable, RenderFailed, InvalidOptions (or any other file problem) | Failed, with the plain message | Next file |
| NotSent, FileBusy (locked by another program) | Waiting while retrying | Same file tried 2 more times, 3 s apart (safe: nothing was sent); then Failed "This file is open in another program..." and next file |
| NotSent, PrinterNotFound or PrinterUnavailable | stays Waiting | Pause, reason PrinterNotAvailable: "The printer is not responding. Check that it is on and has paper, then press Continue." Continue = the same file again (nothing was sent). Stop = end |
| NotSent, Cancelled (Stop now before the job started) | stays Waiting | End (Stopped) |
| Unknown (error after the job started, or Stop now mid-file) | Check the printer | Pause, reason CheckThePrinter. Continue = next file (this one is NOT printed again), PrintAgain = this file once more (only on the user's choice), Stop = end. After Stop now: no pause, end |
| The engine throws (must not happen) | Check the printer | Same as Unknown |
| File missing before printing | Failed, "This file was moved or deleted." | Next file, engine not called |
| File changed before printing | inspected again: new pages and paper, or Cannot open / Needs a password | Prints with the new values, or next file |
| Anything else goes wrong in the runner itself | (unchanged) | End = Interrupted, warning shown, journal kept for recovery |

### Journal: %APPDATA%\FolderToPaper\journal.jsonl

One JSON object per line (camelCase, enums as names), opened with FileOptions.WriteThrough and flushed to the disk
(FlushFileBuffers) after every line. A RunStarted line starts a new file; any older journal becomes journal.last.jsonl.

```
{"type":"RunStarted","time":"...","runId":"20261112-024146-514e68","printer":"...","settings":{...},"items":[{"index":0,"path":"...","name":"...","size":1234,"modifiedUtc":"...","pages":5}, ...]}
{"type":"ItemStarting","time":"...","index":0,"path":"..."}     <- on disk BEFORE the engine is called (tested)
{"type":"ItemResult","time":"...","index":0,"outcome":"Sent","errorCode":"None"}
{"type":"RunPaused","time":"...","reason":"CheckThePrinter"}
{"type":"RunResumed","time":"..."}
{"type":"RunFinished","time":"...","state":"Completed"}
```

After a Completed or Stopped run: RunFinished, one line in history.jsonl, then journal.jsonl becomes journal.last.jsonl.
After an Interrupted run nothing is added, so the next start offers recovery. Reading never throws: damaged lines
(for example a line cut off by a power cut) are skipped and the lines before them still count.

### Recovery

`RecoveryService.Inspect()` returns null when there is no journal, no readable RunStarted, or a RunFinished. Otherwise
a `RecoveryReport`; the last journal line about each file decides:

| Last line about the file | Recovered as |
|---|---|
| ItemResult Sent | Sent |
| ItemStarting with no result after it, or ItemResult Unknown | Unknown: "Check the printer", never printed again by itself |
| ItemResult NotSent, or nothing | Waiting (nothing of it was sent, so printing it is safe) |

The report has the words for the step 05 screen: "FolderToPaper closed while printing. 37 files were sent. 1 file needs
checking. 462 files are waiting." and the choices "Continue with the 462 files" (`ResumePlan()`: the Waiting files
only, in the old order, with the old settings), "Start over" (`Discard()` puts the journal aside) and "Close" (nothing
changes; offered again next start).

### History: %APPDATA%\FolderToPaper\history.jsonl

One line per Completed or Stopped run: run id, start and end time (UTC), printer, end, files total, counts per status,
the names (not paths) of up to 50 files that did not end as Sent, and how many there were. Appended with write-through.
Past 5 MB the file becomes history.1.jsonl (one old file kept).

## Saved settings per printer (built in step 06)

`PresetStore` (Core) keeps `%APPDATA%\FolderToPaper\presets.json` (or under FOLDERTOPAPER_DATA_DIR):

```json
{ "schemaVersion": 1, "migratedOldOptions": true,
  "printers": [ { "printer": "Canon office", "default": "Invoices",
                  "lastUsed": { "copies": 1, "duplex": "None", "colour": "Colour", "scaling": "FitToPrintableArea", "render": "DirectToPrinter" },
                  "settings": [ { "name": "Invoices", "choices": { "copies": 2, "duplex": "LongEdge", "colour": "BlackAndWhite",
                                  "scaling": "FitToPrintableArea", "render": "DirectToPrinter" } } ] } ] }
```

- `PrintChoices` = copies, duplex, colour, fixed paper (null = Match each file), scaling, render (Bitmap300 =
  Compatibility mode), PDF output folder (Microsoft Print to PDF). `SavedSetting` = name + choices.
- Printer names match exactly, ignoring case. Printers not installed are kept (never deleted, never shown).
- Every change saves at once: write presets.json.tmp, flush to disk, `File.Replace` (old file -> presets.bak.json).
  Save errors: logged, told once (`Problem` event), the settings stay in memory.
- Load: an unreadable file, a missing or newer schema version -> renamed to presets.bad-<time>.json, empty store,
  `LoadWarning` shown once. Invalid single entries are dropped (logged). Unknown fields are kept.
- `SavedSettingNames` (1-40 characters, no control characters, unique per printer ignoring case, at most 50),
  `PresetValidation` (copies 1-999, defined enums, paper name, absolute local folder), `SavedSettingCheck.Apply`
  (B3: corrects against `PrinterCapabilities` with one plain message per change).
- Import (`PlanImport` / `ApplyImport`): 1 MB, 500 entries, strict JSON (depth 16, enums as words), summary before any
  change, duplicates Keep both / Replace / Skip. Export: readable JSON of saved settings and defaults.
- `PrintViewModel`: on printer change applies default -> last used -> factory, through `SavedSettingCheck`; every
  option change marks "(changed)" (against the applied options) and stores the printer's last used options.
- `RunPlan.SavedSettingName`; journal RunStarted `savedSetting`; history `savedSetting` + `settings` (snapshot).

## Printed, reports, history and the printed-files index (built in step 07)

- `JobRunner.AfterSentAsync`: `QueueWaitKind.LeftQueueNormally` -> status Printed, journal `ItemConfirmed`
  (with `pagesPrinted` / `totalPages` when the queue showed them), entry in `IPrintedFiles`. `CouldNotRead` -> stays
  Sent, one `RunWarning` per run. `NotChecked` (no queue check, tools) -> stays Sent, no note. Cancelled -> Failed;
  TimedOut -> Check the printer; stopped while the printer needs attention -> stays Sent. Page counts are kept on the
  item and in the journal as information only and never decide anything.
- Recovery: `ItemConfirmed` -> `RecoveredStatus.Printed`; a Sent result without it -> `RecoveredStatus.Sent`. Both are
  never printed again and are carried into the resumed run (journal `carried`, history, report).
- `RunReportData.From(plan, summary)` (carried-over rows first, then the run in order) and `RunReportWriter.Write`:
  `AppPaths.ReportsFolder` = Documents\FolderToPaper Reports, or `<FOLDERTOPAPER_DATA_DIR>\Reports`. Files are created
  with `FileMode.CreateNew` (never overwrite). CSV: UTF-8 with BOM, CRLF, RFC 4180 quoting; a cell starting with `=`,
  `+`, `-`, `@`, tab or CR gets a leading apostrophe. HTML: one file, no scripts, no links, no fonts, a
  Content-Security-Policy `default-src 'none'`, the five HTML special characters escaped. Any failure returns null,
  is logged and gives one warning; the run result is unchanged. The runner calls the writer through
  `JobRunnerOptions.WriteReport` before it appends the history line, so `RunSummary.ReportPath` is in history.jsonl.
- `HistoryViewModel` reads history.jsonl in the background (bad lines skipped), newest 500.
- `PrintedFilesIndex`: printed-files.jsonl (append only, one line per Printed file: path, size, modified UTC, printed
  UTC); match = path (ignoring case) + size + modified time to the second; more than 50,000 lines -> rewritten
  atomically with the newest 40,000. `FilesViewModel.CheckPrintedBefore` runs after each listing in the background.
- `IShell` (`WindowsShell`): opens only a .html/.csv file inside the reports folder (shell open) and the folder
  (explorer.exe with the path as one argument); never anything named inside a report.

## Mixed paper sizes
- Read each PDF's page sizes in mm.
- Match to the printer's paper list with a tolerance of about 3 mm, in either orientation.
- Default mode "Match each file": the file prints on its own size. If the printer does not have it, the Check screen shows a warning on that file, and the user can choose "Fit to the paper I pick" or skip.
- Never silently scale a document.

## Sending 500 jobs safely
Never queue all jobs at once. Send one file, wait until its job has LEFT the Windows queue (queue wait, step 05), then
send the next. This keeps the Windows print queue small and stops one stuck job from burying the rest.

## Queue wait (built in step 05)

`QueueWatchGate : IPrinterQueueGate` (Core, pure logic) reads the queue through `IPrintQueueReader`; Windows:
`WindowsPrintQueueReader` (Printing) = OpenPrinter with default access + EnumJobs level 1. Read only: FolderToPaper never
pauses, changes or deletes any queue job.

- Our job only: same document name as the engine gave it (the file name), same Windows user, submitted at or after the
  time the engine started the job (5 s clock slack). Other users' and other programs' jobs are never counted. A file
  sent as several jobs (mixed paper) is waited for until all of them have left.
- Reads about every 500 ms with `Task.Delay` (no busy loop). A job that left before the first read is fine.
- Job states Error, Offline, PaperOut, UserIntervention, Blocked (BLOCKED_DEVQ), Paused: the gate reports a plain reason
  ("Out of paper", "Offline", ...) and keeps waiting; the runner shows "<printer> needs attention: <reason>. Fix it and
  printing will carry on by itself." with only a Stop button (state Paused, reason PrinterNeedsAttention) and goes on by
  itself when the state clears. The file stays Sent (it was sent).
- A job that disappears after it was seen Deleting/Deleted: CancelledInWindows. The file becomes Failed ("This print job
  was cancelled in Windows. Some pages may have printed.") and the run pauses: Continue with the next file / Stop.
- A job that leaves normally, or stays in the queue marked Complete/Printed ("Keep printed documents"): LeftQueueNormally.
- 30 minutes without leaving: TimedOut -> "Check the printer" (never retried by itself; Continue / Print again / Stop).
- Stop now, or Stop while the printer needs attention, cancels the wait at once (the file stays Sent).
- 10 failed queue reads in a row: NotChecked (logged); the run goes on.
- Every result is written to the journal (`QueueResult` with `queue` = LeftQueueNormally, CancelledInWindows,
  NeedsAttention, TimedOut or NotChecked; `QueueAttention` / `QueueCleared` lines while it waits). Step 05 keeps the
  status "Sent"; step 07 will use LeftQueueNormally to show "Printed".
- After a crash, a file whose queue result was CancelledInWindows or TimedOut counts as "needs checking".

Demo mode (`FOLDERTOPAPER_FAKE_PRINTERS=1`) uses `DemoPrintEngine` and `DemoQueueGate` (App) with the pretend printers:
nothing is printed; file names containing "unknown", "paperout" or "cancelled" show those pauses (used for screenshots).

## Recovery screen and carried-over files (step 05)

At start the app asks `RecoveryService.Inspect()`; an interrupted run shows the recovery screen before anything else.
Continue rebuilds the list from the journal (paths, run order), reads every file again (a changed or vanished file shows
its real status), sets Sent files to Sent and the doubtful file to "Check the printer" (both unticked), loads the old
run's settings and waits for the normal Print confirmation. The next `RunPlan` gets the Sent and doubtful files as
`CarriedOver`: they are written in the new RunStarted line (`carried`) and counted in the final history line, so the
history covers the whole job, and a second crash still knows them. Start over moves the journal to journal.last.jsonl.

## Pictures and Office files (step 08)

Which files: `FileKinds` (Core) decides by extension. PDF always; pictures (.jpg .jpeg .png .bmp .gif .tif .tiff) and
Office files (.doc .docx .xls .xlsx .ppt .pptx) only when their step 1 tick box is on (`FileTypes`, saved as
`IncludePictures` / `IncludeOffice`). `FolderScanner.Find(..., types)` keeps all its old rules. `PrintJobItem.Kind`
comes from the extension, so every list, journal item, report row and recovery item knows its kind without storing it.

Listing: `FileInspector` (Printing) sends each file to its reader: PDFs to PDFium as before; pictures to
`PictureInspector` (one STA thread of its own, 10 s per file, header only: frames, size limit, damaged); Office files
are only checked to exist and not be empty (pages "?" until printing).

Printing, one path for all: `WindowsPrintEngine` opens an `IPrintSource`: `PdfSource` (PDFium, the step 03 drawing
code moved unchanged) or `PictureSource`. Copies, sides, colour, paper, the queue wait, the journal and Printed are the
same for both. Pictures: the plan uses the printer's default paper ("Match each file") or the chosen paper with each page
turned to the picture's shape (`PrintPlanner` with a fixed paper); placement is `PagePlacement.Place(..., enlarge: true)`
for "Fit to page" (PDF placement is unchanged and never enlarges) and the shrink-only rule for "Actual size" (the
picture's DPI, 96 if none). `PictureFile` (WIC through WPF imaging): opens read-only, refuses content that is not JPEG,
PNG, BMP, GIF or TIFF whatever the name says, refuses a frame over 250 megapixels from the header alone, checks a JPEG,
PNG or BMP is not cut off (`PictureIntegrity`: WIC decodes a cut-off JPEG without an error), applies EXIF orientation,
puts transparency on white, decodes through the WIC scaler at no more than 300 DPI of the printed size. The first page is
decoded before the print job starts (a bad picture fails with nothing sent); one page is in memory at a time; memory
is collected after each picture file.

Office files, in the job runner (`JobRunnerOptions.Office`, an `IOfficeConverter`):
1. journal `ItemStarting`; the row shows Printing with "Preparing..." (`PrintJobItem.Detail`);
2. `ConvertAsync(original, %TEMP%\FolderToPaper\convert\bp-<guid>.pdf)`; problems end the file without printing
   (Needs a password, Cannot open this file, Failed "Office took too long", Failed "needs Microsoft Office"); Stop now
   makes it Waiting; "Word is open" (opened during the run) pauses the run (`PauseReason.OfficeOpen`);
3. the temporary PDF is read with the normal inspector: the row gets its real pages and paper;
4. journal `ItemPrinting`, then the normal engine call with the temporary PDF, the original name as the queue's
   document name, and `FitToDefaultPaper` when the printer lacks a page's paper (PowerPoint slides are 339 x 190 mm);
5. the temporary PDF is deleted when the file is finished; left-overs are removed at start and exit (`OfficeTemp`).
At the end of every run the runner calls `EndSession()`: our Office programs quit.

`OfficeConverter` (Convert): late-bound COM (`dynamic`, no interop assemblies, no package). Never attaches to the user's
Office: if Word/Excel/PowerPoint is running (and not ours) the file is `OfficeOpen`; our instance is identified as the one
new process after `Activator.CreateInstance` (anything else is let go without quitting it). Settings before any file:
hidden, no alerts, `AutomationSecurity = msoAutomationSecurityForceDisable`, no link updates (Excel also no events).
Files open read-only, not added to recent files, with a fixed wrong password so a protected file fails at once instead of
asking (an encrypted .docx/.xlsx/.pptx is found before opening: an OLE file with an EncryptionInfo stream). Word and
PowerPoint export PDF with standard settings; Excel exports the whole workbook as it would print (each sheet's page setup
and print areas). One file at a time on one STA thread; 120 s per file; on timeout or Stop now only our Office process is
killed (by its id), and a stuck thread is replaced. Our Office processes are put in a kill-on-close job object, so
Windows ends them if FolderToPaper is killed (tested). Not handled (as Office prints by default): hidden sheets are not
printed, very wide sheets print across several pages as Excel's page setup says, comments and speaker notes are not
printed, documents that need a write password or show their own dialogs time out after 120 s.

Journal format 2 (`RunStarted.format = 2`): `ItemStarting` means only "taken" (an Office file may be preparing);
`ItemPrinting` is written and flushed immediately before the engine call (for PDFs and pictures right after
ItemStarting). Recovery: ItemStarting without ItemPrinting is Waiting (nothing was sent); ItemPrinting without a result is
Unknown ("Check the printer"). Older journals (no format) keep their meaning: ItemStarting is Unknown.

Demo and tests: `FOLDERTOPAPER_FAKE_OFFICE=none` (no Office) or `present` (`DemoOfficeConverter`: writes small A4 PDFs,
"password"/"broken"/"slow" in a name for the problems); `FOLDERTOPAPER_FAKE_OFFICE_OPEN=Word` pretends Word is open.

## Hardening (step 10)

**PDF reader worker.** Listing reads PDFs in `FolderToPaper.PdfWorker.exe` (next to FolderToPaper.exe, self-contained like it):
one JSON request per line on its standard input (`{"path":...}`), one answer per line on its standard output (problem,
pages, page sizes in mm). `IsolatedPdfInspector` keeps up to 2 workers, gives each file 10 s, and on a timeout or a crash
kills only that worker: the file is "Cannot open this file" ("This file took too long to open...") and the next file gets
a fresh worker. Workers are in the kill-on-close job (`KillOnCloseJob`, Core, shared with Office), so they never outlive
FolderToPaper. The worker writes no log and no file. Printing still draws with PDFium inside FolderToPaper: a file that
passed the worker but hangs while rendering would stop the run at that file (docs/KNOWN-ISSUES.md). Why: the step 10
corpus of 2,054 damaged PDFs found files that keep PDFium busy for good; in-process, one of them held PDFium's lock and
stopped the rest of the scan.

**Crash handling.** `App.Fatal` handles unhandled exceptions on the screen thread, any background thread, and unobserved
tasks: the stack trace goes to the log, the run is halted at once (`JobRunner.Halt`: no new file, no more journal lines, so
the journal keeps no RunFinished and the next start offers recovery; a file already in the engine recovers as "Check the
printer"), the journal file is closed, the keep-awake request released, the message "FolderToPaper hit a problem and needs
to close. Your printing record is safe. Open it again to continue." shown, and the process exits with code 3. Test hook:
`FOLDERTOPAPER_INJECT_CRASH=ui:N|thread:N|task:N` (throws after N files; nothing without it). The app also refuses Windows
or an installer asking it to close while it prints (`SessionEnding`).

**Paths.** Native DLLs load only from the app folder and System32 (`DefaultDllImportSearchPaths`, all assemblies). A file
whose name is a device name ("CON.pdf") is opened through its `\\?\` path (`SafePath.ForOpen`), and no output gets a
device name. OneDrive files that are not on this PC ("recall on data access") are never read; they show "Not on this PC
yet (OneDrive)", unticked. "Open report" opens only .html/.csv inside the reports folder; "Open folder" opens only a
folder (a file of that name is refused).

**Temporary files.** Only under `%TEMP%\FolderToPaper`: `convert\bp-<guid>.pdf` (Office files while they print; deleted after
each file, and at start and exit), `selftest-<guid>.pdf` (deleted at once). Nothing else is written there by the app.

**What is logged** (`logs\app.log`, plain text, 1 MB per file, the newest 3 files kept: app.log, app.1.log, app.2.log):
start and close, version, data folder kind (normal, FOLDERTOPAPER_DATA_DIR, portable), theme, high contrast on, Office found,
printers found and their capability reads (printer names), each run's start and end (run id, number of files, printer,
counts), report file names, listing totals and times, files that could not be read and why (the file name appears in
some of these lines), Office conversions (time and outcome, no names), queue waits, every unexpected exception with its
stack trace (Windows' or Office's own text can contain a file or folder path), the self-test result, measured UI stalls
when FOLDERTOPAPER_MEASURE_UI=1. Never the contents of a document, never a password, never anything sent anywhere.

## Threads
- UI thread only draws.
- Folder scanning and PDF inspection run in the background with limited parallelism (about 3), reporting progress.
- Printing runs on one dedicated worker, one job at a time.
- Every long operation takes a CancellationToken.

## Storage
- `%APPDATA%\FolderToPaper\settings.json`, `presets.json`, `history.jsonl`, `journal.jsonl`, `logs\app.log` (rotating, size-limited).
- `FOLDERTOPAPER_DATA_DIR`: when this environment variable is set, ALL app data (settings, journal, history, logs) goes to
  that folder instead (`AppPaths.DataFolder`). UI test scripts and tools use it so they never touch the real
  %APPDATA%\FolderToPaper. The tools use it too when set; otherwise they write to %TEMP%\FolderToPaper.
- Microsoft Print to PDF output: "Documents\FolderToPaper PDFs" by default (settings `PdfOutputFolder`), each file saved as
  `<original name>.pdf`, never overwriting (" (2)", " (3)", ...; `PdfOutputNames`).
- Temp files in `%TEMP%\FolderToPaper\` and removed on exit and on next start. Office files become
  `%TEMP%\FolderToPaper\convert\bp-<guid>.pdf` while they print (deleted after each file, at start and at exit).
- Nothing is written inside the install folder.

## Robustness
- PDFs are untrusted input. Open them read-only. Catch every exception around PDFium. If PDFium crashes the process, the journal lets the next start recover. (Later option: run PDF work in a helper process.)
- Long paths and Unicode file names must work.
- Single instance: starting a second copy brings the first to the front.
- Closing the window ends the process. No tray, no service.

## Logging
Plain text log with time, level, message. Log file names only if the user allows; never log document contents. `tools/collect-diagnostics.ps1` zips the log for bug reports.

## Theme
`Themes/Light.xaml` and `Themes/Dark.xaml` define every colour and size as named resources. The app follows the Windows setting (registry value `AppsUseLightTheme` under `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize`) and reacts when the user changes it. A manual override (System, Light, Dark) lives in Settings.

## Packaging (step 09)
`tools\build-release.ps1` (see docs/RELEASE.md) builds everything into `dist\` (git-ignored).
- Publish: `dotnet publish src\FolderToPaper.App -c Release -r win-x64 --self-contained -p:PublishReadyToRun=true`, no
  .pdb, no trimming, no single file (WPF). 249 files, about 141 MB; nothing else needed on the PC (the .NET 10 runtime
  and WPF are inside; pdfium.dll uses only Windows' own DLLs; the runtime's native files use the Universal C runtime,
  part of Windows 10). ReadyToRun: measured about 0.1 s faster start for +1 MB.
- MSI (`installer\wix`, WiX Toolset 5.0.2 SDK project): per machine, `Program Files\FolderToPaper`, `licenses\` with every
  licence text, `THIRD-PARTY-NOTICES.md`, Start menu and desktop shortcuts "FolderToPaper" with the icon. Version from
  `Directory.Build.props`, Manufacturer from `installer\branding.props`, the fixed UpgradeCode from
  `installer\upgrade-codes.props`. MajorUpgrade (newer replaces older, same version reinstalls, older refused with "A
  newer version of FolderToPaper is already installed."). Launch conditions: 64-bit, Windows build 14393 or newer (read from
  the registry). Restart Manager asks a running FolderToPaper to close (MSIRMSHUTDOWN=0, never forced); the app refuses a
  close request while it is printing (Application.SessionEnding). UI: one welcome page with Install, progress, Finish
  with "Start FolderToPaper" (WixShellExec, not elevated); Repair/Remove pages from WixUI. Compression "high".
- Setup EXE (`installer\setup-exe`): a WiX Burn bundle that contains the same MSI (no second installer technology), our
  copy of WiX's HyperlinkLarge theme without the licence controls, Install/Close, progress, Finish with "Start
  FolderToPaper". Burn hides the MSI's own Add/Remove entry, so an EXE install shows one entry (the bundle), whose Uninstall
  removes the MSI; an MSI install shows the MSI's entry.
- Portable ZIP: the publish folder plus `portable.txt`, `README.txt`, the notices and `licenses\`. The marker makes
  `AppPaths` keep all data in `Data\` next to the exe (settings, saved settings, journal, history, logs, reports, the
  Microsoft Print to PDF output). `FOLDERTOPAPER_DATA_DIR` still wins over the marker.
- `FolderToPaper.exe --selftest`: no window, no lock, no settings touched; PDFium draws a built-in page, printers are
  listed (names), the data folder is written and cleaned, Office is detected; result in `logs\selftest.json`, exit code
  0 when all is well (1 PDF, 2 data folder, 3 printers, 9 unexpected).
- Checks without installing: `installer\tests\Verify-Release.ps1` (MSI tables read-only, `msiexec /a` extraction with
  SHA-256 comparison, native imports, Defender scan). Clean-PC tests: `installer\tests\sandbox\` (Windows Sandbox only).
