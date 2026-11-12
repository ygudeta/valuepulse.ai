import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { DialogTabs } from "@elements/DialogTabs";
import { EntityAudit } from "@elements/EnitityAudit";
import { DialogControls } from "@elements/DialogControls";
import { QueryProfile } from "@modules/explorer/QueryProfile";
import { PermissionsList } from "@elements/PermissionsList";

interface QueryRecords extends VPTypeApp.DialogAttributes {
    entity: VPTypeExplorer.Query;
    tab?: "permissions" | "audit";
    callbacks?: {
        update?: () => void;
        delete?: () => void;
    };
}

export const QueryRecords: m.ClosureComponent<QueryRecords> = ({ attrs }) => {
    const { entity } = attrs,
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        status = attrs._status,
        sections = {
            permissions: {
                fallback: true,
                label: $L.l092,
                icon: $A.icons.ui.key,
                component: PermissionsList,
                state: $U.http.collection({
                    status,
                    path: $V.api.endpoints.explorer.permissions,
                    params: { id: entity.id },
                }),
                extras: {
                    from: "query",
                    scope: $A.scopes.explorer,
                    create: $A.permissions.queryPermissionCreate,
                    update: $A.permissions.queryPermissionUpdate,
                    delete: $A.permissions.queryPermissionDelete,
                },
                allowed: $U.auth.can($A.permissions.queryPermissionsList, $A.scopes.explorer, entity),
            },
            audit: {
                label: $L.l043,
                icon: $A.icons.ui.audit,
                component: EntityAudit,
                state: $U.http.document({
                    status,
                    path: $V.api.endpoints.explorer.audit,
                    params: { id: entity.id },
                }),
                extras: { from: "query" },
                allowed: $U.auth.can($A.permissions.queryAuditRead, $A.scopes.explorer, entity),
            },
        } as DialogTabs["sections"],
        current = {
            state: null,
            component: null,
            extras: null,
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
                        {m(QueryProfile, {
                            entity,
                            profile: {
                                bold: true,
                                link: false,
                                tooltip: "left",
                                className: "vp:text-sm vp:mr-auto vp:ml-5",
                            },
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
