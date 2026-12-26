# Installer assets

Pictures and the icon for the installers. The installers themselves are built in step 09; nothing here is used yet.
All files come from `branding/tools/build_assets.py` (run it from the repo root; it needs Python 3, Pillow and rsvg-convert).

## WiX (MSI)
| WiX setting | File |
|---|---|
| WixUIBannerBmp | `wix/WixUIBannerBmp.bmp` (493 x 58) |
| WixUIDialogBmp | `wix/WixUIDialogBmp.bmp` (493 x 312) |
| ARPPRODUCTICON (Add or remove programs) and shortcut icon | `BulkPrinter.ico` |
| Bootstrapper logo | `wix/bootstrapper-logo-64.png` (128 px version: `wix/bootstrapper-logo-128.png`) |

## EXE setup (Inno Setup style)
| Setting | File |
|---|---|
| WizardImageFile | `exe-setup/wizard-164x314.bmp,exe-setup/wizard-192x386.bmp,exe-setup/wizard-246x459.bmp,exe-setup/wizard-273x556.bmp,exe-setup/wizard-328x604.bmp,exe-setup/wizard-355x700.bmp,exe-setup/wizard-410x797.bmp` (164x314 up to 410x797) |
| WizardSmallImageFile | `exe-setup/wizard-small-58.bmp,exe-setup/wizard-small-77.bmp,exe-setup/wizard-small-97.bmp,exe-setup/wizard-small-116.bmp,exe-setup/wizard-small-124.bmp,exe-setup/wizard-small-143.bmp,exe-setup/wizard-small-159.bmp` |
| SetupIconFile | `BulkPrinter.ico` |
| UninstallDisplayIcon | `BulkPrinter.ico` (or the installed `BulkPrinter.exe`, which has the same icon embedded) |

PNG copies of every wizard picture are in `exe-setup/png/` (for setup tools that take PNG).

## Shortcuts
Desktop and Start menu shortcuts are named exactly "BulkPrinter" and use `BulkPrinter.ico`.

## Text in the pictures
The wizard pictures contain text set in the Inter font (SIL Open Font License 1.1), baked into the images.
The font itself is not shipped. See THIRD-PARTY-NOTICES.md.
