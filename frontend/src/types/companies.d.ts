declare global {
    namespace VPTypeCompanies {
        type Department = VPTypeEntities.Basic & {
            /** Short name or abbreviation */
            short?: string;
            /** Symbol className (iconify.design) */
            symbol?: string;
            /** Color distinguisher */
            color?: string;
        };

        /** A suggested domain from the industry catalog (no id until added to a company). */
        type DomainSeed = { name: string; short: string; symbol: string; color: string };

        /** GET /enums/industries: every company gets `core`; an industry adds its `domains`. */
        type IndustryCatalog = {
            core: Array<DomainSeed>;
            industries: Array<{ key: string; label: string; symbol: string; domains: Array<DomainSeed> }>;
        };

        type CompanyLight = VPTypeEntities.Basic & {
            status: VPTypeEntities.Status;
            image?: string | null;
        };

        type CompanyFull = VPTypeCompanies.CompanyLight & {
            status: VPTypeEntities.Status;
            created: VPTypeApp.DateTime;
            owner: VPTypeUsers.UserLight;
            /** Full address */
            address: string;
            /** Valid E-Mail */
            email: string;
            /** Formatted phone number */
            phone: string;
            /** Social media @ handle */
            handle?: string;
            /** Industry key (e.g. "airlines"); drives suggested domains */
            industry?: string | null;
            /** Payment details of a company */
            payment?: {
                /** Bank name */
                bank?: string;
                /** Account holder name */
                holder?: string;
                /** Account ID or number */
                account?: string;
            };
            /** Departments in a company */
            departments?: Array<VPTypeCompanies.Department>;
            [key: string]: any;
        };
    }
}
export {};
