using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.Repository;

/// <summary>
/// Every SQL run on a customer connection reaches the audit log through here: each repository binds the connection to
/// the request when a query starts and reports the outcome when it logs it; the API sets <see cref="Sink"/> at startup
/// (it writes a query.run access event with company, connection, channel, rows, success and a hash of the SQL).
/// Never throws and never delays the query.
/// </summary>
public static class QueryAudit
{
    public static Func<QueryRequestModel, int, bool, string?, Task>? Sink { get; set; }

    public static void Bind(QueryRequestModel request, ConnectionDB connection)
    {
        if (request == null || connection == null) return;
        request.AuditConnectionId = connection.Id;
        request.AuditCompanyId = connection.CompanyId;
    }

    public static void Record(QueryRequestModel request, int rows, bool success, string? sql)
    {
        var sink = Sink;
        if (sink == null || request?.AuditCompanyId == null) return;
        _ = Run();
        async Task Run()
        {
            try { await sink(request, rows, success, sql); }
            catch { /* the audit log must never break a query */ }
        }
    }
}
