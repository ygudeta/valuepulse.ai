/**
 * Back Office
 * System Management
 */

declare global {
    namespace VPTypeBO {
        type Admin = {
            id: string;
            status: VPTypeEntities.Status;
            created: VPTypeApp.DateTime;
            name: string;
            email: string;
            phone: string;
            note?: string;
            owner?: VPTypeBO.Admin;
        };

        type Company = {
            id: string;
            status: VPTypeEntities.Status;
            created: VPTypeApp.DateTime;
            name: string;
            email: string;
            phone: string;
            note?: string;
            /** the tenant (company) id */
            companyId?: number;
            owner?: VPTypeBO.Admin;
            custodian: {
                name: string;
                email: string;
                phone: string;
            };
        };
    }
}
export {};
