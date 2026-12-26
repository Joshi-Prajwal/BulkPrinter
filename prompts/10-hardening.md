# Step 10: Hardening and release checklist

Read CLAUDE.md and docs/TEST_PLAN.md.

## Goal
Make it solid for real customers. Find problems before they do.

## Do
1. 500-file stress with the fake engine and with "Microsoft Print to PDF" to files: total time, peak memory, memory after the run, CPU while idle and while running. Report real numbers against the performance budget in CLAUDE.md. If a number is bad, find the cause and fix it.
2. Edge cases: folder with 5,000 files, long paths over 260 characters, Unicode and emoji names, files locked by another program, network folder disconnecting mid-run, disk full for temp, folder changes during a run, two copies of the app started, closing the window during a run (ask: stop after this file or keep printing), PC sleep during a run, user logs off.
3. Error messages: grep the UI strings; none may show exception text, codes or paths. Every error says what happened and what to do.
4. Security pass: no network access anywhere (search the code for HttpClient/sockets/telemetry), PDFs opened read-only, no execution of file contents, CSV export safe, file paths never used to build commands, temp files in a private folder.
5. Logs: useful, no document contents, size-limited. `tools/collect-diagnostics.ps1` makes one ZIP for bug reports.
6. Fix the real bugs you found. Add a test for each.
7. Update README with: install, first test, where logs are, what Sent vs Printed means, known limits.
8. Create `docs/RELEASE_CHECKLIST.md`: build, tests, installers, hash check, manual tests (docs/TEST_PLAN.md A, B, C), sign-off lines for the owner.
9. Create `docs/TEST_RESULTS.md` containing only results that were actually observed, with dates and how they were observed. Leave manual items empty for the owner.

## Acceptance
Build and tests pass. Show the numbers. List the bugs found and fixed, and the known problems left.

## Report
Update docs/STATUS.md. Commit locally. Tell me exactly what I must test by hand next.
