import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { DialogTabs } from "@elements/DialogTabs";
import { EntityAudit } from "@elements/EnitityAudit";
import { JobProfile } from "@modules/jobs/JobProfile";
import { JobOptions } from "@modules/jobs/JobOptions";
import { JobDetails } from "@modules/jobs/JobDetails";
import { DialogControls } from "@elements/DialogControls";
import { PermissionsList } from "@elements/PermissionsList";

interface JobRecords extends VPTypeApp.DialogAttributes {
    entity: VPTypeJobs.JobLight;
    tab?: "details" | "permissions" | "audit";
    callbacks?: {
        update?: () => void;
        delete?: () => void;
    };
}

export const JobRecords: m.ClosureComponent<JobRecords> = ({ attrs }) => {
    const { entity } = attrs,
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        status = attrs._status,
        sections = {
            details: {
                fallback: true,
                label: $L.l041,
                icon: $A.icons.ui.note,
                component: JobDetails,
                state: $U.http.document({
                    status,
                    path: $V.api.endpoints.jobs.document,
                    params: { id: entity.id },
                }),
                allowed: $U.auth.can($A.permissions.jobDetailsRead, $A.scopes.jobs, entity),
                size: "large",
            },
            permissions: {
                label: $L.l092,
                icon: $A.icons.ui.key,
                component: PermissionsList,
                state: $U.http.collection({
                    status,
                    path: $V.api.endpoints.jobs.permissions,
                    params: { id: entity.id },
                }),
                extras: {
                    from: "job",
                    scope: $A.scopes.jobs,
                    create: $A.permissions.jobPermissionCreate,
                    update: $A.permissions.jobPermissionUpdate,
                    delete: $A.permissions.jobPermissionDelete,
                },
                allowed: $U.auth.can($A.permissions.jobPermissionsList, $A.scopes.jobs, entity),
            },
            audit: {
                label: $L.l043,
                icon: $A.icons.ui.audit,
                component: EntityAudit,
                state: $U.http.document({
                    status,
                    path: $V.api.endpoints.jobs.audit,
                    params: { id: entity.id },
                }),
                extras: { from: "job" },
                allowed: $U.auth.can($A.permissions.jobAuditRead, $A.scopes.jobs, entity),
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
                        {m(JobProfile, {
                            entity,
                            profile: {
                                bold: true,
                                link: false,
                                tooltip: "left",
                                className: "vp:text-sm vp:mr-auto vp:ml-5",
                            },
                        })}
                        {m(JobOptions, {
                            entity,
                            omit: Object.keys(sections) as JobOptions["omit"],
                            callbacks,
                        })}
                        {m(DialogControls, {
                            dialog: attrs,
                            join: true,
                            className: "vp:mr-5",
                        })}
                        {m(DialogTabs, { sections, dialog, current })}
                    </header>
                    <section class={`vp:flex vp:flex-col ${attrs.tab == "details" ? "vp:-mt-4" : ""}`.trim()}>
                        {component && state && m(component, { state, entity, dialog, extras })}
                    </section>
                </article>
            );
        },
    };
};
