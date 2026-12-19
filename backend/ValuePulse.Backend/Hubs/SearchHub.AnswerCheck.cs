using System.Diagnostics;
using System.Security.Claims;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools;
using Valuepulse.Backend.Agents.Tools.Valuepulse.Backend.Agents.Tools;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.API.Hubs
{
    /// <summary>
    /// "PulseIQ checks its own numbers": what the browser asks for once an answer is on screen (never part of making it).
    /// The browser names the answer by the id the server gave it; the SQL it runs is the one the server kept for that
    /// answer (<see cref="AnswerCheckRegistry"/>), never SQL sent by the browser. Every call checks again that the caller
    /// may still use PulseIQ on the product and that the query reads only the product's tables and no protected column.
    /// </summary>
    public partial class SearchHub
    {
        /// <summary>The most the check and the probing of readings (run side by side) may add after an answer is shown.</summary>
        private static readonly TimeSpan AnswerCheckBudget = TimeSpan.FromSeconds(3);

        /// <summary>
        /// The assumption chips of an answer, a second method for its number, and, when a ranking really has two readings
        /// with different leaders (and the thread has not chosen one), the choice. Everything runs read-only, with the
        /// caller's own access to the product; any failure leaves the answer as it was, with no badge.
        /// </summary>
        public async Task<AnswerCheckResponse> CheckAnswer(AnswerCheckRequest req)
        {
            var response = new AnswerCheckResponse();
            var services = Context.GetHttpContext()!.RequestServices;
            var log = services.GetService<ILogger<SearchHub>>();
            var clock = Stopwatch.StartNew();
            try
            {
                var (entry, connection, _) = await AnswerCheckAuthorizeAsync(req?.AnswerId, services);
                if (entry == null || connection == null) return response;
                // what the thread chose and edited is kept on the server (the browser's own copy is never trusted)
                await LoadThreadMemoryAsync(entry);
                var choices = ThreadMemory.Choices(entry.CompanyId, entry.UserId, entry.ThreadId, entry.SessionId);
                var choiceKey = string.Join("|", choices.OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => c.Key + "=" + c.Value));
                // the same answer shown again (a redraw, the thread reopened) costs nothing
                if (entry.Results.TryGetValue(choiceKey, out var cached) && cached is AnswerCheckResponse done) { done.Edits = ThreadEdits(entry); return done; }

                var exec = services.GetRequiredService<ToolRegistry>().GetAllTools().OfType<SqlExecutionTool>().FirstOrDefault();
                if (exec == null) return response;
                var sql = entry.Sql;

                async Task<string?[]?> Row(string q, CancellationToken ct)
                {
                    ct.ThrowIfCancellationRequested();
                    var run = exec.RunQueryAsync(connection, q, ct);
                    var finished = await Task.WhenAny(run, Task.Delay(Timeout.Infinite, ct));
                    if (finished != run) throw new OperationCanceledException(ct);
                    var model = await run;
                    var first = model?.Success == true ? model.Output?.Rows?.Data?.FirstOrDefault() : null;
                    if (first == null) log?.LogInformation("Answer check query returned no row ({Error})", model?.ErrorMessage);
                    return first?.Select(v => v is IFormattable f ? f.ToString(null, System.Globalization.CultureInfo.InvariantCulture) : v?.ToString()).ToArray();
                }
                async Task<double?[]?> Scalars(string q, CancellationToken ct) =>
                    (await Row(q, ct))?.Select(v => double.TryParse(v?.Replace(",", ""), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? (double?)d : null).ToArray();

                // the chips are read from the SQL alone
                response.Chips = AnswerAssumptions.Chips(sql).Select(c => new AnswerChipDto
                {
                    Id = c.Id, Kind = c.Kind, Label = c.Label, Value = c.Value, Editable = c.Editable,
                    Options = c.Options.Select(o => new AnswerChipOptionDto { Key = o.Key, Label = o.Label }).ToList(),
                    Column = c.Column, Operator = c.Operator, Literal = c.Literal, Numeric = c.Numeric,
                    Operators = c.Column == null ? new() : AnswerAssumptions.Operators.Where(o => !c.Numeric || !o.Contains("LIKE")).ToList(),
                }).ToList();
                if (SqlShape.Parse(sql) is { } parsed && !string.IsNullOrWhiteSpace(parsed.GroupBy)) response.Term = AnswerAssumptions.Term(parsed);

                // the second method and the readings do not depend on each other: side by side, each within the budget
                // (every query opens its own connection from the pool)
                var checkTask = AnswerCheck.RunAsync(sql, Scalars, AnswerCheckBudget, Context.ConnectionAborted);
                var readingsTask = AnswerAssumptions.ReadingsAsync(sql, Row, AnswerCheckBudget, Context.ConnectionAborted);
                await Task.WhenAll(checkTask, readingsTask);
                var check = await checkTask;
                response.Check = new AnswerCheckDto
                {
                    Status = check.Status, Reason = check.Reason, Method = check.Method, Answer = check.Answer, Second = check.Second,
                    Difference = check.Difference, Rows = check.Rows, DistinctRows = check.DistinctRows,
                };
                var readings = await readingsTask;
                if (readings != null && readings.Readings.Count >= 2)
                {
                    var chosen = choices.TryGetValue(readings.Term, out var key) ? readings.Readings.FirstOrDefault(r => r.Key == key) : null;
                    if (chosen != null)
                    {
                        if (!chosen.Current) (response.RerunKey, response.RerunLabel) = (chosen.Key, chosen.Label);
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
                // a skipped check may succeed next time: only a finished one is kept
                if (check.Status != "skipped") entry.Results[choiceKey] = response;
                response.Edits = ThreadEdits(entry);
                log?.LogInformation("Answer check {Status} in {Ms} ms", check.Status, clock.ElapsedMilliseconds);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // the answer stands without a badge; never claim a check that did not run
                log?.LogWarning(ex, "Answer check failed");
                response.Check = null;
                response.Ask = null;
            }
            return response;
        }

        private static AnswerThreadMemory ThreadMemory => AnswerThreadMemory.Shared;

        /// <summary>The thread's saved memory (database) is read into the process before it is used or changed.</summary>
        private Task LoadThreadMemoryAsync(AnswerCheckEntry entry) =>
            ThreadMemory.LoadAsync(new EfAnswerThreadMemoryStore(_context), entry.CompanyId, entry.UserId, entry.ThreadId, entry.SessionId, Context.ConnectionAborted);

        private Task SaveThreadMemoryAsync(AnswerCheckEntry entry) =>
            ThreadMemory.SaveAsync(new EfAnswerThreadMemoryStore(_context), entry.CompanyId, entry.UserId, entry.ThreadId, entry.SessionId, Context.ConnectionAborted);

        /// <summary>The chip edits this answer's thread has made.</summary>
        private static Dictionary<string, AnswerChipEditDto> ThreadEdits(AnswerCheckEntry entry) =>
            ThreadMemory.Edits(entry.CompanyId, entry.UserId, entry.ThreadId, entry.SessionId)
                .ToDictionary(e => e.Key, e => new AnswerChipEditDto { From = e.Value.From, Operator = e.Value.Operator, Value = e.Value.Value }, StringComparer.Ordinal);

        /// <summary>The thread keeps the reader's choice of a reading for this answer's ranking (also when it is the reading already shown).</summary>
        public async Task<AnswerCheckResponse> ChooseReading(AnswerCheckRequest req)
        {
            var response = new AnswerCheckResponse();
            var (entry, connection, denied) = await AnswerCheckAuthorizeAsync(req?.AnswerId, Context.GetHttpContext()!.RequestServices);
            if (entry == null || connection == null) { response.Error = denied ?? "This answer can't be changed here."; return response; }
            await LoadThreadMemoryAsync(entry);
            RememberReading(entry, req!.ReadingKey);
            await SaveThreadMemoryAsync(entry);
            return response;
        }

        private static void RememberReading(AnswerCheckEntry entry, string? readingKey)
        {
            if (AnswerAssumptions.SqlForReading(entry.Sql, readingKey).Sql == null || SqlShape.Parse(entry.Sql) is not { } shape || string.IsNullOrWhiteSpace(shape.GroupBy)) return;
            ThreadMemory.Choose(entry.CompanyId, entry.UserId, entry.ThreadId, entry.SessionId, AnswerAssumptions.Term(shape), readingKey!);
        }

        /// <summary>
        /// A chip edited by the reader: the answer's own SQL with that one condition rebuilt on the server from the chip's
        /// column, a listed comparison and the value (a number, or quoted text). Returns the SQL to rerun the answer with.
        /// </summary>
        public async Task<AnswerCheckResponse> EditAnswerChip(AnswerCheckRequest req)
        {
            var response = new AnswerCheckResponse();
            var services = Context.GetHttpContext()!.RequestServices;
            var log = services.GetService<ILogger<SearchHub>>();
            var (entry, connection, denied) = await AnswerCheckAuthorizeAsync(req?.AnswerId, services);
            if (entry == null || connection == null) { response.Error = denied ?? "This answer can't be changed here."; return response; }
            var (edited, error) = AnswerAssumptions.EditChip(entry.Sql, req!.ChipId, req.Operator, req.Value);
            if (edited == null) { log?.LogInformation("Answer chip edit refused: the edit could not be built"); response.Error = error ?? "That change can't be applied."; return response; }
            // the edit keeps the answer's tables and columns; checked again all the same (fail closed)
            if (!AnswerProvenanceBuilder.MayShowQuery(edited, await AnswerCheckReadableAsync(entry.ProductId, entry.CompanyId, services)))
            { log?.LogInformation("Answer chip edit refused: the edited query reads outside the product or a protected column"); response.Error = "That change can't be applied."; return response; }
            if (await AnswerCheckReadOnlyAsync(edited, connection.PlatformName, services) is { } notReadOnly)
            { log?.LogInformation("Answer chip edit refused: {Reason}", notReadOnly); response.Error = notReadOnly; return response; }
            response.EditedSql = edited;
            return response;
        }

        /// <summary>The most rows a rerun shows (the answer's own ranking is short; this only bounds what is sent).</summary>
        private const int RerunRows = 50;

        /// <summary>
        /// The structured rerun: the reader edited a chip (chipId, comparison, value) or chose a reading (readingKey). The
        /// server builds the new SQL from the answer's own SQL it kept, checks it the same way as the answer itself, runs it
        /// and returns the rows, with an id of its own so the new answer gets chips and a check. Nothing goes through a prompt,
        /// so the numbers are exactly those of the SQL built here.
        /// </summary>
        public async Task<AnswerCheckResponse> RerunAnswer(AnswerCheckRequest req)
        {
            var response = new AnswerCheckResponse();
            var services = Context.GetHttpContext()!.RequestServices;
            var log = services.GetService<ILogger<SearchHub>>();
            try
            {
                var (entry, connection, denied) = await AnswerCheckAuthorizeAsync(req?.AnswerId, services);
                if (entry == null || connection == null) { response.Error = denied ?? "This answer can't be changed here."; return response; }

                var reading = !string.IsNullOrWhiteSpace(req!.ReadingKey);
                var what = reading ? "reading" : "chip edit";
                string? sql, label, error = null;
                if (reading)
                    (sql, label) = AnswerAssumptions.SqlForReading(entry.Sql, req.ReadingKey);
                else
                {
                    (sql, error) = AnswerAssumptions.EditChip(entry.Sql, req.ChipId, req.Operator, req.Value);
                    label = null;
                }
                if (sql == null) { log?.LogInformation("Answer rerun ({What}) refused: the new query could not be built", what); response.Error = error ?? "That change can't be applied."; return response; }
                // the new SQL keeps the answer's tables and columns; checked again all the same (fail closed)
                if (!AnswerProvenanceBuilder.MayShowQuery(sql, await AnswerCheckReadableAsync(entry.ProductId, entry.CompanyId, services)))
                { log?.LogInformation("Answer rerun ({What}) refused: the new query reads outside the product or a protected column", what); response.Error = "That change can't be applied."; return response; }
                if (await AnswerCheckReadOnlyAsync(sql, connection.PlatformName, services) is { } notReadOnly)
                { log?.LogInformation("Answer rerun ({What}) refused: {Reason}", what, notReadOnly); response.Error = notReadOnly; return response; }

                var exec = services.GetRequiredService<ToolRegistry>().GetAllTools().OfType<SqlExecutionTool>().FirstOrDefault();
                if (exec == null) { log?.LogWarning("Answer rerun ({What}) refused: no SQL runner is registered", what); response.Error = "That change can't be applied."; return response; }
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(Context.ConnectionAborted);
                cts.CancelAfter(TimeSpan.FromSeconds(20));
                var model = await exec.RunQueryAsync(connection, sql, cts.Token);
                var data = model?.Success == true ? model.Output?.Rows?.Data : null;
                if (data == null) { log?.LogInformation("Answer rerun ({What}) returned no result", what); response.Error = "The rerun didn't return a result."; return response; }

                var columns = (model!.Output?.Columns?.Data ?? new()).Select(c => c.Name ?? "").ToList();
                if (reading) columns = AnswerAssumptions.ReadingColumns(sql, label, columns);
                var rerun = new AnswerRerunDto
                {
                    Label = label ?? "Your change applied",
                    Columns = columns,
                    Truncated = data.Count > RerunRows,
                    Rows = data.Take(RerunRows).Select(r => r.Select(v => v is IFormattable f ? f.ToString(null, System.Globalization.CultureInfo.InvariantCulture) : v?.ToString()).ToList()).ToList(),
                };
                // the new answer is checkable like the first
                rerun.AnswerId = AnswerCheckRegistry.Shared.Register(new AnswerCheckEntry
                {
                    Sql = sql, CompanyId = entry.CompanyId, UserId = entry.UserId, ProductId = entry.ProductId,
                    ConnectionId = entry.ConnectionId, Platform = entry.Platform, ThreadId = entry.ThreadId, SessionId = entry.SessionId,
                });
                // the rerun worked: the thread keeps the reading or the edit for its later answers
                await LoadThreadMemoryAsync(entry);
                if (reading) RememberReading(entry, req.ReadingKey);
                else if (AnswerAssumptions.Chips(entry.Sql).FirstOrDefault(c => c.Id == req.ChipId) is { Column: not null } chip)
                    ThreadMemory.Edit(entry.CompanyId, entry.UserId, entry.ThreadId, entry.SessionId, AnswerThreadMemory.EditKey(chip.Kind, chip.Column, chip.Label),
                        new ThreadChipEdit(chip.Value, req.Operator ?? "=", (req.Value ?? "").Trim()));
                await SaveThreadMemoryAsync(entry);
                response.Rerun = rerun;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log?.LogWarning("Answer rerun failed ({Type})", ex.GetType().Name);
                response.Rerun = null;
                response.Error = "The rerun didn't return a result.";
            }
            return response;
        }

        /// <summary>
        /// The answer the caller names, only when: the id is one the server gave this same person (and company); they may
        /// still use PulseIQ on its product; its SQL reads only that product's tables and no protected column (the same
        /// rule that decides whether the answer's query is shown to them); it is read-only; and its connection is their
        /// company's. Otherwise nothing, and nothing runs.
        /// </summary>
        private async Task<(AnswerCheckEntry? Entry, ConnectionDB? Connection, string? Denied)> AnswerCheckAuthorizeAsync(string? answerId, IServiceProvider services)
        {
            var log = services.GetService<ILogger<SearchHub>>();
            (AnswerCheckEntry?, ConnectionDB?, string?) Refuse(string why, string? denied)
            {
                // the reason only: never the SQL, the answer id or any value
                log?.LogInformation("Answer check refused: {Why}", why);
                return (null, null, denied);
            }
            if (!long.TryParse(Context.User?.FindFirstValue("company_id"), out var companyId) || companyId <= 0) return Refuse("no company", "You don't have access to this data product.");
            long? userId = long.TryParse(Context.User?.FindFirstValue(ClaimTypes.NameIdentifier), out var u) ? u : null;
            var registry = AnswerCheckRegistry.Shared;
            var entry = registry.Get(answerId, companyId, userId);
            if (entry == null) return Refuse("unknown, expired or someone else's answer id", null);
            if (!await _context.Products.AsNoTracking().AnyAsync(p => p.Id == entry.ProductId && p.CompanyId == companyId)) return Refuse("product not in the caller's company", "You don't have access to this data product.");
            var access = services.GetRequiredService<ValuePulse.Backend.API.Services.ResourceGrants.IResourceAccessEvaluator>();
            if (!await access.HasProductPermissionAsync(entry.ProductId, "productAIChat", Context.User!)) return Refuse("no PulseIQ permission on the product", "You don't have access to this data product.");
            if (!AnswerProvenanceBuilder.MayShowQuery(entry.Sql, await AnswerCheckReadableAsync(entry.ProductId, companyId, services))) return Refuse("the answer's query reads outside the product or a protected column", null);
            if (await AnswerCheckReadOnlyAsync(entry.Sql, entry.Platform, services) is { } notReadOnly) return Refuse(notReadOnly, null);
            var connection = await _context.Connections.AsNoTracking().FirstOrDefaultAsync(c => c.Id == entry.ConnectionId && c.CompanyId == companyId);
            if (connection == null) return Refuse("the answer's connection is not the company's", null);
            return (entry, connection, null);
        }

        /// <summary>
        /// The tables of the product (its own and, for a 360 product, its assets'), each with its protected columns
        /// (confidential, restricted or personal), as the answer's query popover judges them.
        /// </summary>
        private async Task<IReadOnlyDictionary<string, IReadOnlyCollection<string>>> AnswerCheckReadableAsync(long productId, long companyId, IServiceProvider services)
        {
            var readable = new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase);
            var product = await _context.Products.AsNoTracking().Where(p => p.Id == productId && p.CompanyId == companyId)
                .Select(p => new { p.Id, p.Assets }).FirstOrDefaultAsync();
            if (product == null) return readable;
            var ids = (product.Assets ?? new List<long>()).Append(product.Id).Distinct().ToList();
            var keys = (await _context.Products.AsNoTracking().Where(p => ids.Contains(p.Id) && p.CompanyId == companyId).Select(p => p.RepositoryId).ToListAsync())
                .Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k!.StartsWith("Table/", StringComparison.OrdinalIgnoreCase) ? k[6..] : k!)
                .Distinct(StringComparer.Ordinal).ToList();
            if (keys.Count == 0) return readable;
            // a table the person is denied at table level (its own grants don't include them) is left out, so a query
            // naming it fails MayShowQuery and no check, reading, chip or rerun is made over it
            var guard = services.GetRequiredService<ValuePulse.Backend.API.Services.ResourceGrants.ITableAccessGuard>();
            var granted = (await _context.ResourceGrants.AsNoTracking()
                .Where(g => g.CompanyId == companyId && g.ResourceKind == ValuePulse.Backend.API.Services.ResourceGrants.ResourceGrantKinds.Repository && keys.Contains(g.ResourceId))
                .Select(g => g.ResourceId).Distinct().ToListAsync()).ToHashSet(StringComparer.Ordinal);
            var denied = new List<string>();
            foreach (var t in await ChatAnswerContextService.ColumnsOfAsync(_arangoGraphService, keys))
            {
                if (granted.Contains(t.Key) && await guard.DenyReasonAsync(t.Key, "repositoryQuery", Context.User!) != null) { denied.Add(t.Name); continue; }
                // a table with no column metadata can't be judged: not readable here
                if (string.IsNullOrWhiteSpace(t.Name) || t.Columns == 0) continue;
                var hidden = (t.Protected ?? new()).Where(c => !string.IsNullOrWhiteSpace(c)).ToList();
                readable[t.Name] = readable.TryGetValue(t.Name, out var seen) ? seen.Concat(hidden).ToList() : hidden;
            }
            return AnswerProvenanceBuilder.WithoutTables(readable, denied);
        }

        /// <summary>The SQL only runs when it can't change anything (fail closed).</summary>
        private async Task<string?> AnswerCheckReadOnlyAsync(string? sql, string? platform, IServiceProvider services)
        {
            if (string.IsNullOrWhiteSpace(sql)) return "Only read-only queries can run here.";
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
