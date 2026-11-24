import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { DialogTabs } from "@elements/DialogTabs";
import { EntityAudit } from "@elements/EnitityAudit";
import { DialogControls } from "@elements/DialogControls";
import { BIBoardProfile } from "@modules/bi/BIBoardProfile";
import { PermissionsList } from "@elements/PermissionsList";

interface BIBoardRecords extends VPTypeApp.DialogAttributes {
    entity: VPTypeBI.BoardLight;
    tab?: "permissions" | "audit";
    callbacks?: {
        update?: () => void;
        delete?: () => void;
    };
}

export const BIBoardRecords: m.ClosureComponent<BIBoardRecords> = ({ attrs }) => {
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
                    path: $V.api.endpoints.bi.permissions,
                    params: { id: entity.id },
                }),
                extras: {
                    from: "biboard",
                    scope: $A.scopes.bi,
                    create: $A.permissions.biBoardPermissionCreate,
                    update: $A.permissions.biBoardPermissionUpdate,
                    delete: $A.permissions.biBoardPermissionDelete,
                },
                allowed: $U.auth.can($A.permissions.biBoardPermissionsList, $A.scopes.bi, entity),
            },
            audit: {
                label: $L.l043,
                icon: $A.icons.ui.audit,
                component: EntityAudit,
                state: $U.http.document({
                    status,
                    path: $V.api.endpoints.bi.audit,
                    params: { id: entity.id },
                }),
                extras: { from: "biboard" },
                allowed: $U.auth.can($A.permissions.biBoardDetailsRead, $A.scopes.bi, entity),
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
                        {m(BIBoardProfile, {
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
