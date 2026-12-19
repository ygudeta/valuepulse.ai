using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.ResourceGrants;
using Valuepulse.Backend.Agents.Pipeline;

namespace ValuePulse.Backend.API.Controllers
{
    public partial class BiController
    {
        /// <summary>
        /// The widgets whose query details (SQL, tables, conditions) the reader may see in the number popover: every
        /// table the query reads is one they have technical access to, and it can read no protected column. Only widget
        /// keys are returned, never table or column names. Anything that can't be judged is left out.
        /// </summary>
        [HttpGet("{id}/provenance-access")]
        public async Task<IActionResult> GetProvenanceAccess(string id, [FromServices] ITableAccessGuard guard, CancellationToken ct)
        {
            var board = await _graphService.GetBoardByIdAsync(id.Contains('/') ? id : $"Board/{id}");
            if (board == null) return NotFound();
            if (board.CompanyId != _currentUser.CompanyId || !await _resourceAccess.HasBiBoardPermissionAsync(board.Key ?? id, "biBoardDetailsRead", User))
                return Forbid();

            var readable = await ReadableTablesAsync(board, guard, ct);
            var widgets = (board.Widgets ?? new()).Where(w => AnswerProvenanceBuilder.MayShowWidgetQuery(w.Query, w.QueryTemplate, readable))
                .Select(w => w.Id).Where(k => !string.IsNullOrEmpty(k)).ToList();
            return Ok(new { widgets });
        }

        /// <summary>The tables of a board's sources the reader has technical access to, each with the columns that are protected for
        /// them. The number popover, drill-down and records all judge a widget's query by this one list.</summary>
        private async Task<Dictionary<string, IReadOnlyCollection<string>>> ReadableTablesAsync(ValuePulse.Backend.Models.Graph.BoardVertex board, ITableAccessGuard guard, CancellationToken ct)
        {
            var productIds = new List<long>();
            var tableKeys = new List<string>();
            foreach (var source in board.Sources ?? new())
            {
                var (from, entity) = PictureSourceOf(source);
                if (from == "product" && long.TryParse(entity, out var pid)) productIds.Add(pid);
                else if (from is "repository" or "table" && entity.Length > 0)
                    tableKeys.Add(entity.StartsWith("Table/", StringComparison.OrdinalIgnoreCase) ? entity[6..] : entity);
            }
            if (productIds.Count > 0)
            {
                var all = await _context.Products.AsNoTracking().Where(p => p.CompanyId == _currentUser.CompanyId)
                    .Select(p => new { p.Id, p.RepositoryId, p.Assets }).ToListAsync(ct);
                var byId = all.ToDictionary(p => p.Id);
                var withAssets = productIds.Where(byId.ContainsKey).SelectMany(i => byId[i].Assets?.Prepend(i) ?? new[] { i });
                tableKeys.AddRange(withAssets.Select(i => byId.TryGetValue(i, out var p) ? p.RepositoryId : null)
                    .Where(t => !string.IsNullOrEmpty(t)).Select(t => t!));
            }

            var readable = new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase);
            var keys = tableKeys.Distinct(StringComparer.Ordinal).ToList();
            if (keys.Count > 0)
            {
                // protected as in PulseIQ's popover; a table with no column metadata can't be judged, so it is not readable
                var rows = await ValuePulse.Backend.API.Hubs.ChatAnswerContextService.ColumnsOfAsync(_graphService, keys);
                foreach (var t in rows)
                {
                    if (string.IsNullOrWhiteSpace(t.Name) || t.Columns == 0 || await guard.DenyReasonAsync(t.Key, "repositoryDetailsRead", User, ct) != null) continue;
                    var hidden = (t.Protected ?? new()).Where(c => !string.IsNullOrWhiteSpace(c));
                    // two tables of one name: protect the columns of both
                    readable[t.Name] = readable.TryGetValue(t.Name, out var seen) ? seen.Concat(hidden).ToList() : hidden.ToList();
                }
            }
            return readable;
        }
    }
}
