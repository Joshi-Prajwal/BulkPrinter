# Going back to an earlier version

How to undo something in the project. Run the commands in PowerShell in the project folder, with FolderToPaper closed.

## Undo one change (the safest way)
This keeps the history and adds a new commit that reverses the old one.
```powershell
git log --oneline
git revert <commit>
```
Replace `<commit>` with the short code from the list. Then build and test before you push `main`.

## Bring one file back
```powershell
git restore --source=<commit> -- docs/QUICK-START.md
```

## Look at an old version without changing anything
This opens the old version in a second folder.
```powershell
git worktree add ..\FolderToPaper-old v0.10.0
```
When you no longer need it: `git worktree remove ..\FolderToPaper-old`

## The project folder is lost or broken
Download it again into a new folder:
```powershell
git clone https://github.com/Joshi-Prajwal/FolderToPaper.git
```

## Someone needs an earlier version of the app
The installer refuses to replace a newer version with an older one. Uninstall FolderToPaper first, then install the older
version from the [Releases page](../../../releases). Settings, history and reports are kept.
