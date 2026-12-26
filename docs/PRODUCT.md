# Product definition: FolderToPaper

## One sentence
Choose a folder. Press Print. Every PDF prints, one by one, without opening anything.

## The main story (must work perfectly)
Ravi has a folder with 500 PDFs. File 1 has 5 pages, file 2 has 20 pages, file 3 has 1 page, and so on. He opens FolderToPaper, chooses the folder, sees "500 files, 4,213 pages", picks his printer, presses Print, and leaves. Each file prints completely, in order. When he comes back he sees "498 sent, 2 problems" and can reprint just the 2.

## Users
- Office staff, shop owners, accountants, school and college staff, print shops.
- Ages 20 to 70. Many are not technical. Printers are a mix of Canon, Konica Minolta, HP and others, local and network.

## Scope

### Milestone 1: PDF only (prompts 00 to 07, 09, 10)
- Choose a folder (optionally including sub-folders). Or choose files.
- List of files with: name, pages, paper size, status. Tick boxes. Sort by name (natural order: 2 before 10) or date.
- Total files and total pages shown. Warnings before printing.
- Printer list: every printer installed in Windows. Default printer pre-selected.
- Options (only what the chosen printer supports): copies, both sides, colour or black and white, paper size (default: match each file), orientation (default: automatic).
- Saved settings ("presets").
- Print one by one. Stop and Pause. Per-file result. Retry failed.
- History and CSV report.
- Light, dark and system theme.
- Installer: MSI and EXE setup. Portable ZIP.

### Milestone 2: later (prompt 08)
- Word, Excel and picture files (Office or a fallback converter).

### Not now
Cloud, accounts, licence keys, auto-update, languages other than English, Windows 7, hot-folder watching, scheduling, remote printing, drag-and-drop (consider later), PDF preview (consider later).

## Behaviour rules

| Situation | What the app does |
|---|---|
| Damaged or unreadable PDF | Shows "Cannot open this file" in the list. Not ticked. Never stops the run. |
| Password-protected PDF | Shows "Needs a password". Not ticked. |
| Printer goes offline during a run | Pauses. Says "The printer is not responding. Check it, then press Continue." |
| App or PC crashes mid-run | On next start offers "Continue from file 213" or "Start over". Never reprints sent files without asking. |
| File finished | Status becomes Sent, then Printed once the Windows queue confirms. |
| Outcome unknown (timeout, forced stop) | Status "Check the printer". Never retried automatically. |
| Run finishes | Sent files are unticked so a second click cannot print them again. |
| Same folder opened again | Files already sent in the last run are marked "Already printed" and unticked. |
| Mixed paper sizes | Each file uses its own size when the printer has it (default). If the printer lacks it, the file is flagged before the run starts. |
| Odd page count with both sides | Each file is its own job, so no file ever starts on the back of another file. |

## Status words (use exactly these)
Waiting, Printing, Sent, Printed, Skipped, Failed, Check the printer, Cannot open this file, Needs a password.

## Definitions
- Sent: Windows accepted the job.
- Printed: the Windows print queue reports the job finished. This still cannot prove paper came out. Never claim more than that.
