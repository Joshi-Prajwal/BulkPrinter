# Installing BulkPrinter

BulkPrinter prints every PDF in a folder, one after another. It works on Windows 10 (version 1607 or newer) and
Windows 11, 64-bit. You do not need to install anything else first.

There are three ways to get it. Choose one:

| File | Choose it when |
|---|---|
| **BulkPrinter-0.10.1-Setup.exe** | You install it yourself. This is the easiest. |
| **BulkPrinter-0.10.1-x64.msi** | Your IT department installs programs for you. |
| **BulkPrinter-0.10.1-portable-x64.zip** | You may not install programs, or you want BulkPrinter on a USB stick. |

The setup EXE and the MSI need an administrator password (or your OK if you are an administrator).

## Installing with the setup file
1. Double-click **BulkPrinter-0.10.1-Setup.exe**.
2. Windows may show a blue window that says **"Windows protected your PC"**. This happens because BulkPrinter is new
   and not signed. Click the words **"More info"**. The window then shows "Publisher: Unknown publisher" and a new
   button **"Run anyway"**. Click **Run anyway**.
3. Windows asks **"Do you want to allow this app to make changes to your device?"**. Click **Yes**.
4. The BulkPrinter setup window opens. Click **Install**.
5. Wait about a minute until it says **"BulkPrinter is ready"**. Click **Start BulkPrinter**, or **Close**.

## Installing with the MSI
1. Double-click **BulkPrinter-0.10.1-x64.msi**. (If the blue "Windows protected your PC" window appears, do as in
   step 2 above.)
2. Click **Install**. Windows asks for permission: click **Yes**.
3. When it says **"BulkPrinter is ready"**, leave **"Start BulkPrinter"** ticked if you want to start it now, and click **Finish**.

If BulkPrinter is open while you install a new version, the installer asks you to close it first. Close BulkPrinter
(wait until printing has finished), then let the installer go on.

## After installing
- **Start menu**: "BulkPrinter".
- **Desktop**: a "BulkPrinter" icon.
- BulkPrinter is installed in `C:\Program Files\BulkPrinter`.

## Where your things are kept
| What | Where |
|---|---|
| Settings, saved settings, history, log | `%APPDATA%\BulkPrinter` (type this into the address bar of File Explorer) |
| Run reports | Documents\BulkPrinter Reports |
| PDFs made with "Microsoft Print to PDF" | Documents\BulkPrinter PDFs (or the folder you chose) |

The portable version keeps all of these in the **Data** folder next to BulkPrinter.exe instead.

## Uninstalling
Open **Settings > Apps > Installed apps** (Windows 10: **Settings > Apps**), find **BulkPrinter**, click it (or the
**...** next to it) and choose **Uninstall**. This removes the program and its shortcuts.
Your settings, history, reports and PDFs are **not** deleted. To delete them too, delete the folder
`%APPDATA%\BulkPrinter` and, if you want, the folders "BulkPrinter Reports" and "BulkPrinter PDFs" in Documents.

The portable version: close it and delete its folder.

## For IT departments: silent installation
Run as administrator. Nothing is shown and nothing needs to be clicked.
```
msiexec /i BulkPrinter-0.10.1-x64.msi /qn /l*v "%TEMP%\BulkPrinter-install.log"
msiexec /x BulkPrinter-0.10.1-x64.msi /qn /l*v "%TEMP%\BulkPrinter-uninstall.log"
BulkPrinter-0.10.1-Setup.exe /quiet /log "%TEMP%\BulkPrinter-setup.log"
BulkPrinter-0.10.1-Setup.exe /uninstall /quiet /log "%TEMP%\BulkPrinter-setup-uninstall.log"
```
`/passive` instead of `/qn` or `/quiet` shows a progress bar only. A newer version installs over an older one by itself.
An older version is refused with "A newer version of BulkPrinter is already installed."
Exit code 0 means done, 3010 means done but Windows wants a restart, 1638 means another version is already installed.

## If something is wrong: the self-test
1. Open the Start menu, type **cmd** and press Enter.
2. Type this and press Enter (portable version: the path of your BulkPrinter folder instead):
   ```
   "C:\Program Files\BulkPrinter\BulkPrinter.exe" --selftest
   ```
3. It checks BulkPrinter without printing anything and shows **OK** or what is wrong.
4. Send the **logs** folder to the person who gave you BulkPrinter. To find it: start BulkPrinter, click **Printers**,
   and at the bottom click **Open logs folder**. (It is `%APPDATA%\BulkPrinter\logs`, or `Data\logs` for the portable
   version.) The log contains no document contents.
