# Step 00: Bootstrap

Read CLAUDE.md and docs/ARCHITECTURE.md first.

## Goal
A clean solution that builds, tests and starts an empty window in light and dark theme. No features yet.

## Do
1. Create the folder structure from docs/ARCHITECTURE.md. Create the solution `FolderToPaper.sln`, projects `FolderToPaper.Core`, `FolderToPaper.Pdf`, `FolderToPaper.Printing`, `FolderToPaper.App` (WPF), and test projects `FolderToPaper.Core.Tests`, `FolderToPaper.Pdf.Tests`, `FolderToPaper.Printing.Tests` (xUnit). Skip `FolderToPaper.Convert` for now.
2. Add `global.json` (.NET 10 SDK), `Directory.Build.props` (nullable on, warnings as errors, one shared version number), `.editorconfig`, `.gitignore` (bin, obj, artifacts, .vs, user files), `THIRD-PARTY-NOTICES.md` (empty list for now).
3. `git init` is already done by me. Make the first local commit. Do not add any remote.
4. App project: single-instance start, a main window titled "FolderToPaper", `Themes/Light.xaml` and `Themes/Dark.xaml` using the colours and sizes from docs/UX.md as named resources, a theme service that reads the Windows light/dark setting, reacts when it changes, and supports a manual override (System, Light, Dark). Put a temporary "Theme" selector on the window so I can see it work. Window closing ends the process completely.
5. Logging: a tiny file logger to `%APPDATA%\FolderToPaper\logs\app.log` (size-limited, rotating). No logging library unless it is clearly worth it.
6. Scripts: `tools/run-tests.ps1` (build with warnings as errors, then test), `installer/build.ps1` placeholder that prints "not built yet".
7. One real test per library project so the test runner proves itself (for example theme resource names exist, logger writes a line).

## Acceptance (run these and show the output)
- `dotnet build -warnaserror` passes.
- `dotnet test` passes.
- `dotnet run --project src/FolderToPaper.App` opens the window; switching theme works; closing it leaves no FolderToPaper process (check with `Get-Process FolderToPaper*`).
- Measure and report: time from launch to window visible, and memory after 30 seconds idle. Say how you measured it.

## Report
Update docs/STATUS.md. Commit locally: `step 00: bootstrap`. Then stop and wait.
