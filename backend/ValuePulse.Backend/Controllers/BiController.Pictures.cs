using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.BI.Input;
using ValuePulse.Backend.Models.Graph;

namespace ValuePulse.Backend.API.Controllers
{
    /// <summary>
    /// Dashboard pictures on the PulseBI list. A stored picture (captured in someone's browser) contains data, so the
    /// default card is the layout sketch; the picture is sent only when the board is "picture-safe": every source is a
    /// data product or table we can judge, none of them is Restricted / Confidential / PII (or shared with specific
    /// people), no table holds PII or restricted columns, and the board shows the same data to everyone (no
    /// per-viewer filters exist in PulseBI today). Anything we can't determine counts as restricted. The per-viewer part
    /// (can this person open the board) is the list's own biBoardDetailsRead filter / the details endpoint's check.
    /// Computed per request (three batched lookups), so a product relabelled Restricted hides its pictures at once.
    /// </summary>
    public partial class BiController
    {
        internal sealed record PictureSafety(bool Safe, string? Why);

        /// <summary>Why a picture is never shown (the progress window says it): restricted data, or sources we can't judge.</summary>
        internal const string PictureRestricted = "restricted", PictureUnknown = "unknown";

        private async Task<Dictionary<string, PictureSafety>> PictureSafetyAsync(IEnumerable<BoardVertex> boards, CancellationToken ct = default)
        {
            var result = new Dictionary<string, PictureSafety>(StringComparer.Ordinal);
            // board -> (product ids, table keys) it reads
            var reads = new Dictionary<string, (List<long> Products, List<string> Tables)>(StringComparer.Ordinal);
            foreach (var b in boards)
            {
                if (string.IsNullOrEmpty(b.Key)) continue;
                var sources = (b.Sources ?? new()).Concat((b.Widgets ?? new()).SelectMany(w => w?.Sources ?? new()))
                    .Where(s => s != null).ToList();
                var products = new List<long>();
                var tables = new List<string>();
                var unknown = sources.Count == 0;
                foreach (var s in sources)
                {
                    var (from, entity) = PictureSourceOf(s);
                    if (from == "product" && long.TryParse(entity, out var pid) && pid > 0) products.Add(pid);
                    else if (from is "repository" or "table" && !string.IsNullOrWhiteSpace(entity))
                        tables.Add(entity.StartsWith("Table/", StringComparison.OrdinalIgnoreCase) ? entity[6..] : entity);
                    else unknown = true; // a saved query or anything else: its tables can't be judged here
                }
                if (unknown) result[b.Key] = new(false, PictureUnknown);
                else reads[b.Key] = (products.Distinct().ToList(), tables.Distinct().ToList());
            }
            if (reads.Count == 0) return result;

            try
            {
                var co = _currentUser.CompanyId;
                // every product of the company (small): labels, general access, what it is built on
                var all = await _context.Products.AsNoTracking().Where(p => p.CompanyId == co)
                    .Select(p => new { p.Id, p.Kit, p.RepositoryId, p.Assets, p.Sensitivity, p.Audience, p.GeneralAccess })
                    .ToListAsync(ct).ConfigureAwait(false);
                var byId = all.ToDictionary(p => p.Id);
                var sharedProducts = (await _context.ResourceGrants.AsNoTracking()
                        .Where(g => g.CompanyId == co && g.ResourceKind == ResourceGrantKinds.Product && g.Source != "request")
                        .Select(g => g.ResourceId).Distinct().ToListAsync(ct).ConfigureAwait(false)).ToHashSet(StringComparer.Ordinal);
                var grantedTables = (await _context.ResourceGrants.AsNoTracking()
                        .Where(g => g.CompanyId == co && g.ResourceKind == ResourceGrantKinds.Repository)
                        .Select(g => g.ResourceId).Distinct().ToListAsync(ct).ConfigureAwait(false)).ToHashSet(StringComparer.Ordinal);

                // a product is closed when labelled so, or its general access is Restricted (explicitly, or by the older
                // rule: shared with specific people)
                bool Closed(long id)
                {
                    if (!byId.TryGetValue(id, out var p)) return true; // gone or another company's: can't judge
                    var s = (p.Sensitivity ?? "").Trim().ToLowerInvariant();
                    if (s is "confidential" or "restricted" or "pii") return true;
                    if (string.Equals(p.Audience, "restricted", StringComparison.OrdinalIgnoreCase)) return true;
                    var ga = (p.GeneralAccess ?? "").Trim().ToLowerInvariant();
                    if (ga is "restricted" or "closed") return true;
                    return ga is not ("company" or "organization" or "open") && sharedProducts.Contains(id.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
                // a product's tables: its own (asset) and its assets' (360); a 360 also carries its assets' labels
                IEnumerable<long> WithAssets(long id) =>
                    byId.TryGetValue(id, out var p) && p.Assets != null ? p.Assets.Prepend(id) : new[] { id };
                IEnumerable<string> TablesOf(long id) =>
                    WithAssets(id).Select(a => byId.TryGetValue(a, out var ap) ? ap.RepositoryId : null).Where(t => !string.IsNullOrEmpty(t))!;
                // a table read directly: the stricter of the table and the products built on it (as TableAccessGuard)
                IEnumerable<long> ProductsOnTable(string table)
                {
                    var assets = all.Where(p => p.RepositoryId == table).Select(p => p.Id).ToList();
                    return assets.Concat(all.Where(p => p.Kit == "360" && p.Assets != null && p.Assets.Any(assets.Contains)).Select(p => p.Id));
                }

                var boardTables = reads.ToDictionary(r => r.Key,
                    r => r.Value.Products.SelectMany(TablesOf).Concat(r.Value.Tables).Distinct(StringComparer.Ordinal).ToList(), StringComparer.Ordinal);
                var sensitiveTables = await SensitiveTablesAsync(boardTables.Values.SelectMany(t => t), ct).ConfigureAwait(false);

                foreach (var (key, r) in reads)
                {
                    var closed = r.Products.SelectMany(WithAssets).Any(Closed)
                                 || r.Tables.Any(t => grantedTables.Contains(t) || ProductsOnTable(t).Any(Closed))
                                 || boardTables[key].Any(sensitiveTables.Contains);
                    result[key] = closed ? new(false, PictureRestricted) : new(true, null);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // can't judge: no pictures (the sketch is always safe)
                _logger.LogWarning(ex, "Dashboard picture safety could not be checked");
                foreach (var key in reads.Keys) result[key] = new(false, PictureUnknown);
            }
            return result;
        }

        /// <summary>Tables (catalog keys) with a column classified as PII / PHI / PCI or labelled Restricted. Throws when the
        /// catalog can't be read (the caller then treats every board as restricted).</summary>
        private async Task<HashSet<string>> SensitiveTablesAsync(IEnumerable<string> tableKeys, CancellationToken ct)
        {
            var keys = tableKeys.Where(k => !string.IsNullOrWhiteSpace(k)).Distinct(StringComparer.Ordinal).ToList();
            if (keys.Count == 0) return new HashSet<string>(StringComparer.Ordinal);
            ct.ThrowIfCancellationRequested();
            var rows = await _graphService.QueryAsync<string>(@"
                FOR k IN @keys
                    LET t = DOCUMENT(CONCAT('Table/', k))
                    FILTER t != null
                    LET hit = FIRST(
                        FOR c IN 1..1 OUTBOUND t HasColumn
                            LET cl = c.classification || c.Classification || {}
                            LET regs = cl.regulations || cl.Regulations || []
                            FILTER c.isPII == true OR c.IsPII == true
                                OR LOWER(cl.categoryKey || cl.CategoryKey || '') IN ['pii', 'health_phi', 'security_credentials']
                                OR LOWER(cl.sensitivity || cl.Sensitivity || '') == 'restricted'
                                OR LENGTH(INTERSECTION(regs, ['PII', 'PHI', 'PCI'])) > 0
                            LIMIT 1
                            RETURN 1)
                    FILTER hit != null
                    RETURN k",
                new Dictionary<string, object> { { "keys", keys } }).ConfigureAwait(false);
            return rows.ToHashSet(StringComparer.Ordinal);
        }

        private static (string From, string Entity) PictureSourceOf(SourceRecord s)
        {
            var from = (s.From ?? (s.TryGetValue("from", out var f) ? f?.ToString() : null) ?? "product").Trim().ToLowerInvariant();
            if (!s.TryGetValue("entity", out var e) || e == null) return (from, "");
            var text = e is System.Text.Json.JsonElement je
                ? (je.ValueKind == System.Text.Json.JsonValueKind.Object
                    ? (je.TryGetProperty("id", out var idEl) ? idEl.ToString() : je.TryGetProperty("_key", out var k) ? k.ToString() : "")
                    : je.ToString())
                : e is IDictionary<string, object> d ? (d.TryGetValue("id", out var idObj) ? idObj?.ToString() : null) ?? "" : e.ToString() ?? "";
            return (from, text.Trim());
        }

        /// <summary>
        /// The card's preview for this viewer: "picture" only for a picture-safe board whose picture is fresh (not stale
        /// after a data refresh or an edit) and exists; otherwise "sketch" and the image URLs are dropped, so a viewer
        /// never receives a picture they shouldn't see. The images go out as stored (the list uses one theme's picture for
        /// both; filling the other theme here would be saved back by the editor as a shared file).
        /// </summary>
        private static string ApplyPicture(BoardImagesDto? images, PictureSafety? safety, bool stale, out BoardImagesDto? shown)
        {
            shown = null;
            if (safety?.Safe != true || stale || images == null) return "sketch";
            if (string.IsNullOrEmpty(images.Light) && string.IsNullOrEmpty(images.Dark)) return "sketch";
            shown = new BoardImagesDto { Light = images.Light, Dark = images.Dark };
            return "picture";
        }

        /// <summary>The same decision on a full board payload (details, refresh, filter, list with widgets).</summary>
        private static void ApplyPicture(Dictionary<string, object> boardDict, BoardVertex board, PictureSafety? safety)
        {
            var stale = board.ImagesStale == true;
            var kind = ApplyPicture(board.Images, safety, stale, out var shown);
            boardDict["thumbnail"] = kind;
            boardDict["pictureSafe"] = safety?.Safe == true;
            if (safety?.Why != null) boardDict["pictureWhy"] = safety.Why;
            boardDict["imagesStale"] = stale;
            if (shown != null) boardDict["images"] = shown;
            else boardDict.Remove("images");
        }

        /// <summary>Removes a stored picture file (a blob name; never a URL or inline data). Best effort.</summary>
        private void TryDeleteBlob(string value)
        {
            if (value.StartsWith("http", StringComparison.OrdinalIgnoreCase) || value.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return;
            try { _azureBlob.DeleteBlob(value, ContainerName); }
            catch (Exception ex) { _logger.LogWarning(ex, "Old board picture could not be removed"); }
        }

        private async Task ApplyPictureAsync(Dictionary<string, object> boardDict, BoardVertex board)
        {
            var safety = (await PictureSafetyAsync(new[] { board }).ConfigureAwait(false)).GetValueOrDefault(board.Key ?? "");
            ApplyPicture(boardDict, board, safety);
        }
    }
}
