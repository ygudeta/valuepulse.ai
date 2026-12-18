using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace ValuePulse.Backend.API.Services.CodeMaps;

/// <summary>
/// The objects of one downloaded Git pack, held in memory and read as data only. The pack comes from a server the
/// person chose, so every length is checked and the unpacked size is capped.
/// </summary>
internal sealed class GitPack
{
    public sealed record Obj(int Type, byte[] Data);
    public sealed record Entry(string Path, string Mode, string Sha);
    public const int Commit = 1, Tree = 2, Blob = 3, Tag = 4;
    private const int OfsDelta = 6, RefDelta = 7, MaxDepth = 40, MaxEntries = 1_000_000;

    private readonly Dictionary<string, Obj> _objects = new();
    private readonly long _maxBytes;
    private long _bytes;
    private int _entries; // folders that point at each other many times over must not keep us walking

    private GitPack(long maxBytes) => _maxBytes = maxBytes;

    public Obj Get(string sha, int type) =>
        _objects.TryGetValue(sha, out var o) && o.Type == type ? o : throw new InvalidDataException($"Object {sha} is missing.");

    public bool Has(string sha) => _objects.ContainsKey(sha);

    public static GitPack Read(byte[] pack, long maxBytes, CancellationToken ct)
    {
        if (pack.Length < 32 || Encoding.ASCII.GetString(pack, 0, 4) != "PACK") throw new InvalidDataException("Not a pack.");
        var result = new GitPack(maxBytes);
        var count = (int)((uint)pack[8] << 24 | (uint)pack[9] << 16 | (uint)pack[10] << 8 | pack[11]);
        var byOffset = new Dictionary<int, Obj>();
        var waiting = new List<(int At, string Base, byte[] Delta)>(); // deltas against an object named further on
        var input = new OneByteStream(pack);
        var at = 12;
        for (var i = 0; i < count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var start = at;
            int c = pack[at++], type = (c >> 4) & 7, shift = 4;
            long size = c & 15;
            while ((c & 0x80) != 0)
            {
                c = pack[at++];
                size |= (long)(c & 0x7f) << shift;
                shift += 7;
                if (shift > 40) throw new InvalidDataException("Bad object size.");
            }
            var baseAt = 0;
            string? baseSha = null;
            if (type == OfsDelta)
            {
                c = pack[at++];
                long back = c & 0x7f;
                while ((c & 0x80) != 0)
                {
                    c = pack[at++];
                    back = ((back + 1) << 7) | (uint)(c & 0x7f);
                    if (back > start) throw new InvalidDataException("Bad delta offset.");
                }
                baseAt = start - (int)back;
            }
            else if (type == RefDelta)
            {
                baseSha = Convert.ToHexString(pack, at, 20).ToLowerInvariant();
                at += 20;
            }
            result.Count(size);
            input.Position = at;
            var data = Inflate(input, (int)size);
            at = (int)input.Position;
            if (type == OfsDelta) byOffset[start] = result.Add(result.Patch(byOffset[baseAt], data));
            else if (type == RefDelta)
            {
                if (result._objects.TryGetValue(baseSha!, out var b)) byOffset[start] = result.Add(result.Patch(b, data));
                else waiting.Add((start, baseSha!, data));
            }
            else if (type is Commit or Tree or Blob or Tag) byOffset[start] = result.Add(new Obj(type, data));
            else throw new InvalidDataException("Unknown object type.");
        }
        for (var left = waiting.Count; left > 0; left = waiting.Count)
        {
            foreach (var w in waiting.ToList())
                if (result._objects.TryGetValue(w.Base, out var b)) { result.Add(result.Patch(b, w.Delta)); waiting.Remove(w); }
            if (waiting.Count == left) throw new InvalidDataException("A delta has no base.");
        }
        return result;
    }

    private void Count(long size)
    {
        if (size < 0 || size > _maxBytes - _bytes) throw new PackTooLargeException();
        _bytes += size;
    }

    private Obj Add(Obj o)
    {
        var name = Encoding.ASCII.GetBytes($"{o.Type switch { Commit => "commit", Tree => "tree", Blob => "blob", _ => "tag" }} {o.Data.Length}\0");
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA1); // Git's object names, not a security check
        sha.AppendData(name);
        sha.AppendData(o.Data);
        _objects[Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant()] = o;
        return o;
    }

    private static byte[] Inflate(Stream input, int size)
    {
        using var z = new ZLibStream(input, CompressionMode.Decompress, leaveOpen: true);
        var data = new byte[size];
        z.ReadExactly(data);
        // reading to the end also takes the checksum, so the next object starts at the right place
        if (z.Read(new byte[1], 0, 1) != 0) throw new InvalidDataException("An object is longer than it says.");
        return data;
    }

    private Obj Patch(Obj source, byte[] delta)
    {
        var p = 0;
        long Length()
        {
            long value = 0;
            var shift = 0;
            int c;
            do
            {
                c = delta[p++];
                value |= (long)(c & 0x7f) << shift;
                shift += 7;
                if (shift > 42) throw new InvalidDataException("Bad delta size.");
            } while ((c & 0x80) != 0);
            return value;
        }
        if (Length() != source.Data.Length) throw new InvalidDataException("A delta does not fit its base.");
        var size = Length();
        Count(size);
        var result = new byte[size];
        var to = 0;
        while (p < delta.Length)
        {
            int op = delta[p++];
            if ((op & 0x80) != 0)
            {
                int offset = 0, length = 0;
                for (var i = 0; i < 4; i++) if ((op & (1 << i)) != 0) offset |= delta[p++] << (8 * i);
                for (var i = 0; i < 3; i++) if ((op & (0x10 << i)) != 0) length |= delta[p++] << (8 * i);
                if (length == 0) length = 0x10000;
                Array.Copy(source.Data, offset, result, to, length);
                to += length;
            }
            else if (op > 0)
            {
                Array.Copy(delta, p, result, to, op);
                p += op;
                to += op;
            }
            else throw new InvalidDataException("Bad delta.");
        }
        return to == size ? new Obj(source.Type, result) : throw new InvalidDataException("A delta is short.");
    }

    // ---- commits and trees ----

    public sealed record CommitInfo(string Tree, List<string> Parents, long Time, string Subject);

    public CommitInfo ReadCommit(string sha)
    {
        var text = Encoding.UTF8.GetString(Get(sha, Commit).Data);
        var split = text.IndexOf("\n\n", StringComparison.Ordinal);
        var head = (split < 0 ? text : text[..split]).Split('\n');
        var tree = head.First(l => l.StartsWith("tree ", StringComparison.Ordinal))[5..];
        var parents = head.Where(l => l.StartsWith("parent ", StringComparison.Ordinal)).Select(l => l[7..]).ToList();
        var committer = head.FirstOrDefault(l => l.StartsWith("committer ", StringComparison.Ordinal))?.Split(' ');
        var time = committer is { Length: > 2 } && long.TryParse(committer[^2], out var t) ? t : 0;
        var message = split < 0 ? "" : text[(split + 2)..].TrimStart('\n');
        var end = message.IndexOf("\n\n", StringComparison.Ordinal);
        var subject = (end < 0 ? message : message[..end]).Trim().Replace('\n', ' ');
        return new CommitInfo(tree, parents, time, subject);
    }

    private IEnumerable<(string Mode, string Name, string Sha)> Children(string tree)
    {
        var data = Get(tree, Tree).Data;
        for (var p = 0; p < data.Length;)
        {
            if (++_entries > MaxEntries) throw new PackTooLargeException();
            var space = Array.IndexOf(data, (byte)' ', p);
            var nul = Array.IndexOf(data, (byte)0, space + 1);
            yield return (Encoding.ASCII.GetString(data, p, space - p), Encoding.UTF8.GetString(data, space + 1, nul - space - 1),
                Convert.ToHexString(data, nul + 1, 20).ToLowerInvariant());
            p = nul + 21;
        }
    }

    /// <summary>Every file under a tree, in Git's order.</summary>
    public IEnumerable<Entry> Files(string tree, string prefix = "", int depth = 0)
    {
        if (depth > MaxDepth) throw new InvalidDataException("Folders are nested too deeply.");
        foreach (var (mode, name, sha) in Children(tree))
        {
            if (mode == "40000") foreach (var e in Files(sha, prefix + name + "/", depth + 1)) yield return e;
            else yield return new Entry(prefix + name, mode, sha);
        }
    }

    /// <summary>The files that differ between two trees; folders that are the same are not opened.</summary>
    public void Changed(string? before, string? after, List<string> into, int limit, string prefix = "", int depth = 0)
    {
        if (before == after || into.Count >= limit) return;
        if (depth > MaxDepth) throw new InvalidDataException("Folders are nested too deeply.");
        var old = before == null ? new() : Children(before).ToDictionary(c => (c.Name, Folder: c.Mode == "40000"));
        var now = after == null ? new() : Children(after).ToDictionary(c => (c.Name, Folder: c.Mode == "40000"));
        foreach (var key in old.Keys.Union(now.Keys).OrderBy(k => k.Name, StringComparer.Ordinal))
        {
            var had = old.TryGetValue(key, out var a);
            var has = now.TryGetValue(key, out var b);
            if (had && has && a.Sha == b.Sha && a.Mode == b.Mode) continue;
            if (key.Folder) Changed(had ? a.Sha : null, has ? b.Sha : null, into, limit, prefix + key.Name + "/", depth + 1);
            else into.Add(prefix + key.Name);
        }
    }

    /// <summary>Gives the inflater one byte at a time, so it stops exactly where an object ends.</summary>
    private sealed class OneByteStream(byte[] data) : Stream
    {
        public override long Position { get; set; }
        public override int Read(Span<byte> buffer)
        {
            if (buffer.Length == 0 || Position >= data.Length) return 0;
            buffer[0] = data[Position++];
            return 1;
        }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => data.Length;
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

internal sealed class PackTooLargeException : Exception;
