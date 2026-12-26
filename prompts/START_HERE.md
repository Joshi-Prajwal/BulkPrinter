# Paste this into Claude Code first

You are building FolderToPaper, a Windows 10/11 desktop app that prints every PDF in a folder, one by one, automatically.

Before writing any code:
1. Read CLAUDE.md, then every file in docs/ (PRODUCT, ARCHITECTURE, UX, TEST_PLAN, DECISIONS, STATUS).
2. Read the step list in README.md and skim the files in prompts/.
3. Check the tools on this PC: run `dotnet --list-sdks`, `git --version`, and tell me what is missing. Do not install anything big without telling me.
4. Reply with a short plan: what you understood (5 lines), any risk or question that truly blocks you (at most 3), and what you will do in step 00.

Then do prompts/00-bootstrap.md only. Do not start step 01 until I say so.

Rules that apply to every step: small steps, run `dotnet build -warnaserror` and `dotnet test` before saying done, never claim something is tested if you did not run it, mark real-printer checks as NOT TESTED, update docs/STATUS.md, commit locally, push only when the owner asks.
