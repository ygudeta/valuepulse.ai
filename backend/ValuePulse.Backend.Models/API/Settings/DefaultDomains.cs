namespace ValuePulse.Backend.Models.API.Settings
{
    /// <summary>One domain template: name, acronym, icon (mdi name from the web client's symbol catalog) and oklch colour.</summary>
    public sealed record DomainSeed(string Name, string Short, string Icon, string Color);

    /// <summary>An industry and the domains it adds on top of the core set.</summary>
    public sealed record IndustryPack(string Key, string Label, string Icon, IReadOnlyList<DomainSeed> Domains);

    /// <summary>
    /// Day-zero domain catalog. Every company starts with <see cref="Core"/>; choosing an industry adds its pack.
    /// Icons must exist in the web client's symbol catalog ($A.symbols) or they won't render.
    /// </summary>
    public static class DefaultDomains
    {
        public static readonly IReadOnlyList<DomainSeed> Core = new DomainSeed[]
        {
            new("Executive Management", "MGT", "briefcase-account-outline", "oklch(70% 0.191 22.216)"),
            new("Finance", "FIN", "currency-usd", "oklch(76% 0.177 163.223)"),
            new("Human Resources", "HR", "account-group", "oklch(70% 0.165 254.624)"),
            new("Sales", "SLS", "sale", "oklch(82% 0.189 84.429)"),
            new("Marketing", "MKT", "bullhorn", "oklch(74% 0.238 322.16)"),
            new("Customer Experience", "CX", "account-heart", "oklch(74% 0.238 322.16)"),
            new("Legal & Compliance", "LEG", "scale-balance", "oklch(70% 0.183 293.541)"),
            new("Risk Management", "RM", "shield-check", "oklch(78% 0.154 211.53)"),
            new("Procurement", "PRC", "cart-plus", "oklch(47% 0.114 61.907)"),
            new("Operations", "OPS", "tools", "oklch(84% 0.238 128.85)"),
            new("Information Technology", "IT", "laptop", "oklch(70% 0.165 254.624)"),
            new("Data & Analytics", "DA", "chart-bar", "oklch(78% 0.154 211.53)"),
            new("Strategy & Planning", "STR", "target", "oklch(70% 0.183 293.541)"),
        };

        public static readonly IReadOnlyList<IndustryPack> Industries = new IndustryPack[]
        {
            new("airlines", "Airlines", "airplane", new DomainSeed[]
            {
                new("Flight Operations", "FOP", "airplane", "oklch(70% 0.165 254.624)"),
                new("Network & Scheduling", "NET", "calendar", "oklch(78% 0.154 211.53)"),
                new("Revenue Management", "REV", "finance", "oklch(76% 0.177 163.223)"),
                new("Crew Management", "CRW", "account-tie", "oklch(70% 0.183 293.541)"),
                new("Maintenance & Engineering", "MRO", "wrench", "oklch(47% 0.114 61.907)"),
                new("Ground & Airport Operations", "GND", "airport", "oklch(82% 0.189 84.429)"),
                new("Cargo", "CGO", "package-variant-closed", "oklch(47% 0.114 61.907)"),
                new("Loyalty Program", "LOY", "star", "oklch(74% 0.238 322.16)"),
                new("Safety & Security", "SAF", "shield-airplane", "oklch(70% 0.191 22.216)"),
            }),
            new("car-rental", "Car Rental", "car", new DomainSeed[]
            {
                new("Fleet Management", "FLT", "car", "oklch(70% 0.191 22.216)"),
                new("Reservations", "RES", "calendar-check", "oklch(70% 0.165 254.624)"),
                new("Pricing & Yield", "PRY", "tag", "oklch(76% 0.177 163.223)"),
                new("Branch Operations", "BRO", "store", "oklch(82% 0.189 84.429)"),
                new("Vehicle Maintenance", "VMT", "car-wrench", "oklch(47% 0.114 61.907)"),
                new("Damage & Claims", "DMG", "alert", "oklch(70% 0.191 22.216)"),
                new("Remarketing & Vehicle Sales", "RMK", "cash", "oklch(78% 0.154 211.53)"),
                new("Loyalty Program", "LOY", "star", "oklch(74% 0.238 322.16)"),
            }),
            new("high-tech", "High Tech / SaaS", "laptop", new DomainSeed[]
            {
                new("Product Management", "PM", "package-variant-closed", "oklch(47% 0.114 61.907)"),
                new("Engineering", "ENG", "xml", "oklch(70% 0.165 254.624)"),
                new("Customer Success", "CS", "handshake", "oklch(74% 0.238 322.16)"),
                new("Revenue Operations", "ROP", "finance", "oklch(76% 0.177 163.223)"),
                new("Cloud Operations", "COP", "cloud", "oklch(78% 0.154 211.53)"),
                new("Security", "SEC", "shield-lock", "oklch(70% 0.191 22.216)"),
                new("Partnerships", "PTN", "handshake", "oklch(70% 0.183 293.541)"),
                new("Support", "SUP", "headset", "oklch(82% 0.189 84.429)"),
            }),
            new("manufacturing", "Manufacturing", "factory", new DomainSeed[]
            {
                new("Production", "PRD", "factory", "oklch(47% 0.114 61.907)"),
                new("Quality Assurance", "QA", "check-decagram", "oklch(76% 0.177 163.223)"),
                new("Plant Maintenance", "PMT", "wrench", "oklch(82% 0.189 84.429)"),
                new("Supply Chain", "SC", "truck-delivery", "oklch(78% 0.154 211.53)"),
                new("Inventory & Warehousing", "INV", "warehouse", "oklch(47% 0.114 61.907)"),
                new("Engineering & R&D", "RND", "flask", "oklch(70% 0.183 293.541)"),
                new("Health, Safety & Environment", "HSE", "hard-hat", "oklch(84% 0.238 128.85)"),
                new("Demand Planning", "DP", "chart-timeline-variant", "oklch(70% 0.165 254.624)"),
            }),
            new("healthcare", "Healthcare", "hospital-building", new DomainSeed[]
            {
                new("Clinical Operations", "CLN", "stethoscope", "oklch(70% 0.191 22.216)"),
                new("Patient Access", "PAC", "calendar-check", "oklch(70% 0.165 254.624)"),
                new("Revenue Cycle", "RCM", "cash-multiple", "oklch(76% 0.177 163.223)"),
                new("Nursing", "NUR", "mother-nurse", "oklch(74% 0.238 322.16)"),
                new("Pharmacy", "PHM", "pill", "oklch(70% 0.183 293.541)"),
                new("Laboratory", "LAB", "test-tube", "oklch(78% 0.154 211.53)"),
                new("Medical Records", "HIM", "file-document", "oklch(47% 0.114 61.907)"),
                new("Quality & Patient Safety", "QPS", "shield-check", "oklch(84% 0.238 128.85)"),
                new("Population Health", "POP", "account-group", "oklch(82% 0.189 84.429)"),
            }),
            new("pharma", "Pharma / Life Sciences", "pill", new DomainSeed[]
            {
                new("Research & Development", "RND", "flask", "oklch(70% 0.183 293.541)"),
                new("Clinical Trials", "CTR", "clipboard-pulse", "oklch(70% 0.165 254.624)"),
                new("Regulatory Affairs", "REG", "file-certificate", "oklch(78% 0.154 211.53)"),
                new("Pharmacovigilance", "PV", "shield-alert", "oklch(70% 0.191 22.216)"),
                new("Manufacturing", "MFG", "factory", "oklch(47% 0.114 61.907)"),
                new("Medical Affairs", "MED", "stethoscope", "oklch(74% 0.238 322.16)"),
                new("Market Access", "MAC", "earth", "oklch(76% 0.177 163.223)"),
            }),
            new("retail-cpg", "Retail / CPG", "store", new DomainSeed[]
            {
                new("Merchandising", "MER", "tag", "oklch(74% 0.238 322.16)"),
                new("Store Operations", "STO", "store", "oklch(82% 0.189 84.429)"),
                new("E-commerce", "ECM", "web", "oklch(70% 0.165 254.624)"),
                new("Category Management", "CAT", "shape", "oklch(70% 0.183 293.541)"),
                new("Pricing & Promotions", "PRP", "sale", "oklch(70% 0.191 22.216)"),
                new("Supply Chain", "SC", "truck-delivery", "oklch(78% 0.154 211.53)"),
                new("Inventory", "INV", "warehouse", "oklch(47% 0.114 61.907)"),
                new("Loyalty Program", "LOY", "star", "oklch(76% 0.177 163.223)"),
            }),
            new("banking", "Banking", "bank", new DomainSeed[]
            {
                new("Retail Banking", "RBK", "bank", "oklch(70% 0.165 254.624)"),
                new("Commercial Lending", "LND", "handshake", "oklch(76% 0.177 163.223)"),
                new("Treasury", "TRY", "safe", "oklch(82% 0.189 84.429)"),
                new("Credit Risk", "CR", "shield-alert", "oklch(70% 0.191 22.216)"),
                new("Fraud", "FRD", "incognito", "oklch(70% 0.191 22.216)"),
                new("Payments", "PAY", "credit-card", "oklch(78% 0.154 211.53)"),
                new("Wealth Management", "WM", "piggy-bank", "oklch(70% 0.183 293.541)"),
                new("Regulatory Reporting", "RRP", "file-document", "oklch(47% 0.114 61.907)"),
            }),
            new("insurance", "Insurance", "shield-check", new DomainSeed[]
            {
                new("Underwriting", "UW", "file-sign", "oklch(70% 0.165 254.624)"),
                new("Claims", "CLM", "alert", "oklch(70% 0.191 22.216)"),
                new("Actuarial", "ACT", "calculator", "oklch(70% 0.183 293.541)"),
                new("Policy Administration", "POL", "file-document", "oklch(47% 0.114 61.907)"),
                new("Distribution & Agents", "DST", "account-tie", "oklch(82% 0.189 84.429)"),
                new("Reinsurance", "RI", "shield-check", "oklch(78% 0.154 211.53)"),
                new("Fraud", "FRD", "incognito", "oklch(70% 0.191 22.216)"),
            }),
            new("energy-utilities", "Energy & Utilities", "lightning-bolt", new DomainSeed[]
            {
                new("Generation", "GEN", "lightning-bolt", "oklch(82% 0.189 84.429)"),
                new("Transmission & Distribution", "TND", "transmission-tower", "oklch(70% 0.165 254.624)"),
                new("Grid Operations", "GRD", "transmission-tower", "oklch(78% 0.154 211.53)"),
                new("Asset Management", "AST", "wrench", "oklch(47% 0.114 61.907)"),
                new("Metering & Billing", "MTR", "meter-electric", "oklch(76% 0.177 163.223)"),
                new("Field Services", "FLD", "account-hard-hat", "oklch(84% 0.238 128.85)"),
                new("Trading", "TRD", "swap-horizontal", "oklch(70% 0.183 293.541)"),
                new("Health, Safety & Environment", "HSE", "hard-hat", "oklch(70% 0.191 22.216)"),
            }),
            new("logistics", "Supply Chain & Logistics", "truck-delivery", new DomainSeed[]
            {
                new("Transportation", "TRN", "truck", "oklch(70% 0.165 254.624)"),
                new("Warehousing", "WHS", "warehouse", "oklch(47% 0.114 61.907)"),
                new("Fleet Management", "FLT", "truck", "oklch(70% 0.191 22.216)"),
                new("Freight Brokerage", "FRB", "handshake", "oklch(70% 0.183 293.541)"),
                new("Last-Mile Delivery", "LMD", "truck-delivery", "oklch(82% 0.189 84.429)"),
                new("Customs & Trade", "CUS", "passport", "oklch(78% 0.154 211.53)"),
                new("Network Planning", "NET", "map-marker-path", "oklch(76% 0.177 163.223)"),
            }),
            new("cybersecurity", "Cybersecurity", "shield-lock", new DomainSeed[]
            {
                new("Security Operations", "SOC", "shield-check", "oklch(70% 0.165 254.624)"),
                new("Threat Intelligence", "TI", "radar", "oklch(70% 0.183 293.541)"),
                new("Identity & Access", "IAM", "key", "oklch(82% 0.189 84.429)"),
                new("Vulnerability Management", "VUL", "bug", "oklch(70% 0.191 22.216)"),
                new("Incident Response", "IR", "alert", "oklch(70% 0.191 22.216)"),
                new("Governance, Risk & Compliance", "GRC", "scale-balance", "oklch(78% 0.154 211.53)"),
            }),
            new("telecom", "Telecommunications", "antenna", new DomainSeed[]
            {
                new("Network Operations", "NOC", "lan", "oklch(70% 0.165 254.624)"),
                new("Subscriber Management", "SUB", "account-group", "oklch(74% 0.238 322.16)"),
                new("Billing", "BIL", "receipt", "oklch(76% 0.177 163.223)"),
                new("Field Engineering", "FLD", "account-hard-hat", "oklch(47% 0.114 61.907)"),
                new("Spectrum & Planning", "SPC", "antenna", "oklch(78% 0.154 211.53)"),
                new("Churn & Retention", "CHN", "heart", "oklch(70% 0.191 22.216)"),
            }),
            new("hospitality", "Hospitality & Travel", "bed", new DomainSeed[]
            {
                new("Reservations", "RES", "calendar-check", "oklch(70% 0.165 254.624)"),
                new("Front Office", "FO", "bell", "oklch(82% 0.189 84.429)"),
                new("Housekeeping", "HSK", "broom", "oklch(84% 0.238 128.85)"),
                new("Food & Beverage", "FNB", "silverware-fork-knife", "oklch(70% 0.191 22.216)"),
                new("Revenue Management", "REV", "finance", "oklch(76% 0.177 163.223)"),
                new("Events", "EVT", "party-popper", "oklch(74% 0.238 322.16)"),
                new("Loyalty Program", "LOY", "star", "oklch(70% 0.183 293.541)"),
            }),
            new("public-sector", "Public Sector & Education", "bank", new DomainSeed[]
            {
                new("Program Management", "PGM", "clipboard-list", "oklch(70% 0.165 254.624)"),
                new("Grants", "GRT", "hand-coin", "oklch(76% 0.177 163.223)"),
                new("Citizen & Student Services", "SVC", "account-group", "oklch(74% 0.238 322.16)"),
                new("Admissions & Enrollment", "ENR", "school", "oklch(70% 0.183 293.541)"),
                new("Facilities", "FAC", "office-building", "oklch(47% 0.114 61.907)"),
                new("Public Safety", "PS", "police-badge", "oklch(70% 0.191 22.216)"),
            }),
        };

        /// <summary>Icons (mdi names) known to exist in the web client's symbol catalog; AI-generated domains must use one of these.</summary>
        public static readonly IReadOnlyList<string> AllowedIcons = new[]
        {
            "account", "account-group", "account-hard-hat", "account-heart", "account-tie", "airplane", "airport", "alert",
            "anchor", "antenna", "bank", "barley", "bed", "bell", "bike", "book",
            "brain", "briefcase", "briefcase-account-outline", "broom", "brush", "bug", "bullhorn", "bus",
            "calculator", "calendar", "calendar-check", "car", "car-wrench", "cart-plus", "cash", "cash-multiple",
            "chart-bar", "chart-line", "chart-pie", "chart-timeline-variant", "check-decagram", "chip", "church", "city",
            "clipboard-list", "clipboard-pulse", "clipboard-text", "clock", "cloud", "coffee", "cog", "cogs",
            "cow", "credit-card", "currency-usd", "database", "dna", "dog", "domain", "earth",
            "email", "eye", "factory", "ferry", "file-certificate", "file-document", "file-sign", "finance",
            "fire", "fish", "flask", "folder", "food", "gavel", "gift", "hammer",
            "hand-coin", "handshake", "hanger", "hard-hat", "headset", "heart", "home", "home-city",
            "home-lightning-bolt", "hospital", "hospital-building", "incognito", "key", "lan", "laptop", "leaf",
            "library", "lightbulb", "lightbulb-on", "lightning-bolt", "map", "map-marker", "map-marker-path", "medal",
            "memory", "meter-electric", "microscope", "mother-nurse", "movie", "music", "office-building", "oil",
            "package-variant", "package-variant-closed", "party-popper", "passport", "paw", "phone", "pickaxe", "piggy-bank",
            "pill", "police-badge", "printer", "radar", "receipt", "robot", "rocket", "run",
            "safe", "sale", "scale-balance", "school", "server", "shape", "shield-airplane", "shield-alert",
            "shield-check", "shield-lock", "shopping", "silverware-fork-knife", "soccer", "solar-power", "sprout", "star",
            "stethoscope", "store", "swap-horizontal", "tag", "target", "test-tube", "tools", "tooth",
            "train", "transmission-tower", "tree", "trophy", "truck", "truck-delivery", "tshirt-crew", "warehouse",
            "water", "web", "wifi", "wind-turbine", "wrench", "xml",
        };

        /// <summary>Colour palette (the web client's oklch colours) assigned round-robin to generated domains.</summary>
        public static readonly IReadOnlyList<string> Palette = new[]
        {
            "oklch(70% 0.165 254.624)", "oklch(76% 0.177 163.223)", "oklch(82% 0.189 84.429)", "oklch(74% 0.238 322.16)",
            "oklch(78% 0.154 211.53)", "oklch(70% 0.183 293.541)", "oklch(70% 0.191 22.216)", "oklch(84% 0.238 128.85)",
            "oklch(47% 0.114 61.907)",
        };

        public static IndustryPack? FindIndustry(string? key) =>
            string.IsNullOrWhiteSpace(key)
                ? null
                : Industries.FirstOrDefault(i => string.Equals(i.Key, key.Trim(), StringComparison.OrdinalIgnoreCase));

        /// <summary>Core domains plus the industry's pack (pack entries whose name already exists in core are skipped).</summary>
        public static IEnumerable<DomainSeed> For(string? industry)
        {
            var pack = FindIndustry(industry)?.Domains ?? Array.Empty<DomainSeed>();
            var names = new HashSet<string>(Core.Select(d => d.Name), StringComparer.OrdinalIgnoreCase);
            return Core.Concat(pack.Where(d => names.Add(d.Name)));
        }

        /// <summary>Fresh company departments (new ids) for a new organization.</summary>
        public static List<Department> Create(string? industry = null) =>
            For(industry).Select(ToDepartment).ToList();

        public static Department ToDepartment(DomainSeed d) => new()
        {
            Id = Guid.NewGuid().ToString(),
            Name = d.Name,
            Short = d.Short,
            Symbol = $"vp:i-[mdi--{d.Icon}]",
            Color = d.Color,
        };
    }
}
