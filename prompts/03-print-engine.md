# Step 03: Print engine (the most important step)

Read CLAUDE.md and docs/ARCHITECTURE.md (Printing method, Mixed paper sizes).

## Goal
Print one PDF correctly to a chosen printer with the chosen options. Prove it with real output, before building anything on top.

## Do
1. Spike first (small, throwaway code allowed, but record the findings in docs/DECISIONS.md):
   a. Render a PDF page with PDFium straight onto a printer device context via `PrintDocument` (vector output). Check: does it print all pages, in order, at the right size, with correct orientation?
   b. Check that you can print to "Microsoft Print to PDF" as a file without any dialog (set the print-to-file option and file name in code). If this does not work on this PC, find another dialog-free way to capture output for tests and say so.
   c. Check per-file settings reach the driver: copies, duplex, colour or black and white, paper size, orientation. For Microsoft Print to PDF some will not apply; say which, and do not pretend.
   d. Check a file with pages of different sizes (A4 then A3): does each page use its own paper size?
   If (a) is not good enough, try the fallback in the architecture doc and report the quality and memory cost honestly.
2. Implement `IPrintEngine.PrintAsync(item, options, ct)` in `FolderToPaper.Printing`. Rules:
   - One file = one print job with a clear document name (the file name).
   - Paper: "Match each file" picks the printer's paper size nearest to each page (tolerance about 3 mm, either orientation). If none matches, return a clear "paper size not available" result before printing, never print on the wrong size silently.
   - Never modify the PDF. Never leave temp files behind.
   - Timeout and cancellation. If cancelled mid-file, report Unknown, never claim Sent.
   - All errors become friendly results; details go to the log.
3. `FakePrintEngine` for runner tests.
4. Tests: the round trip from docs/TEST_PLAN.md: print the fixtures to Microsoft Print to PDF as files, then read the outputs and check page count, order and page size equal the input (A4/A3/Letter, mixed, landscape). Include the 5, 20 and 1 page files.
5. A tiny developer command-line tool `tools/print-one` (not shipped) that prints one file to a named printer with options, so I can test on my real printers by hand.

## Acceptance
- Show the round-trip test output. Show what did and did not apply on Microsoft Print to PDF.
- NOT TESTED until I run `tools/print-one` on Canon/Konica/HP: add exact commands for me to run to docs/TEST_PLAN.md, with what I should look at on the paper.
- Build and tests pass.

## Report
Update docs/STATUS.md. Commit locally. Stop and wait for my real-printer results before step 04.
