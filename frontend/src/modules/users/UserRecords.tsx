import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { DialogTabs } from "@elements/DialogTabs";
import { EntityAudit } from "@elements/EnitityAudit";
import { UserProfile } from "@modules/users/UserProfile";
import { UserOptions } from "@modules/users/UserOptions";
import { UserDetails } from "@modules/users/UserDetails";
import { DialogControls } from "@elements/DialogControls";
import { PermissionsList } from "@elements/PermissionsList";
import { UserAccess } from "@modules/users/UserAccess";

interface UserRecords extends VPTypeApp.DialogAttributes {
    entity: VPTypeUsers.UserLight;
    tab?: "details" | "access" | "members" | "permissions" | "audit";
    callbacks?: {
        update?: () => void;
        delete?: () => void;
    };
}

export const UserRecords: m.ClosureComponent<UserRecords> = ({ attrs }) => {
    const { entity } = attrs,
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        status = attrs._status,
        sections = {
            details: {
                fallback: true,
                label: $L.l041,
                icon: $A.icons.ui.note,
                component: UserDetails,
                state: $U.http.document({
                    status,
                    path: $V.api.endpoints.users.document,
                    params: { id: entity.id },
                }),
                allowed: $U.auth.can($A.permissions.userDetailsRead, $A.scopes.users, entity),
                size: "tiny",
            },
            /** what this person can do: platform permissions (role + added) and the data granted to them */
            access: {
                label: $L.l4284,
                icon: "vp:i-[hugeicons--shield-key]",
                component: UserAccess,
                state: $U.http.document({
                    status,
                    path: "/users/:id/access",
                    params: { id: entity.id },
                }),
                allowed: entity.id == $V.user.me?.id || $U.auth.can($A.permissions.userDetailsRead, $A.scopes.users, entity),
            },
            /** who may view or manage this person's account (grants on the account itself) */
            permissions: {
                label: $L.l4283,
                icon: $A.icons.ui.key,
                component: PermissionsList,
                state: $U.http.collection({
                    status,
                    path: $V.api.endpoints.users.permissions,
                    params: { id: entity.id },
                }),
                extras: {
                    from: "user",
                    scope: $A.scopes.users,
                    create: $A.permissions.userPermissionCreate,
                    update: $A.permissions.userPermissionUpdate,
                    delete: $A.permissions.userPermissionDelete,
                },
                allowed: $U.auth.can($A.permissions.userPermissionsList, $A.scopes.users, entity),
            },
            audit: {
                label: $L.l043,
                icon: $A.icons.ui.audit,
                component: EntityAudit,
                state: $U.http.document({
                    status,
                    path: $V.api.endpoints.users.audit,
                    params: { id: entity.id },
                }),
                extras: { from: "user" },
                allowed: $U.auth.can($A.permissions.userAuditRead, $A.scopes.users, entity),
            },
        } as DialogTabs["sections"],
        current = {
            state: null,
            component: null,
            extras: null,
        },
        callbacks = {
            update: () => {
                sections.details.state.get(); //Update self
                attrs.callbacks?.update?.(); //Update incoming
            },
            delete: () => {
                $U.dialog.close(attrs); //Close dialog
                attrs.callbacks?.delete?.(); //Delete incoming
            },
        };
    /** Set dialog parameters. */
    dialog._screen.controls = true;
    dialog._screen.mode = "drawer";

    return {
        view: () => {
            const { component, state, extras } = current;
            return (
                <article>
                    <header class="vp:px-0!">
                        {m(UserProfile, {
                            entity,
                            profile: {
                                bold: true,
                                link: false,
                                tooltip: "left",
                                className: "vp:text-sm vp:mr-auto vp:ml-5",
                            },
                        })}
                        {m(UserOptions, {
                            entity,
                            omit: Object.keys(sections) as UserOptions["omit"],
                            callbacks,
                        })}
                        {m(DialogControls, {
                            dialog: attrs,
                            join: true,
                            className: "vp:mr-5",
                        })}
                        {m(DialogTabs, { sections, dialog, current })}
                    </header>
                    <section class="vp:flex vp:flex-col">
                        {component && state && m(component, { state, entity, dialog, extras })}
                    </section>
                </article>
            );
        },
    };
};
