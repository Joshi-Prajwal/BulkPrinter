FolderToPaper (portable)
======================

FolderToPaper prints every PDF in a folder, one file after another.

How to start
- Unpack this ZIP into a folder of your own, for example on a USB stick or in Documents.
  (Do not start it from inside the ZIP.)
- Double-click FolderToPaper.exe.
- No installation and no administrator rights are needed.

FolderToPaper in five steps
1. Choose the folder: click "Choose folder" and pick the folder with your files. Tick "Also print pictures" or
   "Also print Word, Excel and PowerPoint files" if you want those printed too.
2. Check the list: every file is listed with its pages and paper. Untick a file you do not want. A file FolderToPaper
   cannot use says why and is left out by itself.
3. Choose the printer on the right, under "Print". Change copies, sides and colour if you need to.
4. Press Print. FolderToPaper shows a short summary first; press Print again to start. Each file shows "Printing",
   then "Printed" when Windows has finished with it.
5. When it is done FolderToPaper says "Done. 20 files printed." Click "Open report" to see what was printed. Printed
   files are unticked, so they do not print again by accident.
If the printer runs out of paper or is switched off, FolderToPaper waits and says what to do. If FolderToPaper or the PC
stops in the middle, start FolderToPaper again: it shows what was already printed and continues with the rest.

Where your things are kept
- Everything FolderToPaper saves (settings, saved settings, history, reports, the PDFs made with
  "Microsoft Print to PDF", and the log) is kept in the "Data" folder next to FolderToPaper.exe.
- Nothing is saved in your user profile or in Documents.
- The file "portable.txt" makes this happen. Do not delete it.

Moving or removing it
- To move FolderToPaper, move the whole folder (with its "Data" folder).
- To remove it, close FolderToPaper and delete the whole folder.

If Windows shows "Windows protected your PC"
- Press "More info", then "Run anyway". This appears because FolderToPaper is not signed.

If something is wrong
- Open a Command Prompt in this folder and type:  FolderToPaper.exe --selftest
  It checks FolderToPaper without printing anything and saves the result in Data\logs\selftest.json.
- Send the "logs" folder from the Data folder to the person who gave you FolderToPaper.

Licences of the parts inside FolderToPaper: THIRD-PARTY-NOTICES.md and the "licenses" folder.
