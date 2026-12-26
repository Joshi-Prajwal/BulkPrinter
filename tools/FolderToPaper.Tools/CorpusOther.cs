using System.Diagnostics;
using System.IO.Compression;
using FolderToPaper.Core;

namespace FolderToPaper.Tools;

/// <summary>Step 10, A4: damaged pictures and Office files (developer and test use only). Deterministic.</summary>
public static class CorpusOther
{
    /// <summary>500 damaged pictures from the good test pictures: byte flips, cuts, absurd header sizes, swapped formats.</summary>
    public static int MakePictures(string folder, int seed = 11)
    {
        Directory.CreateDirectory(folder);
        var source = Path.Combine(folder, ".good");
        PictureFixtures.MakeAll(source);
        var rnd = new Random(seed);
        var good = PictureFixtures.Good.Select(g => (g.Name, Bytes: File.ReadAllBytes(Path.Combine(source, g.Name)))).ToList();
        var n = 0;
        void Save(string name, byte[] b) { File.WriteAllBytes(Path.Combine(folder, name), b); n++; }
        var i = 0;
        while (n < 500)
        {
            var (name, bytes) = good[i++ % good.Count];
            var ext = Path.GetExtension(name);
            var b = (byte[])bytes.Clone();
            switch (rnd.Next(6))
            {
                case 0: // flips in the header area
                    for (var f = 0; f < 1 + rnd.Next(8); f++) b[rnd.Next(Math.Min(b.Length, 512))] = (byte)rnd.Next(256);
                    break;
                case 1: // flips anywhere
                    for (var f = 0; f < 1 + rnd.Next(200); f++) b[rnd.Next(b.Length)] = (byte)rnd.Next(256);
                    break;
                case 2: // cut
                    b = b[..Math.Max(1, rnd.Next(b.Length))];
                    break;
                case 3: // absurd sizes written into the header bytes where width and height usually are
                    foreach (var at in (int[])[16, 18, 20, 22, 163, 165])
                        if (at + 3 < b.Length) { b[at] = 0x7F; b[at + 1] = 0xFF; b[at + 2] = 0xFF; b[at + 3] = 0xFF; }
                    break;
                case 4: // another format's content under this name
                    b = good[rnd.Next(good.Count)].Bytes;
                    break;
                default: // zeros in the middle
                    var start = rnd.Next(b.Length);
                    Array.Clear(b, start, Math.Min(b.Length - start, 1 + rnd.Next(4096)));
                    break;
            }
            Save($"pic-{n:000}{ext}", b);
        }
        PrintCommands.TryDelete(source);
        return n;
    }

    /// <summary>100 damaged Office files from OpenXml ones: flips, cuts, ZIP parts removed or damaged.</summary>
    public static int MakeOffice(string folder, int seed = 12)
    {
        Directory.CreateDirectory(folder);
        var source = Path.Combine(folder, ".good");
        OfficeFixtures.MakeBasic(source);
        var rnd = new Random(seed);
        var good = new[] { "letter.docx", "figures.xlsx", "slides.pptx" }.Select(x => (Name: x, Bytes: File.ReadAllBytes(Path.Combine(source, x)))).ToList();
        var n = 0;
        while (n < 100)
        {
            var (name, bytes) = good[n % 3];
            var ext = Path.GetExtension(name);
            var target = Path.Combine(folder, $"office-{n:000}{ext}");
            switch (n / 3 % 4)
            {
                case 0: // flips
                    var b = (byte[])bytes.Clone();
                    for (var f = 0; f < 1 + rnd.Next(50); f++) b[rnd.Next(b.Length)] = (byte)rnd.Next(256);
                    File.WriteAllBytes(target, b);
                    break;
                case 1: // cut
                    File.WriteAllBytes(target, bytes[..Math.Max(1, rnd.Next(bytes.Length))]);
                    break;
                case 2: // a part removed from the ZIP
                    File.WriteAllBytes(target, bytes);
                    using (var zip = ZipFile.Open(target, ZipArchiveMode.Update))
                    {
                        var entries = zip.Entries.ToList();
                        entries[rnd.Next(entries.Count)].Delete();
                    }
                    break;
                default: // a part's XML replaced by garbage
                    File.WriteAllBytes(target, bytes);
                    using (var zip = ZipFile.Open(target, ZipArchiveMode.Update))
                    {
                        var entry = zip.Entries.Where(e => e.FullName.EndsWith(".xml")).OrderBy(_ => rnd.Next()).First();
                        var entryName = entry.FullName;
                        entry.Delete();
                        using var w = new StreamWriter(zip.CreateEntry(entryName).Open());
                        w.Write("<broken><<" + new string('x', rnd.Next(10_000)));
                    }
                    break;
            }
            n++;
        }
        PrintCommands.TryDelete(source);
        return n;
    }

    /// <summary>Converts every Office file with the real converter (start/done lines, resumable). Office must be closed.</summary>
    public static async Task<int> ConvertAll(string folder, string outFolder, string results)
    {
        Directory.CreateDirectory(outFolder);
        var done = File.Exists(results) ? File.ReadAllLines(results).Where(l => l.StartsWith("{\"start\"")).Select(l => l.Split('"')[3]).ToHashSet() : [];
        using var output = new StreamWriter(results, append: true) { AutoFlush = true };
        using var converter = new FolderToPaper.Convert.OfficeConverter();
        using var self = Process.GetCurrentProcess();
        foreach (var file in Directory.GetFiles(folder).Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(file);
            if (done.Contains(name)) continue;
            output.WriteLine($"{{\"start\":\"{name}\"}}");
            var timer = Stopwatch.StartNew();
            var target = Path.Combine(outFolder, name + ".pdf");
            var r = await converter.ConvertAsync(file, target, CancellationToken.None);
            try { File.Delete(target); } catch (IOException) { }
            self.Refresh();
            output.WriteLine($"{{\"done\":\"{name}\",\"outcome\":\"{r.Outcome}\",\"ms\":{timer.ElapsedMilliseconds},\"privateMb\":{self.PrivateMemorySize64 / 1048576},\"office\":{converter.OurProcesses().Count}}}");
        }
        converter.EndSession();
        return 0;
    }
}
