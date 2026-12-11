import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";
import { ListDelete } from "@elements/ListDelete";
import { UserUpsert } from "@modules/users/UserUpsert";
import { UserRecords } from "@modules/users/UserRecords";

export interface UserOptions {
    entity: VPTypeUsers.UserLight;
    anchor?: m.Children;
    compact?: boolean;
    propagate?: boolean;
    callbacks?: {
        update?: () => void;
        delete?: () => void;
    };
    omit?: Array<"details" | "permissions" | "audit">;
}

export const UserOptions: m.Component<UserOptions> = {
    view: ({ attrs: { entity, anchor, omit, compact, callbacks, propagate } }) => {
        const record = [
                /** Details */
                omit?.includes("details") ||
                !$U.auth.can($A.permissions.userDetailsRead, $A.scopes.users, entity) ? undefined : (
                    <li>
                        <button onclick={() => $U.dialog.open(UserRecords, { entity, tab: "details", callbacks })}>
                            <i class={$A.icons.ui.note} />
                            {$L.l041}
                        </button>
                    </li>
                ),
                /** Permissions */
                omit?.includes("permissions") ||
                !$U.auth.can($A.permissions.userPermissionsList, $A.scopes.users, entity) ? undefined : (
                    <li>
                        <button onclick={() => $U.dialog.open(UserRecords, { entity, tab: "permissions", callbacks })}>
                            <i class={$A.icons.ui.key} />
                            {$L.l092}
                        </button>
                    </li>
                ),
                /** Audit */
                omit?.includes("audit") ||
                !$U.auth.can($A.permissions.userAuditRead, $A.scopes.users, entity) ? undefined : (
                    <li>
                        <button onclick={() => $U.dialog.open(UserRecords, { entity, callbacks, tab: "audit" })}>
                            <i class={$A.icons.ui.audit} />
                            {$L.l043}
                        </button>
                    </li>
                ),
            ],
            manage = [
                /** Edit */
                !$U.auth.can($A.permissions.userUpdate, $A.scopes.users, entity) ? undefined : (
                    <li>
                        <button
                            class="vp:text-primary"
                            onclick={() => $U.dialog.open(UserUpsert, { entity, callback: callbacks?.update })}
                        >
                            <i class={$A.icons.ui.edit} />
                            {$L.l044}
                        </button>
                    </li>
                ),
                /** Delete */
                !$U.auth.can($A.permissions.userDelete, $A.scopes.users, entity) ? undefined : (
                    <li>
                        <button
                            class="vp:text-error"
                            onclick={() =>
                                $U.dialog.open(ListDelete, {
                                    callback: callbacks?.delete,
                                    title: $L.l037,
                                    field: "users",
                                    from: "user",
                                    entities: [entity],
                                    path: $V.api.endpoints.users.collection,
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
