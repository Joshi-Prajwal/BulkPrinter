# Step 07: Windows print queue check and report

Read CLAUDE.md, docs/PRODUCT.md (Definitions) and docs/ARCHITECTURE.md (Sending 500 jobs safely).

## Goal
Show the truth: Sent means Windows accepted the job; Printed only when the Windows print queue confirms it finished. Keep the queue small and notice stuck jobs.

## Do
1. `ISpoolerMonitor` in Printing: after a file is sent, find its job in the printer's queue (use `System.Printing`; use WMI or the Win32 spooler API only if needed) and watch it until it is gone/finished, or reports an error, paper problem, offline, or is stuck. Never poll fast: use events if available, otherwise a gentle interval; CPU must stay near zero. Return Printed, Stuck(reason), Error(reason), or Unknown (could not find the job).
2. Runner integration: send file N, wait for acceptance, then do not send file N+1 until file N is finished or a safe maximum wait passes (configurable, default generous; choose a sensible default and explain). Never have more than a few jobs waiting in the Windows queue.
3. Compare expected pages with what the queue reports when it exposes a page count; flag a mismatch as a warning, not an error.
4. Map outcomes to the words in docs/PRODUCT.md. "Stuck" pauses the run with a plain message ("The printer is not printing. Check paper, ink and jams, then press Continue.").
5. Virtual printers (PDF, XPS): the job may vanish instantly; treat that as Printed-or-Unknown and say which, do not guess.
6. Report: a printable summary page for the run (files, pages, results, printer, options, start/end time) and CSV export with all columns. Open from the Finished dialog and from History.
7. Tests with `FakeSpoolerMonitor` for every outcome. One integration test against Microsoft Print to PDF if it is reliable on this PC; otherwise mark NOT TESTED and say why.

## Acceptance
Build and tests pass. Show the outcome table you implemented (queue state -> status -> message). List what real printers might do differently, as NOT TESTED items for my manual list.

## Report
Update docs/STATUS.md. Commit locally. Stop and wait.
