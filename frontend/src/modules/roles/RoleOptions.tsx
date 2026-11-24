import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";
import { ListDelete } from "@elements/ListDelete";
import { RoleUpsert } from "@modules/roles/RoleUpsert";
import { RoleRecords } from "@modules/roles/RoleRecords";

export interface RoleOptions {
    entity: VPTypeRoles.RoleLight;
    anchor?: m.Children;
    compact?: boolean;
    propagate?: boolean;
    callbacks?: {
        update?: () => void;
        delete?: () => void;
    };
    omit?: Array<"details" | "members" | "permissions" | "audit">;
}

export const RoleOptions: m.Component<RoleOptions> = {
    view: ({ attrs: { entity, anchor, omit, compact, callbacks, propagate } }) => {
        const record = [
                /** Details */
                omit?.includes("details") ||
                !$U.auth.can($A.permissions.roleDetailsRead, $A.scopes.roles, entity) ? undefined : (
                    <li>
                        <button onclick={() => $U.dialog.open(RoleRecords, { entity, tab: "details", callbacks })}>
                            <i class={$A.icons.ui.note} />
                            {$L.l041}
                        </button>
                    </li>
                ),
                /** Members */
                omit?.includes("members") ||
                !$U.auth.can($A.permissions.roleMembersList, $A.scopes.roles, entity) ? undefined : (
                    <li>
                        <button onclick={() => $U.dialog.open(RoleRecords, { entity, callbacks, tab: "members" })}>
                            <i class={$A.icons.ui.users} />
                            {$L.l090}
                        </button>
                    </li>
                ),
                /** Permissions */
                omit?.includes("permissions") ||
                !$U.auth.can($A.permissions.rolePermissionsList, $A.scopes.roles, entity) ? undefined : (
                    <li>
                        <button onclick={() => $U.dialog.open(RoleRecords, { entity, tab: "permissions", callbacks })}>
                            <i class={$A.icons.ui.key} />
                            {$L.l092}
                        </button>
                    </li>
                ),
                /** Audit */
                omit?.includes("audit") ||
                !$U.auth.can($A.permissions.roleAuditRead, $A.scopes.roles, entity) ? undefined : (
                    <li>
                        <button onclick={() => $U.dialog.open(RoleRecords, { entity, callbacks, tab: "audit" })}>
                            <i class={$A.icons.ui.audit} />
                            {$L.l043}
                        </button>
                    </li>
                ),
            ],
            manage = [
                /** Edit */
                !$U.auth.can($A.permissions.roleUpdate, $A.scopes.roles, entity) ? undefined : (
                    <li>
                        <button
                            class="vp:text-primary"
                            onclick={() => $U.dialog.open(RoleUpsert, { entity, callback: callbacks?.update })}
                        >
                            <i class={$A.icons.ui.edit} />
                            {$L.l044}
                        </button>
                    </li>
                ),
                /** Delete */
                !$U.auth.can($A.permissions.roleDelete, $A.scopes.roles, entity) ? undefined : (
                    <li>
                        <button
                            class="vp:text-error"
                            onclick={() =>
                                $U.dialog.open(ListDelete, {
                                    callback: callbacks?.delete,
                                    title: $L.l036,
                                    field: "roles",
                                    from: "role",
                                    entities: [entity],
                                    path: $V.api.endpoints.roles.collection,
                                })
                            }
                        >
                            <i class={$A.icons.ui.delete} />
                            {$L.l045}
                        </button>
                    </li>
                ),
            ],
            options = $U.menuOptions([record, manage]);
        return (
            !!options.length &&
            m(FloatingPopper, {
                options: { trigger: "hover", placement: "bottom-end", propagate },
                anchor: anchor || (
                    <button
                        disabled={!options.length}
                        class="vp:btn vp:join-item vp:btn-square vp:cursor-default vp:text-base vp:btn-sm"
                    >
                        <i class={$A.icons.ui.dotsThree} />
                    </button>
                ),
                content: (
                    <ul class="vp:sh-menu vp:text-smx" data-menu-compact={compact}>
                        {options}
                    </ul>
                ),
            })
        );
    },
};
