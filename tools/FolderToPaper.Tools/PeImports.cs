using System.Reflection.PortableExecutable;
using System.Text;

namespace FolderToPaper.Tools;

/// <summary>Lists the DLLs a native Windows file imports (normal and delay-load), to check what a clean PC must have.</summary>
public static class PeImports
{
    /// <summary>Null for a managed (.NET) file; otherwise the imported DLL names.</summary>
    public static List<string>? For(string path)
    {
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        if (pe.HasMetadata && !IsMixed(pe))
            return null;
        var headers = pe.PEHeaders.PEHeader!;
        var names = new List<string>();
        Read(pe, headers.ImportTableDirectory.RelativeVirtualAddress, 20, 12, names);
        Read(pe, headers.DelayImportTableDirectory.RelativeVirtualAddress, 32, 4, names);
        return names.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static bool IsMixed(PEReader pe) => (pe.PEHeaders.CorHeader?.Flags & System.Reflection.PortableExecutable.CorFlags.ILOnly) == 0;

    /// <summary>Walks a table of descriptors (size bytes each) whose DLL name RVA is at nameOffset; stops at a zero entry.</summary>
    private static void Read(PEReader pe, int rva, int size, int nameOffset, List<string> names)
    {
        if (rva == 0) return;
        for (var at = rva; ; at += size)
        {
            var entry = pe.GetSectionData(at).GetReader();
            if (entry.Length < size) return;
            var bytes = entry.ReadBytes(size);
            if (bytes.All(b => b == 0)) return;
            var nameRva = BitConverter.ToInt32(bytes, nameOffset);
            if (nameRva == 0) return;
            var name = pe.GetSectionData(nameRva).GetReader();
            var sb = new StringBuilder();
            while (name.RemainingBytes > 0 && name.ReadByte() is var c && c != 0)
                sb.Append((char)c);
            names.Add(sb.ToString());
        }
    }
}
