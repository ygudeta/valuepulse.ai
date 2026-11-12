import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { DialogTabs } from "@elements/DialogTabs";
import { EntityAudit } from "@elements/EnitityAudit";
import { DialogControls } from "@elements/DialogControls";
import { PermissionsList } from "@elements/PermissionsList";
import { WorkflowProfile } from "@modules/workflows/WorkflowProfile";
import { WorkflowOptions } from "@modules/workflows/WorkflowOptions";
import { WorkflowDetails } from "@modules/workflows/WorkflowDetails";

interface WorkflowRecords extends VPTypeApp.DialogAttributes {
    entity: VPTypeWorkflows.WorkflowLight;
    tab?: "details" | "permissions" | "audit";
    callbacks?: {
        update?: () => void;
        delete?: () => void;
    };
}

export const WorkflowRecords: m.ClosureComponent<WorkflowRecords> = ({ attrs }) => {
    const { entity } = attrs,
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        status = attrs._status,
        sections = {
            details: {
                fallback: true,
                label: $L.l041,
                icon: $A.icons.ui.note,
                component: WorkflowDetails,
                state: $U.http.document({
                    status,
                    path: $V.api.endpoints.workflows.document,
                    params: { id: entity.id },
                }),
                allowed: $U.auth.can($A.permissions.workflowDetailsRead, $A.scopes.workflows, entity),
            },
            permissions: {
                label: $L.l092,
                icon: $A.icons.ui.key,
                component: PermissionsList,
                state: $U.http.collection({
                    status,
                    path: $V.api.endpoints.workflows.permissions,
                    params: { id: entity.id },
                }),
                extras: {
                    from: "workflow",
                    scope: $A.scopes.workflows,
                    create: $A.permissions.workflowPermissionCreate,
                    update: $A.permissions.workflowPermissionUpdate,
                    delete: $A.permissions.workflowPermissionDelete,
                },
                allowed: $U.auth.can($A.permissions.workflowPermissionsList, $A.scopes.workflows, entity),
            },
            audit: {
                label: $L.l043,
                icon: $A.icons.ui.audit,
                component: EntityAudit,
                state: $U.http.document({
                    status,
                    path: $V.api.endpoints.workflows.audit,
                    params: { id: entity.id },
                }),
                extras: { from: "workflow" },
                allowed: $U.auth.can($A.permissions.workflowAuditRead, $A.scopes.workflows, entity),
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
                        {m(WorkflowProfile, {
                            entity,
                            profile: {
                                bold: true,
                                link: false,
                                tooltip: "left",
                                className: "vp:text-sm vp:mr-auto vp:ml-5",
                            },
                        })}
                        {m(WorkflowOptions, {
                            entity,
                            omit: Object.keys(sections) as WorkflowOptions["omit"],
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
