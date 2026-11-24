declare global {
    namespace VPTypeUsers {
        type UserLight = VPTypeEntities.Basic & {
            status: VPTypeEntities.Status;
            /** Company is required for "user" profile, but optional anywhere */
            company: VPTypeCompanies.CompanyLight;
            image?: string | null;
            email?: string;
            role?: VPTypeRoles.RoleLight;
            department?: VPTypeCompanies.Department;
            isBO?: boolean; //Check if user is a backoffice admin
        };

        type UserFull = VPTypeUsers.UserLight & {
            created: VPTypeApp.DateTime;
            owner: VPTypeUsers.UserLight;
            /** User related counts */
            counts?: {
                users?: {
                    owner?: number;
                };
                roles?: {
                    owner?: number;
                    member?: number;
                };
                jobs?: {
                    owner?: number;
                    assigned?: number;
                    linked?: number;
                };
                threads?: {
                    owner?: number;
                    helpers?: number;
                    linked?: number;
                };
                connections?: {
                    owner?: number;
                    linked?: number;
                };
                products?: {
                    owner?: number;
                    requested?: number;
                    approved?: number;
                    rejected?: number;
                    expired?: number;
                    escalated?: number;
                    linked?: number;
                };
            };
            [key: string]: any;
        };
    }
}
export {};
