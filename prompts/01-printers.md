# Step 01: Printers

Read CLAUDE.md, docs/ARCHITECTURE.md (Printing section) and docs/UX.md (Printers page).

## Goal
The app lists every printer installed in Windows, marks the default, shows status, and reads what each printer can do. This works for Canon, Konica, HP and any other brand because it asks the Windows driver, not the brand.

## Do
1. In `FolderToPaper.Printing`: `IPrinterCatalog` with `GetPrinters()`, `GetDefaultPrinterName()`, `GetStatus(name)` (Ready, Offline, Error, Unknown) and `GetCapabilities(name)`: can duplex (and which edges), colour or black and white only, paper sizes (name and width/height in mm), paper trays, maximum copies, and whether it is a virtual printer (PDF, XPS, OneNote, Fax) so the UI can warn. Use `System.Drawing.Printing.PrinterSettings` and `System.Printing` first. If something is missing, use the Win32 `DeviceCapabilities` API through a small, well-tested wrapper. Never crash if a driver misbehaves: return "Unknown" and log it.
2. Capability reading can be slow for some network printers. Run it in the background with a timeout, cache the result for the session, and offer Refresh.
3. A `FakePrinterCatalog` for tests: a colour duplex Canon, a black-and-white Konica without duplex, an offline network printer, a virtual PDF printer.
4. Pure, tested logic in Core: `OptionRules` that, given capabilities, says which options are available and why not ("This printer prints in black and white only."), and fixes a saved option that the printer cannot do.
5. UI: a simple Printers page (reachable from the header button): list with name, status text, default mark, kind (real or virtual). Buttons per printer: "Print a test page" and "Open Windows printer settings". Follow docs/UX.md. No printer = friendly empty state: "No printers found. Add a printer in Windows, then press Refresh."
6. Add a developer switch (environment variable `FOLDERTOPAPER_FAKE_PRINTERS=1`) so the UI can be seen without real printers.

## Acceptance
- Build and tests pass, including OptionRules tests with the fake printers.
- Show me the list from this PC next to Windows Settings > Printers so I can compare. Claude Code: print the list to the console from a small `tools` command and tell me to compare.
- NOT TESTED until I confirm: Canon, Konica, HP, network printer. Add them to docs/TEST_PLAN.md manual list with what to look at.

## Report
Update docs/STATUS.md. Commit locally. Stop and wait.
