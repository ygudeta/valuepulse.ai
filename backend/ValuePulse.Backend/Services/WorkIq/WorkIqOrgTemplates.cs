using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.WorkIq;

public sealed record TemplateDto(string Id, string Kind, string Name, string Description, string Source, string? By, DateTime? Updated, long? Size);

/// <summary>
/// Organization templates: company admins upload Word / Excel / PowerPoint / PDF files (or Office template files, which
/// become normal files), or save an open WorkIQ file as a template. Everyone in the company can start from them.
/// </summary>
public sealed class WorkIqOrgTemplates
{
    public const long MaxBytes = 100L * 1024 * 1024;
    private static readonly Dictionary<string, (string Kind, string Ext)> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        [".docx"] = ("document", ".docx"), [".dotx"] = ("document", ".docx"),
        [".xlsx"] = ("spreadsheet", ".xlsx"), [".xltx"] = ("spreadsheet", ".xlsx"),
        [".pptx"] = ("presentation", ".pptx"), [".potx"] = ("presentation", ".pptx"),
        [".pdf"] = ("pdf", ".pdf"),
    };
    private readonly AppDbContext _db;
    private readonly WorkIqService _files;
    public WorkIqOrgTemplates(AppDbContext db, WorkIqService files) { _db = db; _files = files; }

    public async Task<List<TemplateDto>> ListAsync(long companyId, CancellationToken ct)
    {
        var rows = await _db.WorkIqTemplates.AsNoTracking().Where(t => t.CompanyId == companyId).OrderBy(t => t.Kind).ThenBy(t => t.Name).ToListAsync(ct);
        var ids = rows.Select(r => r.CreatedBy).Distinct().ToList();
        var names = await _db.Users.AsNoTracking().Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.Name, u.Email }).ToListAsync(ct);
        var org = rows.Select(r =>
        {
            var n = names.FirstOrDefault(x => x.Id == r.CreatedBy);
            return new TemplateDto("org:" + r.Id, r.Kind, r.Name, r.Description ?? "", "organization", string.IsNullOrEmpty(n?.Name) ? n?.Email : n.Name, r.UpdatedDate, r.Size);
        });
        var builtIn = WorkIqTemplates.All.Select(t => new TemplateDto(t.Id, t.Kind, t.Name, t.Description, "builtin", null, null, null));
        return org.Concat(builtIn).ToList();
    }

    /// <summary>Office template files (.potx/.dotx/.xltx) are switched to normal documents so editors open them.</summary>
    private static MemoryStream Normalize(Stream content, string ext)
    {
        var ms = new MemoryStream();
        content.CopyTo(ms);
        if (ms.Length > MaxBytes) throw new WorkIqException(413, "Templates can be up to 100 MB.");
        ms.Position = 0;
        try
        {
            switch (ext.ToLowerInvariant())
            {
                case ".potx": using (var d = PresentationDocument.Open(ms, true)) d.ChangeDocumentType(PresentationDocumentType.Presentation); break;
                case ".dotx": using (var d = WordprocessingDocument.Open(ms, true)) d.ChangeDocumentType(WordprocessingDocumentType.Document); break;
                case ".xltx": using (var d = SpreadsheetDocument.Open(ms, true)) d.ChangeDocumentType(SpreadsheetDocumentType.Workbook); break;
                case ".pptx": using (PresentationDocument.Open(ms, false)) { } break;
                case ".docx": using (WordprocessingDocument.Open(ms, false)) { } break;
                case ".xlsx": using (SpreadsheetDocument.Open(ms, false)) { } break;
                case ".pdf":
                    var head = new byte[5]; ms.ReadExactly(head);
                    if (System.Text.Encoding.ASCII.GetString(head) != "%PDF-") throw new WorkIqException(400, "That file isn't a PDF.");
                    break;
            }
        }
        catch (WorkIqException) { throw; }
        catch (Exception) { throw new WorkIqException(400, "That file can't be opened as a template (is it a valid Office file?)."); }
        ms.Position = 0;
        return ms;
    }

    public async Task<TemplateDto> CreateAsync(long companyId, long userId, string fileName, Stream content, string? name, string? description, CancellationToken ct)
    {
        var ext = Path.GetExtension(fileName ?? "");
        if (!Types.TryGetValue(ext, out var type)) throw new WorkIqException(400, "Upload a .pptx, .potx, .docx, .dotx, .xlsx, .xltx or .pdf file.");
        using var bytes = Normalize(content, ext);
        var t = new WorkIqTemplateDb
        {
            Id = Guid.NewGuid(), CompanyId = companyId, Kind = type.Kind, Extension = type.Ext, CreatedBy = userId, Size = bytes.Length,
            Name = Clip(string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(fileName)! : name, 120),
            Description = string.IsNullOrWhiteSpace(description) ? null : Clip(description, 400),
        };
        t.StorageKey = $"{companyId}/_templates/{t.Id:N}{t.Extension}";
        t.StorageProvider = await _files.PutBlobAsync(companyId, t.StorageKey, bytes, ct);
        _db.WorkIqTemplates.Add(t);
        await _db.SaveChangesAsync(ct);
        return (await ListAsync(companyId, ct)).First(x => x.Id == "org:" + t.Id);
    }

    /// <summary>Saves an existing WorkIQ file (that the admin can open) as an organization template.</summary>
    public async Task<TemplateDto> FromFileAsync(long companyId, long userId, Guid fileId, string? name, string? description, CancellationToken ct)
    {
        await _files.RequireAsync(companyId, userId, fileId, WorkIqService.Editor, ct);   // publishing a file needs edit rights on it
        var (stream, fileName, _) = await _files.ReadAsync(companyId, userId, fileId, ct);
        await using (stream)
            return await CreateAsync(companyId, userId, fileName, stream, string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(fileName) : name, description, ct);
    }

    public async Task<TemplateDto> UpdateAsync(long companyId, Guid id, string? name, string? description, CancellationToken ct)
    {
        var t = await _db.WorkIqTemplates.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId, ct) ?? throw new WorkIqException(404, "Template not found.");
        if (!string.IsNullOrWhiteSpace(name)) t.Name = Clip(name, 120);
        if (description != null) t.Description = string.IsNullOrWhiteSpace(description) ? null : Clip(description, 400);
        t.UpdatedDate = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return (await ListAsync(companyId, ct)).First(x => x.Id == "org:" + t.Id);
    }

    public async Task DeleteAsync(long companyId, Guid id, CancellationToken ct)
    {
        var t = await _db.WorkIqTemplates.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId, ct) ?? throw new WorkIqException(404, "Template not found.");
        _db.WorkIqTemplates.Remove(t);
        await _db.SaveChangesAsync(ct);
        try { await _files.DeleteBlobAsync(companyId, t.StorageProvider, t.StorageKey, ct); } catch { /* the row is gone; an orphaned blob is harmless */ }
    }

    /// <summary>The bytes of an organization template ("org:{id}") for New › From a template.</summary>
    public async Task<(Stream Content, string Kind, string Name, string Extension)> OpenAsync(long companyId, string templateId, CancellationToken ct)
    {
        if (!Guid.TryParse(templateId.StartsWith("org:") ? templateId[4..] : "", out var id)) throw new WorkIqException(400, "Unknown template.");
        var t = await _db.WorkIqTemplates.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId, ct) ?? throw new WorkIqException(400, "Unknown template.");
        return (await _files.GetBlobAsync(companyId, t.StorageProvider, t.StorageKey, ct), t.Kind, t.Name, t.Extension);
    }

    private static string Clip(string s, int n) { s = s.Trim(); return s.Length > n ? s[..n] : s; }
}
