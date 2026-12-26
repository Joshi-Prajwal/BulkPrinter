# Third-party notices

BulkPrinter itself is under the MIT licence (`LICENSE`; `BulkPrinter-MIT.txt` in the installed `licenses` folder).
This file lists the parts made by others. Only MIT, BSD or Apache-2.0 dependencies are allowed. No GPL or AGPL.

## Shipped with the app

| Package | Version | Licence | Used for |
|---|---|---|---|
| CommunityToolkit.Mvvm | 8.4.0 | MIT (c) .NET Foundation and Contributors | MVVM helpers in BulkPrinter.App |
| bblanchon.PDFium.Win32 | 159.0.8152 | Package: Apache-2.0 (Benoit Blanchon, github.com/bblanchon/pdfium-binaries). Contains pdfium.dll, see below | Reading PDFs now; printing PDFs from step 03 |

The .NET 10 runtime and Windows Desktop runtime (WPF, System.Drawing.Common, System.Printing) are MIT, (c) .NET Foundation and Contributors.
Pictures (step 08) are read with WPF's imaging classes, which use Windows Imaging Component, part of Windows: no new package.
Word, Excel and PowerPoint files (step 08) are converted by the user's own Microsoft Office through late-bound COM: no
Office interop assembly and no package is shipped; Office itself is not part of BulkPrinter.

### What is inside pdfium.dll (native PDFium, Chromium build 8152, no V8/XFA)

PDFium itself is BSD-3-Clause, (c) The PDFium Authors (Google and Foxit). The DLL also contains these
libraries, all built into PDFium. Strings found in the DLL (checked with `strings` on 2026-11-11) confirm ICU 78, AGG,
abseil, OpenJPEG, libjpeg-turbo and FreeType; the others are standard parts of the PDFium build.

| Library | Licence | Allowed by rule 8? |
|---|---|---|
| PDFium | BSD-3-Clause | yes |
| abseil-cpp | Apache-2.0 | yes |
| OpenJPEG | BSD-2-Clause | yes |
| Little CMS (lcms2) | MIT | yes |
| AGG 2.3 (PDFium's copy) | AGG licence (BSD-style: copy, use, modify with notice) | permissive; accepted by owner 2026-11-11 |
| FreeType | FreeType Licence (FTL, BSD-style with credit clause); FreeType is dual FTL / GPLv2, we use it under FTL | permissive; accepted by owner 2026-11-11 |
| libjpeg-turbo | IJG licence + BSD-3-Clause + zlib | permissive; accepted by owner 2026-11-11 |
| libpng | libpng licence (zlib-style) | permissive; accepted by owner 2026-11-11 |
| zlib | zlib licence | permissive; accepted by owner 2026-11-11 |
| ICU 78 | Unicode Licence v3 (MIT-style) | permissive; accepted by owner 2026-11-11 |
| dragonbox | Apache-2.0 with LLVM exception, or Boost Software License 1.0 | yes (found in step 09) |
| fast_float | MIT (also Apache-2.0 / Boost) | yes (found in step 09) |
| HarfBuzz | Old MIT | yes (found in step 09) |
| Highway | Apache-2.0 (or BSD-3-Clause) | yes (found in step 09) |
| LLVM libc | Apache-2.0 with LLVM exception | yes (found in step 09) |
| simdutf | MIT (or Apache-2.0) | yes (found in step 09) |

None of these is GPL or AGPL. (ICU's licence file also quotes GPL notices of ICU's Autoconf build scripts, with the
Autoconf exception; those scripts are not part of pdfium.dll.)

Step 09: the full licence texts were taken from the official pdfium-binaries release archive of this exact build
(github.com/bblanchon/pdfium-binaries, release chromium/8152, pdfium-win-x64.tgz: folder `licenses` and file `LICENSE`;
its pdfium.dll has the same SHA-256 as the one in the NuGet package we ship,
ba884cc5c6f2c3cd7c2ecca9dce36c2e341f78eb586abd691a2bbc017aa9871e). The NuGet package itself contains no licence texts.
They are kept in `installer/licenses/` and installed as `licenses\` next to BulkPrinter.exe (MSI, EXE setup and portable
ZIP): pdfium.txt, abseil.txt, agg23.txt, dragonbox-Apache2-LLVM.txt, dragonbox-Boost.txt, fast_float.txt,
freetype.txt, harfbuzz.txt, highway.txt, icu.txt, lcms.txt, libjpeg_turbo.ijg, libjpeg_turbo.md, libopenjpeg.txt,
libpng.txt, llvm-libc.txt, simdutf.txt, zlib.txt, pdfium-binaries-build-scripts.txt (MIT, the build scripts),
CommunityToolkit.Mvvm-License.md and CommunityToolkit.Mvvm-ThirdPartyNotices.txt (from the CommunityToolkit.Mvvm 8.4.0
package), WiX-Toolset-MS-RL.txt (see below). The .NET runtime's own notices are not shipped as a separate file.

## Inside the installers (step 09)

| Part | Version | Licence | Where |
|---|---|---|---|
| WiX Toolset: WixUI dialogs and the WixUtil custom action DLL (WixShellExec: "Start BulkPrinter" on the last page) | 5.0.2 | MS-RL | inside the MSI |
| WiX Toolset: Burn engine and the WiX standard bootstrapper application | 5.0.2 | MS-RL | inside the setup EXE |
| WiX HyperlinkLarge theme and its texts, changed by us (no licence link, bigger text, plainer words) | 5.0.2 | MS-RL | installer/setup-exe/HyperlinkLargeTheme.xml and HyperlinkTheme.wxl, inside the setup EXE |

The Microsoft Reciprocal License is permissive for our use: we ship the WiX parts unchanged (except the theme files,
whose changed source is the XML itself, in this repository) and include the licence text (`licenses\WiX-Toolset-MS-RL.txt`,
from github.com/wixtoolset/wix, tag v5.0.2). Its reciprocal part applies only to WiX's own files: their source is public
at github.com/wixtoolset/wix (tag v5.0.2). It does not reach BulkPrinter's own code. WiX 6 and newer add the "Open Source
Maintenance Fee" agreement for their binaries; we stay on 5.0.2 (see docs/DECISIONS.md).

## Artwork

All BulkPrinter artwork (app icon, UI icons, empty-state pictures, installer pictures in branding/ and
installer/assets/) is original work made for BulkPrinter.

| Item | Licence | Used for |
|---|---|---|
| Inter font (Rasmus Andersson) | SIL Open Font License 1.1 | Only as text baked into the installer wizard pictures (installer/assets). The font file is not shipped and the app does not use it (the app uses Segoe UI). OFL allows this use; it is not a code dependency. |

## Development and tests only (not shipped to customers)

| Package | Version | Licence | Used for |
|---|---|---|---|
| PDFsharp | 6.2.4 | MIT | tools/BulkPrinter.Tools: creating test PDFs. Do NOT upgrade: PDFsharp 6.5.0 is AGPL-3.0 |
| System.Security.Cryptography.Pkcs | 10.0.15 | MIT | Replaces the vulnerable 8.0.1 that PDFsharp pulls in |
| WixToolset.Sdk, WixToolset.UI.wixext, WixToolset.Util.wixext, WixToolset.Bal.wixext | 5.0.2 | MS-RL | building the MSI and the setup EXE (parts end up inside them, see above) |
| DocumentFormat.OpenXml | 3.3.0 | MIT (c) Microsoft | tools/BulkPrinter.Tools: writing the .docx, .xlsx and .pptx test files (step 08) |
| DocumentFormat.OpenXml.Framework | 3.3.0 | MIT (c) Microsoft | pulled in by DocumentFormat.OpenXml |
| xunit | 2.9.3 | Apache-2.0 | tests |
| xunit.runner.visualstudio | 3.1.4 | Apache-2.0 | tests |
| Microsoft.NET.Test.Sdk | 17.14.1 | MIT | tests |
