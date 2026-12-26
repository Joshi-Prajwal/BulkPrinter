# Step 05: The real main screen

Read CLAUDE.md and docs/UX.md fully.

## Goal
The finished three-step screen, with the check dialog, progress dialog, finished screen, History and Settings, in light and dark, accessible, for people aged 20 to 70.

## Do
1. Build every screen in docs/UX.md: main window (steps 1, 2, 3), Check dialog, Progress dialog (big "File 37 of 498", Pause, Stop with the two Stop choices), Finished dialog (Retry problems, Open report, Close), Printers page (from step 01), History (list of runs, details, Export CSV), Settings (theme, sub-folders default, ask before printing). Resume dialog after a crash.
2. Printer and options area is capability-aware (OptionRules from step 01): unsupported options are hidden or disabled with a short reason. "Match each file" is the default paper mode. Virtual printers show a note ("This printer asks where to save each file.").
3. Plain words exactly as in docs/UX.md and the status words in docs/PRODUCT.md. No technical error text on screen.
4. Accessibility: keyboard-only flow, Tab order, default/cancel buttons, automation names on every control, progress announcements, High Contrast support, text and display scaling to 200% without clipping, 48 px targets, visible focus ring.
5. Theme: light, dark and system; changing Windows theme while the app is open updates it live.
6. Contrast check: write a small script/test that computes contrast for every foreground/background pair in both themes and fails below 4.5:1. Fix colours that fail (record changes in docs/UX.md).
7. Performance: list virtualised; progress updates throttled so the UI never lags during a fast run.
8. Screenshot every screen in both themes at 100% and 200% scaling and save them in `docs/screenshots/` (use a UI automation or built-in render-to-bitmap approach; say how).

## Acceptance
- Build and tests pass; contrast test passes.
- Walk through the main story with fixtures and the fake engine: choose folder, see totals, press Print, check dialog, progress, finished, retry. Describe exactly what you did and saw.
- NOT TESTED until I do: Narrator, High Contrast, 200% scaling on real screens, a 55+ person trying it (add to manual list).

## Report
Update docs/STATUS.md. Commit locally. Stop and wait.
