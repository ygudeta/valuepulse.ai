import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { DialogTabs } from "@elements/DialogTabs";
import { EntityAudit } from "@elements/EnitityAudit";
import { DialogControls } from "@elements/DialogControls";
import { ThreadProfile } from "@modules/aichats/ThreadProfile";
import { PermissionsList } from "@elements/PermissionsList";

interface ThreadRecords extends VPTypeApp.DialogAttributes {
    entity: VPTypeAIChats.ThreadLight;
    tab?: "permissions" | "audit";
    callbacks?: {
        update?: () => void;
        delete?: () => void;
    };
}

export const ThreadRecords: m.ClosureComponent<ThreadRecords> = ({ attrs }) => {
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
                    path: $V.api.endpoints.threads.permissions,
                    params: { id: entity.id },
                }),
                extras: {
                    from: "thread",
                    scope: $A.scopes.threads,
                    create: $A.permissions.threadPermissionCreate,
                    update: $A.permissions.threadPermissionUpdate,
                    delete: $A.permissions.threadPermissionDelete,
                },
                allowed: $U.auth.can($A.permissions.threadPermissionsList, $A.scopes.threads, entity),
            },
            audit: {
                label: $L.l043,
                icon: $A.icons.ui.audit,
                component: EntityAudit,
                state: $U.http.document({
                    status,
                    path: $V.api.endpoints.threads.audit,
                    params: { id: entity.id },
                }),
                extras: { from: "thread" },
                allowed: $U.auth.can($A.permissions.threadAuditRead, $A.scopes.threads, entity),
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
                        {m(ThreadProfile, {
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
