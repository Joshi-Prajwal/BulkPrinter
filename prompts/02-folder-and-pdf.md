# Step 02: Folder and PDF inspection

Read CLAUDE.md, docs/PRODUCT.md and docs/ARCHITECTURE.md (Pdf section, Threads).

## Goal
Choose a folder (or files). Show every PDF with page count, paper size and a clear status, even for 500 files, without freezing the window.

## Do
1. Pick and prove the PDF library for inspection and later printing. Candidates: PDFium through a permissive .NET wrapper (check the licence of the wrapper and of the native binaries), PdfPig (Apache-2.0) for reading only. Make a short spike: open a normal, an encrypted and a damaged PDF; read page count and each page size. Write the choice and the reason in docs/DECISIONS.md and the licence in THIRD-PARTY-NOTICES.md. No GPL/AGPL.
2. `tools/make-fixtures.ps1` (or a small C# test tool; use a permissive PDF-writing library only in tests): generate PDFs of 5, 20 and 1 pages; A4, A3, Letter; landscape; a file with mixed page sizes; a damaged file; an encrypted file; a 0-byte file; a Unicode name; a very long name; a nested folder. Put them in `tests/fixtures/` (git-ignore large output).
3. `IPdfInspector.Inspect(path)` returns pages, page sizes (mm), encrypted, damaged, plus a friendly error code. Never throws. Open read-only. Time limit per file.
4. Folder scanner: choose a folder (WPF folder dialog; use the modern Windows dialog), optional sub-folders, only `.pdf` (case-insensitive), skip hidden/system files and temp files, natural sort (2 before 10), handle long paths and access-denied folders. Run in the background, limited parallel inspection (about 3), report progress, cancellable.
5. Core models: `PrintJobItem`, statuses from docs/PRODUCT.md. Damaged and encrypted files are shown but unticked.
6. UI: the "1 Choose folder" and "2 Check" parts of the main screen from docs/UX.md: file list (virtualised so 5,000 rows stay smooth), tick boxes, select all/none, sort, totals line ("500 files, 4,213 pages, 3 paper sizes, 2 problems"), problems highlighted with word + icon. No printing yet.
7. Remember the last folder.

## Acceptance
- Unit tests for natural sort, scanner (nested, access denied, hidden), inspector against every fixture.
- Report real timings: 500 generated PDFs scanned and inspected; window stays responsive (say how you checked).
- Memory before/after the scan.
- Build and tests pass.

## Report
Update docs/STATUS.md. Commit locally. Stop and wait.
