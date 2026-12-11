import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { DialogTabs } from "@elements/DialogTabs";
import { EntityAudit } from "@elements/EnitityAudit";
import { DialogControls } from "@elements/DialogControls";
import { PermissionsList } from "@elements/PermissionsList";
import { ConnectionProfile } from "@modules/connections/ConnectionProfile";
import { ConnectionOptions } from "@modules/connections/ConnectionOptions";
import { ConnectionDetails } from "@modules/connections/ConnectionDetails";
import { ConnectionRepository } from "@modules/connections/ConnectionRepository";

interface ConnectionRecords extends VPTypeApp.DialogAttributes {
    entity: VPTypeConnections.ConnectionLight;
    tab?: "details" | "repository" | "permissions" | "audit";
    callbacks?: {
        update?: () => void;
        delete?: () => void;
    };
}

export const ConnectionRecords: m.ClosureComponent<ConnectionRecords> = ({ attrs }) => {
    const { entity } = attrs,
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        status = attrs._status,
        sections = {
            details: {
                fallback: true,
                label: $L.l041,
                icon: $A.icons.ui.note,
                component: ConnectionDetails,
                state: $U.http.document({
                    status,
                    path: $V.api.endpoints.connections.document,
                    params: { id: entity.id },
                }),
                extras: {
                    platformsState: $U.http.document({ status, path: $V.api.endpoints.enums.platforms }),
                    authenticationsState: $U.http.document({ status, path: $V.api.endpoints.enums.authentications }),
                },
                allowed: $U.auth.can($A.permissions.connectionDetailsRead, $A.scopes.connections, entity),
                size: "small",
            },
            repository: {
                label: $L.l042,
                icon: $A.icons.ui.library,
                component: ConnectionRepository,
                state: $U.http.collection({
                    status,
                    path: $V.api.endpoints.repository.collection,
                    params: { from: "connection", entity: entity.id },
                }),
                allowed: $U.auth.can($A.permissions.connectionRepositoryRead, $A.scopes.connections, entity),
                size: "small",
            },
            permissions: {
                label: $L.l092,
                icon: $A.icons.ui.key,
                component: PermissionsList,
                state: $U.http.collection({
                    status,
                    path: $V.api.endpoints.connections.permissions,
                    params: { id: entity.id },
                }),
                extras: {
                    from: "connection",
                    scope: $A.scopes.connections,
                    create: $A.permissions.connectionPermissionCreate,
                    update: $A.permissions.connectionPermissionUpdate,
                    delete: $A.permissions.connectionPermissionDelete,
                },
                allowed: $U.auth.can($A.permissions.connectionPermissionsList, $A.scopes.connections, entity),
            },
            audit: {
                label: $L.l043,
                icon: $A.icons.ui.audit,
                component: EntityAudit,
                state: $U.http.document({
                    status,
                    path: $V.api.endpoints.connections.audit,
                    params: { id: entity.id },
                }),
                extras: { from: "connection" },
                allowed: $U.auth.can($A.permissions.connectionAuditRead, $A.scopes.connections, entity),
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
                        {m(ConnectionProfile, {
                            entity,
                            profile: {
                                bold: true,
                                link: false,
                                tooltip: "left",
                                className: "vp:text-sm vp:mr-auto vp:ml-5",
                            },
                        })}
                        {m(ConnectionOptions, {
                            entity,
                            omit: Object.keys(sections) as ConnectionOptions["omit"],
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
