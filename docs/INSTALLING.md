# Installing FolderToPaper

FolderToPaper prints every PDF in a folder, one after another. It works on Windows 10 (version 1607 or newer) and
Windows 11, 64-bit. You do not need to install anything else first.

There are three ways to get it. Choose one:

| File | Choose it when |
|---|---|
| **FolderToPaper-0.10.0-Setup.exe** | You install it yourself. This is the easiest. |
| **FolderToPaper-0.10.0-x64.msi** | Your IT department installs programs for you. |
| **FolderToPaper-0.10.0-portable-x64.zip** | You may not install programs, or you want FolderToPaper on a USB stick. |

The setup EXE and the MSI need an administrator password (or your OK if you are an administrator).

## Installing with the setup file
1. Double-click **FolderToPaper-0.10.0-Setup.exe**.
2. Windows may show a blue window that says **"Windows protected your PC"**. This happens because FolderToPaper is new
   and not signed. Click the words **"More info"**. The window then shows "Publisher: Unknown publisher" and a new
   button **"Run anyway"**. Click **Run anyway**.
3. Windows asks **"Do you want to allow this app to make changes to your device?"**. Click **Yes**.
4. The FolderToPaper setup window opens. Click **Install**.
5. Wait about a minute until it says **"FolderToPaper is ready"**. Click **Start FolderToPaper**, or **Close**.

## Installing with the MSI
1. Double-click **FolderToPaper-0.10.0-x64.msi**. (If the blue "Windows protected your PC" window appears, do as in
   step 2 above.)
2. Click **Install**. Windows asks for permission: click **Yes**.
3. When it says **"FolderToPaper is ready"**, leave **"Start FolderToPaper"** ticked if you want to start it now, and click **Finish**.

If FolderToPaper is open while you install a new version, the installer asks you to close it first. Close FolderToPaper
(wait until printing has finished), then let the installer go on.

## After installing
- **Start menu**: "FolderToPaper".
- **Desktop**: a "FolderToPaper" icon.
- FolderToPaper is installed in `C:\Program Files\FolderToPaper`.

## Where your things are kept
| What | Where |
|---|---|
| Settings, saved settings, history, log | `%APPDATA%\FolderToPaper` (type this into the address bar of File Explorer) |
| Run reports | Documents\FolderToPaper Reports |
| PDFs made with "Microsoft Print to PDF" | Documents\FolderToPaper PDFs (or the folder you chose) |

The portable version keeps all of these in the **Data** folder next to FolderToPaper.exe instead.

## Uninstalling
Open **Settings > Apps > Installed apps** (Windows 10: **Settings > Apps**), find **FolderToPaper**, click it (or the
**...** next to it) and choose **Uninstall**. This removes the program and its shortcuts.
Your settings, history, reports and PDFs are **not** deleted. To delete them too, delete the folder
`%APPDATA%\FolderToPaper` and, if you want, the folders "FolderToPaper Reports" and "FolderToPaper PDFs" in Documents.

The portable version: close it and delete its folder.

## For IT departments: silent installation
Run as administrator. Nothing is shown and nothing needs to be clicked.
```
msiexec /i FolderToPaper-0.10.0-x64.msi /qn /l*v "%TEMP%\FolderToPaper-install.log"
msiexec /x FolderToPaper-0.10.0-x64.msi /qn /l*v "%TEMP%\FolderToPaper-uninstall.log"
FolderToPaper-0.10.0-Setup.exe /quiet /log "%TEMP%\FolderToPaper-setup.log"
FolderToPaper-0.10.0-Setup.exe /uninstall /quiet /log "%TEMP%\FolderToPaper-setup-uninstall.log"
```
`/passive` instead of `/qn` or `/quiet` shows a progress bar only. A newer version installs over an older one by itself.
An older version is refused with "A newer version of FolderToPaper is already installed."
Exit code 0 means done, 3010 means done but Windows wants a restart, 1638 means another version is already installed.

## If something is wrong: the self-test
1. Open the Start menu, type **cmd** and press Enter.
2. Type this and press Enter (portable version: the path of your FolderToPaper folder instead):
   ```
   "C:\Program Files\FolderToPaper\FolderToPaper.exe" --selftest
   ```
3. It checks FolderToPaper without printing anything and shows **OK** or what is wrong.
4. Send the **logs** folder to the person who gave you FolderToPaper. To find it: start FolderToPaper, click **Printers**,
   and at the bottom click **Open logs folder**. (It is `%APPDATA%\FolderToPaper\logs`, or `Data\logs` for the portable
   version.) The log contains no document contents.
