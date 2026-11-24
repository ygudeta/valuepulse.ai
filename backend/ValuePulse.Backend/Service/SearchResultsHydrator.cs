using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using ValuePulse.Backend.API.Hubs.Mapper; // For DTOs
using ValuePulse.Backend.Connectors.VectorDB;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Models.API.Products;
using ValuePulse.Backend.Models.API.Repository;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Services;
using PlatformProfile = ValuePulse.Backend.Models.API.Resources.PlatformProfile;

namespace ValuePulse.Backend.API.Service
{
    public class SearchResultsHydrator
    {
        // --- FIX: Inject the service scope factory instead of a direct DbContext ---
        private readonly IServiceScopeFactory _serviceScopeFactory;
        private readonly RepositoryService _repositoryService;
        private readonly ArangoGraphService _graphService;

        public SearchResultsHydrator(
            // --- FIX: DbContext removed from constructor ---
            IServiceScopeFactory serviceScopeFactory,
            RepositoryService repositoryService,
            ArangoGraphService graphService)
        {
            _serviceScopeFactory = serviceScopeFactory;
            _repositoryService = repositoryService;
            _graphService = graphService;
        }

        /// <param name="terms">the search words, highlighted in file passages</param>
        public async Task<List<FormatCompoundBaseDto>> HydrateAndFormatAsync(List<UniversalSearchDocument> documents, string? terms = null)
        {
            var responseChunks = new List<FormatCompoundBaseDto>();
            var extendedRecords = new List<FormatRecordsDto.RecordDto>();

            // --- 1. Separate Web from Internal Results ---
            var webDocs = documents.Where(d => d.Type.Equals("WebInsight", StringComparison.OrdinalIgnoreCase)).ToList();
            var internalDocs = documents.Where(d => !d.Type.Equals("WebInsight", StringComparison.OrdinalIgnoreCase)).ToList();

            // --- 2. Process Web Insights First (They appear at the top) ---
            if (webDocs.Any())
            {
                var sourcesList = BuildWebSourcesList(webDocs);
                responseChunks.Add(BuildWebSummaryHtml(webDocs, includeTrailingHr: sourcesList != null));
                if (sourcesList != null)
                {
                    responseChunks.Add(sourcesList);
                }
            }

            // --- 3. Pre-computation and Batch Fetching for Internal Docs ---
            var productIds = new HashSet<long>();
            var tableIds = new HashSet<string>();
            var boardIds = new HashSet<string>();
            var queryIds = new HashSet<long>();
            var unhydratableDocs = new List<UniversalSearchDocument>();

            foreach (var doc in internalDocs)
            {
                switch (doc.Type.ToUpperInvariant())
                {
                    case "PRODUCT":
                        if (long.TryParse(ParseId(doc.Id), out var pid)) productIds.Add(pid);
                        break;
                    case "TABLE":
                        tableIds.Add(doc.Id);
                        break;
                    case "DASHBOARD":
                        var boardKey = ParseId(doc.Id);
                        if (!string.IsNullOrEmpty(boardKey)) boardIds.Add(boardKey);
                        break;
                    case "QUERY":
                        if (long.TryParse(ParseId(doc.Id), out var qid)) queryIds.Add(qid);
                        break;
                    case "WIDGET":
                        var parts = doc.Id.Split('/');
                        if (parts.Length >= 3)
                        {
                            boardIds.Add(parts[1]);
                        }
                        break;
                    default:
                        unhydratableDocs.Add(doc);
                        break;
                }
            }

            // Fetch all data in parallel
            var productTask = FetchProductsAsync(productIds.ToList());
            var tableTask = FetchTablesAsync(tableIds.ToList());
            var boardTask = FetchBoardsAsync(boardIds.Distinct().ToList());
            var queryTask = FetchQueriesAsync(queryIds.ToList());

            await Task.WhenAll(productTask, tableTask, boardTask, queryTask);

            var productMap = await productTask;
            var tableMap = await tableTask;
            var boardMap = await boardTask;
            var queryMap = await queryTask;

            // Fetch child asset products for any 360 products
            var childAssetIds = productMap.Values
                .Where(p => p.Kit == "360" && p.Assets?.Any() == true)
                .SelectMany(p => p.Assets)
                .Where(id => !productMap.ContainsKey(id))
                .Distinct()
                .ToList();

            if (childAssetIds.Any())
            {
                var childProducts = await FetchProductsAsync(childAssetIds);
                foreach (var kvp in childProducts)
                    productMap[kvp.Key] = kvp.Value;
            }

            // Collect repo IDs from all products (top-level assets + child assets of 360s)
            var allRepoIds = productMap.Values
                .Where(p => !string.IsNullOrWhiteSpace(p.RepositoryId))
                .Select(p => p.RepositoryId!)
                .Distinct()
                .ToList();

            var productRepositoryMap = await FetchProductRepositoriesAsync(allRepoIds);

            // --- 4. Iterate Through Internal Docs IN ORDER and Hydrate from Lookups ---
            foreach (var doc in internalDocs)
            {
                switch (doc.Type.ToUpperInvariant())
                {
                    case "PRODUCT":
                        if (long.TryParse(ParseId(doc.Id), out var pid) && productMap.TryGetValue(pid, out var product))
                        {
                            extendedRecords.Add(BuildProductRecord(product, productMap, productRepositoryMap));
                        }
                        break;
                    case "TABLE":
                        if (TryGetRepositoryTable(tableMap, doc.Id, out var repoTable) && repoTable != null)
                        {
                            extendedRecords.Add(BuildRepositoryRecord(repoTable));
                        }
                        break;
                    case "DASHBOARD":
                        var boardKey = ParseId(doc.Id);
                        if (!string.IsNullOrEmpty(boardKey) && boardMap.TryGetValue(boardKey, out var board))
                        {
                            var safeEntity = new { id = board.Key, name = board.Name, description = board.Description };
                            responseChunks.Add(new FormatRecordsDto { Data = new List<FormatRecordsDto.RecordDto> { new FormatRecordsDto.RecordDto { From = "biboard", Entity = safeEntity } } });

                            var sb = new StringBuilder();
                            if (!string.IsNullOrWhiteSpace(board.Description)) sb.Append($"<small>{board.Name}</small><br/>");
                            sb.Append($"<small>Contains {board.Widgets?.Count ?? 0} widgets</small>");
                            responseChunks.Add(new FormatHtmlDto { Data = sb.ToString() });
                        }
                        break;
                    case "WIDGET":
                        var widgetParts = doc.Id.Split('/');
                        if (widgetParts.Length >= 3)
                        {
                            var bId = widgetParts[1];
                            var wId = widgetParts[2];
                            if (boardMap.TryGetValue(bId, out var boardVertex) && boardVertex?.Widgets != null)
                            {
                                var widget = boardVertex.Widgets.FirstOrDefault(w => w.Id == wId);
                                if (widget != null)
                                {
                                    if (widget is WidgetMap mapWidget) { responseChunks.Add(new FormatMapDto { Data = ConvertObjectToType<ViewMapDto>(mapWidget.Option) ?? new ViewMapDto() }); }
                                    else if (widget is WidgetKpi kpiWidget)
                                    {
                                        var kpiOpt = ConvertObjectToType<WidgetKpi.KpiOption>(kpiWidget.Option) ?? new WidgetKpi.KpiOption();
                                        responseChunks.Add(new FormatKpiDto { Data = new List<FormatKpiDto.KpiItemDto> { new FormatKpiDto.KpiItemDto { Name = widget.Name, Value = kpiOpt.Value, Trend = kpiOpt.Trend, Sign = kpiOpt.Sign } } });
                                    }
                                    else if (widget is WidgetChart chartWidget && chartWidget.Option != null) { responseChunks.Add(new FormatChartDto { Data = new FormatChartDto.ChartDataDto { Option = chartWidget.Option } }); }
                                    var sb = new StringBuilder();
                                    sb.Append($"<b>{widget.Name}</b>");
                                    if (!string.IsNullOrWhiteSpace(widget.Insight)) sb.Append($"<br/><small>{widget.Insight}</small>");
                                    sb.Append($"<br/><small>Source: {boardVertex?.Name ?? "Unknown Dashboard"}</small>");
                                    responseChunks.Add(new FormatHtmlDto { Data = sb.ToString() });
                                }
                            }
                        }
                        break;
                    case "QUERY":
                        if (long.TryParse(ParseId(doc.Id), out var qid) && queryMap.TryGetValue(qid, out var query))
                        {
                            var safeEntity = new { id = query.Id, name = query.Name, note = query.Note, input = query.Input, pinned = query.Pinned };
                            responseChunks.Add(new FormatRecordsDto { Data = new List<FormatRecordsDto.RecordDto> { new FormatRecordsDto.RecordDto { From = "query", Entity = safeEntity } } });
                            var sb = new StringBuilder();
                            if (!string.IsNullOrWhiteSpace(query.Note)) sb.Append($"<small>{query.Note}</small><br/>");
                            var snippet = query.Input.Length > 100 ? query.Input.Substring(0, 100) + "..." : query.Input;
                            sb.Append($"<small><code>{snippet}</code></small>");
                            responseChunks.Add(new FormatHtmlDto { Data = sb.ToString() });
                        }
                        break;
                }
            }

            if (extendedRecords.Any())
            {
                responseChunks.Insert(webDocs.Any() ? 1 : 0, new FormatRecordsDto
                {
                    Title = "Click on any item to view its details.",
                    Extended = true,
                    Data = extendedRecords
                });
            }

            // --- 5. Add any unhydratable documents at the end as a fallback ---
            // WorkIQ files (already filtered to what the asker can open): type, name linking into WorkIQ, owner, matching passage
            var files = unhydratableDocs.Where(d => d.SubType == "WorkIQ").ToList(); // files and wiki pages
            unhydratableDocs = unhydratableDocs.Where(d => d.SubType != "WorkIQ").ToList();
            if (files.Any())
            {
                var e = (string? x) => System.Net.WebUtility.HtmlEncode(x ?? "");
                var sb = new System.Text.StringBuilder($"<section data-search-group><h4 data-search-heading>Files <span>{files.Count}</span></h4><ul data-result-cards>");
                foreach (var d in files)
                    sb.Append($"<li data-kind=\"{e(d.Type.ToLowerInvariant())}\"><a href=\"{e(d.Route)}\"><span data-result-icon></span><span data-result-body>" +
                              $"<b>{e(d.Name)}</b><small data-result-meta>{e(d.Type)} · {e(d.Owner)}</small>" +
                              $"<span data-result-snippet>{Snippet(d.Description, terms)}</span></span></a></li>");
                responseChunks.Add(new FormatHtmlDto { Data = sb.Append("</ul></section>").ToString() });
            }

            // CollabIQ chat messages (already filtered to conversations the asker can read)
            var chats = unhydratableDocs.Where(d => d.SubType == "CollabIQ").ToList();
            unhydratableDocs = unhydratableDocs.Where(d => d.SubType != "CollabIQ").ToList();
            if (chats.Any())
            {
                var e = (string? x) => System.Net.WebUtility.HtmlEncode(x ?? "");
                var sb = new System.Text.StringBuilder($"<section data-search-group><h4 data-search-heading>Messages <span>{chats.Count}</span></h4><ul data-result-cards>");
                foreach (var d in chats)
                    sb.Append($"<li data-kind=\"chat\"><a href=\"{e(d.Route)}\"><span data-result-icon></span><span data-result-body>" +
                              $"<b>{e(d.Name)}</b><small data-result-meta>Chat · {e(d.Owner)}</small>" +
                              $"<span data-result-snippet>{Snippet(d.Description, terms)}</span></span></a></li>");
                responseChunks.Add(new FormatHtmlDto { Data = sb.Append("</ul></section>").ToString() });
            }

            if (unhydratableDocs.Any())
            {
                responseChunks.Add(new FormatHtmlDto { Data = "<b>Other Results</b>" });
                foreach (var doc in unhydratableDocs)
                {
                    var html = $"<b>{doc.Name}</b><br/><small>{doc.Description}</small>";
                    responseChunks.Add(new FormatHtmlDto { Data = html });
                }
            }

            return responseChunks;
        }

        /// <summary>A readable passage: table pipes and markup removed, about two lines, the search words marked.</summary>
        internal static string Snippet(string? text, string? terms, int max = 220)
        {
            var t = System.Text.RegularExpressions.Regex.Replace(text ?? "", @"<[^>]+>", " ");
            t = System.Text.RegularExpressions.Regex.Replace(t, @"\s*\|\s*(\|\s*)*", " · ");
            t = System.Text.RegularExpressions.Regex.Replace(t, @"[#*_`>]+|-{3,}", " ");
            t = System.Text.RegularExpressions.Regex.Replace(t, @"(\s*·\s*){2,}", " · ");
            t = System.Text.RegularExpressions.Regex.Replace(t, @"\s+", " ").Trim(' ', '·');
            var words = (terms ?? "").Split(new[] { ' ', ',', '?', '.' }, StringSplitOptions.RemoveEmptyEntries)
                .Where(w => w.Length > 2).Select(w => w.ToLowerInvariant()).Distinct().ToList();
            // start near the first search word, so the passage shows why it matched
            var first = words.Select(w => t.IndexOf(w, StringComparison.OrdinalIgnoreCase)).Where(i => i >= 0).DefaultIfEmpty(-1).Min();
            var start = first > 60 ? t.LastIndexOf(' ', first - 40) + 1 : 0;
            if (start > 0) t = "…" + t[start..];
            if (t.Length > max)
            {
                var cut = t.LastIndexOf(' ', max);
                t = t[..(cut > max / 2 ? cut : max)] + "…";
            }
            var html = System.Net.WebUtility.HtmlEncode(t);
            foreach (var w in words)
                html = System.Text.RegularExpressions.Regex.Replace(html, System.Text.RegularExpressions.Regex.Escape(System.Net.WebUtility.HtmlEncode(w)),
                    m => $"<mark>{m.Value}</mark>", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return html;
        }

        // --- Batch Fetching Methods ---

        private async Task<Dictionary<long, ProductDB>> FetchProductsAsync(List<long> ids)
        {
            if (ids == null || !ids.Any()) return new Dictionary<long, ProductDB>();

            // --- FIX: Create a scope to get a temporary, thread-safe DbContext ---
            using (var scope = _serviceScopeFactory.CreateScope())
            {
                var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var products = await context.Products
                    .Include(p => p.Connection)
                    .Include(p => p.Owner)
                    .Include(p => p.Company)
                    .Where(p => ids.Contains(p.Id))
                    .ToListAsync();
                return products.ToDictionary(p => p.Id, p => p);
            }
        }

        private async Task<Dictionary<string, RepositoryTable>> FetchTablesAsync(List<string> ids)
        {
            if (ids == null || !ids.Any()) return new Dictionary<string, RepositoryTable>();
            var tasks = ids.Select(async rawId =>
            {
                var lookupId = rawId.Contains("/") ? rawId : $"Table/{rawId}";
                try { return await _repositoryService.GetRepositoryDetailsAsync(lookupId) as RepositoryTable; } catch { return null; }
            });
            var tables = (await Task.WhenAll(tasks)).Where(t => t != null).ToList();
            return tables.ToDictionary(t => t.Id, t => t);
        }

        private async Task<Dictionary<string, RepositoryBase>> FetchProductRepositoriesAsync(List<string> repoIds)
        {
            if (repoIds == null || !repoIds.Any()) return new Dictionary<string, RepositoryBase>();
            var tasks = repoIds.Distinct().Select(async repoId =>
            {
                try
                {
                    var repository = await _repositoryService.GetRepositoryDetailsAsync($"Table/{repoId}");
                    if (repository != null)
                    {
                        repository.Definitions = null;
                    }

                    return (RepoId: repoId, Repository: repository);
                }
                catch
                {
                    return (RepoId: repoId, Repository: null as RepositoryBase);
                }
            });

            var repositories = await Task.WhenAll(tasks);
            return repositories
                .Where(r => r.Repository != null)
                .ToDictionary(r => r.RepoId, r => r.Repository);
        }

        private async Task<Dictionary<string, BoardVertex>> FetchBoardsAsync(List<string> keys)
        {
            if (keys == null || !keys.Any()) return new Dictionary<string, BoardVertex>();
            var tasks = keys.Select(async key =>
            {
                try { return await _graphService.GetBoardByIdAsync($"Board/{key}"); } catch { return null; }
            });
            var boards = (await Task.WhenAll(tasks)).Where(b => b != null).ToList();
            return boards.ToDictionary(b => b.Key, b => b);
        }

        private async Task<Dictionary<long, ExplorerDb>> FetchQueriesAsync(List<long> ids)
        {
            if (ids == null || !ids.Any()) return new Dictionary<long, ExplorerDb>();

            // --- FIX: Create a scope to get a temporary, thread-safe DbContext ---
            using (var scope = _serviceScopeFactory.CreateScope())
            {
                var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var queries = await context.Explorers.Where(q => ids.Contains(q.Id)).ToListAsync();
                return queries.ToDictionary(q => q.Id, q => q);
            }
        }

        // --- Helper Methods (Unchanged) ---
        #region Helpers
        private FormatRecordsDto.RecordDto BuildProductRecord(
            ProductDB product,
            Dictionary<long, ProductDB> productMap,
            Dictionary<string, RepositoryBase> productRepositoryMap)
        {
            var department = product.Company?.Departments?.FirstOrDefault(d => d.Id.ToString() == product.Department);
            if (department == null && !string.IsNullOrWhiteSpace(product.Department))
            {
                department = new Department { Id = product.Department };
            }

            var certification = product.Certification ?? new Certification { Status = "pending" };

            if (product.Kit == "360")
            {
                return BuildProduct360Record(product, certification, department, productMap, productRepositoryMap);
            }

            return BuildProductAssetRecord(product, certification, department, productRepositoryMap);
        }

        private FormatRecordsDto.RecordDto BuildProductAssetRecord(
            ProductDB product,
            Certification certification,
            Department department,
            Dictionary<string, RepositoryBase> productRepositoryMap)
        {
            productRepositoryMap.TryGetValue(product.RepositoryId ?? string.Empty, out var repository);

            if (product.Connection != null && repository != null)
            {
                repository.Platform = GetPlatformProfile(product.Connection.PlatformName);
            }

            var (symbol, color) = GetProductSymbolAndColorFromRepository(repository);
            var repoTable = repository as RepositoryTable;

            var entity = new
            {
                id = product.Id.ToString(),
                name = product.Name,
                kit = product.Kit,
                status = product.Status,
                created = product.CreatedDate,
                note = product.Note,
                symbol,
                color,
                connection = product.Connection == null ? null : new
                {
                    id = product.Connection.Id,
                    name = product.Connection.Name,
                    platform = GetPlatformProfile(product.Connection.PlatformName)
                },
                repository = repository == null ? null : new
                {
                    id = repository.Id,
                    name = repository.Name,
                    type = repository.Type.ToString().ToLowerInvariant(),
                    figure = repository.Figure,
                    icon = repoTable?.Icon,
                    color = repoTable?.Color
                },
                certification,
                department
            };

            return new FormatRecordsDto.RecordDto { From = "product", Entity = entity };
        }

        private FormatRecordsDto.RecordDto BuildProduct360Record(
            ProductDB product,
            Certification certification,
            Department department,
            Dictionary<long, ProductDB> productMap,
            Dictionary<string, RepositoryBase> productRepositoryMap)
        {
            var assetEntities = new List<object>();

            if (product.Assets?.Any() == true)
            {
                foreach (var assetId in product.Assets)
                {
                    if (!productMap.TryGetValue(assetId, out var assetProduct))
                        continue;

                    var assetDept = assetProduct.Company?.Departments?.FirstOrDefault(d => d.Id.ToString() == assetProduct.Department);
                    if (assetDept == null && !string.IsNullOrWhiteSpace(assetProduct.Department))
                    {
                        assetDept = new Department { Id = assetProduct.Department };
                    }

                    productRepositoryMap.TryGetValue(assetProduct.RepositoryId ?? string.Empty, out var assetRepo);

                    if (assetProduct.Connection != null && assetRepo != null)
                    {
                        assetRepo.Platform = GetPlatformProfile(assetProduct.Connection.PlatformName);
                    }

                    var (assetSymbol, assetColor) = GetProductSymbolAndColorFromRepository(assetRepo);
                    var assetRepoTable = assetRepo as RepositoryTable;

                    assetEntities.Add(new
                    {
                        id = assetProduct.Id.ToString(),
                        name = assetProduct.Name,
                        kit = assetProduct.Kit,
                        status = assetProduct.Status,
                        created = assetProduct.CreatedDate,
                        note = assetProduct.Note,
                        symbol = assetSymbol,
                        color = assetColor,
                        connection = assetProduct.Connection == null ? null : new
                        {
                            id = assetProduct.Connection.Id,
                            name = assetProduct.Connection.Name,
                            platform = GetPlatformProfile(assetProduct.Connection.PlatformName)
                        },
                        repository = assetRepo == null ? null : new
                        {
                            id = assetRepo.Id,
                            name = assetRepo.Name,
                            type = assetRepo.Type.ToString().ToLowerInvariant(),
                            figure = assetRepo.Figure,
                            icon = assetRepoTable?.Icon,
                            color = assetRepoTable?.Color
                        },
                        certification = assetProduct.Certification ?? new Certification { Status = "pending" },
                        department = assetDept
                    });
                }
            }

            var entity = new
            {
                id = product.Id.ToString(),
                name = product.Name,
                kit = product.Kit,
                status = product.Status,
                created = product.CreatedDate,
                note = product.Note,
                certification,
                department,
                assets = assetEntities
            };

            return new FormatRecordsDto.RecordDto { From = "product", Entity = entity };
        }

        private FormatRecordsDto.RecordDto BuildRepositoryRecord(RepositoryTable repoTable)
        {
            var items = repoTable.Definitions?
                .Select(definition => new
                {
                    id = definition.Id,
                    name = definition.Name,
                    note = definition.Note,
                    type = definition.Type.ToString().ToLowerInvariant(),
                    ordinal = definition.Ordinal,
                    path = BuildDefinitionPath(repoTable.Path, definition.Name),
                    figure = repoTable.Figure,
                    platform = repoTable.Platform
                })
                .ToList();

            var entity = new
            {
                id = repoTable.Id,
                name = repoTable.Name,
                note = repoTable.Note,
                type = repoTable.Type.ToString().ToLowerInvariant(),
                figure = repoTable.Figure,
                path = repoTable.Path,
                platform = repoTable.Platform,
                items
            };

            return new FormatRecordsDto.RecordDto
            {
                From = "repository",
                Entity = entity
            };
        }

        private bool TryGetRepositoryTable(Dictionary<string, RepositoryTable> tableMap, string rawDocId, out RepositoryTable repoTable)
        {
            repoTable = null;
            if (tableMap == null || string.IsNullOrWhiteSpace(rawDocId))
            {
                return false;
            }

            var normalizedId = ParseId(rawDocId);
            return tableMap.TryGetValue(rawDocId, out repoTable)
                || (!string.IsNullOrWhiteSpace(normalizedId) && tableMap.TryGetValue(normalizedId, out repoTable))
                || (!string.IsNullOrWhiteSpace(normalizedId) && tableMap.TryGetValue($"Table/{normalizedId}", out repoTable));
        }

        private FormatCompoundBaseDto BuildWebSummaryHtml(List<UniversalSearchDocument> webDocs, bool includeTrailingHr = false)
        {
            var sb = new StringBuilder();
            foreach (var doc in webDocs)
            {
                var text = doc.AdditionalPayload.ContainsKey("full_analysis") ? doc.AdditionalPayload["full_analysis"].ToString() : doc.Description;
                sb.Append($"<div data-web-finding>{text}</div>");
            }

            // (sources follow as chips; no rule between them)

            return new FormatHtmlDto { Data = sb.ToString() };
        }

        /// <summary>Matches <see cref="ProductLightMappingHelper.ApplyTableVisuals"/> / Products API (<c>symbol</c>, <c>color</c>).</summary>
        private static (string? symbol, string? color) GetProductSymbolAndColorFromRepository(RepositoryBase? repository)
        {
            var light = new ProductAssetLight();
            ProductLightMappingHelper.ApplyTableVisuals(light, repository);
            return (light.Icon, light.Color);
        }

        private FormatCompoundBaseDto BuildWebSourcesList(List<UniversalSearchDocument> webDocs)
        {
            // one chip per site (several findings often cite the same pages)
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var chips = new StringBuilder();
            foreach (var doc in webDocs)
            {
                if (!doc.AdditionalPayload.TryGetValue("source_urls", out var urls) || urls is not JsonElement arr || arr.ValueKind != JsonValueKind.Array) continue;
                foreach (var u in arr.EnumerateArray())
                {
                    if (!Uri.TryCreate(u.ToString(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) continue;
                    var host = uri.Host.Replace("www.", "");
                    if (!seen.Add(host)) continue;
                    Func<string, string> en = System.Net.WebUtility.HtmlEncode;
                    chips.Append($"<a data-source href=\"{en(uri.ToString())}\" target=\"_blank\" rel=\"noopener\" title=\"{en(doc.Name)}\"><span data-source-mark>{en(host[..1].ToUpperInvariant())}</span>{en(host)}</a>");
                }
            }
            if (chips.Length > 0)
                return new FormatHtmlDto { Data = $"<div data-web-sources><small>Sources</small>{chips}</div>" };
            return null;
        }

        private FormatListDto BuildWebSourcesListLegacy(List<UniversalSearchDocument> webDocs)
        {
            var items = new List<FormatListDto.ListItem>();
            foreach (var doc in webDocs)
            {
                if (doc.AdditionalPayload.TryGetValue("source_urls", out var urlsObj) && urlsObj is JsonElement urlArray)
                {
                    foreach (var urlElement in urlArray.EnumerateArray())
                    {
                        var url = urlElement.ToString();
                        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
                        {
                            continue;
                        }

                        var host = uri.Host.Replace("www.", "");
                        var suffix = BuildSourceMetaSuffix(doc, host);
                        items.Add(new FormatListDto.ListItem
                        {
                            Html = $"{doc.Name} <small style=\"opacity:0.5\">{suffix}</small>",
                            Size = "small",
                            Action = new ResponseActionDto
                            {
                                Type = "navigate",
                                Value = uri.ToString()
                            }
                        });
                    }
                }
            }

            if (!items.Any())
            {
                return null;
            }

            return new FormatListDto
            {
                Title = "Sources",
                Symbol = "vp:i-[mdi--world-wide-web]",
                Color = "oklch(0.7 0.165 254.624)",
                Style = "decimal",
                Gap = "small",
                Data = items
            };
        }

        private string BuildSourceMetaSuffix(UniversalSearchDocument doc, string host)
        {
            var published = GetAdditionalPayloadString(doc, "published_at", "published", "date");
            return string.IsNullOrWhiteSpace(published) ? host : $"{host} {published}";
        }

        private string GetAdditionalPayloadString(UniversalSearchDocument doc, params string[] keys)
        {
            if (doc?.AdditionalPayload == null || keys == null)
            {
                return null;
            }

            foreach (var key in keys)
            {
                if (!doc.AdditionalPayload.TryGetValue(key, out var value) || value == null)
                {
                    continue;
                }

                if (value is JsonElement jsonElement)
                {
                    if (jsonElement.ValueKind == JsonValueKind.String)
                    {
                        return jsonElement.GetString();
                    }

                    return jsonElement.ToString();
                }

                return value.ToString();
            }

            return null;
        }

        private string BuildDefinitionPath(string tablePath, string definitionName)
        {
            if (string.IsNullOrWhiteSpace(tablePath))
            {
                return definitionName;
            }

            if (string.IsNullOrWhiteSpace(definitionName))
            {
                return tablePath;
            }

            return $"{tablePath}.{definitionName}";
        }

        private PlatformProfile GetPlatformProfile(string platformKey)
        {
            var platformMap = PlatformProvider.GetPlatforms();
            var platformInfo = platformMap.FirstOrDefault(p => p.Key == platformKey);
            return new PlatformProfile { Key = platformKey, Label = platformInfo?.Label ?? platformKey, Type = platformInfo?.Type ?? "unknown", Image = platformInfo?.Image };
        }

        private string ParseId(string compositeId)
        {
            if (string.IsNullOrEmpty(compositeId)) return null;
            var parts = compositeId.Split('/');
            return parts.Length > 1 ? parts[1] : compositeId;
        }

        public static T ConvertObjectToType<T>(object obj)
        {
            if (obj == null) return default;
            if (obj is IDictionary<string, object> dictionary && typeof(T) == typeof(ViewMapDto))
            {
                if (dictionary.TryGetValue("static", out var staticValue) && staticValue is JsonElement staticArrayElement && staticArrayElement.ValueKind == JsonValueKind.Array)
                {
                    var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                    var tempMarkers = JsonSerializer.Deserialize<List<TempMapMarker>>(staticArrayElement.GetRawText(), options);
                    var finalMarkers = tempMarkers.Select(temp => new MapMarkerDto
                    {
                        Id = temp.Id,
                        Name = temp.Name,
                        Note = temp.Note,
                        Color = temp.Color,
                        Symbol = temp.Symbol,
                        Extra = new List<string>(),
                        LatLon = temp.LatLon?.Select(d => d.ToString(CultureInfo.InvariantCulture)).ToArray() ?? Array.Empty<string>(),
                    }).ToList();
                    return (T)(object)new ViewMapDto { Static = finalMarkers };
                }
            }

            var defaultOptions = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            var json = JsonSerializer.Serialize(obj, defaultOptions);
            return JsonSerializer.Deserialize<T>(json, defaultOptions);
        }

        private class TempMapMarker
        {
            public string Id { get; set; }
            public string Name { get; set; }
            public string Note { get; set; }
            public string Color { get; set; }
            public string Symbol { get; set; }
            public double[] LatLon { get; set; }
        }
        #endregion
    }
}