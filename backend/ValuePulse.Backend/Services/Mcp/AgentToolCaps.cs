using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml;

namespace ValuePulse.Backend.API.Services.Mcp;

/// <summary>
/// The size rules of the agent tools: what a result weighs as the JSON text the agent gets (UTF-8 bytes, escaping
/// included), cutting text to fit, and reading streams and Word files without ever holding more than a bounded amount.
/// </summary>
public static class AgentToolCaps
{
    /// <summary>The options tool results are written with (OntologyMcpController.Result): the sizes are measured the same way.</summary>
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>UTF-8 bytes of a value written as a tool result.</summary>
    public static int Bytes(object? value) => JsonSerializer.SerializeToUtf8Bytes(value, Json).Length;

    /// <summary>The longest start of <paramref name="text"/> whose JSON string (without its quotes) is at most <paramref name="maxBytes"/>.</summary>
    public static string FitJson(string text, int maxBytes)
    {
        if (maxBytes <= 0 || text.Length == 0) return "";
        if (Bytes(text) - 2 <= maxBytes) return text;
        // every character is written as at least one byte: the answer is never longer than maxBytes characters
        int lo = 0, hi = Math.Min(text.Length, maxBytes);
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (Bytes(Cut(text, mid)) - 2 <= maxBytes) lo = mid; else hi = mid - 1;
        }
        return Cut(text, lo);
    }

    /// <summary>The first <paramref name="length"/> characters, never splitting a surrogate pair.</summary>
    private static string Cut(string text, int length)
    {
        if (length >= text.Length) return text;
        if (length > 0 && char.IsHighSurrogate(text[length - 1])) length--;
        return text[..length];
    }

    /// <summary>
    /// Reads at most <paramref name="maxBytes"/> bytes of a stream as UTF-8 text, never reading further (one more byte is
    /// asked for to know whether there is more). A character cut in half at the end is dropped.
    /// </summary>
    public static async Task<(string Text, bool More)> ReadPrefixAsync(Stream s, int maxBytes, CancellationToken ct)
    {
        var buffer = new byte[maxBytes + 1];
        var read = 0;
        while (read < buffer.Length)
        {
            var n = await s.ReadAsync(buffer.AsMemory(read, buffer.Length - read), ct);
            if (n == 0) break;
            read += n;
        }
        var more = read > maxBytes;
        var length = Math.Min(read, maxBytes);
        if (more)
        {
            // back off to the start of the character the cut falls in (continuation bytes are 10xxxxxx)
            var start = length;
            while (start > 0 && start > length - 4 && (buffer[start] & 0xC0) == 0x80) start--;
            length = start;
        }
        var text = Encoding.UTF8.GetString(buffer, 0, length);
        if (text.Length > 0 && text[0] == '﻿') text = text[1..]; // byte order mark
        return (text, more);
    }

    /// <summary>
    /// The text of a Word document's word/document.xml, read as a stream: no DTD, no external entities, at most
    /// <paramref name="maxXmlBytes"/> unpacked bytes, and reading stops once <paramref name="maxChars"/> characters of
    /// text were found. Throws <see cref="AgentToolException"/> (cap_exceeded / invalid_input) for what can't be read.
    /// </summary>
    public static (string Text, bool More) DocxText(Stream zipStream, long maxXmlBytes, int maxChars)
    {
        System.IO.Compression.ZipArchive zip;
        try { zip = new System.IO.Compression.ZipArchive(zipStream, System.IO.Compression.ZipArchiveMode.Read, leaveOpen: true); }
        catch (InvalidDataException) { throw new AgentToolException("invalid_input", "That file is not a readable Word document."); }
        using (zip)
        {
            var entry = zip.GetEntry("word/document.xml") ?? throw new AgentToolException("invalid_input", "That file has no readable text.");
            // the size the archive declares; the bounded stream below holds even when the declaration lies
            if (entry.Length > maxXmlBytes)
                throw new AgentToolException("cap_exceeded", $"That Word document's text part is larger than {maxXmlBytes / (1024 * 1024)} MB unpacked, so it is not read.");
            using var raw = entry.Open();
            using var bounded = new BoundedReadStream(raw, maxXmlBytes);
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = maxXmlBytes,
                MaxCharactersFromEntities = 1024, IgnoreComments = true, IgnoreProcessingInstructions = true, Async = false,
            };
            const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            var text = new StringBuilder();
            var line = new StringBuilder();
            var more = false;
            try
            {
                using var reader = XmlReader.Create(bounded, settings);
                // reading a text element moves the reader past it, onto the next node: that node is looked at next, not skipped
                var positioned = false;
                while (positioned || reader.Read())
                {
                    positioned = false;
                    if (reader.EOF) break;
                    if (reader.NamespaceURI != W) continue;
                    if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "t" && !reader.IsEmptyElement)
                    {
                        line.Append(reader.ReadElementContentAsString());
                        positioned = true;
                    }
                    else if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "tab")
                        line.Append('\t');
                    else if (reader.NodeType == XmlNodeType.EndElement && reader.LocalName == "p")
                    {
                        if (line.Length > 0) { if (text.Length > 0) text.Append('\n'); text.Append(line); line.Clear(); }
                    }
                    if (text.Length + line.Length > maxChars) { more = true; break; } // enough: the rest is never read
                }
            }
            catch (BoundedReadStream.LimitException)
            {
                throw new AgentToolException("cap_exceeded", $"That Word document's text part is larger than {maxXmlBytes / (1024 * 1024)} MB unpacked, so it is not read.");
            }
            catch (XmlException)
            {
                throw new AgentToolException("invalid_input", "That Word document could not be read (its content is not plain document XML).");
            }
            catch (InvalidDataException)
            {
                throw new AgentToolException("invalid_input", "That file is not a readable Word document.");
            }
            if (line.Length > 0) { if (text.Length > 0) text.Append('\n'); text.Append(line); }
            var all = text.ToString();
            return all.Length > maxChars ? (all[..maxChars], true) : (all, more);
        }
    }

    /// <summary>Reads at most a given number of bytes from a stream; reading past it throws instead of going on.</summary>
    public sealed class BoundedReadStream(Stream inner, long limit) : Stream
    {
        public sealed class LimitException() : IOException("The stream is longer than allowed.");

        private long _read;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _read; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            // one byte past the limit is asked for, so a stream of exactly the limit still ends cleanly
            var allowed = (int)Math.Min(count, limit - _read + 1);
            if (allowed <= 0) throw new LimitException();
            var n = inner.Read(buffer, offset, allowed);
            _read += n;
            if (_read > limit) throw new LimitException();
            return n;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }
    }
}

/// <summary>
/// The rows a query may return to an agent: at most <see cref="MaxRows"/>, and the whole answer (column names, the
/// envelope and every row as JSON) at most <see cref="MaxBytes"/>. Rows are offered one by one while they are read from
/// the source; once the budget is spent <see cref="Done"/> is set and the reader stops fetching.
/// </summary>
public sealed class AgentQueryBudget
{
    /// <summary>Room kept for the note, the counts and the truncated flag, which are known only at the end.</summary>
    private const int Reserve = 512;

    public AgentQueryBudget(int maxRows = AgentToolCatalogue.MaxRows, int maxBytes = AgentToolCatalogue.MaxBytes)
    { MaxRows = maxRows; MaxBytes = maxBytes; }

    public int MaxRows { get; }
    public int MaxBytes { get; }
    public List<string> Columns { get; private set; } = new();
    public List<List<object?>> Rows { get; } = new();
    public bool Truncated { get; private set; }
    public string? Reason { get; private set; }
    /// <summary>True once nothing more is wanted: stop reading.</summary>
    public bool Done { get; private set; }
    /// <summary>The bytes the answer weighs so far (envelope and reserve included).</summary>
    public int Used { get; private set; }

    private void Cut(string reason) { Truncated = true; Reason ??= reason; Done = true; }

    /// <summary>The answer's envelope: the shape the tool returns, with the rows given.</summary>
    public object Answer(IReadOnlyList<List<object?>> rows) => new
    {
        columns = Columns, rowCount = rows.Count, truncated = Truncated,
        note = Truncated ? $"The result was cut: {Reason}. Only the first {rows.Count} rows are shown." : null,
        maxRows = MaxRows, maxKilobytes = MaxBytes / 1024, rows,
    };

    /// <summary>The column names; when they alone exceed the budget no row is kept.</summary>
    public void Start(IEnumerable<string> columns)
    {
        Columns = columns.ToList();
        Used = AgentToolCaps.Bytes(Answer(Array.Empty<List<object?>>())) + Reserve;
        if (Used > MaxBytes)
        {
            Columns = Columns.Select(c => c.Length > 64 ? AgentToolCaps.FitJson(c, 64) : c).ToList();
            // still too big (very many columns): keep the longest start of the list that fits, so the hard cap always holds
            Used = AgentToolCaps.Bytes(Answer(Array.Empty<List<object?>>())) + Reserve;
            if (Used > MaxBytes)
            {
                int lo = 0, hi = Columns.Count;
                var all = Columns;
                while (lo < hi)
                {
                    var mid = (lo + hi + 1) / 2;
                    Columns = all.Take(mid).ToList();
                    if (AgentToolCaps.Bytes(Answer(Array.Empty<List<object?>>())) + Reserve <= MaxBytes) lo = mid; else hi = mid - 1;
                }
                Columns = all.Take(lo).ToList();
                Used = AgentToolCaps.Bytes(Answer(Array.Empty<List<object?>>())) + Reserve;
            }
            Cut($"over {MaxBytes / 1024} KB");
        }
    }

    /// <summary>Offers one row. Returns false (and sets <see cref="Done"/>) when it was not kept or nothing more is wanted.</summary>
    public bool Add(IReadOnlyList<object?> values)
    {
        if (Done) return false;
        if (Rows.Count >= MaxRows) { Cut($"more than {MaxRows} rows"); return false; }
        var row = values.Select(v => v is DBNull ? null : v).ToList();
        int size;
        try { size = AgentToolCaps.Bytes(row); }
        catch (Exception) // a driver type JSON can't write: its text
        {
            row = row.Select(v => v == null ? null : (object?)v.ToString()).ToList();
            size = AgentToolCaps.Bytes(row);
        }
        var cost = size + (Rows.Count > 0 ? 1 : 0); // the comma between rows
        if (Used + cost > MaxBytes) { Cut($"over {MaxBytes / 1024} KB"); return false; }
        Used += cost;
        Rows.Add(row);
        return true;
    }
}
