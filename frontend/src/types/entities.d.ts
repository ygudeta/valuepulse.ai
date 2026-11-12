import m from "mithril";
import type { Placement } from "@floating-ui/dom";

declare global {
    namespace VPTypeEntities {
        type Status = "active" | "disabled" | "archived" | "deleted";

        type Basic = {
            id: string;
            name: string;
            note?: string;
            permissions?: VPTypeEnums.ScopedPermission["permissions"];
        };

        type Operation = {
            created: VPTypeApp.DateTime;
            owner: VPTypeUsers.UserLight;
            note?: string;
        };

        type Profile<T = Record<string, any>> = {
            tooltip?: Placement | false;
            sub?: m.Children; //Custom sub info
            bold?: boolean;
            link?: boolean;
            blank?: boolean;
            mini?: boolean;
            extended?: boolean;
            avatar?: boolean;
            text?: boolean;
            small?: boolean;
            border?: boolean; //Avatar border
            truncate?: boolean; //Prevent new line text
            host?: boolean; //Primary content among other profiles
            alternate?: boolean; //Alternate view
            className?: string;
            arrow?: boolean; //Used for menu arrow
            close?: () => void;
            onclick?: (entity: T, close?: () => void, event?: PointerEvent) => void;
            callbacks?: {
                update?: () => void;
                delete?: () => void;
            };
        };

        type Source =
            | { from: "admin"; entity: VPTypeBO.Admin }
            | { from: "job"; entity: VPTypeJobs.JobLight }
            | { from: "user"; entity: VPTypeUsers.UserLight }
            | { from: "role"; entity: VPTypeRoles.RoleLight }
            | { from: "query"; entity: VPTypeExplorer.Query }
            | { from: "biboard"; entity: VPTypeBI.BoardLight }
            | { from: "aimodel"; entity: VPTypeAIModels.Model }
            | { from: "timezone"; entity: VPTypeEnums.Timezone }
            | { from: "thread"; entity: VPTypeAIChats.ThreadLight }
            | { from: "biwidget"; entity: VPTypeBI.WidgetCompound }
            | { from: "aiprovider"; entity: VPTypeAIModels.Provider }
            | { from: "company"; entity: VPTypeCompanies.CompanyLight }
            | { from: "product"; entity: VPTypeProducts.CompoundLight }
            | { from: "platform"; entity: VPTypeEnums.PlatformProfile }
            | { from: "department"; entity: VPTypeCompanies.Department }
            | { from: "workflow"; entity: VPTypeWorkflows.WorkflowLight }
            | { from: "connection"; entity: VPTypeConnections.ConnectionLight }
            | { from: "repository"; entity: VPTypeRepositories.RepositoryCompound };
    }
}
export {};
