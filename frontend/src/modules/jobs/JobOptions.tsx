import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { $V } from "@core/values";
import { ListDelete } from "@elements/ListDelete";
import { FloatingPopper } from "@elements/FloatingPopper";
import { JobUpdate } from "@modules/jobs/JobUpdate";
import { JobRecords } from "@modules/jobs/JobRecords";

export interface JobOptions {
    entity: VPTypeJobs.JobLight;
    anchor?: m.Children;
    compact?: boolean;
    propagate?: boolean;
    callbacks?: {
        update?: () => void;
        delete?: () => void;
    };
    omit?: Array<"details" | "permissions" | "audit">;
}

export const JobOptions: m.Component<JobOptions> = {
    view: ({ attrs: { entity, anchor, omit, compact, callbacks, propagate } }) => {
        const record = [
                /** Details */
                omit?.includes("details") ||
                !$U.auth.can($A.permissions.jobDetailsRead, $A.scopes.jobs, entity) ? undefined : (
                    <li>
                        <button
                            onclick={() =>
                                $U.dialog.open(JobRecords, {
                                    entity,
                                    callbacks,
                                    tab: "details",
                                })
                            }
                        >
                            <i class={$A.icons.ui.note} />
                            {$L.l041}
                        </button>
                    </li>
                ),
                /** Permissions */
                omit?.includes("permissions") ||
                !$U.auth.can($A.permissions.jobPermissionsList, $A.scopes.jobs, entity) ? undefined : (
                    <li>
                        <button
                            onclick={() =>
                                $U.dialog.open(JobRecords, {
                                    entity,
                                    callbacks,
                                    tab: "permissions",
                                })
                            }
                        >
                            <i class={$A.icons.ui.key} />
                            {$L.l092}
                        </button>
                    </li>
                ),
                /** Audit */
                omit?.includes("audit") ||
                !$U.auth.can($A.permissions.jobAuditRead, $A.scopes.jobs, entity) ? undefined : (
                    <li>
                        <button
                            onclick={() =>
                                $U.dialog.open(JobRecords, {
                                    entity,
                                    callbacks,
                                    tab: "audit",
                                })
                            }
                        >
                            <i class={$A.icons.ui.audit} />
                            {$L.l043}
                        </button>
                    </li>
                ),
            ],
            operations = [
                /** AI Chat */
                !$U.auth.can($A.permissions.jobAIChat, $A.scopes.jobs, entity) ? undefined : (
                    <li>
                        <button data-ai-chat onclick={() => {}}>
                            <i class={$A.icons.ui.aiGenerate} />
                            <span>{$L.l467}</span>
                        </button>
                    </li>
                ),
            ],
            manage = [
                /** Edit */
                !$U.auth.can($A.permissions.jobUpdate, $A.scopes.jobs, entity) ? undefined : (
                    <li>
                        <button
                            class="vp:text-primary"
                            onclick={() =>
                                $U.dialog.open(JobUpdate, {
                                    entity,
                                    callback: callbacks?.update,
                                })
                            }
                        >
                            <i class={$A.icons.ui.edit} />
                            {$L.l044}
                        </button>
                    </li>
                ),
                /** Delete */
                !$U.auth.can($A.permissions.jobDelete, $A.scopes.jobs, entity) ? undefined : (
                    <li>
                        <button
                            class="vp:text-error"
                            onclick={() =>
                                $U.dialog.open(ListDelete, {
                                    callback: callbacks?.delete,
                                    title: $L.l016,
                                    field: "jobs",
                                    from: "job",
                                    entities: [entity],
                                    path: $V.api.endpoints.jobs.collection,
                                })
                            }
                        >
                            <i class={$A.icons.ui.delete} />
                            {$L.l045}
                        </button>
                    </li>
                ),
            ],
            options = $U.menuOptions([record, operations, manage]);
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
