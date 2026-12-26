# Security

## Supported versions
Only the newest version on the [Releases page](../../releases) gets fixes.

## Reporting a security problem
Please do **not** open a public issue. Use
[Report a vulnerability](https://github.com/Joshi-Prajwal/FolderToPaper/security/advisories/new) on the Security page.
Only the maintainer can read it.

Say which version you use, what can go wrong, and the steps to see it. A small test file helps; do not send private
documents. This is a small project, so there is no promised answer time, but security reports come first.

## What matters most
FolderToPaper opens files that may come from strangers. Especially important are:
- a PDF, picture or Office file that can run code, or read or change other files
- anything that changes or deletes the user's original files
- anything that sends data off the PC (the app makes no network calls of its own)

PDFs are read with [PDFium](https://pdfium.googlesource.com/pdfium/). Please report problems in PDFium itself to that
project too.
