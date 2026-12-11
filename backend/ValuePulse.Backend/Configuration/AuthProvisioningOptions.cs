namespace ValuePulse.Backend.API.Configuration
{
    /// <summary>Optional auto-provisioning when a Google account is not yet linked and no user matches by email.</summary>
    public sealed class AuthProvisioningOptions
    {
        public const string SectionName = "Authentication:Provisioning";

        /// <summary>When true, creates a user row if no match is found (requires default company and role).</summary>
        public bool AutoProvisionUsers { get; set; }

        public long? DefaultCompanyId { get; set; }

        /// <summary>Optional literal FK when provisioning external users. If missing or not present in <c>Roles</c>, the linker resolves by <see cref="DefaultProvisionRoleName"/>.</summary>
        public long? DefaultRoleId { get; set; }

        /// <summary>
        /// Optional role name for auto-provisioned people (in that company). Empty (the default): "New member", which holds
        /// no permissions itself. Never default to an administrative role: anyone who can sign in would become one.
        /// </summary>
        public string DefaultProvisionRoleName { get; set; } = "";

        /// <summary>Login is rejected (case-insensitive) if the user status matches an entry in this list.</summary>
        public string[] BlockedUserStatuses { get; set; } = ["inactive", "disabled"];

        /// <summary>
        /// Platform-owner bootstrap: emails listed here that sign in with no existing user are created as the
        /// Superadmin of a company (all governance permissions) and added to <c>BOAdmins</c>. Any other unknown
        /// email still follows the normal rules (rejected unless <see cref="AutoProvisionUsers"/>).
        /// Empty by default, so nothing is bootstrapped unless explicitly configured.
        /// </summary>
        public string[] BootstrapSuperadminEmails { get; set; } = [];

        /// <summary>
        /// Providers trusted for the bootstrap. Defaults to Google only: the Microsoft "common" endpoint can
        /// return tenant-controlled, unverified email/UPN values, which must never grant superadmin.
        /// </summary>
        public string[] BootstrapProviders { get; set; } = ["google"];

        /// <summary>Existing company to make the bootstrapped user Superadmin of. When unset, a new company is created.</summary>
        public long? BootstrapCompanyId { get; set; }

        /// <summary>Name for the company created by the bootstrap when <see cref="BootstrapCompanyId"/> is unset.</summary>
        public string BootstrapCompanyName { get; set; } = "ValuePulse";

        /// <summary>Industry key (see DefaultDomains.Industries) for the bootstrapped company's starting domains; empty = core domains only.</summary>
        public string? BootstrapIndustry { get; set; }

        /// <summary>Name of the full-access role used for the bootstrapped user.</summary>
        public string BootstrapRoleName { get; set; } = "Superadmin";
    }
}
