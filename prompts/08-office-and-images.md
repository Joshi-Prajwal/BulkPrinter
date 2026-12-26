# Step 08: Word, Excel and pictures (Milestone 2, start only when I say)

Read CLAUDE.md and docs/PRODUCT.md. Milestone 1 must be accepted first.

## Goal
Add Word (.doc, .docx), Excel (.xls, .xlsx) and picture (.jpg, .png, .tif, .bmp) files to the same list and the same one-by-one run, without changing the rules.

## Do
1. New project `FolderToPaper.Convert`. Detect what is available on the PC: Microsoft Word/Excel (COM automation), or LibreOffice (headless). If neither exists, show those files as "Needs Word, Excel or LibreOffice installed" and unticked, with a plain explanation.
2. Convert to a temporary PDF from a temporary copy of the original. Never touch the original. Office: open read-only, no macros (disable automation macros), no prompts, no visible window, always release COM objects and kill leftover Office processes the app started. LibreOffice: separate user profile, timeout, kill on timeout.
3. After conversion the file follows the normal PDF path (page count, paper size, printing, queue check). Before conversion, page count is "unknown" in the list and shows as "?"; the totals line says so.
4. Pictures: print through the same engine (fit to page option; keep aspect ratio; DPI handling). No upscaling surprises.
5. Temp files removed after each file and on exit. Password-protected or corrupt Office files get friendly errors.
6. Do not bundle LibreOffice. Do not add a GPL dependency to our code. Calling LibreOffice as a separate program is allowed; note this in THIRD-PARTY-NOTICES.md.
7. Tests with small generated .docx/.xlsx (use a permissive library in tests only) and a fake converter; Office/LibreOffice paths are NOT TESTED unless installed here: say which were actually run.

## Acceptance
Build and tests pass. A mixed folder (PDF, docx, xlsx, png, damaged docx, `~$` temp file) behaves per the rules. List the manual tests I must do with real Office.

## Report
Update docs/STATUS.md. Commit locally. Stop and wait.
