using System.Security.Claims;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Valuepulse.Backend.Agents.Agents.Sql;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools;
using Valuepulse.Backend.Agents.Tools.Valuepulse.Backend.Agents.Tools;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.Connectors.SqLGlot;

namespace ValuePulse.Backend.API.Hubs
{
    /// <summary>
    /// "PulseIQ checks its own numbers": what the browser asks for once an answer is on screen (never part of making it).
    /// </summary>
    public partial class SearchHub
    {
        /// <summary>The most the check, and then the probing of readings, may each add after an answer is shown.</summary>
        private static readonly TimeSpan AnswerCheckBudget = TimeSpan.FromSeconds(10);

        /// <summary>
        /// The assumption chips of an answer, a second method for its number, and, when a ranking really has two readings
        /// with different leaders (and the thread has not chosen one), the choice. Everything runs read-only, with the
        /// caller's own access to the product; any failure leaves the answer as it was, with no badge.
        /// </summary>
        public async Task<AnswerCheckResponse> CheckAnswer(AnswerCheckRequest req)
        {
            var response = new AnswerCheckResponse();
            if (string.IsNullOrWhiteSpace(req?.Sql) || req.ProductId <= 0) return response;
            try
            {
                var services = Context.GetHttpContext()!.RequestServices;
                var (context, denied) = await AnswerCheckContextAsync(req.ProductId, services);
                if (context?.Connection == null || denied != null || await AnswerCheckReadOnlyAsync(req.Sql, context.Connection.PlatformName, services) != null) return response;
                var exec = services.GetRequiredService<ToolRegistry>().GetAllTools().OfType<SqlExecutionTool>().FirstOrDefault();
                if (exec == null) return response;

                async Task<string?[]?> Row(string sql, CancellationToken ct)
                {
                    ct.ThrowIfCancellationRequested();
                    var run = exec.ExecuteAsync(new Dictionary<string, object> { { "sql", sql } }, context);
                    var done = await Task.WhenAny(run, Task.Delay(Timeout.Infinite, ct));
                    if (done != run) throw new OperationCanceledException(ct);
                    var model = ((await run) as RichAgentResult)?.MainOutput is SqlGenerationResult g ? g.QueryResult : null;
                    var first = model?.Success == true ? model.Output?.Rows?.Data?.FirstOrDefault() : null;
                    if (first == null)
                        services.GetService<ILogger<SearchHub>>()?.LogInformation("Answer check query returned no row ({Error})", model?.ErrorMessage);
                    return first?.Select(v => v?.ToString()).ToArray();
                }
                async Task<double?[]?> Scalars(string sql, CancellationToken ct) =>
                    (await Row(sql, ct))?.Select(v => double.TryParse(v?.Replace(",", ""), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? (double?)d : null).ToArray();

                // the chips are read from the SQL alone
                response.Chips = AnswerAssumptions.Chips(req.Sql).Select(c => new AnswerChipDto
                {
                    Id = c.Id, Kind = c.Kind, Label = c.Label, Value = c.Value, Editable = c.Editable,
                    Options = c.Options.Select(o => new AnswerChipOptionDto { Key = o.Key, Label = o.Label }).ToList(),
                }).ToList();
                if (SqlShape.Parse(req.Sql) is { } parsed && !string.IsNullOrWhiteSpace(parsed.GroupBy)) response.Term = AnswerAssumptions.Term(parsed);

                // one after the other (they share one connection), each within its own budget
                var check = await AnswerCheck.RunAsync(req.Sql, Scalars, AnswerCheckBudget, Context.ConnectionAborted);
                response.Check = new AnswerCheckDto
                {
                    Status = check.Status, Reason = check.Reason, Method = check.Method, Answer = check.Answer, Second = check.Second,
                    Difference = check.Difference, Rows = check.Rows, DistinctRows = check.DistinctRows,
                };
                var readings = await AnswerAssumptions.ReadingsAsync(req.Sql, Row, AnswerCheckBudget, Context.ConnectionAborted);
                if (readings != null && readings.Readings.Count >= 2)
                {
                    var chosen = req.Choices != null && req.Choices.TryGetValue(readings.Term, out var key) ? readings.Readings.FirstOrDefault(r => r.Key == key) : null;
                    if (chosen != null)
                    {
                        if (!chosen.Current) (response.RerunSql, response.RerunLabel) = (chosen.Sql, chosen.Label);
                    }
                    else if (readings.Ask)
                        response.Ask = new AnswerAskDto
                        {
                            Term = readings.Term,
                            Readings = readings.Readings.Select(r => new AnswerReadingDto
                            {
                                Key = r.Key, Label = r.Label, Leader = r.Leader, Value = AnswerAssumptions.FormatNumber(r.Value), Sql = r.Sql, Current = r.Current,
                            }).ToList(),
                        };
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // the answer stands without a badge; never claim a check that did not run
                Context.GetHttpContext()?.RequestServices.GetService<ILogger<SearchHub>>()?.LogWarning(ex, "Answer check failed");
                response.Check = null;
                response.Ask = null;
            }
            return response;
        }

        /// <summary>A chip edited by the reader: the answer's SQL with that one condition changed, to rerun (refused unless it stays read-only).</summary>
        public async Task<AnswerCheckResponse> EditAnswerChip(AnswerCheckRequest req)
        {
            var response = new AnswerCheckResponse();
            var edited = AnswerAssumptions.ApplyChip(req?.Sql, req?.OldCondition ?? "", req?.NewCondition ?? "");
            if (edited == null) { response.Error = "That change can't be applied."; return response; }
            var services = Context.GetHttpContext()!.RequestServices;
            if (!await AnswerCheckAllowedAsync(req!.ProductId, services)) { response.Error = "You don't have access to this data product."; return response; }
            var platform = await _context.Products.AsNoTracking().Where(p => p.Id == req.ProductId).Select(p => p.Connection != null ? p.Connection.PlatformName : null).FirstOrDefaultAsync();
            if (await AnswerCheckReadOnlyAsync(edited, platform, services) is { } notReadOnly) { response.Error = notReadOnly; return response; }
            response.EditedSql = edited;
            return response;
        }

        /// <summary>The product is the caller's company's, and the caller may ask it questions.</summary>
        private async Task<bool> AnswerCheckAllowedAsync(long productId, IServiceProvider services)
        {
            if (!long.TryParse(Context.User?.FindFirstValue("company_id"), out var companyId) || companyId <= 0) return false;
            if (!await _context.Products.AsNoTracking().AnyAsync(p => p.Id == productId && p.CompanyId == companyId)) return false;
            var access = services.GetRequiredService<ValuePulse.Backend.API.Services.ResourceGrants.IResourceAccessEvaluator>();
            return await access.HasProductPermissionAsync(productId, "productAIChat", Context.User!);
        }

        private async Task<(OrchestrationContext? Context, string? Denied)> AnswerCheckContextAsync(long productId, IServiceProvider services)
        {
            if (!await AnswerCheckAllowedAsync(productId, services)) return (null, "denied");
            long.TryParse(Context.User?.FindFirstValue("company_id"), out var companyId);
            long? userId = long.TryParse(Context.User?.FindFirstValue(ClaimTypes.NameIdentifier), out var u) ? u : null;
            var request = new UserMessageRequest
            {
                // one session per person and product: its connection stays warm between answers
                SessionId = $"check-{companyId}-{userId}-{productId}", ProductId = productId, TenantId = companyId, UserId = userId, Message = "Check answer",
            };
            return (await _sessionManager.GetActiveContextForRequestAsync(request, Context.ConnectionId), null);
        }

        /// <summary>SQL sent by the browser only runs when it can't change anything (fail closed).</summary>
        private async Task<string?> AnswerCheckReadOnlyAsync(string? sql, string? platform, IServiceProvider services)
        {
            if (string.IsNullOrWhiteSpace(sql)) return null;
            try
            {
                var dialect = SqlDialectMapper.MapPlatformToSqlDialectString(platform ?? "") ?? "";
                return await services.GetRequiredService<SqlGlotClient>().QuerySafeAsync(sql, dialect) ? null : "Only read-only queries can run here.";
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return "The query couldn't be checked, so it wasn't run.";
            }
        }
    }
}
