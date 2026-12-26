# BulkPrinter: project rules (read at the start of every session)

## What it is
BulkPrinter is a Windows 10/11 x64 desktop app. The user chooses a folder; every PDF in it prints one by one, automatically, on a printer installed in Windows. Example: 500 PDFs (5 pages, 20 pages, 1 page and so on); each prints completely, in order. Users are all ages including people over 60 who are not technical. Open source under the MIT licence: github.com/Joshi-Prajwal/BulkPrinter, branch main; push only when the owner asks. Never change the product name (0.10.0 was briefly called FolderToPaper; the owner wanted BulkPrinter back). Never push the owner's old local branch master or its tag v0.9.0-rc1. No telemetry, no network calls, no accounts, no licence keys, English only, no Windows 7. Milestone 1 is PDF only; Word, Excel and pictures come later.

## Stack (fixed)
C# on .NET 10 LTS. WPF with MVVM (CommunityToolkit.Mvvm). Our own light/dark theme dictionaries; no heavy UI libraries. xUnit for tests. PDF handling with PDFium (permissive licence); the exact wrapper is chosen in step 02 and recorded in docs/DECISIONS.md. Installers later: MSI (WiX) plus an EXE setup plus a portable ZIP.

## Non-negotiables
1. Originals are never modified or deleted.
2. One print job at a time, in the order shown on screen.
3. The UI thread is never blocked. Closing the window ends every process of the app (no tray, no service, no auto-start).
4. "Sent" is not "Printed". Show "Printed" only when the Windows print queue confirmed it.
5. Never retry a job automatically if its outcome is unknown.
6. Never print a file twice by accident: sent files are unticked after a run.
7. Plain words in the UI. No exception text, codes or file paths in messages. Every error says what happened and what to do.
8. Only MIT, BSD or Apache-2.0 dependencies. No GPL or AGPL (SumatraPDF is excluded). Record every dependency in THIRD-PARTY-NOTICES.md.
9. Light and fast: about 0% CPU when idle, no polling loops that burn CPU.

## Working rules
- Small steps. Finish one step before the next. Do only what the current message asks.
- Before saying a step is done: `dotnet build -warnaserror` and `dotnet test` pass. Run them and show the result.
- Never claim something was tested if you did not run it. Anything needing a real printer or a person is written as NOT TESTED and added to the manual checklist in docs/TEST_PLAN.md.
- No over-engineering: no plugin systems, no abstractions with one user. Prefer deleting code to adding it.
- At the end of every step add an entry to docs/STATUS.md and commit locally: `git add -A` then `git commit -m "step NN: summary"`. Push only when the owner asks, and only branch main.
- Ask me a question only if a decision truly blocks you and cannot be undone. Otherwise pick the simplest option and note it in docs/DECISIONS.md.

## Folder structure
BulkPrinter/
  CLAUDE.md, THIRD-PARTY-NOTICES.md, BulkPrinter.sln, global.json, Directory.Build.props, .editorconfig, .gitignore
  docs/                 STATUS.md, DECISIONS.md, TEST_PLAN.md (create when first needed)
  src/
    BulkPrinter.Core/       models, job runner, state machine, settings, presets, history, journal, OptionRules. No UI, no Windows printing.
    BulkPrinter.Pdf/        PDF page count, page sizes, validation (PDFium wrapper)
    BulkPrinter.Printing/   printer catalog, capabilities, print engine, spooler monitor (Windows only)
    BulkPrinter.Convert/    later: Word, Excel, pictures
    BulkPrinter.App/        WPF app: Views, ViewModels, Themes, Assets
  tests/
    BulkPrinter.Core.Tests/, BulkPrinter.Pdf.Tests/, BulkPrinter.Printing.Tests/, fixtures/
  installer/            wix/, setup-exe/, build.ps1 (later)
  tools/                run-tests.ps1, BulkPrinter.Tools (developer console tool), make-fixtures, collect-diagnostics (later)
  artifacts/            build output, git-ignored
Dependencies point one way: App -> Printing, Pdf, Core. Printing -> Pdf -> Core (the print engine draws pages with PDFium). Pdf -> Core. Core depends on nothing of ours. Everything that touches Windows (printers, spooler, registry, dialogs) sits behind a small interface with a fake for tests.

## Architecture summary
- Core types: PrintJobItem (path, name, pages, paper size in mm, status, error text); PrintOptions (printer, copies, duplex None/LongEdge/ShortEdge, colour Colour/BlackAndWhite, paper mode MatchEachFile or Fixed(name), orientation Auto/Portrait/Landscape); run states Idle, Checking, Ready, Running, Paused, Stopping, Finished; JobRunner runs ticked items strictly one at a time; Journal (JSON lines, flushed after every file) for crash recovery; settings, presets, history as files in %APPDATA%\BulkPrinter written atomically.
- Interfaces: IPdfInspector (never throws; returns pages, page sizes, encrypted, damaged); IPrinterCatalog; IPrintEngine.PrintAsync(item, options, ct) returns Sent, Failed(reason) or Unknown; ISpoolerMonitor reports Printed, Stuck, Error after sending. Fakes for all of them.
- Printing method (proven in step 03): render each PDF page with PDFium onto the printer device context through PrintDocument/PrinterSettings/PageSettings, with per-file copies, duplex, colour, paper size, orientation; page sizes can change inside one file via QueryPageSettings. Never use the shell "printto" verb or SumatraPDF.
- Mixed paper: read page sizes in mm; match to the printer's paper list with about 3 mm tolerance in either orientation; default "Match each file"; if the printer lacks the size, warn before the run; never scale silently.
- Never queue all jobs at once: send one file, wait until Windows accepted it (later: until the queue shows it finished), then send the next.
- Threads: UI thread only draws; folder scanning and PDF inspection run in the background with limited parallelism (about 3), cancellable; printing runs on one worker; every long operation takes a CancellationToken.
- Storage: %APPDATA%\BulkPrinter\settings.json, presets.json, history.jsonl, journal.jsonl, logs\app.log. Temp files only in %TEMP%\BulkPrinter, cleaned on exit and on start. Nothing written in the install folder.
- PDFs are untrusted input: open read-only, catch every exception around PDFium, support long paths and Unicode names.

## Product behaviour
Status words (use exactly): Waiting, Printing, Sent, Printed, Skipped, Failed, Check the printer, Cannot open this file, Needs a password.
- Damaged or password-protected files are shown, unticked, and never stop a run.
- Printer offline mid-run: pause with "The printer is not responding. Check that it is on and has paper, then press Continue."
- Crash mid-run: on next start offer Continue from the next file / Start over / Do nothing; never reprint sent files without asking.
- Unknown outcome (timeout, forced stop): "Check the printer"; never retried automatically.
- After a run, sent files are unticked; "Retry the problems" re-ticks only failed ones.
- Each file is its own job, so a file never starts on the back of another.

## UX summary
One screen, three steps always visible: 1 Choose folder, 2 Check, 3 Print. One big primary button at a time. Words, not icons alone. Calm light-blue, high contrast. No gimmicks (no zoom button, no sounds). Nothing disappears by itself. Nothing prints until the user presses Print after seeing a summary. Keyboard-only works. Text scaling to 200% works.
- Light: background #F4F8FE, cards #FFFFFF, primary #0B63CE, text #0F1B2D, secondary text #44546A, border #C9D6E8.
- Dark (true black, neutral greys, no blue tint in any background, border or scroll bar): background #000000, surface (cards, panels, list) #0D0D0D, raised (hover, text boxes) #1A1A1A, border #2E2E2E, text #F2F2F2, secondary text #B8B8B8, disabled text #7A7A7A, accent #6AB0FF (black #000000 text on it), selection = accent at 25%.
- Status: success #1E7B3A (dark #5FD38D), warning #8A5A00 (dark #FFC857), error #B3261E (dark #FF7B72). Never colour alone: also a word and an icon. Every text/background pair must have contrast of at least 4.5:1; check it with a script and adjust colours that fail.
- Font Segoe UI; base 16 px, buttons 18 px, title 24 px, follows Windows text scaling. Buttons at least 48 px high, primary button 56 px; corner radius 8 px; 3 px keyboard focus ring; spacing in multiples of 8 px; list rows at least 44 px.
- Wording: sentence case, short, active voice ("Print 498 files", not "Submit"). Same word for the same thing: "Saved settings" (presets), "Print", "Stop", "Folder".

## Performance budget (measure and report, never guess)
Window usable within about 2 seconds of launch; about 0% CPU idle; folder of 500 PDFs listed with page counts within a few seconds without freezing; memory flat during a 500-file run.

## Roadmap (one step at a time, only when I ask)
00-01 bootstrap and printers; 02 choose folder and PDF inspection; 03 print engine (the most important: prove real output first); 04 job queue, stop, history, crash recovery; 05 the real three-step screen; 06 saved settings; 07 Windows print-queue check and report; 08 Word, Excel and pictures; 09 installers (MSI, EXE, portable ZIP); 10 hardening and release checklist.
