namespace ValuePulse.Backend.Connectors.VectorDB;

/// <summary>
/// Qdrant tenant filtering for universal search: company 6 may match legacy index tenant 1 or tenant 6;
/// all other companies match exactly their company id.
/// </summary>
public static class VectorTenantFilter
{
    /// <summary>Legacy vectors indexed before company-scoped tenant ids.</summary>
    public const long LegacyIndexedTenantId = 1;

    /// <summary>Company id that may search both legacy (1) and canonical (6) vector payloads.</summary>
    public const long LegacyDualSearchCompanyId = 6;

    public static Condition BuildTenantCondition(long companyId)
    {
        if (companyId == LegacyDualSearchCompanyId)
        {
            return new Condition
            {
                Filter = new Filter
                {
                    Should =
                    [
                        new Condition { Field = new FieldCondition { Key = "tenantId", Match = new Match { Integer = LegacyIndexedTenantId } } },
                        new Condition { Field = new FieldCondition { Key = "tenantId", Match = new Match { Integer = LegacyDualSearchCompanyId } } }
                    ]
                }
            };
        }

        return new Condition
        {
            Field = new FieldCondition { Key = "tenantId", Match = new Match { Integer = companyId } }
        };
    }
}
