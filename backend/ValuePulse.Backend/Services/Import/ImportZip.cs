using System.IO.Compression;

namespace ValuePulse.Backend.API.Services.Import;

/// <summary>A refusal the person can act on, in plain words.</summary>
public sealed class ImportRefusedException(string message) : Exception(message);

public sealed record ZipLimits(long MaxUploadBytes, int MaxEntries, long MaxTotalBytes, long MaxEntryBytes, int MaxRatio, long MaxImageBytes)
{
    public static readonly ZipLimits Default = new(25L << 20, 2000, 100L << 20, 5L << 20, 100, 1L << 20);

    public string Describe() =>
        $"A zip can be up to {MaxUploadBytes >> 20} MB, hold up to {MaxEntries} files, unpack to up to {MaxTotalBytes >> 20} MB " +
        $"(up to {MaxEntryBytes >> 20} MB per file) and compress at most {MaxRatio}:1.";
}

public sealed record ZipFileEntry(string Path, byte[] Bytes);
public sealed record SkippedEntry(string Path, string Reason);

public sealed class ZipContents
{
    public List<ZipFileEntry> Files { get; } = new();
    public List<SkippedEntry> Skipped { get; } = new();
}

/// <summary>
/// Reads an uploaded zip safely. Sizes are counted from the bytes actually unpacked (never from the zip's own headers),
/// so a zip that lies about its sizes is stopped while it is read. Names with "..", absolute paths, drive letters,
/// backslashes or symlinks are skipped and reported; nested archives are never opened.
/// </summary>
public static class ImportZip
{
    private static readonly HashSet<string> Readable = new(StringComparer.OrdinalIgnoreCase) { ".html", ".htm", ".md", ".markdown", ".png", ".jpg", ".jpeg", ".gif", ".webp" };
    private static readonly HashSet<string> Archives = new(StringComparer.OrdinalIgnoreCase) { ".zip", ".jar", ".gz", ".tgz", ".tar", ".7z", ".rar", ".bz2", ".xz", ".war" };

    public static ZipContents Read(Stream upload, ZipLimits limits)
    {
        if (upload.CanSeek && upload.Length > limits.MaxUploadBytes)
            throw new ImportRefusedException($"That file is larger than {limits.MaxUploadBytes >> 20} MB. {limits.Describe()}");
        ZipArchive zip;
        try { zip = new ZipArchive(upload, ZipArchiveMode.Read, leaveOpen: true); }
        catch (Exception e) when (e is InvalidDataException or NotSupportedException or IOException)
        { throw new ImportRefusedException("That file is not a zip archive, or it is damaged."); }
        using (zip)
        {
            if (zip.Entries.Count > limits.MaxEntries)
                throw new ImportRefusedException($"The zip holds {zip.Entries.Count} entries, more than the {limits.MaxEntries} allowed. {limits.Describe()}");
            var result = new ZipContents();
            long total = 0, uploadSize = upload.CanSeek ? Math.Max(1, upload.Length) : limits.MaxUploadBytes;
            foreach (var entry in zip.Entries)
            {
                if (entry.FullName.EndsWith('/') && entry.Length == 0) continue; // a folder
                var name = entry.FullName;
                var bad = UnsafeReason(entry, name);
                if (bad != null) { result.Skipped.Add(new SkippedEntry(Shown(name), bad)); continue; }
                var ext = Path.GetExtension(name);
                if (Archives.Contains(ext)) { result.Skipped.Add(new SkippedEntry(name, "A zip inside a zip is not opened.")); continue; }
                if (!Readable.Contains(ext)) { result.Skipped.Add(new SkippedEntry(name, "File type is not imported.")); continue; }
                var cap = Math.Min(limits.MaxEntryBytes, limits.MaxTotalBytes - total);
                byte[]? bytes;
                try { bytes = ReadCounted(entry, cap, out var over); if (over) throw Over(entry, limits, total); }
                catch (InvalidDataException) { result.Skipped.Add(new SkippedEntry(name, "The file is damaged.")); continue; }
                if (bytes == null) continue;
                total += bytes.Length;
                if (total > limits.MaxTotalBytes) throw Over(entry, limits, total);
                // the ratio of the whole archive, from bytes really unpacked
                if (total > (1L << 20) && total / uploadSize > limits.MaxRatio)
                    throw new ImportRefusedException($"The zip unpacks to far more than its size (more than {limits.MaxRatio}:1), which looks like a zip bomb. {limits.Describe()}");
                result.Files.Add(new ZipFileEntry(name.Replace('\\', '/'), bytes));
            }
            return result;
        }
    }

    private static ImportRefusedException Over(ZipArchiveEntry entry, ZipLimits l, long total) =>
        new($"The zip unpacks to more than the allowed size (at \"{Shown(entry.FullName)}\"). {l.Describe()}");

    private static string Shown(string n) => n.Length > 120 ? n[..120] + "…" : n;

    private static byte[]? ReadCounted(ZipArchiveEntry entry, long cap, out bool over)
    {
        over = false;
        using var s = entry.Open();
        using var ms = new MemoryStream();
        var buf = new byte[81920];
        int n;
        while ((n = s.Read(buf, 0, buf.Length)) > 0)
        {
            if (ms.Length + n > cap) { over = true; return null; }
            ms.Write(buf, 0, n);
        }
        return ms.ToArray();
    }

    /// <summary>Why an entry name is not safe to read, or null.</summary>
    public static string? UnsafeReason(ZipArchiveEntry entry, string name)
    {
        if (name.Contains('\0')) return "The name holds an invalid character.";
        if (name.Contains('\\')) return "The name uses a backslash path.";
        if (name.StartsWith('/') || (name.Length > 1 && name[1] == ':' && char.IsAsciiLetter(name[0]))) return "An absolute path is not allowed.";
        if (name.Split('/').Any(p => p == "..")) return "A path with '..' is not allowed.";
        // unix mode in the high 16 bits of the external attributes: S_IFLNK = 0xA000
        var mode = (entry.ExternalAttributes >> 16) & 0xF000;
        if (mode == 0xA000) return "A symbolic link is not followed.";
        return null;
    }
}
