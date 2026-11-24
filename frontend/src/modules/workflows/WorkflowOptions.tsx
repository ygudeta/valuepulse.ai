import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";
import { WorkflowStage } from "@modules/workflows/WorkflowStage";
import { WorkflowRecords } from "@modules/workflows/WorkflowRecords";

export interface WorkflowOptions {
    entity: VPTypeWorkflows.WorkflowLight;
    anchor?: m.Children;
    compact?: boolean;
    propagate?: boolean;
    callbacks?: {
        update?: () => void;
        delete?: () => void;
    };
    omit?: Array<"details" | "permissions" | "audit">;
}

export const WorkflowOptions: m.Component<WorkflowOptions> = {
    view: ({ attrs: { entity, anchor, omit, compact, callbacks, propagate } }) => {
        const status = entity.status,
            isPendingOrEscalated = status === "pending" || status === "escalated",
            isRejectedOrExpired = status === "rejected" || status === "expired",
            record = [
                /** Details */
                omit?.includes("details") ||
                !$U.auth.can($A.permissions.workflowDetailsRead, $A.scopes.workflows, entity) ? undefined : (
                    <li>
                        <button onclick={() => $U.dialog.open(WorkflowRecords, { entity, tab: "details", callbacks })}>
                            <i class={$A.icons.ui.note} />
                            {$L.l041}
                        </button>
                    </li>
                ),
                /** Permissions */
                omit?.includes("permissions") ||
                !$U.auth.can($A.permissions.workflowPermissionsList, $A.scopes.workflows, entity) ? undefined : (
                    <li>
                        <button
                            onclick={() => $U.dialog.open(WorkflowRecords, { entity, tab: "permissions", callbacks })}
                        >
                            <i class={$A.icons.ui.key} />
                            {$L.l092}
                        </button>
                    </li>
                ),
                /** Audit */
                omit?.includes("audit") ||
                !$U.auth.can($A.permissions.workflowAuditRead, $A.scopes.workflows, entity) ? undefined : (
                    <li>
                        <button onclick={() => $U.dialog.open(WorkflowRecords, { entity, tab: "audit", callbacks })}>
                            <i class={$A.icons.ui.audit} />
                            {$L.l043}
                        </button>
                    </li>
                ),
            ],
            operations = [
                /** AI Chat */
                !$U.auth.can($A.permissions.workflowAIChat, $A.scopes.workflows, entity) ? undefined : (
                    <li>
                        <button data-ai-chat>
                            <i class={$A.icons.ui.aiGenerate} />
                            <span>{$L.l467}</span>
                        </button>
                    </li>
                ),
            ],
            manage = [
                /** Approve */
                !isPendingOrEscalated ||
                !$U.auth.can($A.permissions.workflowApprove, $A.scopes.workflows, entity) ? undefined : (
                    <li>
                        <button
                            class="vp:text-success"
                            onclick={() =>
                                $U.dialog.open(WorkflowStage, {
                                    status: "approved",
                                    entity,
                                    callback: callbacks?.update,
                                })
                            }
                        >
                            <i class={$A.icons.ui.stamp} />
                            {$L.l176}
                        </button>
                    </li>
                ),
                /** Reject */
                isRejectedOrExpired ||
                !$U.auth.can($A.permissions.workflowReject, $A.scopes.workflows, entity) ? undefined : (
                    <li>
                        <button
                            class="vp:text-error"
                            onclick={() =>
                                $U.dialog.open(WorkflowStage, {
                                    status: "rejected",
                                    entity,
                                    callback: callbacks?.update,
                                })
                            }
                        >
                            <i class={$A.icons.ui.banCircle} />
                            {$L.l177}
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
