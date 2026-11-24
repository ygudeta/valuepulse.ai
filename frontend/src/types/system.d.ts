declare global {
    namespace VPTypeSystem {
        type SystemInfo = {
            version: string;
            build?: string;
            released?: VPTypeApp.DateTime;
            environment?: string;
            license?: string;
            about?: string;
            company?: VPTypeCompanies.CompanyLight;
            stats?: {
                users?: number;
                products?: number;
                connections?: number;
                roles?: number;
                jobs?: number;
                threads?: number;
                biboards?: number;
                workflows?: number;
            };
            runtime?: {
                uptime?: string;
                server?: string;
                timezone?: string;
            };
            links?: {
                website?: string;
                docs?: string;
                support?: string;
            };
        };

        type SystemPrivacy = {
            policy: VPTypeApp.MarkdownDocument;
        };
    }
}
export {};
