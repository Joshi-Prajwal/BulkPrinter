# Step 04: Job queue, stop, history, crash recovery

Read CLAUDE.md, docs/PRODUCT.md (Behaviour rules) and docs/ARCHITECTURE.md (state machine, journal, Threads).

## Goal
Run 500 files one by one, safely, honestly, and recover after a crash.

## Do
1. `JobRunner` in Core: runs ticked items in the order shown, strictly one at a time, using `IPrintEngine`. Events for progress. Run states from the architecture doc. A failure in one file never stops the run. Results: Sent, Failed(reason), Skipped, Check the printer (unknown outcome). Unknown outcomes are never retried automatically.
2. Pause and Continue (stops before the next file), Stop after this file, Stop right now (cancels the current one, marks it "Check the printer").
3. Printer problems: if the engine reports the printer offline or not responding, pause and raise a clear message; Continue retries only that file, once, after the user presses it.
4. After the run: sent files are unticked; "Retry failed" re-ticks only failed ones.
5. Journal: after every file, append one line (run id, file, result, time) and flush. On start, if a run was unfinished, offer: Continue from the next file / Start over / Do nothing. Never reprint sent files unless the user chooses Start over.
6. History: one record per run (printer, options, counts, times) plus per-file results, in `history.jsonl`. Keep the last 100 runs by default; allow clear. CSV export with formula-injection protection (cells starting with = + - @ get a leading apostrophe).
7. Temp cleanup on exit and on start.
8. Tests with `FakePrintEngine`: 500 items with one failure and one that hangs; ordering; no parallelism (assert max concurrency is 1); stop modes; pause/continue; offline printer; crash and resume (kill a child process mid-run); journal corruption (half-written last line); memory does not grow with item count (measure and report).

## Acceptance
- All tests pass; show the 500-item timing with the fake engine and the memory measurement.
- Build and tests pass.

## Report
Update docs/STATUS.md. Commit locally. Stop and wait.
