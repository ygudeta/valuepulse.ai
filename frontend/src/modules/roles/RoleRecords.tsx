import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { DialogTabs } from "@elements/DialogTabs";
import { EntityAudit } from "@elements/EnitityAudit";
import { RoleProfile } from "@modules/roles/RoleProfile";
import { RoleOptions } from "@modules/roles/RoleOptions";
import { RoleMembers } from "@modules/roles/RoleMembers";
import { RoleDetails } from "@modules/roles/RoleDetails";
import { DialogControls } from "@elements/DialogControls";
import { PermissionsList } from "@elements/PermissionsList";

interface RoleRecords extends VPTypeApp.DialogAttributes {
    entity: VPTypeRoles.RoleLight;
    tab?: "details" | "members" | "permissions" | "audit";
    callbacks?: {
        update?: () => void;
        delete?: () => void;
    };
}

export const RoleRecords: m.ClosureComponent<RoleRecords> = ({ attrs }) => {
    const { entity } = attrs,
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        status = attrs._status,
        sections = {
            details: {
                fallback: true,
                label: $L.l041,
                icon: $A.icons.ui.note,
                component: RoleDetails,
                state: $U.http.document({
                    status,
                    path: $V.api.endpoints.roles.document,
                    params: { id: entity.id },
                }),
                allowed: $U.auth.can($A.permissions.roleDetailsRead, $A.scopes.roles, entity),
                size: "small",
            },
            members: {
                label: $L.l090,
                icon: $A.icons.ui.users,
                component: RoleMembers,
                state: $U.http.collection({
                    status,
                    path: $V.api.endpoints.roles.members,
                    params: { id: entity.id },
                }),
                allowed: $U.auth.can($A.permissions.roleMembersList, $A.scopes.roles, entity),
                size: "small",
            },
            permissions: {
                label: $L.l092,
                icon: $A.icons.ui.key,
                component: PermissionsList,
                state: $U.http.collection({
                    status,
                    path: $V.api.endpoints.roles.permissions,
                    params: { id: entity.id },
                }),
                extras: {
                    from: "role",
                    scope: $A.scopes.roles,
                    create: $A.permissions.rolePermissionCreate,
                    update: $A.permissions.rolePermissionUpdate,
                    delete: $A.permissions.rolePermissionDelete,
                },
                allowed: $U.auth.can($A.permissions.rolePermissionsList, $A.scopes.roles, entity),
            },
            audit: {
                label: $L.l043,
                icon: $A.icons.ui.audit,
                component: EntityAudit,
                state: $U.http.document({
                    status,
                    path: $V.api.endpoints.roles.audit,
                    params: { id: entity.id },
                }),
                extras: { from: "role" },
                allowed: $U.auth.can($A.permissions.roleAuditRead, $A.scopes.roles, entity),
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
                        {m(RoleProfile, {
                            entity,
                            profile: {
                                bold: true,
                                link: false,
                                tooltip: "left",
                                className: "vp:text-sm vp:mr-auto vp:ml-5",
                            },
                        })}
                        {m(RoleOptions, {
                            entity,
                            omit: Object.keys(sections) as RoleOptions["omit"],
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
