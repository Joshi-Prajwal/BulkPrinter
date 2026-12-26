# Contributing to FolderToPaper

Thank you for helping. Bug reports, printer test results, documentation fixes and code are all welcome.

## The most useful help right now
FolderToPaper has only been tested with "Microsoft Print to PDF". If you have a real printer, follow
[the acceptance test](docs/OWNER-ACCEPTANCE-TEST.md) with a few pages and open a **Printer test result** issue, also
when everything worked.

## Reporting a bug
Open a **Bug report** issue. Say what you did, what happened and what you expected. Remove private file names, folder
names and document contents from logs and pictures first: issues are public.

Security problems are different: see [SECURITY.md](SECURITY.md).

## Changing the code
1. For anything bigger than a small fix, open an issue first, so we can agree on it before you spend time.
2. Fork the repository and make a branch from `main`.
3. Build and test. You need 64-bit Windows 10 or 11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
   ```powershell
   dotnet build FolderToPaper.sln -warnaserror
   dotnet test FolderToPaper.sln
   dotnet format FolderToPaper.sln --verify-no-changes
   ```
   If you changed printing, also run `tools\run-tests.ps1 -Spooler`. It prints only to files, with "Microsoft Print to PDF".
4. Open a pull request. Say what changed, why, and how you tested it. Say plainly what you did **not** test.

To see the screens without a printer, use demo mode. It shows pretend printers and prints nothing:
```powershell
$env:FOLDERTOPAPER_FAKE_PRINTERS = '1'; dotnet run --project src/FolderToPaper.App
```

## Rules that keep the app safe
- Never change or delete the user's files.
- Print one file at a time, in the order on the screen.
- Never print a file again by itself when the result is not known.
- Show "Printed" only when the Windows print queue confirmed it.
- Never block the screen while working.
- Use plain words in messages: what happened and what to do. No codes or exception text.
- No network calls, accounts or tracking.
- New dependencies must have an MIT, BSD or Apache-2.0 licence and be listed in
  [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
- Add a test for every bug you fix.

[Architecture](docs/ARCHITECTURE.md) explains how the parts fit together, and [Decisions](docs/DECISIONS.md) why things
are the way they are.

## Licence
By contributing, you agree that your contribution is licensed under the [MIT Licence](LICENSE).
