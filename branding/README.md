# BulkPrinter icon pack

Everything visual for BulkPrinter, drawn once and generated from code (`branding/tools/build_assets.py`).

## What is inside
| Folder | Contents |
|---|---|
| `branding/app-icon/BulkPrinter.ico` | The app icon. 10 sizes: 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 px. Small sizes use simpler drawings so they stay sharp. |
| `branding/app-icon/png/` | Same icon as PNG, 16 to 1024 px. |
| `branding/app-icon/mono/` | One-colour black and white versions (for tray or title bar use). |
| `branding/source/` | SVG masters: `mark-master` (48 px and up), `mark-small` (24 to 40 px), `mark-tiny` (16 to 20 px), mono black and white. |
| `branding/ui-icons/Icons.xaml` | 25 in-app icons for WPF (Folder, Files, Pdf, Printer, Stop, Pause, Check, Printed, Waiting, Sent, Skipped, Failed, Warning, Info, Help, Lock, Settings, Sun, Moon, Monitor, Refresh, Sort, Close, ChevronDown, History). They take the colour of the text, so light, dark and true-black themes work with no extra files. `svg/` holds the same icons as SVG. |
| `branding/illustrations/` | Empty-state picture (folder with pages), light and dark, 1x and 2x. |
| `branding/tiles/` | Square 44, 50, 71, 150, 310 PNGs. Optional, only for a later Store or MSIX package. |
| `installer/assets/BulkPrinter.ico` | Same icon file, for the installer, shortcuts and Add or remove programs. |
| `installer/assets/wix/` | MSI images: banner 493x58 and dialog 493x312 (BMP and PNG), bootstrapper logo 64 and 128 px. |
| `installer/assets/exe-setup/` | EXE setup wizard images for all Windows scale settings (BMP and PNG). Names are sizes, for example `wizard-164x314.bmp`. |
| `branding/preview/contact-sheet.png` | One picture showing everything. |
| `branding/tools/` | Generator and preview script (needs Python 3, Pillow, rsvg-convert). Run from the repo root: `python branding/tools/build_assets.py`, then `python branding/tools/make_preview.py`. |

## Design in one paragraph
A stack of pages coming out of a printer slot, on a blue tile (#2E8DF0 to #0A56B8, brand blue #0B63CE). "Many pages, printed in order" is the whole product, so the pages are the hero. The green dot on the slot is a small "ready" light. It works on light, dark and true-black backgrounds because the tile carries its own colour.

## How to use
The app uses copies: `src/BulkPrinter.App/Assets/BulkPrinter.ico`, `src/BulkPrinter.App/Assets/empty-state-*.png` and
`src/BulkPrinter.App/Resources/Icons.xaml`. After regenerating, copy those again; a test
(tests/BulkPrinter.App.Tests, BrandingTests) fails if the App copies differ from branding/.

## Honest notes
- Built on Linux. On Windows (2026-11-12) the exe icon, title bar icon, UI icons and empty-state pictures were checked in the app; taskbar at 150 and 200 % scale, Explorer thumbnails and the installer wizard screens are NOT tested (see docs/TEST_PLAN.md).
- Installer text in the wizard images is set in Inter (SIL Open Font License), baked into the pictures. The app itself uses Segoe UI.
- Everything here is original artwork made for BulkPrinter.
