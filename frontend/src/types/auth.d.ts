declare global {
    namespace VPTypeAuth {
        type Grant = VPTypeEntities.Basic & {
            status: VPTypeEntities.Status;
            created: VPTypeApp.DateTime;
            owner: VPTypeUsers.UserLight;
            permissions: VPTypeEnums.ScopedPermission["permissions"];
            principals: Array<
                | { from: "user"; entity: VPTypeUsers.UserLight }
                | { from: "role"; entity: VPTypeRoles.RoleLight }
                | { from: "department"; entity: VPTypeCompanies.Department }
            >;
            expiry?: VPTypeApp.DateTime;
            /** Last time this grant let someone open the resource (null = never) */
            lastUsed?: VPTypeApp.DateTime | null;
            /** Data products: "read" or "elevated" */
            access?: "read" | "elevated" | null;
        };
    }
}
export {};
