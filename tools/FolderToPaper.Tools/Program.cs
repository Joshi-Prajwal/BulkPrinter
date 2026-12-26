using System.Diagnostics;
using FolderToPaper.Core;
using FolderToPaper.Printing;
using FolderToPaper.Tools;

// Developer tool, never shipped.
//   printers [--fake]                 list every printer on this PC with status and capabilities
//   make-fixtures [folder]            create the test PDFs (default: tests/fixtures/generated)
//   make-many <folder> <count> [--tiny]  create many PDFs (1-20 pages, or 1 tiny page) for timing
//   print-one <file> --printer "<name>" [...] [--out <pdf>] [--confirm-real]  print one file (real printers need --confirm-real)
//   roundtrip [--bitmap]               print every fixture to Microsoft Print to PDF and check the output
//   render-compare [--bitmap]          timings, size, sharpness and memory for one render mode
//   soak [pages]                       print 200 pages in a row to a file and report memory
//   make-pages <folder> <5,1,20,...>  create PDFs with these page counts (doc-01-5p.pdf, ...)
//   pages <folder>                    page count of every PDF in a folder, oldest first
//   make-pictures [folder]            test pictures (good and bad) | picture-roundtrip | picture-soak [count]
//   make-office <folder> [--with-office]   Office test files | office-convert <out> <file>...  real Office conversion
//   run-folder <folder> --printer "<name>" --out-dir <dir> [--limit N] [--pause-after N] [--journal f] [--resume] [--mem-every N]
//                                      the real job runner; Microsoft Print to PDF as files only, unless --confirm-real
switch (args.FirstOrDefault())
{
    case "printers":
        return await Printers(args.Contains("--fake"));
    case "print-one":
        return await PrintCommands.PrintOne(args);
    case "roundtrip":
        return await PrintCommands.RoundTrip(args);
    case "render-compare":
        return await PrintCommands.RenderCompare(args);
    case "soak":
        return await PrintCommands.Soak(args);
    case "run-folder":
        return await RunFolder.Run(args);
    case "compare" when args.Length >= 3:
        {
            // compare <source.pdf> <output.pdf>: picture-check score of every page (dev tool).
            using var src = FolderToPaper.Pdf.PdfFile.Open(args[1], out _);
            using var output = FolderToPaper.Pdf.PdfFile.Open(args[2], out _);
            if (src is null || output is null) { Console.WriteLine("cannot open"); return 1; }
            for (var i = 0; i < Math.Min(src.PageCount, output.PageCount); i++)
                Console.WriteLine($"page {i + 1}: similarity {PrintCheck.Similarity(src, i, output, i):0.000}, " +
                                  $"at 90 dpi {PrintCheck.Similarity(src, i, output, i, 90):0.000}");
            return 0;
        }
    case "render-png" when args.Length >= 5:
        return PrintCommands.RenderPng(args);
    case "make-fixtures":
        {
            var folder = args.Length > 1 ? args[1] : Path.Combine(FindRepoRoot(), "tests", "fixtures", "generated");
            var timer = Stopwatch.StartNew();
            FixtureMaker.MakeAll(folder);
            Console.WriteLine($"Fixtures written to {folder} in {timer.ElapsedMilliseconds} ms.");
            return 0;
        }
    case "make-many" when args.Length >= 3 && int.TryParse(args[2], out var count):
        {
            var timer = Stopwatch.StartNew();
            FixtureMaker.MakeMany(args[1], count, args.Contains("--tiny"));
            Console.WriteLine($"{count} PDFs written to {args[1]} in {timer.ElapsedMilliseconds} ms.");
            return 0;
        }
    case "make-pages" when args.Length >= 3:
        {
            // make-pages <folder> <pages,pages,...>: doc-01-5p.pdf, doc-02-1p.pdf, ... (for UI end-to-end runs)
            var counts = args[2].Split(',').Select(int.Parse).ToList();
            var made = FixtureMaker.MakePages(args[1], counts);
            Console.WriteLine($"{made.Count} PDFs written to {args[1]}.");
            return 0;
        }
    case "pages" when args.Length >= 2:
        {
            // pages <folder>: "name<TAB>pages<TAB>written" for every PDF, oldest first (checks print-to-file output).
            foreach (var file in new DirectoryInfo(args[1]).GetFiles("*.pdf").OrderBy(f => f.LastWriteTimeUtc))
            {
                using var doc = FolderToPaper.Pdf.PdfFile.Open(file.FullName, out _);
                Console.WriteLine($"{file.Name}	{doc?.PageCount ?? -1}	{file.LastWriteTimeUtc:HH:mm:ss.fff}");
            }
            return 0;
        }
    case "make-pictures":
        {
            // make-pictures [folder]: the test pictures (good and bad ones).
            var folder = args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "FolderToPaper", "pictures");
            PictureFixtures.MakeAll(folder);
            Console.WriteLine($"Pictures written to {folder}.");
            return 0;
        }
    case "make-mixed" when args.Length >= 2:
        {
            // make-mixed <folder> [n]: n files file-01 ... in one numbered order, mixed: pictures (from the test pictures,
            // a 3-frame TIFF among them) and PDFs (1-4 pages). Every 3rd one is a PDF. Prints "name<TAB>pages" per file.
            var n = args.Length > 2 ? int.Parse(args[2]) : 17;
            Directory.CreateDirectory(args[1]);
            var good = PictureFixtures.Good;
            var temp = Path.Combine(args[1], ".make");
            PictureFixtures.MakeAll(temp);
            for (int i = 1, picture = 0, pdf = 0; i <= n; i++)
            {
                if (i % 3 == 0)
                {
                    var pages = 1 + pdf++ % 4;
                    var made = FixtureMaker.MakePages(temp + "-pdf", [pages]).Single(); // MakePages empties its folder first
                    var name = $"file-{i:00}.pdf";
                    File.Move(made, Path.Combine(args[1], name), overwrite: true);
                    Console.WriteLine($"{name}	{pages}");
                }
                else
                {
                    var g = good[picture++ % good.Length];
                    var name = $"file-{i:00}{Path.GetExtension(g.Name)}";
                    File.Copy(Path.Combine(temp, g.Name), Path.Combine(args[1], name), overwrite: true);
                    Console.WriteLine($"{name}	{g.Seeds.Length}");
                }
            }
            PrintCommands.TryDelete(temp);
            PrintCommands.TryDelete(temp + "-pdf");
            return 0;
        }
    case "make-office" when args.Length >= 2:
        {
            // make-office <folder> [--with-office]: docx, xlsx, pptx (OpenXml); with Office also .doc/.xls/.ppt and password files.
            if (args.Contains("--with-office")) OfficeFixtures.MakeWithOffice(args[1]);
            else OfficeFixtures.MakeBasic(args[1]);
            Console.WriteLine($"Office files written to {args[1]}.");
            return 0;
        }
    case "picture-roundtrip":
        {
            // picture-roundtrip: print every test picture to Microsoft Print to PDF and check the output.
            var work = Path.Combine(Path.GetTempPath(), "FolderToPaper", "picture-roundtrip");
            PictureFixtures.MakeAll(Path.Combine(work, "in"));
            var results = await PictureCheck.RoundTripAllAsync(Path.Combine(work, "in"), Path.Combine(work, "out"));
            foreach (var r in results)
            {
                Console.WriteLine($"{r.Name}: {(r.Pass ? "PASS" : "FAIL")} pages {r.OutputPages}/{r.ExpectedPages} {r.Problem}");
                foreach (var p in r.Pages)
                    Console.WriteLine($"  page {p.Page}: {p.Actual.WidthMm:0.0} x {p.Actual.HeightMm:0.0} mm (expected {p.Expected.WidthMm:0.0} x {p.Expected.HeightMm:0.0}) " +
                                      $"similarity {p.Similarity:0.000}, blank {p.Blank:0.000}, wrong picture {p.Wrong:0.000}");
            }
            return results.All(r => r.Pass) ? 0 : 1;
        }
    case "picture-soak":
        {
            // picture-soak [count]: print count 12-megapixel photos in a row; memory after each and time per picture.
            var count = args.Length > 1 ? int.Parse(args[1]) : 100;
            var work = Path.Combine(Path.GetTempPath(), "FolderToPaper", "picture-soak");
            var files = PictureFixtures.MakeMany(Path.Combine(work, "in"), count);
            var (memory, seconds) = await PictureCheck.SoakAsync(files, Path.Combine(work, "out"));
            Console.WriteLine($"{count} pictures: memory after 1st {memory[0]:0} MB, after 10th {memory[Math.Min(9, count - 1)]:0} MB, " +
                              $"after last {memory[^1]:0} MB, highest {memory.Max():0} MB; seconds per picture: average {seconds.Average():0.00}, " +
                              $"slowest {seconds.Max():0.00}");
            Console.WriteLine("memory MB every 10: " + string.Join(", ", memory.Where((_, i) => i % 10 == 9).Select(m => m.ToString("0"))));
            PrintCommands.TryDelete(work);
            return 0;
        }
    case "runner-soak":
        // runner-soak [n]: the real runner, journal, history and printed-files index with n pretend files (nothing printed).
        return await RunnerSoak.Run(args.Length > 1 ? int.Parse(args[1]) : 20_000,
            Path.Combine(Path.GetTempPath(), "FolderToPaper", "runner-soak-" + Guid.NewGuid().ToString("N")[..6]));
    case "corpus-pdf" when args.Length >= 2:
        {
            // corpus-pdf <folder>: the damaged-PDF corpus (step 10), made from the PDF fixtures.
            var fixtures = Path.Combine(Path.GetTempPath(), "FolderToPaper", "corpus-fixtures");
            FixtureMaker.MakeAll(fixtures);
            Console.WriteLine($"{Corpus.MakePdfs(args[1], fixtures)} damaged PDFs written to {args[1]}.");
            return 0;
        }
    case "corpus-pictures" when args.Length >= 2:
        Console.WriteLine($"{CorpusOther.MakePictures(args[1])} damaged pictures written to {args[1]}.");
        return 0;
    case "corpus-office" when args.Length >= 2:
        Console.WriteLine($"{CorpusOther.MakeOffice(args[1])} damaged Office files written to {args[1]}.");
        return 0;
    case "corpus-convert" when args.Length >= 4:
        // corpus-convert <folder> <out-folder> <results.jsonl>: every Office file through the real OfficeConverter.
        return await CorpusOther.ConvertAll(args[1], args[2], args[3]);
    case "corpus-inspect" when args.Length >= 3:
        // corpus-inspect <folder> <results.jsonl>: inspect every file in this process (start/done lines; resumable).
        return await Corpus.InspectAll(args[1], args[2], new FolderToPaper.Pdf.PdfiumInspector());
    case "corpus-inspect-isolated" when args.Length >= 3:
        {
            // corpus-inspect-isolated <folder> <results.jsonl>: the same through the worker processes (as the app reads PDFs).
            using var isolated = new FolderToPaper.Pdf.IsolatedPdfInspector();
            var code = await Corpus.InspectAll(args[1], args[2], isolated);
            Console.WriteLine($"Workers ended because of a slow or crashing file: {isolated.Restarts}");
            return code;
        }
    case "corpus-inspect-files" when args.Length >= 3:
        // corpus-inspect-files <folder> <results.jsonl>: the same through the app's FileInspector (pictures, Office).
        return await Corpus.InspectAll(args[1], args[2], new FileInspector(new FolderToPaper.Pdf.PdfiumInspector(), new PictureInspector()));
    case "make-big" when args.Length >= 2:
        // make-big <folder>: pages-2000.pdf and huge-200in.pdf (step 10 failure cases).
        Corpus.MakeBig(args[1]);
        return 0;
    case "leak-probe" when args.Length >= 4:
        // leak-probe <print|pdfium|open> <folder> <count>: memory every 100 files for one part of printing.
        return await LeakProbe.Run(args[1], args[2], int.Parse(args[3]),
            Path.Combine(Path.GetTempPath(), "FolderToPaper", "leak-probe"));
    case "corpus-print" when args.Length >= 4:
        // corpus-print <list.txt> <out-folder> <results.jsonl>: print each file in the list to Microsoft Print to PDF.
        return await Corpus.PrintAll(File.ReadAllLines(args[1]).Where(l => l.Length > 0).ToList(), args[2], args[3]);
    case "pe-imports" when args.Length >= 2:
        {
            // pe-imports <folder>: every native file and the DLLs it imports that are NOT in the folder itself
            // (those must come from Windows). Managed files are skipped.
            var folder = args[1];
            var local = new HashSet<string>(Directory.GetFiles(folder).Select(Path.GetFileName)!, StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.GetFiles(folder).Where(f => f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)).Order())
            {
                List<string>? imports;
                try { imports = PeImports.For(file); }
                catch (BadImageFormatException) { continue; }
                if (imports is null) continue;
                var external = imports.Where(i => !local.Contains(i)).Order(StringComparer.OrdinalIgnoreCase).ToList();
                Console.WriteLine($"{Path.GetFileName(file)}\t{string.Join(",", external)}");
            }
            return 0;
        }
    case "office-hold" when args.Length >= 3:
        {
            // office-hold <file> <out.pdf>: converts with the real OfficeConverter, prints "pid N", then waits to be killed
            // (tests kill this process to prove our hidden Office does not outlive a crashed FolderToPaper).
            var converter = new FolderToPaper.Convert.OfficeConverter();
            var r = await converter.ConvertAsync(args[1], args[2], CancellationToken.None);
            Console.WriteLine($"{r.Outcome} pid {string.Join(",", converter.OurProcesses())}");
            Console.Out.Flush();
            Thread.Sleep(Timeout.Infinite);
            return 0;
        }
    case "office-convert" when args.Length >= 3:
        {
            // office-convert <out-folder> <file>...: convert each file with the real OfficeConverter (time, outcome, pages).
            var logPath = Path.Combine(args[1], "office.log");
            using var converter = new FolderToPaper.Convert.OfficeConverter(new FileLogger(logPath));
            Directory.CreateDirectory(args[1]);
            foreach (var file in args.Skip(2))
            {
                var target = Path.Combine(args[1], Path.GetFileNameWithoutExtension(file) + Path.GetExtension(file).Replace('.', '-') + ".pdf");
                var timer = Stopwatch.StartNew();
                var r = await converter.ConvertAsync(file, target, CancellationToken.None);
                using var pdf = r.Outcome == ConvertOutcome.Converted ? FolderToPaper.Pdf.PdfFile.Open(target, out _) : null;
                Console.WriteLine($"{Path.GetFileName(file)}: {r.Outcome} in {timer.ElapsedMilliseconds} ms, pages {pdf?.PageCount}, " +
                                  $"first page {(pdf is null ? "" : PaperNames.Describe(pdf.PageSizes[0]))}, our Office pids [{string.Join(",", converter.OurProcesses())}]");
            }
            converter.EndSession();
            Console.WriteLine($"after EndSession, our Office pids: [{string.Join(",", converter.OurProcesses())}]");
            return 0;
        }
    default:
        Console.WriteLine("Commands: printers [--fake] | make-fixtures [folder] | make-many <folder> <count> [--tiny] | " +
                          "print-one <file> --printer <name> ... | roundtrip [--bitmap] | render-compare [--bitmap] | soak [pages] | " +
                          "run-folder <folder> --printer <name> --out-dir <dir> ...");
        return args.Length == 0 ? 0 : 1;
}

static string FindRepoRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "FolderToPaper.sln")))
        dir = dir.Parent;
    return dir?.FullName ?? Directory.GetCurrentDirectory();
}

static async Task<int> Printers(bool fake)
{
    var log = new FileLogger(Path.Combine(ToolPaths.DataFolder(), "tools.log"));
    IPrinterCatalog catalog = fake ? new FakePrinterCatalog() : new WindowsPrinterCatalog(log);

    var total = Stopwatch.StartNew();
    var printers = catalog.GetPrinters();
    Console.WriteLine($"Default printer: {catalog.GetDefaultPrinterName() ?? "(none)"}");
    Console.WriteLine($"Printers found: {printers.Count} (listed in {total.ElapsedMilliseconds} ms)");
    Console.WriteLine();

    foreach (var p in printers)
    {
        var timer = Stopwatch.StartNew();
        var status = catalog.GetStatus(p.Name);
        var caps = await catalog.GetCapabilitiesAsync(p.Name);
        Console.WriteLine($"{(p.IsDefault ? "* " : "  ")}{p.Name}");
        Console.WriteLine($"    Default:    {(p.IsDefault ? "yes" : "no")}");
        Console.WriteLine($"    Status:     {status}");
        Console.WriteLine($"    Kind:       {(p.IsVirtual ? "Virtual" : "Real")}");
        if (!caps.IsKnown)
        {
            Console.WriteLine("    Capabilities: UNKNOWN (driver did not answer; see log)");
        }
        else
        {
            Console.WriteLine($"    Both sides: {(caps.CanDuplex ? string.Join(", ", caps.DuplexModes) : "no")}");
            Console.WriteLine($"    Colour:     {(caps.SupportsColour ? "yes" : "no (black and white only)")}");
            Console.WriteLine($"    Max copies: {caps.MaxCopies}");
            Console.WriteLine($"    Trays:      {(caps.Trays.Count == 0 ? "(none reported)" : string.Join(", ", caps.Trays))}");
            Console.WriteLine($"    Paper sizes ({caps.PaperSizes.Count}):");
            foreach (var paper in caps.PaperSizes)
                Console.WriteLine($"      {paper.Name,-40} {paper.WidthMm,6:0.0} x {paper.HeightMm,6:0.0} mm");
        }
        Console.WriteLine($"    (read in {timer.ElapsedMilliseconds} ms)");
        Console.WriteLine();
    }

    Console.WriteLine($"Done in {total.ElapsedMilliseconds} ms. Log: {log.Path}");
    return 0;
}
