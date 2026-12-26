# Installer assets

Pictures and the icon for the MSI and the setup EXE.
All files come from `branding/tools/build_assets.py` (run it from the repo root; it needs Python 3, Pillow and rsvg-convert).

## WiX (MSI)
| WiX setting | File |
|---|---|
| WixUIBannerBmp | `wix/WixUIBannerBmp.bmp` (493 x 58) |
| WixUIDialogBmp | `wix/WixUIDialogBmp.bmp` (493 x 312) |
| ARPPRODUCTICON (Add or remove programs) and shortcut icon | `FolderToPaper.ico` |
| Bootstrapper logo | `wix/bootstrapper-logo-64.png` (128 px version: `wix/bootstrapper-logo-128.png`) |

## Shortcuts
Desktop and Start menu shortcuts are named exactly "FolderToPaper" and use `FolderToPaper.ico`.

## Text in the pictures
`wix/WixUIDialogBmp` contains the app name as part of the picture. No font is shipped.
