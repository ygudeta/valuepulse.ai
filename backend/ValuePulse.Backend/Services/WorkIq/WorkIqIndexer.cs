using System.Text;
using DocumentFormat.OpenXml.Packaging;
using Microsoft.EntityFrameworkCore;
using UglyToad.PdfPig;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.VectorDB;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using W = DocumentFormat.OpenXml.Wordprocessing;
using S = DocumentFormat.OpenXml.Spreadsheet;
using D = DocumentFormat.OpenXml.Drawing;

namespace ValuePulse.Backend.API.Services.WorkIq;

/// <summary>
/// Puts WorkIQ files into PulseIQ enterprise search (the same Qdrant collection as tables, products and dashboards):
/// text extracted per type (Word, Excel, PowerPoint, PDF, text), split into chunks, embedded and upserted with the file's
/// type (Document / Spreadsheet / Presentation / PDF). Search filters results by the asker's access to the file.
/// </summary>
public sealed class WorkIqIndexer
{
    public const string Collection = "metadata_collection";
    private const int ChunkChars = 1600, Overlap = 200, MaxChunks = 40;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<WorkIqIndexer> _log;

    public WorkIqIndexer(IServiceScopeFactory scopes, ILogger<WorkIqIndexer> log) { _scopes = scopes; _log = log; }

    public static string TypeOf(string kind) => kind switch
    {
        "document" => "Document", "spreadsheet" => "Spreadsheet", "presentation" => "Presentation", "pdf" => "PDF", _ => "File",
    };

    /// <summary>Runs after the request (saves stay fast); a failure is logged, never shown to the person saving.</summary>
    public void Queue(Guid fileId) => _ = Task.Run(async () =>
    {
        await Task.Delay(1500); // let a burst of autosaves settle
        try { await IndexAsync(fileId, CancellationToken.None); }
        catch (Exception ex) { _log.LogWarning(ex, "WorkIQ index failed for {File}", fileId); }
    });

    public async Task<int> IndexAsync(Guid fileId, CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var qdrant = scope.ServiceProvider.GetRequiredService<QdrantVectorService>();
        var f = await db.WorkIqFiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == fileId, ct);
        await qdrant.DeleteByPayloadAsync(Collection, "workiq_file_id", fileId.ToString());
        if (f == null || f.TrashedAt != null || f.Kind == "folder" || f.StorageKey == null) return 0;

        var svc = scope.ServiceProvider.GetRequiredService<WorkIqService>();
        string text;
        var generated = false; // a saved Deep research report: marked so research never quotes it as a source
        await using (var content = await svc.OpenForIndexAsync(f, ct))
        {
            var ms = new MemoryStream();
            await content.CopyToAsync(ms, ct);
            ms.Position = 0;
            text = Extract(f.Name, ms);
            ms.Position = 0;
            generated = ValuePulse.Backend.API.Hubs.DeepResearchDocuments.IsReportFile(f.Name, ms);
        }
        var chunks = Chunk($"{Path.GetFileNameWithoutExtension(f.Name)}\n{text}");
        if (chunks.Count == 0) return 0;

        var embed = scope.ServiceProvider.GetRequiredService<AzureOpenAIEmbeddingService>();
        var owner = await db.Users.AsNoTracking().Where(u => u.Id == f.OwnerUserId).Select(u => u.Name).FirstOrDefaultAsync(ct) ?? "";
        var type = TypeOf(f.Kind);
        var docs = new List<UniversalSearchDocument>();
        for (var i = 0; i < chunks.Count; i++)
        {
            var vector = await embed.GetEmbeddingAsync($"{type}: {f.Name}\n{chunks[i]}");
            docs.Add(new UniversalSearchDocument
            {
                Id = $"WorkIqFile/{f.Id:N}/{i}",
                Type = type,
                SubType = "WorkIQ",
                Name = f.Name,
                Description = Snippet(chunks[i]),
                Route = $"/workiq/file/{f.Id}",
                DenseVector = vector.ToArray(),
                SparseVector = qdrant.GenerateSparseVector($"{f.Name} {chunks[i]}"),
                TenantId = f.CompanyId,
                Owner = owner,
                AdditionalPayload = new Dictionary<string, object>
                {
                    { "workiq_file_id", f.Id.ToString() }, { "workiq_owner_id", f.OwnerUserId }, { "chunk", i },
                    { "kind", f.Kind }, { "extension", Path.GetExtension(f.Name).TrimStart('.').ToLowerInvariant() },
                    { "updated", f.UpdatedDate.ToString("o") }, { "text", chunks[i] },
                },
            });
            if (generated) docs[^1].AdditionalPayload[ValuePulse.Backend.API.Hubs.DeepResearchDocuments.GeneratedPayloadKey] = ValuePulse.Backend.API.Hubs.DeepResearchDocuments.GeneratedReport;
        }
        await qdrant.UpsertUniversalDocumentsAsync(Collection, docs);
        return docs.Count;
    }

    public void QueueRemove(Guid fileId) => _ = Task.Run(async () =>
    {
        try
        {
            using var scope = _scopes.CreateScope();
            await scope.ServiceProvider.GetRequiredService<QdrantVectorService>().DeleteByPayloadAsync(Collection, "workiq_file_id", fileId.ToString());
        }
        catch (Exception ex) { _log.LogWarning(ex, "WorkIQ unindex failed for {File}", fileId); }
    });

    private static string Snippet(string chunk)
    {
        var t = string.Join(' ', chunk.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return t.Length > 280 ? t[..280] + "…" : t;
    }

    public static List<string> Chunk(string text)
    {
        var t = text.Replace("\r", "").Trim();
        var list = new List<string>();
        var start = 0;
        while (start < t.Length && list.Count < MaxChunks)
        {
            var end = Math.Min(t.Length, start + ChunkChars);
            if (end < t.Length)
            {
                // end on a line or sentence break when one is near the limit
                var brk = t.LastIndexOfAny(new[] { '\n', '.' }, end - 1, Math.Min(300, end - start));
                if (brk > start + ChunkChars / 2) end = brk + 1;
            }
            var piece = t[start..end].Trim();
            if (piece.Length > 0) list.Add(piece);
            if (end >= t.Length) break;
            start = Math.Max(end - Overlap, start + 1);
        }
        return list;
    }

    /// <summary>Plain text of a file, by type. Unknown types index by name only.</summary>
    /// <summary>The searchable text of a file. full = every row and no length cap (used to compare content).</summary>
    public static string Extract(string name, Stream s, bool full = false)
    {
        var sb = new StringBuilder();
        switch (Path.GetExtension(name).ToLowerInvariant())
        {
            case ".docx":
                using (var doc = WordprocessingDocument.Open(s, false))
                {
                    var body = doc.MainDocumentPart?.Document?.Body;
                    if (body != null)
                        foreach (var el in body.Elements())
                        {
                            if (el is W.Table table)
                                foreach (var row in table.Elements<W.TableRow>())
                                    sb.AppendLine(string.Join(" | ", row.Elements<W.TableCell>().Select(c => c.InnerText.Trim())));
                            else if (!string.IsNullOrWhiteSpace(el.InnerText)) sb.AppendLine(el.InnerText.Trim());
                        }
                }
                break;
            case ".xlsx":
                using (var xl = SpreadsheetDocument.Open(s, false))
                {
                    var wb = xl.WorkbookPart!;
                    var shared = wb.SharedStringTablePart?.SharedStringTable?.Elements<S.SharedStringItem>().Select(x => x.InnerText).ToList() ?? new();
                    foreach (var sheet in wb.Workbook.Sheets?.Elements<S.Sheet>() ?? Enumerable.Empty<S.Sheet>())
                    {
                        if (wb.GetPartById(sheet.Id!) is not WorksheetPart wsp) continue;
                        sb.AppendLine($"Sheet {sheet.Name}");
                        var rows = 0;
                        foreach (var row in wsp.Worksheet.Descendants<S.Row>())
                        {
                            if (!full && rows++ > 2000) break;
                            var cells = row.Elements<S.Cell>().Select(c =>
                            {
                                var v = c.CellValue?.Text ?? c.InnerText;
                                return c.DataType?.Value == S.CellValues.SharedString && int.TryParse(v, out var i) && i < shared.Count ? shared[i] : v;
                            }).Where(v => !string.IsNullOrWhiteSpace(v));
                            var line = string.Join(" | ", cells);
                            if (line.Length > 0) sb.AppendLine(line);
                        }
                    }
                }
                break;
            case ".pptx":
                using (var pp = PresentationDocument.Open(s, false))
                {
                    var pres = pp.PresentationPart;
                    var n = 0;
                    foreach (var id in pres?.Presentation?.SlideIdList?.Elements<DocumentFormat.OpenXml.Presentation.SlideId>() ?? Enumerable.Empty<DocumentFormat.OpenXml.Presentation.SlideId>())
                    {
                        if (pres!.GetPartById(id.RelationshipId!) is not SlidePart sp) continue;
                        sb.AppendLine($"Slide {++n}");
                        foreach (var para in sp.Slide.Descendants<D.Paragraph>())
                            if (!string.IsNullOrWhiteSpace(para.InnerText)) sb.AppendLine(para.InnerText.Trim());
                        var notes = sp.NotesSlidePart?.NotesSlide?.InnerText;
                        if (!string.IsNullOrWhiteSpace(notes)) sb.AppendLine("Notes: " + notes.Trim());
                    }
                }
                break;
            case ".pdf":
                using (var pdf = PdfDocument.Open(s))
                    foreach (var page in pdf.GetPages().Take(full ? int.MaxValue : 300)) sb.AppendLine(string.Join(" ", page.GetWords().Select(w => w.Text)));
                break;
            case ".txt": case ".md": case ".csv": case ".tsv":
                using (var r = new StreamReader(s)) sb.Append(r.ReadToEnd());
                break;
        }
        var text = sb.ToString();
        return full || text.Length <= 200_000 ? text : text[..200_000];
    }
}
