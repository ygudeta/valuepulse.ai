namespace ValuePulse.Backend.API.Configuration;

public sealed class BackofficeOptions
{
    public const string SectionName = "Backoffice";

    /// <summary>
    /// The ID of the company whose departments and roles will be copied
    /// when provisioning a new company from the backoffice.
    /// </summary>
    public long? TemplateCompanyId { get; set; }

    /// <summary>
    /// Name of the role assigned to the newly created custodian user.
    /// Defaults to "Superadmin".
    /// </summary>
    public string CustodianRoleName { get; set; } = "Superadmin";

    /// <summary>
    /// Name of the department the custodian user is assigned to.
    /// If the template company does not contain it, "Management" is created.
    /// </summary>
    public string CustodianDepartmentName { get; set; } = "Management";
}
