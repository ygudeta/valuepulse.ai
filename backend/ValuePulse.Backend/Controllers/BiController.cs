using System.Linq;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.Models.API.Governance;
using ValuePulse.Backend.API.Services.ResourceGrants;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.API.Service.Jobs;
using ValuePulse.Backend.Models.API.BI.Input;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Services;
using System.Text.Json;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.Models.API.Products;
using ValuePulse.Backend.API.Services.Auth;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Shared;
using ValuePulse.Backend.Models.Logging;

namespace ValuePulse.Backend.API.Controllers
{
    [ApiController]
    [Route("bi")]
    public partial class BiController : ControllerBase
    {
        private readonly ArangoGraphService _graphService;
        private readonly ILogger<BiController> _logger;
        private readonly AppDbContext _context;
        private readonly RepositoryService _repositoryService;
        private readonly BoardFilteringService _boardFilteringService;
        private readonly IServiceScopeFactory _serviceScopeFactory;
        private readonly DashboardJobService _dashboardJobService;
        private readonly IDashboardJobScheduler _jobScheduler;
        private readonly IResourceGrantService _grantService;
        private readonly IResourceGrantEmbedService _grantEmbed;
        private readonly IResourceAccessEvaluator _resourceAccess;
        private readonly IEffectivePermissionsService _effectivePermissions;
        private readonly ICurrentUserContext _currentUser;
        private readonly global::Valuepulse.Backend.Agents.Tools.Helpers.MetricViewService _metricViews;

        private const string ContainerName = "maincontainer";
        private readonly AzureBlobStorage _azureBlob;

        public BiController(
            AppDbContext context,
            ArangoGraphService graphService,
            ILogger<BiController> logger,
            RepositoryService repositoryService,
            BoardFilteringService boardFilteringService,
            IServiceScopeFactory serviceScopeFactory,
            DashboardJobService dashboardJobService,
            IDashboardJobScheduler jobScheduler,
            IResourceGrantService grantService,
            IResourceGrantEmbedService grantEmbed,
            IResourceAccessEvaluator resourceAccess,
            IEffectivePermissionsService effectivePermissions,
            ICurrentUserContext currentUser,
            global::Valuepulse.Backend.Agents.Tools.Helpers.MetricViewService metricViews)
        {
            _metricViews = metricViews;
            _context = context;
            _graphService = graphService;
            _logger = logger;
            _repositoryService = repositoryService;
            _boardFilteringService = boardFilteringService;
            _serviceScopeFactory = serviceScopeFactory;
            _dashboardJobService = dashboardJobService;
            _jobScheduler = jobScheduler;
            _grantService = grantService;
            _grantEmbed = grantEmbed;
            _resourceAccess = resourceAccess;
            _effectivePermissions = effectivePermissions;
            _currentUser = currentUser;

            _azureBlob = new AzureBlobStorage(ContainerNames.maincontainer);
        }

        #region Standard CRUD
        [HttpGet]
        public async Task<IActionResult> GetBoards([FromQuery] bool widgets = false, [FromQuery] string? search = null)
        {
            // PulseBI needs "BI Boards List"; and a board private to others (shared with named people) isn't listed
            if (!ValuePulse.Backend.API.Services.ResourceGrants.JwtScopeClaims.HasScope(User, "bi", "biBoardsList"))
                return StatusCode(403, new { message = "You don't have access to PulseBI. Ask an admin to add it to your role or team." });
            var fullBoards = (await _graphService.GetBoardsAsync(_currentUser.CompanyId)).ToList();
            {
                var visibleKeys = fullBoards.Select(b => b.Key).Where(k => !string.IsNullOrEmpty(k)).Select(k => k!).ToList();
                var evaluator = HttpContext.RequestServices.GetRequiredService<ValuePulse.Backend.API.Services.ResourceGrants.IResourceAccessEvaluator>();
                var flags = await evaluator.EvaluatePermissionsForManyAsync(ResourceGrantKinds.BiBoard, visibleKeys, new[] { "biBoardDetailsRead" }, User);
                fullBoards = fullBoards.Where(b => b.Key != null && flags.TryGetValue(b.Key, out var f) && f.GetValueOrDefault("biBoardDetailsRead")).ToList();
            }

            // "Find a dashboard": every word must appear in the name, the description or a page (tab) name (the list filters the same way)
            if (!string.IsNullOrWhiteSpace(search))
            {
                var words = search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                fullBoards = fullBoards.Where(b =>
                {
                    var text = string.Join(" ", new[] { b.Name, b.Description }
                        .Concat(b.Pages?.Select(p => p?.Name) ?? Enumerable.Empty<string?>())
                        .Where(t => !string.IsNullOrEmpty(t)));
                    return words.All(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));
                }).ToList();
            }

            if (widgets)
            {
                foreach (var b in fullBoards) PrepareBoardForResponse(b);

                var keys = fullBoards.Select(b => b.Key).Where(k => !string.IsNullOrEmpty(k)).ToList();
                var grantsById = await _grantEmbed.GetGrantsForManyAsync(ResourceGrantKinds.BiBoard, keys, User);
                var permsById = await _effectivePermissions.GetEffectiveForManyAsync(ResourceGrantKinds.BiBoard, keys, User);

                var data = new List<Dictionary<string, object>>();
                var fullSafety = await PictureSafetyAsync(fullBoards);
                foreach (var b in fullBoards)
                {
                    var boardDict = JsonSerializer.Deserialize<Dictionary<string, object>>(JsonSerializer.Serialize(b))!;
                    boardDict["id"] = b.Key;
                    ApplyPicture(boardDict, b, fullSafety.GetValueOrDefault(b.Key ?? ""));
                    grantsById.TryGetValue(b.Key ?? "", out var preloaded);
                    permsById.TryGetValue(b.Key ?? "", out var preloadedPerms);
                    await ApplyBoardGovernancePayloadAsync(boardDict, b.Key, preloaded, preloadedPerms).ConfigureAwait(false);
                    data.Add(boardDict);
                }

                return Ok(new
                {
                    meta = new { type = "collection", count = data.Count, timestamp = DateTime.UtcNow },
                    data
                });
            }

            // Project to BoardLight. The stored picture only for a picture-safe board with a fresh one (else the sketch):
            // a picture contains data, so a viewer who shouldn't see it never gets its URL
            var safety = await PictureSafetyAsync(fullBoards);
            var boardLights = fullBoards.Select(b => {
                var light = new BoardLight
                {
                    Id = b.Key,
                    Name = b.Name,
                    Description = b.Description,
                    Status = b.Status,
                    Created = b.Created,
                    ImagesStale = b.ImagesStale == true,
                    PictureSafe = safety.GetValueOrDefault(b.Key ?? "")?.Safe == true,
                    PictureWhy = safety.GetValueOrDefault(b.Key ?? "")?.Why,
                    Counts = new BoardCountsDto
                    {
                        Widgets = b.Widgets?.Count ?? 0
                    },
                    Tabs = b.Pages?.Where(p => !string.IsNullOrWhiteSpace(p?.Name)).Select(p => p.Name).ToList(),
                    Palette = b.Palette,
                    Owner = new UserLight { Id = b.Owner?.Id },
                    UpdatedAt = b.Refreshed ?? b.Created,
                    Certified = b.Certified,
                    Favorite = b.FavoritedBy?.Contains(_currentUser.UserId) == true,
                    Viewed = b.ViewedBy != null && b.ViewedBy.TryGetValue(_currentUser.UserId.ToString(), out var seen) ? seen : null,
                    Headline = BoardHeadlineOf(b),
                    Warnings = BoardWarningsOf(b),
                    CertRequest = b.CertRequest,
                    CertHistory = b.CertHistory?.Take(10).ToList(),
                    Audiences = BoardAudiencesOf(b),
                    Preview = BoardPreviewOf(b),
                };
                // the first tab's layout, for the card's miniature (a map's kind comes from its layer)
                var firstPage = b.Pages?.FirstOrDefault()?.Id;
                light.Outline = (b.Widgets ?? new List<WidgetCommon>())
                    .Where(w => w?.Grid != null && (firstPage == null || string.IsNullOrEmpty(w.Page) || w.Page == firstPage))
                    .OrderBy(w => w.Grid.Y).ThenBy(w => w.Grid.X).Take(30)
                    .Select(w => new BoardOutlineItem
                    {
                        T = w.Type == "map" && w is WidgetMap wm && wm.Option != null && wm.Option.TryGetValue("layer", out var layer) ? $"map-{layer}" : w.Type ?? "",
                        X = w.Grid.X, Y = w.Grid.Y, W = w.Grid.W, H = w.Grid.H,
                    }).ToList();

                light.Thumbnail = ApplyPicture(b.Images, safety.GetValueOrDefault(b.Key ?? ""), b.ImagesStale == true, out var shown);
                light.Images = shown == null ? null : new BoardImagesDto { Light = shown.Light, Dark = shown.Dark };
                // Convert filenames to full URIs for the list view
                ResolveImageUris(light.Images);
                return light;
            }).ToList();

            // owner and data product names for the cards
            var ownerIds = boardLights.Select(b => long.TryParse(b.Owner?.Id, out var id) ? id : 0).Where(id => id > 0).Distinct().ToList();
            var owners = await _context.Users.Where(u => ownerIds.Contains(u.Id)).Select(u => new { u.Id, u.Name }).ToDictionaryAsync(u => u.Id.ToString(), u => u.Name);
            var productIds = fullBoards.SelectMany(b => b.Sources ?? new()).Select(SourceProductId).Where(id => id > 0).Distinct().ToList();
            var products = await _context.Products.Where(p => productIds.Contains(p.Id)).Select(p => new { p.Id, p.Name }).ToDictionaryAsync(p => p.Id, p => p.Name);
            for (int i = 0; i < boardLights.Count; i++)
            {
                var bl = boardLights[i];
                if (bl.Owner?.Id != null && owners.TryGetValue(bl.Owner.Id, out var ownerName)) bl.Owner.Name = ownerName;
                bl.Products = (fullBoards[i].Sources ?? new()).Select(SourceProductId).Where(products.ContainsKey).Select(id => products[id]).Distinct().ToList();
            }

            var boardPerms = await _effectivePermissions.GetEffectiveForManyAsync(
                ResourceGrantKinds.BiBoard, boardLights.Select(b => b.Id).Where(id => !string.IsNullOrEmpty(id)).ToList(), User);
            foreach (var bl in boardLights)
            {
                if (string.IsNullOrEmpty(bl.Id)) continue;
                if (boardPerms.TryGetValue(bl.Id, out var perms))
                    bl.Permissions = perms.ToList();
            }

            return Ok(new
            {
                meta = new { type = "collection", count = boardLights.Count, timestamp = DateTime.UtcNow },
                data = boardLights
            });
        }

        
        /// <summary>
        /// What to build next: the data products to build from (the most used first), and role templates and quick asks
        /// for the industry their ontology describes (airline: CEO, revenue management, OCC, network, crew, maintenance).
        /// </summary>
        [HttpGet("suggestions")]
        public async Task<IActionResult> GetSuggestions()
        {
            var boards = (await _graphService.GetBoardsAsync(_currentUser.CompanyId)).ToList();
            var used = boards.SelectMany(b => b.Sources ?? new()).Select(SourceProductId).Where(id => id > 0)
                .GroupBy(id => id).ToDictionary(g => g.Key, g => g.Count());
            var products = (await _context.Products.Where(p => p.CompanyId == _currentUser.CompanyId).Select(p => new { p.Id, p.Name }).ToListAsync())
                .OrderByDescending(p => used.GetValueOrDefault(p.Id)).ThenBy(p => p.Name).Take(12).ToList();
            var primary = products.FirstOrDefault();
            string? evidence = primary?.Name;
            if (primary != null)
            {
                try
                {
                    var o = (await _graphService.GetOntologyByProductIdAsync(primary.Id.ToString()))?.Content;
                    if (o != null) evidence += "\n" + o.Domain + "\n" + o.Description + "\n" + string.Join(" ", (o.Entities ?? new()).Select(e => $"{e.Name} {string.Join(" ", (e.KeyAttributes ?? new()).Select(a => a.Name))}"));
                }
                catch (Exception ex) { _logger.LogWarning(ex, "Ontology not available for suggestions"); }
            }
            var (industry, templates, asks) = global::Valuepulse.Backend.Agents.Tools.Helpers.IndustryPlaybooks.StartersFor(evidence);
            return Ok(new
            {
                data = new
                {
                    industry,
                    products = products.Select(p => new { id = p.Id, name = p.Name }),
                    templates = templates.Select(t => new { id = t.Id, title = t.Title, audience = t.Audience, icon = t.Icon, visuals = t.Visuals, prompt = t.Prompt }),
                    asks,
                },
            });
        }

        private static long SourceProductId(SourceRecord s)
        {
            if (s == null || !string.Equals(s.From ?? (s.TryGetValue("from", out var f) ? f?.ToString() : null), "product", StringComparison.OrdinalIgnoreCase)) return 0;
            if (!s.TryGetValue("entity", out var e) || e == null) return 0;
            var text = e is System.Text.Json.JsonElement je
                ? (je.ValueKind == System.Text.Json.JsonValueKind.Object && je.TryGetProperty("id", out var idEl) ? idEl.ToString() : je.ToString())
                : e is IDictionary<string, object> d && d.TryGetValue("id", out var idObj) ? idObj?.ToString() : e.ToString();
            return long.TryParse(text, out var id) ? id : 0;
        }

        /// <summary>The first tab's first headline number, with its change vs the previous period.</summary>
        private static BoardHeadline? BoardHeadlineOf(BoardVertex b)
        {
            var first = b.Pages?.FirstOrDefault()?.Id;
            var kpi = (b.Widgets ?? new List<WidgetCommon>()).OfType<WidgetKpi>()
                .Where(w => w.Grid != null && (first == null || string.IsNullOrEmpty(w.Page) || w.Page == first))
                .OrderBy(w => w.Grid.Y).ThenBy(w => w.Grid.X).FirstOrDefault();
            return kpi == null ? null : KpiNumber(kpi);
        }

        /// <summary>A KPI widget's number, with its change vs the previous period.</summary>
        private static BoardHeadline? KpiNumber(WidgetKpi kpi)
        {
            if (kpi?.Option == null) return null;
            double? Num(object? o) => o == null ? null : double.TryParse(o is System.Text.Json.JsonElement je ? je.ToString() : o.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : null;
            var h = new BoardHeadline { Name = kpi.Name ?? "", Value = Num(kpi.Option.Value), Format = kpi.Option.Format };
            if (kpi.Option.Compare != null)
            {
                var c = System.Text.Json.JsonSerializer.SerializeToElement(kpi.Option.Compare);
                double? Field(string n) => c.ValueKind == System.Text.Json.JsonValueKind.Object && (c.TryGetProperty(n, out var v) || c.TryGetProperty(char.ToLowerInvariant(n[0]) + n[1..], out v)) && v.ValueKind == System.Text.Json.JsonValueKind.Number ? v.GetDouble() : null;
                var cur = Field("Current"); var prev = Field("Previous");
                if (cur != null && prev is { } p && p != 0) h.Change = (cur.Value - p) / Math.Abs(p);
                h.Days = (int?)Field("Days");
                h.Better = c.ValueKind == System.Text.Json.JsonValueKind.Object && (c.TryGetProperty("BetterWhen", out var bw) || c.TryGetProperty("betterWhen", out bw)) ? bw.ToString() : null;
            }
            return h;
        }

        /// <summary>Each tab's first three headline numbers (KPIs, in reading order), for the card's hover preview.</summary>
        private static List<BoardPreviewTab>? BoardPreviewOf(BoardVertex b)
        {
            var widgets = b.Widgets ?? new List<WidgetCommon>();
            if (widgets.Count == 0) return null;
            var pages = b.Pages?.Where(p => p != null).ToList();
            if (pages == null || pages.Count == 0) pages = new List<BoardPage> { new BoardPage { Id = "", Name = "" } };
            var first = pages[0].Id;
            return pages.Select(p =>
            {
                var on = widgets.Where(w => w?.Grid != null && (w.Page == p.Id || (string.IsNullOrEmpty(w.Page) && p.Id == first) || string.IsNullOrEmpty(p.Id))).ToList();
                return new BoardPreviewTab
                {
                    Tab = p.Name ?? "",
                    Widgets = on.Count,
                    Numbers = on.OfType<WidgetKpi>().OrderBy(w => w.Grid.Y).ThenBy(w => w.Grid.X).Take(3)
                        .Select(KpiNumber).Where(n => n != null).Select(n => n!).ToList(),
                };
            }).Take(8).ToList();
        }

        private static readonly (string audience, System.Text.RegularExpressions.Regex words)[] AudienceWords =
        {
            ("Executive", new(@"(?i)\b(ceo|cfo|coo|executive|exec|c-suite|leadership|board\s+of\s+directors|chief)\b")),
            ("Revenue", new(@"(?i)\b(revenue|yield|fares?|pricing|rm|rasm|prasm)\b")),
            ("Commercial", new(@"(?i)\b(marketing|campaigns?|loyalty|customers?|sales|commercial|nps|brand)\b")),
            ("Operations", new(@"(?i)\b(operations|ops|on-?time|otp|delays?|occ|dispatch|irregular)\b")),
            ("Network", new(@"(?i)\b(network|routes?|schedul\w*|capacity|o&d)\b")),
            ("Crew", new(@"(?i)\b(crew|pilots?|attendants?|rostering)\b")),
            ("Maintenance", new(@"(?i)\b(maintenance|mro|engineering|reliability|aog|fleet\s+health)\b")),
            ("Finance", new(@"(?i)\b(finance|financial|costs?|profit\w*|margins?|cask|ebit\w*)\b")),
        };

        /// <summary>Who a board is for, read from its name, description and tab names (up to three).</summary>
        private static List<string>? BoardAudiencesOf(BoardVertex b)
        {
            var text = $"{b.Name} {b.Description} {string.Join(" ", b.Pages?.Select(p => p?.Name) ?? Enumerable.Empty<string?>())}";
            var found = AudienceWords.Where(a => a.words.IsMatch(text)).Select(a => a.audience).Take(3).ToList();
            return found.Count == 0 ? null : found;
        }

        /// <summary>The analyst's data warnings, by title.</summary>
        private static List<string>? BoardWarningsOf(BoardVertex b)
        {
            if (b.Analysis == null) return null;
            try
            {
                var a = System.Text.Json.JsonSerializer.SerializeToElement(b.Analysis);
                if (a.ValueKind != System.Text.Json.JsonValueKind.Object || !(a.TryGetProperty("Warnings", out var w) || a.TryGetProperty("warnings", out w)) || w.ValueKind != System.Text.Json.JsonValueKind.Array) return null;
                return w.EnumerateArray().Select(x => x.ValueKind == System.Text.Json.JsonValueKind.Object && (x.TryGetProperty("Title", out var t) || x.TryGetProperty("title", out t)) ? t.ToString() : null)
                    .Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t!).ToList();
            }
            catch { return null; }
        }

        /// <summary>Star or unstar a board for the current user.</summary>
        [HttpPost("{id}/favorite")]
        public async Task<IActionResult> ToggleFavorite(string id)
        {
            var key = id.Contains('/') ? id.Split('/')[1] : id;
            var board = await _graphService.GetBoardByIdAsync($"Board/{key}");
            if (board == null) return NotFound();
            if (board.CompanyId != _currentUser.CompanyId) return Forbid();
            board.FavoritedBy ??= new List<long>();
            var on = !board.FavoritedBy.Remove(_currentUser.UserId);
            if (on) board.FavoritedBy.Add(_currentUser.UserId);
            await _graphService.UpdateVertexAsync("Board", key, board);
            return Ok(new { data = new { id = key, favorite = on } });
        }

        public class CertifyInput
        {
            /// <summary>certify | withdraw | request | reject | cancel; empty = certify when not certified, else withdraw.</summary>
            public string? Action { get; set; }
            public string? Note { get; set; }
            /// <summary>Certify: the hand checks the certifier confirms (all of <see cref="AttestItems"/>).</summary>
            public List<string>? Attested { get; set; }
            /// <summary>Request: who is asked to certify (required; not the requester).</summary>
            public long? ReviewerId { get; set; }
            /// <summary>Request: business | technical.</summary>
            public string? ReviewerRole { get; set; }
        }

        /// <summary>What a certifier confirms by hand: what no query can check for them.</summary>
        private static readonly (string id, string label)[] AttestItems =
        {
            ("reconciled", "Key totals reconcile with the source system or finance close"),
            ("scope", "Filters, time window and audience are right for how this board will be used"),
        };

        private static readonly System.Text.RegularExpressions.Regex NotProduction =
            new(@"(?i)\b(synthetic|digital[- ]twin|simulated|mock(ed)?|test data|sample data|demo data|dummy|fake)\b");

        /// <summary>
        /// The automated trust checks of a board: governed sources, defined metrics, fresh data, no open warnings,
        /// production data (not synthetic or test feeds), and every widget showing data.
        /// </summary>
        private async Task<List<TrustCheck>> TrustChecksAsync(BoardVertex b)
        {
            var checks = new List<TrustCheck>();
            // 1. sources: the data products behind the board are certified (the product, or its ontology)
            var productIds = (b.Sources ?? new()).Select(SourceProductId).Where(id => id > 0).Distinct().ToList();
            var products = await _context.Products.Where(p => productIds.Contains(p.Id)).ToListAsync();
            var uncertified = new List<string>();
            var glossaryText = new List<(string product, string text)>();
            foreach (var p in products)
            {
                var ok = p.Certification?.Status == "certified";
                if (!ok)
                {
                    try { ok = (await _graphService.GetOntologyByProductIdAsync(p.Id.ToString()))?.Certification?.Status == "certified"; }
                    catch { }
                }
                if (!ok) uncertified.Add(p.Name);
                glossaryText.Add((p.Name, $"{p.Name}\n{p.Glossary}"));
            }
            // a 360 product is a bundle of per-table asset products, each with its own glossary rules
            var assetIds = products.SelectMany(p => p.Assets ?? new List<long>()).Distinct().ToList();
            if (assetIds.Count > 0)
                foreach (var a in await _context.Products.Where(p => assetIds.Contains(p.Id)).Select(p => new { p.Name, p.Glossary }).ToListAsync())
                    glossaryText.Add((a.Name, $"{a.Name}\n{a.Glossary}"));
            checks.Add(new TrustCheck
            {
                Id = "sources", Label = "Data products are certified",
                Status = products.Count == 0 ? "warn" : uncertified.Count == 0 ? "pass" : "fail",
                Detail = products.Count == 0 ? "No data product found behind this board"
                    : uncertified.Count == 0 ? string.Join(", ", products.Select(p => p.Name)) + " certified"
                    : "Not certified: " + string.Join(", ", uncertified),
            });
            // 1b. the business definitions behind it: each data product's glossary is certified, for its current version
            var glossaries = products.Select(p => (p.Name, g: p.GlossaryGovernance, empty: string.IsNullOrWhiteSpace(p.Glossary))).ToList();
            var noGlossary = glossaries.Where(x => x.empty).Select(x => x.Name).ToList();
            var uncertifiedGlossary = glossaries.Where(x => !x.empty && x.g.Certified == null).Select(x => x.Name).ToList();
            var staleGlossary = glossaries.Where(x => !x.empty && x.g.Certified?.Stale == true).Select(x => x.Name).ToList();
            checks.Add(new TrustCheck
            {
                Id = "glossary", Label = "Business definitions are certified",
                Status = products.Count == 0 ? "warn"
                    : noGlossary.Count + uncertifiedGlossary.Count > 0 ? "fail"
                    : staleGlossary.Count > 0 ? "warn" : "pass",
                Detail = products.Count == 0 ? "No data product found behind this board"
                    : noGlossary.Count > 0 ? "No glossary yet: " + string.Join(", ", noGlossary)
                    : uncertifiedGlossary.Count > 0 ? "Glossary not certified: " + string.Join(", ", uncertifiedGlossary)
                    : staleGlossary.Count > 0 ? "Glossary changed since certified: " + string.Join(", ", staleGlossary)
                    : string.Join(", ", glossaries.Select(x => $"{x.Name} glossary v{x.g.Certified!.Version} certified by {x.g.Certified.By}")),
            });
            // 1c. quality: the source tables pass their quality checks (latest run of each; accepted failures don't count)
            {
                var qAssetIds = products.Where(p => p.Kit == "360").SelectMany(p => p.Assets ?? new()).ToHashSet();
                var tableKeys = products.Where(p => !string.IsNullOrEmpty(p.RepositoryId)).Select(p => p.RepositoryId!)
                    .Concat(await _context.Products.Where(p => qAssetIds.Contains(p.Id) && p.RepositoryId != null).Select(p => p.RepositoryId!).ToListAsync())
                    .Distinct().ToList();
                var latest = await Task.WhenAll(tableKeys.Select(async k =>
                {
                    try
                    {
                        var runs = await _graphService.GetProfileRunsForTableAsync("Table/" + k);
                        var run = runs.Where(r => !string.Equals(r.Status, "Active", StringComparison.OrdinalIgnoreCase)).OrderByDescending(r => r.CreatedAt).FirstOrDefault();
                        var name = run == null ? null : (await _graphService.GetTableByIdAsync("Table/" + k))?.Name;
                        return (key: k, run, name);
                    }
                    catch { return (key: k, run: (ValuePulse.Backend.Models.Graph.DataQuality.QualityProfileRunVertex?)null, name: (string?)null); }
                }));
                var checkedTables = latest.Where(x => x.run != null).ToList();
                var broken = checkedTables.Where(x => string.Equals(x.run!.Status, "failed", StringComparison.OrdinalIgnoreCase) || x.run.BlockingFailedCount > 0).ToList();
                var warned = checkedTables.Where(x => !broken.Contains(x) && x.run!.FailedCount - x.run.AcceptedCount > 0 && x.run.FailedCount > 0).ToList();
                var stale = checkedTables.Where(x => DateTime.UtcNow - x.run!.CreatedAt > TimeSpan.FromDays(3)).ToList();
                string Describe((string key, ValuePulse.Backend.Models.Graph.DataQuality.QualityProfileRunVertex? run, string? name) x) =>
                    string.Equals(x.run!.Status, "failed", StringComparison.OrdinalIgnoreCase) ? $"{x.name}: last run didn't finish"
                    : x.run.BlockingFailedCount > 0 ? $"{x.name}: {x.run.BlockingFailedCount} blocking check{(x.run.BlockingFailedCount == 1 ? "" : "s")} fail"
                    : $"{x.name}: {x.run.FailedCount} check{(x.run.FailedCount == 1 ? "" : "s")} fail";
                checks.Add(new TrustCheck
                {
                    Id = "quality", Label = "Source data passes its quality checks",
                    Status = tableKeys.Count == 0 || checkedTables.Count == 0 ? "warn" : broken.Count > 0 ? "fail" : warned.Count > 0 || stale.Count > 0 || checkedTables.Count < tableKeys.Count ? "warn" : "pass",
                    Detail = tableKeys.Count == 0 ? "No source tables to check"
                        : checkedTables.Count == 0 ? $"None of the {tableKeys.Count} source tables has quality checks"
                        : broken.Count + warned.Count > 0 ? string.Join("; ", broken.Concat(warned).Take(4).Select(Describe)) + (broken.Count + warned.Count > 4 ? "…" : "")
                        : stale.Count > 0 ? $"{stale.Count} of {checkedTables.Count} tables not checked in 3 days"
                        : checkedTables.Count < tableKeys.Count ? $"{checkedTables.Count} of {tableKeys.Count} source tables checked; all pass"
                        : $"All {checkedTables.Count} source tables pass",
                });
            }
            // 2. definitions: every measure on the board has a business definition
            var widgets = b.Widgets ?? new List<WidgetCommon>();
            var measures = widgets.SelectMany(w => (w.Metrics?.X ?? new()).Concat(w.Metrics?.Y ?? new()).Concat(w.Metrics?.Single ?? new())
                    .Where(f => f?.Flag == "measure").Select(f => (name: f.Name ?? f.Id ?? "", described: !string.IsNullOrWhiteSpace(f.Description)))
                    .Concat((w.Measures ?? new()).Select(m => (name: m.Label ?? m.Name ?? m.Id ?? "", described: !string.IsNullOrWhiteSpace(m.Description)))))
                .Where(m => m.name.Length > 0)
                .GroupBy(m => m.name, StringComparer.OrdinalIgnoreCase).Select(g => (name: g.Key, described: g.Any(x => x.described))).ToList();
            var undefined = measures.Where(m => !m.described).Select(m => m.name).ToList();
            checks.Add(new TrustCheck
            {
                Id = "definitions", Label = "Every measure has a business definition",
                Status = measures.Count == 0 || undefined.Count == 0 ? "pass" : undefined.Count * 2 <= measures.Count ? "warn" : "fail",
                Detail = measures.Count == 0 ? "No measures to define"
                    : undefined.Count == 0 ? $"{measures.Count} measures defined"
                    : $"{undefined.Count} of {measures.Count} without a definition: " + string.Join(", ", undefined.Take(5)) + (undefined.Count > 5 ? "…" : ""),
            });
            // 3. freshness: when the numbers were last refreshed
            var asOf = b.Refreshed ?? b.Created;
            var age = DateTime.UtcNow - asOf;
            // what this measures: when the board's queries last ran (its saved numbers), not when the source tables loaded
            var ago = age.TotalHours < 1 ? "within the hour" : age.TotalHours < 48 ? $"{(int)age.TotalHours} hours ago" : $"{(int)age.TotalDays} days ago";
            // a Live board (anything but "extract") queries the database each time it opens: its numbers are current,
            // whatever the age of the copy saved with it (the check said "4 days ago" beside a board that had just run)
            var live = !string.Equals(b.DataMode, "extract", StringComparison.OrdinalIgnoreCase);
            checks.Add(new TrustCheck
            {
                Id = "fresh", Label = "Numbers are recent",
                Status = live || age <= TimeSpan.FromHours(24) ? "pass" : age <= TimeSpan.FromDays(7) ? "warn" : "fail",
                Detail = live ? "Live: the board's queries run each time it opens"
                    : $"The board's queries last ran {ago} (within 24 hours passes)",
            });
            // 4. the analyst's data warnings; a board built in the editor never had an analyst review, which is not a pass
            var warnings = BoardWarningsOf(b) ?? new();
            checks.Add(new TrustCheck
            {
                Id = "warnings", Label = "No open data warnings",
                Status = b.Analysis == null ? "warn" : warnings.Count == 0 ? "pass" : "warn",
                Detail = b.Analysis == null ? "Not checked: the AI analyst never reviewed this board (built in the editor, not by the AI)"
                    : warnings.Count == 0 ? "The AI analyst reviewed the data and found nothing to flag" : string.Join(" · ", warnings.Take(3)),
            });
            // 5. production data: no synthetic or test feeds (from the products' own glossary rules)
            var flagged = glossaryText.Select(g => (g.product, hit: g.text.Split('\n', '.').Select(l => l.Trim()).FirstOrDefault(l => NotProduction.IsMatch(l))))
                .Where(g => g.hit != null).ToList();
            checks.Add(new TrustCheck
            {
                Id = "production", Label = "Production data (no synthetic or test feeds)",
                Status = flagged.Count == 0 ? "pass" : "fail",
                Detail = flagged.Count == 0 ? "No synthetic or test sources found in the data products"
                    : $"{flagged[0].product}: “{(flagged[0].hit!.Length > 160 ? flagged[0].hit![..160] + "…" : flagged[0].hit)}”",
            });
            // 6. every widget shows data (an empty widget reads as "zero")
            // on a Live board a widget with a query loads its rows when the board opens, so an empty saved copy isn't empty
            var empty = widgets.Where(w => w != null && w.Type != "html" && w.Type != "image" && !HasData(w)
                    && !(live && (!string.IsNullOrWhiteSpace(w.Query) || !string.IsNullOrWhiteSpace(w.QueryTemplate)))).Select(w => w.Name).ToList();
            var dataWidgets = widgets.Count(w => w != null && w.Type != "html" && w.Type != "image");
            checks.Add(new TrustCheck
            {
                Id = "data", Label = "Every widget shows data",
                Status = empty.Count == 0 ? "pass" : "warn",
                Detail = empty.Count == 0
                    ? (live ? $"All {dataWidgets} chart, KPI and map widgets have a query or saved results" : $"All {dataWidgets} chart, KPI and map widgets have saved results") + (widgets.Count > dataWidgets ? $" ({widgets.Count - dataWidgets} text widgets not counted)" : "")
                    : $"Empty: " + string.Join(", ", empty.Take(4)) + (empty.Count > 4 ? "…" : ""),
            });
            return checks;
        }

        /// <summary>Whether a widget's saved result has anything in it.</summary>
        private static bool HasData(WidgetCommon w)
        {
            try
            {
                var j = System.Text.Json.JsonSerializer.SerializeToElement((object)w);
                bool Rows(System.Text.Json.JsonElement e, params string[] path)
                {
                    foreach (var p in path) { if (e.ValueKind != System.Text.Json.JsonValueKind.Object || !e.TryGetProperty(p, out e)) return false; }
                    return e.ValueKind == System.Text.Json.JsonValueKind.Array && e.GetArrayLength() > 0;
                }
                if (w.Type == "kpi") return j.TryGetProperty("option", out var o) && o.ValueKind == System.Text.Json.JsonValueKind.Object && o.TryGetProperty("value", out var v) && v.ValueKind != System.Text.Json.JsonValueKind.Null;
                return Rows(j, "view", "dataset", "source") || Rows(j, "option", "rows") || Rows(j, "option", "static") || Rows(j, "option", "regions")
                    || Rows(j, "option", "flows") || Rows(j, "option", "aircraft") || Rows(j, "option", "dataset", "source") || Rows(j, "option", "series");
            }
            catch { return true; }
        }

        /// <summary>The board's trust checks, what a certifier confirms by hand, and where it stands.</summary>
        [HttpGet("{id}/trust")]
        public async Task<IActionResult> GetTrust(string id)
        {
            var key = id.Contains('/') ? id.Split('/')[1] : id;
            var board = await _graphService.GetBoardByIdAsync($"Board/{key}");
            if (board == null) return NotFound();
            if (board.CompanyId != _currentUser.CompanyId) return Forbid();
            var perms = await _effectivePermissions.GetEffectiveForManyAsync(ResourceGrantKinds.BiBoard, new List<string> { key }, User);
            var canEdit = perms.TryGetValue(key, out var mine) && mine.Any(p => p.Key == "biBoardUpdate");
            var checks = await TrustChecksAsync(board);
            // who can be asked to certify: everyone in the company but the person asking
            var reviewers = await _context.Users.Where(u => u.CompanyId == _currentUser.CompanyId && u.Kind != "service" && u.Id != _currentUser.UserId)
                .OrderBy(u => u.Name).Select(u => new { id = u.Id, name = u.Name, email = u.Email }).Take(200).ToListAsync();
            var productIds = (board.Sources ?? new()).Select(SourceProductId).Where(i => i > 0).Distinct().ToList();
            var sources = await _context.Products.Where(p => productIds.Contains(p.Id)).Select(p => p.Name).ToListAsync();
            return Ok(new
            {
                data = new
                {
                    id = key,
                    checks,
                    attest = AttestItems.Select(a => new { id = a.id, label = a.label }),
                    sources,
                    asOf = board.Refreshed ?? board.Created,
                    certified = board.Certified,
                    certRequest = board.CertRequest,
                    certHistory = board.CertHistory?.Take(20),
                    // the reviewer the request names certifies it; editors can withdraw a certification
                    canCertify = board.CertRequest?.ReviewerId == _currentUser.UserId,
                    canEdit,
                    reviewers,
                    // the person who asked does not sign off their own request
                    selfRequest = board.CertRequest?.ById == _currentUser.UserId,
                    // how many other people could review (a one-person company has nobody: the dialog says so)
                    otherUsers = await _context.Users.CountAsync(u => u.CompanyId == _currentUser.CompanyId && u.Id != (board.CertRequest != null ? board.CertRequest.ById : _currentUser.UserId)),
                },
            });
        }

        /// <summary>
        /// Certification workflow: anyone who can see a board may ask for it to be certified; an editor certifies
        /// (with a note on what was checked), rejects the request, or withdraws a certification. Every step is kept
        /// in the board's history.
        /// </summary>
        [HttpPost("{id}/certify")]
        public async Task<IActionResult> Certify(string id, [FromBody] CertifyInput? input)
        {
            var key = id.Contains('/') ? id.Split('/')[1] : id;
            var board = await _graphService.GetBoardByIdAsync($"Board/{key}");
            if (board == null) return NotFound();
            if (board.CompanyId != _currentUser.CompanyId) return Forbid();
            var perms = await _effectivePermissions.GetEffectiveForManyAsync(ResourceGrantKinds.BiBoard, new List<string> { key }, User);
            var canEdit = perms.TryGetValue(key, out var mine) && mine.Any(p => p.Key == "biBoardUpdate");
            // a request names its reviewer: only they certify or reject it; withdrawing a certification stays with editors
            var isReviewer = board.CertRequest?.ReviewerId == _currentUser.UserId;
            var canCertify = isReviewer;
            var name = await _context.Users.Where(u => u.Id == _currentUser.UserId).Select(u => u.Name).FirstOrDefaultAsync();
            var note = string.IsNullOrWhiteSpace(input?.Note) ? null : input!.Note!.Trim();
            if (note?.Length > 500) note = note[..500];
            var action = (input?.Action ?? "").Trim().ToLowerInvariant();
            if (action == "") action = board.Certified == null ? "certify" : "withdraw";
            var now = DateTime.UtcNow;
            switch (action)
            {
                case "request":
                    if (board.Certified != null && board.Certified.Stale != true) return BadRequest(new { error = "Already certified." });
                    if (input?.ReviewerId is not long reviewerId) return BadRequest(new { error = "Choose who should certify it." });
                    if (reviewerId == _currentUser.UserId) return BadRequest(new { error = "Ask someone else: you cannot review your own request." });
                    var reviewer = await _context.Users.Where(u => u.Id == reviewerId && u.CompanyId == _currentUser.CompanyId).Select(u => u.Name).FirstOrDefaultAsync();
                    if (reviewer == null) return BadRequest(new { error = "That reviewer is not in your company." });
                    var role = string.Equals(input.ReviewerRole, "technical", StringComparison.OrdinalIgnoreCase) ? "technical" : "business";
                    board.CertRequest = new BoardCertification
                    {
                        By = name, ById = _currentUser.UserId, At = now, Note = note,
                        ReviewerId = reviewerId, Reviewer = reviewer, ReviewerRole = role,
                    };
                    note = $"Assigned to {reviewer} ({role} review)" + (note != null ? $": {note}" : "");
                    break;
                case "cancel":
                    if (board.CertRequest == null) return BadRequest(new { error = "No request to cancel." });
                    if (board.CertRequest.ById != _currentUser.UserId && !canEdit) return Forbid();
                    board.CertRequest = null;
                    break;
                case "certify":
                    // only the reviewer the request names, and never the person who asked
                    if (board.CertRequest == null) return BadRequest(new { error = "Ask a reviewer first: certification goes through a request." });
                    if (!canCertify) return BadRequest(new { error = $"Only {board.CertRequest.Reviewer ?? "the assigned reviewer"} can certify this request." });
                    var missing = AttestItems.Where(a => !(input?.Attested ?? new()).Contains(a.id)).Select(a => a.label).ToList();
                    if (missing.Count > 0) return BadRequest(new { error = "Confirm before certifying: " + string.Join("; ", missing) });
                    var checks = await TrustChecksAsync(board);
                    if (checks.Any(c => c.Status == "fail") && string.IsNullOrWhiteSpace(note))
                        return BadRequest(new { error = "Some checks fail: say why this board can still be certified." });
                    board.Certified = new BoardCertification
                    {
                        By = name, ById = _currentUser.UserId, At = now, Note = note,
                        Checks = checks, Attested = AttestItems.Select(a => a.id).ToList(),
                        ReviewerRole = board.CertRequest.ReviewerRole,
                    };
                    board.CertRequest = null;
                    break;
                case "reject":
                    if (board.CertRequest == null) return BadRequest(new { error = "No request to reject." });
                    if (!canCertify) return BadRequest(new { error = $"Only {board.CertRequest.Reviewer ?? "the assigned reviewer"} can reject this request." });
                    board.CertRequest = null;
                    break;
                case "withdraw":
                    if (!canEdit) return Forbid();
                    board.Certified = null;
                    break;
                default:
                    return BadRequest(new { error = $"Unknown action '{action}'." });
            }
            var past = action switch { "request" => "requested", "cancel" => "cancelled", "certify" => "certified", "reject" => "rejected", _ => "withdrawn" };
            board.CertHistory ??= new List<BoardCertEvent>();
            board.CertHistory.Insert(0, new BoardCertEvent { Action = past, By = name, ById = _currentUser.UserId, At = now, Note = note });
            if (board.CertHistory.Count > 50) board.CertHistory = board.CertHistory.Take(50).ToList();
            await _graphService.UpdateVertexAsync("Board", key, board);
            return Ok(new { data = new { id = key, certified = board.Certified, certRequest = board.CertRequest, certHistory = board.CertHistory.Take(10) } });
        }

        public sealed class WidgetArrowRequest
        {
            public Dictionary<string, List<string>>? Filters { get; set; }
            public int? Limit { get; set; }
        }

        /// <summary>One widget's data as an Arrow stream, with the board's filters applied in the database (pushdown): the
        /// dashboard loads it into DuckDB-WASM and redraws the widget on the canvas, like Explorer's grid.</summary>
        /// <summary>
        /// A dashboard to rebuild (migrate): a Power BI report (.pbix, .pbit, a zipped PBIP folder), a Tableau workbook
        /// (.twb, .twbx), or a picture of one (PNG/JPEG/WebP screenshot, PDF). Read now; the builder sends its id with the
        /// prompt and the planner rebuilds it on the board's data.
        /// </summary>
        [HttpPost("reference")]
        [RequestSizeLimit(Valuepulse.Backend.Agents.Agents.Dashboard.DashboardReferences.MaxBytes)]
        [RequestFormLimits(MultipartBodyLengthLimit = Valuepulse.Backend.Agents.Agents.Dashboard.DashboardReferences.MaxBytes)]
        public async Task<IActionResult> ReadReference(IFormFile file, [FromServices] ValuePulse.Backend.Connectors.AI.OpenAIService ai, CancellationToken ct)
        {
            if (file == null || file.Length == 0) return BadRequest(new { message = "The file is empty." });
            var name = Path.GetFileName(file.FileName);
            var kind = Valuepulse.Backend.Agents.Agents.Dashboard.DashboardReferences.KindOf(name, file.ContentType);
            try
            {
                Valuepulse.Backend.Agents.Agents.Dashboard.DashboardReference reference;
                await using var buffer = new MemoryStream();
                await file.CopyToAsync(buffer, ct);
                buffer.Position = 0;
                if (kind == "zip")
                {
                    // a zip is a PBIP folder (Power BI project) or a packaged Tableau workbook
                    using var peek = new System.IO.Compression.ZipArchive(buffer, System.IO.Compression.ZipArchiveMode.Read, leaveOpen: true);
                    kind = peek.Entries.Any(e => e.FullName.EndsWith(".twb", StringComparison.OrdinalIgnoreCase)) ? "tableau-zip" : "powerbi";
                    buffer.Position = 0;
                }
                if (kind == "powerbi")
                    reference = Valuepulse.Backend.Agents.Agents.Dashboard.DashboardReferences.ReadPowerBi(name, buffer);
                else if (kind is "tableau" or "tableau-zip")
                    reference = Valuepulse.Backend.Agents.Agents.Dashboard.DashboardReferences.ReadTableau(kind == "tableau-zip" ? Path.ChangeExtension(name, ".twbx") : name, buffer);
                else if (kind is "image" or "pdf")
                {
                    if (file.Length > 20 * 1024 * 1024) return BadRequest(new { message = "Pictures and PDFs up to 20 MB, please." });
                    var text = await ai.GetChatCompletionWithAttachmentsAsync(
                        Valuepulse.Backend.Agents.Agents.Dashboard.DashboardReferences.VisionPrompt,
                        new List<ValuePulse.Backend.Connectors.AI.AiAttachment>
                        {
                            new() { MediaType = Valuepulse.Backend.Agents.Agents.Dashboard.DashboardReferences.MediaType(name), Base64 = Convert.ToBase64String(buffer.ToArray()), Name = name },
                        },
                        new ValuePulse.Backend.Connectors.AI.AiModelRequestContext
                        {
                            CompanyId = _currentUser.CompanyId, UserId = _currentUser.UserId,
                            ComponentId = "bi-reference", ComponentName = "Dashboard Reference Reader", TierKey = "tier1", MaxTokens = 6000,
                        }, ct);
                    reference = Valuepulse.Backend.Agents.Agents.Dashboard.DashboardReferences.FromVision(name, kind, text);
                }
                else return BadRequest(new { message = "PulseBI reads Power BI (.pbix, .pbit, PBIP .zip), Tableau (.twb, .twbx), pictures (PNG, JPEG, WebP) and PDFs." });

                reference.CompanyId = _currentUser.CompanyId;
                reference.UserId = _currentUser.UserId;
                Valuepulse.Backend.Agents.Agents.Dashboard.DashboardReferences.Keep(reference);
                return Ok(new
                {
                    id = reference.Id, fileName = reference.FileName, kind = reference.Kind, title = reference.Title,
                    pages = reference.Pages.Select(pg => new { name = pg.Name, visuals = pg.Visuals.Count(v => v.IsData) }),
                    visuals = reference.DataVisuals.Count(), measures = reference.Measures.Count, filters = reference.Filters.Distinct().Count(),
                    notes = reference.Notes,
                });
            }
            catch (InvalidDataException ex) { return BadRequest(new { message = ex.Message.Contains("End of Central Directory", StringComparison.OrdinalIgnoreCase) ? "This file isn't a readable Power BI / Tableau package." : ex.Message }); }
            catch (System.Xml.XmlException) { return BadRequest(new { message = "This Tableau workbook couldn't be read (the XML is damaged)." }); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Reference {Name} not read", name);
                return BadRequest(new { message = ex is InvalidOperationException ? ex.Message : "This file couldn't be read as a dashboard." });
            }
        }

        /// <summary>What was read from an attached dashboard (the person's own): pages, visuals, formulas, filters.</summary>
        [HttpGet("reference/{refId}")]
        public IActionResult GetReference(string refId)
        {
            var r = Valuepulse.Backend.Agents.Agents.Dashboard.DashboardReferences.Get(new[] { refId }, _currentUser.CompanyId, _currentUser.UserId).FirstOrDefault();
            return r == null ? NotFound(new { message = "That file has expired. Attach it again." }) : Ok(r);
        }

        public sealed record GeneralAccessPayload(string Level);

        /// <summary>The dashboard's general access: restricted, or shared with everyone in the company (view / view & ask AI).</summary>
        [HttpGet("{id}/general-access")]
        public async Task<IActionResult> GetGeneralAccess(string id, [FromServices] ValuePulse.Backend.API.Services.ResourceGrants.BoardAccessService boards)
        {
            if (!await _resourceAccess.HasBiBoardPermissionAsync(id, "biBoardDetailsRead", User)) return StatusCode(403, new { message = "You can't open this dashboard." });
            var owner = await boards.OwnerAsync(_currentUser.CompanyId, id);
            var canChange = owner == _currentUser.UserId.ToString() || ValuePulse.Backend.API.Services.ResourceGrants.JwtScopeClaims.HasScope(User, "bi", "biBoardPermissionCreate");
            return Ok(new { level = await boards.LevelAsync(_currentUser.CompanyId, id), canChange });
        }

        [HttpPut("{id}/general-access")]
        public async Task<IActionResult> SetGeneralAccess(string id, [FromBody] GeneralAccessPayload body, [FromServices] ValuePulse.Backend.API.Services.ResourceGrants.BoardAccessService boards)
        {
            var owner = await boards.OwnerAsync(_currentUser.CompanyId, id);
            if (owner == null) return NotFound();
            // the owner decides; so do people who manage dashboard access
            if (owner != _currentUser.UserId.ToString() && !ValuePulse.Backend.API.Services.ResourceGrants.JwtScopeClaims.HasScope(User, "bi", "biBoardPermissionCreate"))
                return StatusCode(403, new { message = "Only the dashboard's owner or an admin can share it with the whole company." });
            if (body.Level is not ("restricted" or "view" or "ai")) return BadRequest(new { message = "Level is restricted, view or ai." });
            await boards.SetAsync(_currentUser.CompanyId, id, body.Level, User.Identity?.Name);
            return Ok(new { level = body.Level, canChange = true });
        }

        [HttpPost("{id}/widgets/{widgetId}/arrow")]
        public async Task WidgetArrow(string id, string widgetId, [FromBody] WidgetArrowRequest? body, CancellationToken ct)
        {
            // a widget's data is part of the dashboard: whoever may open the dashboard sees it (and nobody else)
            if (!await _resourceAccess.HasBiBoardPermissionAsync(id, "biBoardDetailsRead", User)) { Response.StatusCode = 403; return; }
            var prepared = await _boardFilteringService.PrepareWidgetQueryAsync(id, widgetId, body?.Filters);
            if (prepared == null) { Response.StatusCode = 404; return; }
            var (board, sql, connection) = prepared.Value;
            if (board.CompanyId != _currentUser.CompanyId) { Response.StatusCode = 403; return; }
            if (connection == null || string.IsNullOrWhiteSpace(sql)) { Response.StatusCode = 204; return; }
            try
            {
                await _repositoryService.StreamOnConnectionAsync(connection, sql, Math.Clamp(body?.Limit ?? 50_000, 1, 1_000_000), Response, ct);
            }
            catch (NotSupportedException ex)
            {
                // the widget keeps the data the board came with
                if (!Response.HasStarted) { Response.StatusCode = 409; await Response.WriteAsJsonAsync(new { message = ex.Message }, ct); }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Widget arrow stream failed for board {Board} widget {Widget}", LogSafe.Clean(id), LogSafe.Clean(widgetId));
                if (!Response.HasStarted) { Response.StatusCode = 400; await Response.WriteAsJsonAsync(new { message = ex.Message }, ct); }
            }
        }

        /// <summary>One widget re-run with the board's filters and returned whole (option and view built on the server): maps,
        /// whose geography is built there, refresh beside the widgets that stream as Arrow, without the whole board.</summary>
        [HttpPost("{id}/widgets/{widgetId}/view")]
        public async Task<IActionResult> WidgetView(string id, string widgetId, [FromBody] WidgetArrowRequest? body)
        {
            if (!await _resourceAccess.HasBiBoardPermissionAsync(id, "biBoardDetailsRead", User)) return StatusCode(403, new { message = "You can't open this dashboard." });
            var board = await _boardFilteringService.ApplyFiltersAndGetBoardAsync(id, body?.Filters ?? new(), widgetId);
            if (board.CompanyId != _currentUser.CompanyId) return Forbid();
            var widget = board.Widgets?.FirstOrDefault(w => w.Id == widgetId);
            return widget == null ? NotFound() : Ok(new { data = widget });
        }

        [HttpPost("{id}/filter")]
        public async Task<IActionResult> FilterBoard(string id, [FromBody] Dictionary<string, List<string>> activeFilters)
        {
            if (string.IsNullOrEmpty(id)) return BadRequest("Board ID is required.");
            activeFilters ??= new Dictionary<string, List<string>>();

            try
            {
                // 1. Apply Filters, Update Widgets, and Refresh Semantics (Logic in Service)
                var board = await _boardFilteringService.ApplyFiltersAndGetBoardAsync(id, activeFilters);
                if (board.CompanyId != _currentUser.CompanyId)
                    return Forbid();

                // 2. Normalize ID
                board.Id = board.Key;

                // 3. Resolve Image URIs (SAS Tokens)
                PrepareBoardForResponse(board);

                // 4. Hydrate Source Metadata (Match GetBoardDetails logic)
                // This fetches icons/labels for sources like Salesforce, Snowflake, etc.
                var hydratedSourcesResponse = await _dashboardJobService.HydrateSourceMetadataAsync(board);

                ApplyBoardWidgetCounts(board);

                // 5. Build Response Dictionary to match GetBoardDetails structure exactly
                var boardDict = JsonSerializer.Deserialize<Dictionary<string, object>>(JsonSerializer.Serialize(board));

                if (boardDict.ContainsKey("sources"))
                    boardDict["sources"] = hydratedSourcesResponse;
                else
                    boardDict.Add("sources", hydratedSourcesResponse);

                boardDict["id"] = board.Key;
                await ApplyBoardGovernancePayloadAsync(boardDict, board.Key).ConfigureAwait(false);
                await ApplyPictureAsync(boardDict, board).ConfigureAwait(false);

                return Ok(new
                {
                    meta = new { type = "delta", timestamp = DateTime.UtcNow },
                    data = boardDict
                });
            }
            catch (KeyNotFoundException)
            {
                return NotFound($"Board {id} not found.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error filtering board {BoardId}", LogSafe.Clean(id));
                return StatusCode(500, "An error occurred while applying filters.");
            }
        }

        [HttpPost]
        public async Task<IActionResult> SaveBoard([FromBody] BoardGenRequest request)
        {
            if (request == null) return BadRequest("Invalid payload.");
            return await SaveOrUpdateBoardInternal(null, request);
        }

        public sealed class FromAnswerInput
        {
            /// <summary>Existing dashboard to add to; empty = create a new one named <see cref="Name"/>.</summary>
            public string? BoardId { get; set; }
            public string? Name { get; set; }
            /// <summary>The data product the answer queried (becomes a source of the dashboard).</summary>
            public long ProductId { get; set; }
            /// <summary>Explorer: the table a saved query was written on, when it has no product; its data product is used.</summary>
            public string? RepositoryId { get; set; }
            /// <summary>Page (tab) the widgets go on; on an existing dashboard a new page is added with this name.</summary>
            public string? Page { get; set; }
            public List<AnswerWidgetDto> Widgets { get; set; } = new();
        }

        /// <summary>
        /// PulseIQ answer → PulseBI: adds an answer's visuals (their SQL and chart settings) to an existing dashboard or a
        /// new one, as live widgets that refresh like any other, then runs them once so the dashboard opens with data.
        /// </summary>
        [HttpPost("from-answer")]
        public async Task<IActionResult> AddFromAnswer([FromBody] FromAnswerInput input)
        {
            var specs = input?.Widgets?.Where(w => !string.IsNullOrWhiteSpace(w?.Sql)).ToList() ?? new();
            if (specs.Count == 0) return BadRequest("Nothing to add: the answer has no query.");
            // a query written on a table (Explorer): the data product that publishes the table runs it on the dashboard
            if (input!.ProductId <= 0 && !string.IsNullOrWhiteSpace(input.RepositoryId))
            {
                var repo = input.RepositoryId.Split('/').Last();
                input.ProductId = await _context.Products.AsNoTracking().Where(p => p.RepositoryId == repo).Select(p => p.Id).FirstOrDefaultAsync();
            }
            // a table outside any data product: the dashboard runs on the table itself (a repository source)
            var repoOnly = input.ProductId <= 0 && !string.IsNullOrWhiteSpace(input.RepositoryId) ? input.RepositoryId!.Split('/').Last() : null;
            if (input.ProductId <= 0 && repoOnly == null) return BadRequest("The answer's data product is unknown.");
            if (string.IsNullOrWhiteSpace(input.BoardId) && string.IsNullOrWhiteSpace(input.Name)) return BadRequest("Name the new dashboard.");

            BoardVertex board;
            var isNew = string.IsNullOrWhiteSpace(input.BoardId);
            if (isNew)
            {
                board = new BoardVertex
                {
                    Name = input.Name!.Trim(),
                    Description = "Built from a PulseIQ answer.",
                    Status = FlagsEntityStatus.Active,
                    Widgets = new List<WidgetCommon>(),
                    Sources = new List<SourceRecord>(),
                };
            }
            else
            {
                var key = input.BoardId!.Contains('/') ? input.BoardId.Split('/')[1] : input.BoardId;
                var existing = await _graphService.GetBoardByIdAsync($"Board/{key}");
                if (existing == null) return NotFound("Dashboard not found.");
                if (existing.CompanyId != _currentUser.CompanyId) return Forbid();
                board = existing;
                board.Widgets ??= new List<WidgetCommon>();
                board.Sources ??= new List<SourceRecord>();
            }

            // the answer's product (or table) must be a source, or the dashboard can't run its queries
            var sourceFrom = repoOnly != null ? "repository" : "product";
            var productKey = repoOnly ?? input.ProductId.ToString();
            if (!board.Sources.Any(src => string.Equals(src.TryGetValue("from", out var f) ? f?.ToString() : src.From, sourceFrom, StringComparison.OrdinalIgnoreCase)
                                          && (src.TryGetValue("entity", out var e) ? e?.ToString() : null) == productKey))
            {
                var rec = new SourceRecord { From = sourceFrom };
                rec["from"] = sourceFrom;
                rec["entity"] = productKey;
                board.Sources.Add(rec);
            }

            // where the widgets go: a page of their own on a dashboard that has pages, else below what's there
            string? pageId = null;
            var pageName = string.IsNullOrWhiteSpace(input.Page) ? "From PulseIQ" : input.Page!.Trim();
            if (isNew || board.Pages?.Count > 0)
            {
                board.Pages ??= new List<BoardPage>();
                var baseId = "pulseiq-" + new string(pageName.ToLowerInvariant().Where(char.IsLetterOrDigit).Take(24).ToArray());
                pageId = baseId;
                for (var n = 2; board.Pages.Any(p => p.Id == pageId); n++) pageId = $"{baseId}-{n}";
                board.Pages.Add(new BoardPage { Id = pageId, Name = pageName });
            }
            var top = pageId != null ? 0 : board.Widgets.Select(w => (w.Grid?.Y ?? 0) + (w.Grid?.H ?? 0)).DefaultIfEmpty(0).Max();

            var i = 0;
            var names = new HashSet<string>(board.Widgets.Select(w => w.Name ?? ""), StringComparer.OrdinalIgnoreCase);
            foreach (var spec in specs)
            {
                var w = WidgetFromAnswer(spec);
                // refresh matches results to widgets by name: keep names unique on the board
                var name = w.Name; for (var n = 2; !names.Add(name); n++) name = $"{w.Name} ({n})";
                w.Name = name;
                var wide = specs.Count == 1 || w.Type is "table" or "map";
                w.Grid = wide
                    ? new GridPosition { X = 0, Y = top, W = 12, H = 6 }
                    : new GridPosition { X = (i % 2) * 6, Y = top, W = 6, H = 5 };
                if (wide || i % 2 == 1) { top += w.Grid.H; i = 0; } else i++;
                w.Page = pageId;
                w.Owner = new UserLight { Id = _currentUser.UserId.ToString() };
                w.Sources = new List<SourceRecord>();
                board.Widgets.Add(w);
            }

            string finalKey;
            if (isNew)
            {
                board.Created = DateTime.UtcNow;
                board.CompanyId = _currentUser.CompanyId;
                board.Owner = new UserLight { Id = _currentUser.UserId.ToString() };
                var createdId = await _graphService.CreateBoardAsync(board);
                finalKey = createdId.Contains('/') ? createdId.Split('/')[1] : createdId;
            }
            else
            {
                finalKey = board.Key!;
                await _graphService.UpdateVertexAsync<BoardVertex>("Board", finalKey, board);
            }

            // run the new widgets once so the dashboard opens with data (a failed refresh still leaves them saved)
            var refreshed = true;
            try { await _dashboardJobService.RunManualRefreshAsync(finalKey); }
            catch (Exception ex) { refreshed = false; _logger.LogWarning(ex, "Refresh after adding PulseIQ widgets to {Board} failed", finalKey); }

            return Ok(new { data = new { id = finalKey, name = board.Name, page = pageId, added = specs.Count, created = isNew, refreshed } });
        }

        /// <summary>An answer visual as a dashboard widget: chart type, axes, measures and dimensions from the answer.</summary>
        private static WidgetCommon WidgetFromAnswer(AnswerWidgetDto spec)
        {
            var type = (spec.ChartType ?? "table").ToLowerInvariant();
            WidgetCommon w = type switch
            {
                // the answer's "vs previous 30 days" stays with the pinned card (an AI-built dashboard keeps its own the same way)
                "kpi" => new WidgetKpi { Option = new WidgetKpi.KpiOption { Value = "...", Compare = Valuepulse.Backend.Agents.Agents.Dashboard.KpiComparison.Pinned(spec.Compare) } },
                "map" => new WidgetMap { Option = new ViewMap() },
                "table" => new WidgetTable { Option = new ViewTable() },
                _ => new WidgetChart { Option = new EChartsInitOpts() },
            };
            var measures = spec.Measures.Count > 0 ? spec.Measures : spec.Y;
            var dims = spec.Dimensions.Count > 0
                ? spec.Dimensions
                : new[] { spec.X, spec.Series }.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!).ToList();
            w.Type = type;
            w.Id = Guid.NewGuid().ToString();
            w.Name = string.IsNullOrWhiteSpace(spec.Title) ? "PulseIQ answer" : spec.Title!.Trim();
            w.Description = spec.Description;
            w.Insight = spec.Description;
            w.Created = DateTime.UtcNow;
            w.LayoutRole = type == "kpi" ? "KPI" : "Analysis";
            w.Query = spec.Sql;
            w.QueryTemplate = spec.Sql;
            w.Measures = measures.Distinct().Select(m => new Measure { Id = m, Name = m, Label = m }).ToList();
            w.Dimensions = dims.Distinct().Select(d => new Dimension { Id = d, Name = d, Label = d }).ToList();
            // without known axes (an answer saved before it carried them) the refresh picks the layout from the chart type
            w.Config = string.IsNullOrWhiteSpace(spec.X) && (spec.Y == null || spec.Y.Count == 0)
                ? null
                : new WidgetConfig
                {
                    ChartType = type,
                    AxisMapping = new ConfigAxisMapping { X = spec.X, Y = spec.Y ?? new(), Series = spec.Series, Size = spec.Size },
                };
            return w;
        }

        [HttpPut("{id}")]
        public async Task<IActionResult> UpdateBoard(string id, [FromBody] BoardGenRequest request)
        {
            if (request == null) return BadRequest("Invalid payload.");

            // Ensure the ID from the URL is prioritized
            request.Id = id;

            // The internal method handles the "Check if exists -> Update OR Create" logic
            return await SaveOrUpdateBoardInternal(id, request);
        }

        /// <summary>
        /// Change only the refresh schedules (Pause / Resume / Delete without opening the editor): [PUT] /bi/{id}/schedules.
        /// Paused keeps a schedule's cron and zone but removes its recurring refresh; resuming registers it again; an empty
        /// list leaves the board unscheduled (manual refresh only).
        /// </summary>
        [HttpPut("{id}/schedules")]
        public async Task<IActionResult> UpdateBoardSchedules(string id, [FromBody] SchedulesPayload payload)
        {
            var key = id.Contains('/') ? id.Split('/')[1] : id;
            BoardVertex? board;
            try { board = await _graphService.GetBoardByIdAsync($"Board/{key}"); }
            catch { board = null; }
            if (board == null) return NotFound();
            if (board.CompanyId != _currentUser.CompanyId) return Forbid();
            if (!await _resourceAccess.HasBiBoardPermissionAsync(key, "biBoardUpdate", User))
                return StatusCode(403, new { message = "You can't change this dashboard." });
            var schedules = ScheduleRules.ReadList(null, payload?.Schedules ?? new List<Schedule>());
            if (ScheduleRules.Problem(schedules) is { } problem) return BadRequest(problem);

            var primary = ScheduleRules.Primary(schedules);
            await _graphService.PatchVertexAsync("Board", key, new Dictionary<string, object?>
            {
                // arrays are replaced whole; the single schedule (older readers) is written out in full or cleared
                ["schedules"] = schedules,
                ["schedule"] = primary == null ? null : new Dictionary<string, object?>
                {
                    ["id"] = primary.Id,
                    ["cron"] = primary.Cron,
                    ["timezone"] = primary.Timezone,
                    ["mode"] = primary.Mode,
                    ["paused"] = primary.Paused == true,
                },
            });
            return Ok(new { data = new SchedulesPayload { Schedules = _jobScheduler.UpsertDashboardSchedules(key, schedules) } });
        }

        /// <summary>
        /// Replace only the dashboard's preview pictures (light and dark, PNG data URLs captured in the browser):
        /// [PUT] /bi/{id}/thumbnail. Nothing else on the board changes.
        /// </summary>
        [HttpPut("{id}/thumbnail")]
        public async Task<IActionResult> UpdateBoardThumbnail(string id, [FromBody] BoardImagesDto? images)
        {
            if (images == null || (string.IsNullOrEmpty(images.Light) && string.IsNullOrEmpty(images.Dark))) return BadRequest(new { message = "No picture." });
            static bool Png(string? v) => string.IsNullOrEmpty(v) || v.StartsWith("data:image/png;base64,", StringComparison.Ordinal);
            if (!Png(images.Light) || !Png(images.Dark)) return BadRequest(new { message = "Pictures must be PNG data URLs." });
            if ((images.Light?.Length ?? 0) + (images.Dark?.Length ?? 0) > 12_000_000) return BadRequest(new { message = "Pictures are too large." });
            var key = id.Contains('/') ? id.Split('/')[1] : id;
            BoardVertex? board;
            try { board = await _graphService.GetBoardByIdAsync($"Board/{key}"); }
            catch { board = null; }
            if (board == null) return NotFound();
            if (board.CompanyId != _currentUser.CompanyId) return Forbid();
            if (!await _resourceAccess.HasBiBoardPermissionAsync(key, "biBoardUpdate", User))
                return StatusCode(403, new { message = "You can't change this dashboard." });
            var stored = await ProcessBoardImages(key, images, board.Images);
            // an upload that failed keeps the previous picture (never the inline data)
            if (stored == null || (stored.Light == board.Images?.Light && stored.Dark == board.Images?.Dark))
                return StatusCode(502, new { message = "The picture couldn't be stored." });
            // a stale picture recaptured in one theme only: drop the other theme's old one (the fresh one serves both)
            if (board.ImagesStale == true)
            {
                if (string.IsNullOrEmpty(images.Light) && !string.IsNullOrEmpty(stored.Light)) { TryDeleteBlob(stored.Light); stored.Light = null; }
                if (string.IsNullOrEmpty(images.Dark) && !string.IsNullOrEmpty(stored.Dark)) { TryDeleteBlob(stored.Dark); stored.Dark = null; }
            }
            await _graphService.PatchVertexAsync("Board", key, new Dictionary<string, object?>
            {
                ["images"] = new Dictionary<string, object?> { ["light"] = stored.Light, ["dark"] = stored.Dark },
                ["imagesStale"] = false,
            });
            ResolveImageUris(stored);
            return Ok(new { data = stored });
        }

        private async Task<IActionResult> SaveOrUpdateBoardInternal(string? id, BoardGenRequest request)
        {
            BoardVertex boardVertex;
            try
            {
                boardVertex = BoardMapper.ToDomain(request);
                // every schedule as a list (an older single schedule is a one-item list); the single one mirrors the first
                boardVertex.Schedules = ScheduleRules.ReadList(boardVertex.Schedule, boardVertex.Schedules);
                boardVertex.Schedule = ScheduleRules.Primary(boardVertex.Schedules);
                if (ScheduleRules.Problem(boardVertex.Schedules) is { } scheduleProblem) return BadRequest(scheduleProblem);
            }
            catch (Exception ex)
            {
                return BadRequest($"Data Mapping Error: {ex.Message}");
            }

            try
            {
                string? dbKey = null;
                BoardVertex? existingBoard = null;

                // 1. Resolve the ID/Key
                if (!string.IsNullOrEmpty(id))
                {
                    dbKey = id.Contains("/") ? id.Split('/')[1] : id;
                    // 2. Attempt to fetch existing record
                    try
                    {
                        existingBoard = await _graphService.GetBoardByIdAsync($"Board/{dbKey}");
                    }
                    catch (Exception ex)
                    {
                        // Ignored: Record not found, proceed to create
                    }
                }

                // 3. Process Images (Prefixing with the key or a new Guid)
                string filePrefix = dbKey ?? Guid.NewGuid().ToString().Substring(0, 8);
                boardVertex.Images = await ProcessBoardImages(filePrefix, request.Images, existingBoard?.Images);

                string finalKey;

                // 4. BRANCH: Update vs Create (The "Upsert" Logic)
                if (existingBoard != null)
                {
                    // UPDATE PATH
                    if (existingBoard.CompanyId != _currentUser.CompanyId)
                        return Forbid();

                    _logger.LogInformation("Board {BoardId} found. Performing Update.", LogSafe.Clean(dbKey));

                    boardVertex.Key = existingBoard.Key;
                    boardVertex.Id = existingBoard.Id;
                    boardVertex.Created = existingBoard.Created; // Preserve original creation date
                    boardVertex.Owner = existingBoard.Owner;     // Preserve original owner
                    boardVertex.FavoritedBy = existingBoard.FavoritedBy;   // stars, views and certification are not part of an edit
                    boardVertex.ViewedBy = existingBoard.ViewedBy;
                    boardVertex.Certified = existingBoard.Certified;
                    boardVertex.CertRequest = existingBoard.CertRequest;
                    boardVertex.CertHistory = existingBoard.CertHistory;
                    // an edit changes what the board looks like: the old picture is stale until recaptured (a save that
                    // brings new pictures is fresh)
                    var newPictures = boardVertex.Images?.Light != existingBoard.Images?.Light || boardVertex.Images?.Dark != existingBoard.Images?.Dark;
                    boardVertex.ImagesStale = boardVertex.Images == null ? null : newPictures ? false : true;
                    // an edit after sign-off: still certified, but flagged until someone certifies the new version
                    if (boardVertex.Certified != null)
                    {
                        if (boardVertex.Certified.Stale != true)
                        {
                            boardVertex.CertHistory ??= new List<BoardCertEvent>();
                            boardVertex.CertHistory.Insert(0, new BoardCertEvent { Action = "edited", ById = _currentUser.UserId, At = DateTime.UtcNow });
                        }
                        boardVertex.Certified.Stale = true;
                        boardVertex.Certified.EditedAt = DateTime.UtcNow;
                    }
                    boardVertex.CompanyId = existingBoard.CompanyId ?? _currentUser.CompanyId;

                    await _graphService.UpdateVertexAsync<BoardVertex>("Board", dbKey, boardVertex);
                    finalKey = dbKey;
                }
                else
                {
                    // CREATE PATH (Triggered if PUT id doesn't exist or if this is a POST)
                    _logger.LogInformation("Board {BoardId} not found or new request. Performing Save.", LogSafe.Clean(id ?? "New"));

                    boardVertex.Key = dbKey; // If PUT provides an ID that doesn't exist, we try to use it
                    boardVertex.Id = null;
                    boardVertex.Created = DateTime.UtcNow;
                    boardVertex.CompanyId = _currentUser.CompanyId;
                    boardVertex.Owner = new UserLight { Id = _currentUser.UserId.ToString() };

                    var createdId = await _graphService.CreateBoardAsync(boardVertex);
                    finalKey = createdId.Contains("/") ? createdId.Split('/')[1] : createdId;

                    boardVertex.Id = createdId;
                    boardVertex.Key = finalKey;
                }

                // an agent's audit row names the board: its id and name are in the body or made here, not in the route
                AgentActionScope.Current?.Target(finalKey, boardVertex.Name);

                // 5. Handle Scheduling
                // one recurring refresh per active schedule; paused or deleted ones have none
                if (boardVertex.Schedules?.Count > 0)
                    _jobScheduler.UpsertDashboardSchedules(finalKey, boardVertex.Schedules);
                else
                    _jobScheduler.RemoveDashboardSchedule(finalKey);

                // ====================================================================
                // 6. HYDRATION & ENRICHMENT (MATCHING GETBOARDDETAILS EXACTLY)
                // ====================================================================
                ApplyBoardWidgetCounts(boardVertex);
                PrepareBoardForResponse(boardVertex);

                // Hydrate sources so the frontend gets the complex objects back
                var hydratedSourcesResponse = await _dashboardJobService.HydrateSourceMetadataAsync(boardVertex);

                // Rehydrate context and semantics
                OrchestrationContext? orchestrationContext = null;
                try
                {
                    orchestrationContext = await _dashboardJobService.RehydrateContextForBoard(boardVertex, null);
                    if (orchestrationContext != null) await _metricViews.EnsureAsync(orchestrationContext, probe: false);
                    boardVertex.Semantics = orchestrationContext != null
                        ? _dashboardJobService.GetEnrichedDatasets(orchestrationContext)
                        : new List<DatasetReference>();
                if (orchestrationContext != null)
                {
                    // metric views: a table's measures with the fields of the tables it looks up
                    await _metricViews.EnsureAsync(orchestrationContext, probe: false);
                    boardVertex.Semantics = (boardVertex.Semantics ?? new List<DatasetReference>())
                        .Concat(global::Valuepulse.Backend.Agents.Tools.Helpers.MetricViews.AsDatasets(orchestrationContext)).ToList();
                }
                }
                catch
                {
                    boardVertex.Semantics = new List<DatasetReference>();
                    orchestrationContext = null;
                }

                WidgetBoardMetricsEnrichmentHelper.EnrichBoardWidgets(boardVertex, orchestrationContext);

                // Serialize to dictionary so we can swap out the simple sources for the hydrated ones
                var boardDict = JsonSerializer.Deserialize<Dictionary<string, object>>(JsonSerializer.Serialize(boardVertex));

                if (boardDict.ContainsKey("sources"))
                    boardDict["sources"] = hydratedSourcesResponse;
                else
                    boardDict.Add("sources", hydratedSourcesResponse);


                boardDict["id"] = finalKey;
                await ApplyBoardGovernancePayloadAsync(boardDict, finalKey).ConfigureAwait(false);
                await ApplyPictureAsync(boardDict, boardVertex).ConfigureAwait(false);

                return Ok(new
                {
                    meta = new
                    {
                        type = "document",
                        id = finalKey,
                        operation = existingBoard != null ? "updated" : "created"
                    },
                    data = boardDict
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Database error while processing board {BoardId}", LogSafe.Clean(id));
                return StatusCode(500, $"Database error: {ex.Message}");
            }
        }

        [HttpDelete]
        public async Task<IActionResult> DeleteBoards([FromBody] BoardDeletePayload payload)
        {
            if (payload?.Boards == null || !payload.Boards.Any())
                return BadRequest("No board IDs provided.");

            var notFound = new List<string>();

            foreach (var rawId in payload.Boards)
            {
                if (string.IsNullOrWhiteSpace(rawId)) continue;

                var key = rawId.Contains("/") ? rawId.Split('/')[1] : rawId;

                var audited = false;
                try
                {
                    var boardToDelete = await _graphService.GetBoardByIdAsync($"Board/{key}");
                    // the ids are in the body: name each board on an agent's audit trail
                    if (boardToDelete == null)
                    {
                        notFound.Add(key);
                        AgentActionScope.Current?.Target(key, null, "failed");
                        continue;
                    }
                    if (boardToDelete.CompanyId != _currentUser.CompanyId)
                    {
                        notFound.Add(key);
                        AgentActionScope.Current?.Target(key, null, "failed"); // no name: not this company's
                        continue;
                    }

                    await _graphService.DeleteBoardAsync(key);
                    AgentActionScope.Current?.Target(key, boardToDelete.Name);
                    audited = true;
                    _jobScheduler.RemoveDashboardSchedule(key);
                }
                catch (Exception ex)
                {
                    if (!audited) AgentActionScope.Current?.Target(key, null, "failed");
                    _logger.LogWarning(ex, "Failed to delete board {BoardId}", LogSafe.Clean(key));
                    notFound.Add(key);
                }
            }

            if (notFound.Count == payload.Boards.Count)
                return NotFound("None of the provided board IDs were found.");

            if (notFound.Any())
                return Ok(new
                {
                    meta = new { type = "partial", timestamp = DateTime.UtcNow },
                    data = new { deleted = payload.Boards.Except(notFound).ToList(), failed = notFound }
                });

            return NoContent();
        }

        #endregion

        [HttpGet("{id}")]
        public async Task<IActionResult> GetBoardDetails(string id, [FromQuery] string? sessionId = null, [FromQuery] bool view = false)
        {
            string dbId = id.Contains("/") ? id : $"Board/{id}";

            var board = await _graphService.GetBoardByIdAsync(dbId);
            if (board == null) return NotFound($"Board with ID {id} not found.");
            if (board.CompanyId != _currentUser.CompanyId)
                return Forbid();
            if (!await _resourceAccess.HasBiBoardPermissionAsync(board.Key ?? id, "biBoardDetailsRead", User))
                return Forbid();
            // "recently viewed": stamp this user's visit on the stored board, before the response rewrites anything
            try
            {
                board.ViewedBy ??= new Dictionary<string, DateTime>();
                board.ViewedBy[_currentUser.UserId.ToString()] = DateTime.UtcNow;
                if (!string.IsNullOrEmpty(board.Key)) await _graphService.UpdateVertexAsync("Board", board.Key, board);
            }
            catch (Exception ex) { _logger.LogWarning(ex, "Could not record the board view"); }
            board.Id = board.Key;

            //Convert filenames to full SAS URIs before building the response
            PrepareBoardForResponse(board);

            var hydratedSourcesResponse = await _dashboardJobService.HydrateSourceMetadataAsync(board);

            OrchestrationContext? orchestrationContext = null;
            // viewing a board needs the saved board only; the AI session (semantic model, metric views) is for the
            // editor and costs seconds per open
            if (view) board.Semantics = new List<DatasetReference>();
            else try
            {
                orchestrationContext = await _dashboardJobService.RehydrateContextForBoard(board, sessionId);
                if (orchestrationContext != null) await _metricViews.EnsureAsync(orchestrationContext, probe: false);
                board.Semantics = orchestrationContext != null
                    ? _dashboardJobService.GetEnrichedDatasets(orchestrationContext)
                    : new List<DatasetReference>();
                if (orchestrationContext != null)
                {
                    // metric views: a table's measures with the fields of the tables it looks up
                    await _metricViews.EnsureAsync(orchestrationContext, probe: false);
                    board.Semantics = (board.Semantics ?? new List<DatasetReference>())
                        .Concat(global::Valuepulse.Backend.Agents.Tools.Helpers.MetricViews.AsDatasets(orchestrationContext)).ToList();
                }
            }
            catch
            {
                board.Semantics = new List<DatasetReference>();
                orchestrationContext = null;
            }

            WidgetBoardMetricsEnrichmentHelper.EnrichBoardWidgets(board, orchestrationContext);

            ApplyBoardWidgetCounts(board);

            var boardDict = JsonSerializer.Deserialize<Dictionary<string, object>>(JsonSerializer.Serialize(board));
            if (boardDict.ContainsKey("sources")) boardDict["sources"] = hydratedSourcesResponse;
            else boardDict.Add("sources", hydratedSourcesResponse);


            boardDict["id"] = board.Key;
            // the owner in the shape the list uses ({ id, name }): UserLight carries Newtonsoft names only, so the
            // System.Text.Json round trip above wrote "Id" with no name and the Share dialog fell back to "Owner"
            if (long.TryParse(board.Owner?.Id, out var ownerId))
            {
                var ownerName = await _context.Users.Where(u => u.Id == ownerId).Select(u => u.Name).FirstOrDefaultAsync();
                boardDict["owner"] = new { id = board.Owner!.Id, name = ownerName };
            }
            await ApplyBoardGovernancePayloadAsync(boardDict, board.Key ?? id).ConfigureAwait(false);
            // the picture only when it may be shown (the view also learns whether to recapture a stale one)
            await ApplyPictureAsync(boardDict, board).ConfigureAwait(false);
            return Ok(new { meta = new { type = "document" }, data = boardDict });
        }

        [HttpGet("{id}/refresh")]
        public async Task<IActionResult> RefreshBoard(string id)
        {
            string boardKey = id.Contains("/") ? id.Split('/')[1] : id;

            var boardCheck = await _graphService.GetBoardByIdAsync($"Board/{boardKey}");
            if (boardCheck == null) return NotFound();
            if (boardCheck.CompanyId != _currentUser.CompanyId)
                return Forbid();

            try
            {
                var updatedBoard = await _dashboardJobService.RunManualRefreshAsync(boardKey);

                // FIX: Convert filenames to URIs
                PrepareBoardForResponse(updatedBoard);

                updatedBoard.Id = updatedBoard.Key;
                var hydratedSourcesResponse = await _dashboardJobService.HydrateSourceMetadataAsync(updatedBoard);
                ApplyBoardWidgetCounts(updatedBoard);

                var boardDict = JsonSerializer.Deserialize<Dictionary<string, object>>(JsonSerializer.Serialize(updatedBoard));

                if (boardDict.ContainsKey("sources")) boardDict["sources"] = hydratedSourcesResponse;
                else boardDict.Add("sources", hydratedSourcesResponse);

                boardDict["id"] = updatedBoard.Key;
                await ApplyBoardGovernancePayloadAsync(boardDict, updatedBoard.Key).ConfigureAwait(false);
                await ApplyPictureAsync(boardDict, updatedBoard).ConfigureAwait(false);
                return Ok(new { meta = new { type = "document" }, data = boardDict });
            }
            catch (Exception ex)
            {
                return StatusCode(500, $"Refresh failed: {ex.Message}");
            }
        }

        /// <summary>
        /// Logic to resolve raw filenames into full SAS URIs for a specific DTO.
        /// </summary>
        private void ResolveImageUris(BoardImagesDto? images)
        {
            if (images == null) return;

            images.Light = ResolveImageUri(images.Light);
            images.Dark = ResolveImageUri(images.Dark);
        }

        /// <summary>A stored blob name becomes a SAS URL; full URLs and inline data: images are kept; a thumbnail never fails the board list.</summary>
        private string? ResolveImageUri(string? value)
        {
            if (string.IsNullOrEmpty(value)
                || value.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                || value.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
                || value.Length > 1024)
                return value;
            try { return _azureBlob.GetBlobUrl(value, ContainerNames.maincontainer); }
            catch (Exception ex) { _logger.LogWarning(ex, "Board thumbnail could not be resolved"); return null; }
        }

        private static void ApplyBoardWidgetCounts(BoardVertex board)
        {
            if (board == null) return;
            board.Counts = new BoardCountsDto { Widgets = board.Widgets?.Count ?? 0 };
        }

        private BoardVertex PrepareBoardForResponse(BoardVertex board)
        {
            if (board?.Images != null) ResolveImageUris(board.Images);
            return board;
        }

        /// <summary>Adds <c>grants</c> (resource grant rows) and effective <c>permissions</c> chips, matching <see cref="GetBoardDetails"/>.</summary>
        private async Task ApplyBoardGovernancePayloadAsync(
            Dictionary<string, object> boardDict,
            string? boardKey,
            IReadOnlyList<ResourceGrantDto>? preloadedGrants = null,
            IReadOnlyList<GovernancePermissionItemDto>? preloadedPermissions = null)
        {
            if (string.IsNullOrEmpty(boardKey))
            {
                boardDict["grants"] = new List<ResourceGrantDto>();
                boardDict["permissions"] = new List<GovernancePermissionItemDto>();
                return;
            }

            boardDict["grants"] = preloadedGrants != null
                ? preloadedGrants.ToList()
                : (await _grantEmbed.GetGrantsForViewerAsync(ResourceGrantKinds.BiBoard, boardKey, User).ConfigureAwait(false)).ToList();
            boardDict["permissions"] = preloadedPermissions != null
                ? preloadedPermissions.ToList()
                : (await _effectivePermissions.GetEffectiveAsync(ResourceGrantKinds.BiBoard, boardKey, User).ConfigureAwait(false)).ToList();
        }

        private async Task<BoardImagesDto?> ProcessBoardImages(string boardKey, BoardImagesDto? requestImages, BoardImagesDto? existingImages)
        {
            if (requestImages == null) return existingImages;

            var result = new BoardImagesDto
            {
                Light = existingImages?.Light,
                Dark = existingImages?.Dark
            };

            async Task<string?> ProcessField(string? newValue, string? oldValue, string suffix)
            {
                if (newValue == "false")
                {
                    if (!string.IsNullOrEmpty(oldValue)) _azureBlob.DeleteBlob(oldValue, ContainerName);
                    return null;
                }

                if (newValue != null && newValue.Contains("base64,"))
                {
                    var base64 = newValue.Split(',')[1];
                    var fileName = $"board_{boardKey}_{suffix}_{Guid.NewGuid().ToString().Substring(0, 8)}.png";
                    var uri = await _azureBlob.UploadBlobFromBase64Async(base64, fileName, ContainerName);
                    if (uri != null)
                    {
                        if (!string.IsNullOrEmpty(oldValue)) _azureBlob.DeleteBlob(oldValue, ContainerName);
                        return fileName;
                    }
                    // upload failed: never store the inline image on the board, keep the previous thumbnail
                    _logger.LogWarning("Board {Board} thumbnail upload failed; keeping the previous one", LogSafe.Clean(boardKey));
                    return oldValue;
                }

                // If the frontend sends back a full URL, we extract just the filename to avoid saving SAS tokens
                if (newValue != null && newValue.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                {
                    // This extracts 'board_xyz.png' from 'https://storage.../board_xyz.png?sas=...'
                    return Path.GetFileName(new Uri(newValue).AbsolutePath);
                }

                return newValue ?? oldValue;
            }

            result.Light = await ProcessField(requestImages.Light, existingImages?.Light, "light");
            result.Dark = await ProcessField(requestImages.Dark, existingImages?.Dark, "dark");

            return result;
        }

        [HttpGet("{id}/permissions")]
        public async Task<ActionResult<IReadOnlyList<ResourceGrantDto>>> ListBiBoardGrants(string id) =>
            await ResourceGrantHttpResponses.List(_grantService, ResourceGrantKinds.BiBoard, id, User);

        [HttpPost("{id}/permissions")]
        public async Task<ActionResult<ResourceGrantDto>> CreateBiBoardGrant(string id, [FromBody] ResourceGrantWritePayload payload) =>
            await ResourceGrantHttpResponses.Create(_grantService, ResourceGrantKinds.BiBoard, id, payload, User, nameof(ListBiBoardGrants), new { id });

        [HttpPut("{id}/permissions/{grantId:guid}")]
        public async Task<ActionResult<ResourceGrantDto>> UpdateBiBoardGrant(string id, Guid grantId, [FromBody] ResourceGrantWritePayload payload) =>
            await ResourceGrantHttpResponses.Update(_grantService, ResourceGrantKinds.BiBoard, id, grantId, payload, User);

        [HttpDelete("{id}/permissions/{grantId:guid}")]
        public async Task<IActionResult> DeleteBiBoardGrant(string id, Guid grantId) =>
            await ResourceGrantHttpResponses.Delete(_grantService, ResourceGrantKinds.BiBoard, id, grantId, User);
    }
}