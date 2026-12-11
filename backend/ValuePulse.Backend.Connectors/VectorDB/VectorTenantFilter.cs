namespace ValuePulse.Backend.Connectors.VectorDB;

/// <summary>
/// Qdrant tenant filtering for universal search: every company matches exactly its own company id. (Company 6 used
/// to also match legacy tenant-1 vectors; re-index such vectors under their real company instead.)
/// </summary>
public static class VectorTenantFilter
{
    /// <summary>Legacy vectors indexed before company-scoped tenant ids.</summary>
    public const long LegacyIndexedTenantId = 1;

    /// <summary>Company id that may search both legacy (1) and canonical (6) vector payloads.</summary>
    public const long LegacyDualSearchCompanyId = 6;

    public static Condition BuildTenantCondition(long companyId)
    {
        return new Condition
        {
            Field = new FieldCondition { Key = "tenantId", Match = new Match { Integer = companyId } }
        };
    }
}
