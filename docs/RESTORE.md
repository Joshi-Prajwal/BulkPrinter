# Going back to an earlier version

How to undo something in the project, for the owner. Run the commands in PowerShell in the project folder, with
BulkPrinter closed.

## What is where
| Place | What it holds |
|---|---|
| Branch `main` | The project as it is on GitHub. New work goes here. |
| Branch `master` (only on the owner's PC) | The full history of steps 00 to 10 and the client package, up to 2026-11-14. Do not change it. |
| `BulkPrinter-before-github.bundle` (only on the owner's PC, in the folder `BulkPrinter-backup` next to the project) | A complete copy of `master` and the tag `v0.9.0-rc1`, in one file. |
| The Releases page on GitHub | The installers of each version. |

**Never push `master` or the tag `v0.9.0-rc1`.** Their commits contain a private email address and the PC's user name.

## Undo one change (the safest way)
This keeps the history and adds a new commit that reverses the old one.
```powershell
git log --oneline
git revert <commit>
```
Replace `<commit>` with the short code from the list. Then build, test, and push `main`.

## Bring one file back
```powershell
git restore --source=<commit> -- docs/QUICK-START.md
```

## Look at an old version without changing anything
This opens the old version in a second folder.
```powershell
git worktree add ..\BulkPrinter-old v0.9.0-rc1
```
When you no longer need it: `git worktree remove ..\BulkPrinter-old`

## The project folder is lost or broken
Download it again from GitHub into a new folder:
```powershell
git clone https://github.com/Joshi-Prajwal/BulkPrinte.git BulkPrinter
```
Or, with the full old history, from the backup file:
```powershell
git clone BulkPrinter-before-github.bundle BulkPrinter-restored
```
Keep a copy of the backup file on another disk. On the same disk it does not help if the disk fails.

## A customer needs an earlier version of the app
The installer refuses to replace a newer version with an older one. Uninstall BulkPrinter first, then install the older
version from the Releases page. Settings, history and reports are kept.
