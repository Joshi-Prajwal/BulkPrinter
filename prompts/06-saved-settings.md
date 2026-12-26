# Step 06: Saved settings (presets)

Read CLAUDE.md, docs/UX.md and docs/ARCHITECTURE.md (Storage).

## Goal
The user can save a group of settings (printer, paper mode, both sides, colour, copies, orientation) under a name and pick it again later. In the UI the word is "Saved settings".

## Do
1. `Presets` in Core: list, add, rename, delete, set as the one used at start. A built-in "Default" that uses the Windows default printer and plain options. Stored in `presets.json` (atomic writes, tolerate a corrupt file by keeping a `.bak` and starting with the default).
2. A saved setting remembers the printer by name. If that printer is missing when loaded: use the Windows default printer, keep the other options that still make sense, and show a calm notice ("Printer 'X' is not available. Using 'Y'."). If the printer exists but lost a capability (for example duplex), apply OptionRules and say what changed.
3. UI: "Saved settings" dropdown beside the printer, a "Save" button that asks for a name (suggest "<printer>, both sides"), plus "Rename" and "Delete" in a small menu. A small note when the current options differ from the selected saved setting ("Changed. Save to keep.").
4. The last used settings are remembered at the next start.
5. Tests: save/load/rename/delete; corrupt file recovery; missing printer; lost capability; unicode names; two settings with the same name are refused with a clear message.

## Acceptance
Build and tests pass. Describe a walkthrough: save "Canon, both sides", change printer, pick the saved one again, unplug (fake) printer, reload.

## Report
Update docs/STATUS.md. Commit locally. Stop and wait.
