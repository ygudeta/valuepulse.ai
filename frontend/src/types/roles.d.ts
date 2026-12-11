declare global {
    namespace VPTypeRoles {
        type RoleLight = VPTypeEntities.Basic & {
            status: VPTypeEntities.Status;
            /** Role related counts */
            counts?: {
                scopes?: number;
                permissions?: number;
                members?: number;
            };
            /** Whether members reach raw data (tables, connections, raw queries, jobs), and through which areas */
            access?: { technical: boolean; areas: string[] };
        };

        /** A ready-made role: a starting permission set */
        type RoleTemplate = {
            key: string;
            label: string;
            description: string;
            technical: boolean;
            scopes: Record<string, string[]>;
        };

        type RoleFull = VPTypeRoles.RoleLight & {
            created: VPTypeApp.DateTime;
            owner: VPTypeUsers.UserLight;
            /** Scopes with permissions */
            scopes: Array<VPTypeEnums.ScopedPermission>;
            [key: string]: any;
        };
    }
}
export {};
