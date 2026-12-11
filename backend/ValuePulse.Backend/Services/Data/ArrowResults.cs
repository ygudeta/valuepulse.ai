using System.Data.Common;
using Apache.Arrow;
using Apache.Arrow.Ipc;
using Apache.Arrow.Types;

namespace ValuePulse.Backend.API.Services.Data;

/// <summary>
/// Query results as an Apache Arrow IPC stream (columnar, typed): read by DuckDB-WASM in the browser with no per-value
/// parsing. Rows are written in record batches as they are read, so large results never sit in memory as a list.
/// </summary>
public static class ArrowResults
{
    public const string ContentType = "application/vnd.apache.arrow.stream";
    private const int BatchRows = 50_000;

    private enum Kind { Bool, Int32, Int64, Double, Text, Date, Timestamp }

    private static Kind KindOf(Type t, string dbType)
    {
        t = Nullable.GetUnderlyingType(t) ?? t;
        if (t == typeof(bool)) return Kind.Bool;
        if (t == typeof(byte) || t == typeof(sbyte) || t == typeof(short) || t == typeof(int) || t == typeof(ushort)) return Kind.Int32;
        if (t == typeof(long) || t == typeof(uint)) return Kind.Int64;
        if (t == typeof(float) || t == typeof(double) || t == typeof(decimal)) return Kind.Double;
        if (t == typeof(DateOnly) || (t == typeof(DateTime) && dbType.Equals("date", StringComparison.OrdinalIgnoreCase))) return Kind.Date;
        if (t == typeof(DateTime) || t == typeof(DateTimeOffset)) return Kind.Timestamp;
        return Kind.Text;
    }

    private static IArrowType ArrowType(Kind k) => k switch
    {
        Kind.Bool => BooleanType.Default,
        Kind.Int32 => Int32Type.Default,
        Kind.Int64 => Int64Type.Default,
        Kind.Double => DoubleType.Default,
        Kind.Date => Date32Type.Default,
        Kind.Timestamp => new TimestampType(TimeUnit.Microsecond, (string?)null),
        _ => StringType.Default,
    };

    /// <summary>One column's values for the current batch.</summary>
    private sealed class Column
    {
        public readonly Kind Kind;
        private readonly List<object?> _values = new(BatchRows);
        public Column(Kind kind) => Kind = kind;
        public void Add(object? v) => _values.Add(v is DBNull ? null : v);
        public void Clear() => _values.Clear();

        public IArrowArray Build()
        {
            switch (Kind)
            {
                case Kind.Bool: { var b = new BooleanArray.Builder(); foreach (var v in _values) if (v == null) b.AppendNull(); else b.Append(Convert.ToBoolean(v)); return b.Build(); }
                case Kind.Int32: { var b = new Int32Array.Builder(); foreach (var v in _values) if (v == null) b.AppendNull(); else b.Append(Convert.ToInt32(v)); return b.Build(); }
                case Kind.Int64: { var b = new Int64Array.Builder(); foreach (var v in _values) if (v == null) b.AppendNull(); else b.Append(Convert.ToInt64(v)); return b.Build(); }
                case Kind.Double: { var b = new DoubleArray.Builder(); foreach (var v in _values) if (v == null) b.AppendNull(); else b.Append(Convert.ToDouble(v)); return b.Build(); }
                case Kind.Date:
                {
                    var b = new Date32Array.Builder();
                    foreach (var v in _values)
                        if (v == null) b.AppendNull();
                        else b.Append(v is DateOnly d ? d.ToDateTime(TimeOnly.MinValue) : Convert.ToDateTime(v));
                    return b.Build();
                }
                case Kind.Timestamp:
                {
                    var b = new TimestampArray.Builder(new TimestampType(TimeUnit.Microsecond, (string?)null));
                    foreach (var v in _values)
                        if (v == null) b.AppendNull();
                        else b.Append(v is DateTimeOffset o ? o : new DateTimeOffset(DateTime.SpecifyKind(Convert.ToDateTime(v), DateTimeKind.Utc)));
                    return b.Build();
                }
                default: { var b = new StringArray.Builder(); foreach (var v in _values) if (v == null) b.AppendNull(); else b.Append(Text(v)); return b.Build(); }
            }
        }

        private static string Text(object v) => v switch
        {
            byte[] bytes => Convert.ToBase64String(bytes),
            string s => s,
            IFormattable f => f.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
            _ => System.Text.Json.JsonSerializer.Serialize(v),
        };
    }

    /// <summary>Unique, non-empty column names (joins can repeat a name; DuckDB needs them distinct).</summary>
    private static List<string> Names(IEnumerable<string?> raw)
    {
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        return raw.Select((n, i) =>
        {
            var name = string.IsNullOrWhiteSpace(n) ? $"column_{i + 1}" : n!;
            if (seen.TryGetValue(name, out var c)) { seen[name] = c + 1; return $"{name}_{c + 1}"; }
            seen[name] = 1;
            return name;
        }).ToList();
    }

    private static async Task<int> WriteAsync(Stream output, List<string> names, List<Kind> kinds, IAsyncEnumerable<object?[]> rows, int maxRows, CancellationToken ct)
    {
        var schema = new Schema.Builder();
        for (var i = 0; i < names.Count; i++) schema.Field(f => f.Name(names[i]).DataType(ArrowType(kinds[i])).Nullable(true));
        var built = schema.Build();
        var columns = kinds.Select(k => new Column(k)).ToList();
        using var writer = new ArrowStreamWriter(output, built, leaveOpen: true);
        int total = 0, inBatch = 0;
        async Task Flush()
        {
            if (inBatch == 0) return;
            var batch = new RecordBatch(built, columns.Select(c => c.Build()), inBatch);
            await writer.WriteRecordBatchAsync(batch, ct);
            await output.FlushAsync(ct);
            columns.ForEach(c => c.Clear());
            inBatch = 0;
        }
        await foreach (var row in rows.WithCancellation(ct))
        {
            if (total >= maxRows) break;
            for (var i = 0; i < columns.Count; i++) columns[i].Add(i < row.Length ? row[i] : null);
            total++; inBatch++;
            if (inBatch >= BatchRows) await Flush();
        }
        await Flush();
        await writer.WriteEndAsync(ct);
        return total;
    }

    /// <summary>Streams a database reader (rows read as they arrive).</summary>
    public static Task<int> WriteAsync(DbDataReader reader, Stream output, int maxRows, CancellationToken ct)
    {
        var names = Names(Enumerable.Range(0, reader.FieldCount).Select(reader.GetName));
        var kinds = Enumerable.Range(0, reader.FieldCount).Select(i => KindOf(reader.GetFieldType(i), reader.GetDataTypeName(i))).ToList();
        async IAsyncEnumerable<object?[]> Rows()
        {
            while (await reader.ReadAsync(ct))
            {
                // one call per row: per-cell async null checks cost little on PostgreSQL but dominate on ODP.NET (Oracle)
                var row = new object?[reader.FieldCount];
                reader.GetValues(row!);
                for (var i = 0; i < row.Length; i++) if (row[i] is DBNull) row[i] = null;
                yield return row;
            }
        }
        return WriteAsync(output, names, kinds, Rows(), maxRows, ct);
    }

    /// <summary>A result a connector already returned as a list (platforms without streaming yet).</summary>
    public static Task<int> WriteAsync(IReadOnlyList<(string Name, string Type)> columns, IReadOnlyList<IList<object?>> rows, Stream output, CancellationToken ct)
    {
        var names = Names(columns.Select(c => c.Name));
        var kinds = columns.Select((c, i) =>
        {
            var sample = rows.Select(r => i < r.Count ? r[i] : null).FirstOrDefault(v => v != null && v is not DBNull);
            return sample == null ? Kind.Text : KindOf(sample.GetType(), c.Type ?? "");
        }).ToList();
        async IAsyncEnumerable<object?[]> Rows()
        {
            foreach (var r in rows) { yield return r.ToArray(); await Task.Yield(); }
        }
        return WriteAsync(output, names, kinds, Rows(), int.MaxValue, ct);
    }
}
