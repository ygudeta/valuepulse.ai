import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { ListDelete } from "@elements/ListDelete";
import { FloatingPopper } from "@elements/FloatingPopper";
import { ThreadUpdate } from "@modules/aichats/ThreadUpdate";
import { ThreadDrawer } from "@modules/aichats/ThreadDrawer";
import { ThreadRecords } from "@modules/aichats/ThreadRecords";

export interface ThreadOptions {
    entity: VPTypeAIChats.ThreadLight;
    anchor?: m.Children;
    compact?: boolean;
    propagate?: boolean;
    callbacks?: {
        update?: () => void;
        delete?: () => void;
    };
    omit?: Array<"details" | "permissions" | "audit">;
    className?: string;
}

export const ThreadOptions: m.Component<ThreadOptions> = {
    view: ({ attrs: { omit, entity, anchor, compact, callbacks, propagate, className = "" } }) => {
        const record = [
                /** Details */
                omit?.includes("details") ||
                !$U.auth.can($A.permissions.threadDetailsRead, $A.scopes.threads, entity) ? undefined : (
                    <li>
                        <button onclick={() => $U.dialog.open(ThreadDrawer, { entity, callbacks })}>
                            <i class={$A.icons.ui.note} />
                            {$L.l041}
                        </button>
                    </li>
                ),
                /** Share */
                !$U.auth.can($A.permissions.threadShare, $A.scopes.threads, entity) ? undefined : (
                    <li>
                        <button>
                            <i class={$A.icons.ui.share} />
                            {$L.l281}
                        </button>
                    </li>
                ),
                /** Permissions */
                omit?.includes("permissions") ||
                !$U.auth.can($A.permissions.threadPermissionsList, $A.scopes.threads, entity) ? undefined : (
                    <li>
                        <button
                            onclick={() => $U.dialog.open(ThreadRecords, { entity, tab: "permissions", callbacks })}
                        >
                            <i class={$A.icons.ui.key} />
                            {$L.l092}
                        </button>
                    </li>
                ),
                /** Audit */
                omit?.includes("audit") ||
                !$U.auth.can($A.permissions.threadAuditRead, $A.scopes.threads, entity) ? undefined : (
                    <li>
                        <button onclick={() => $U.dialog.open(ThreadRecords, { entity, tab: "audit", callbacks })}>
                            <i class={$A.icons.ui.audit} />
                            {$L.l043}
                        </button>
                    </li>
                ),
            ],
            manage = [
                /** Edit */
                !$U.auth.can($A.permissions.threadUpdate, $A.scopes.threads, entity) ? undefined : (
                    <li>
                        <button
                            class="vp:text-primary"
                            onclick={() =>
                                $U.dialog.open(ThreadUpdate, {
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
                !$U.auth.can($A.permissions.threadDelete, $A.scopes.threads, entity) ? undefined : (
                    <li>
                        <button
                            class="vp:text-error"
                            onclick={() =>
                                $U.dialog.open(ListDelete, {
                                    callback: callbacks?.delete,
                                    title: $L.l018,
                                    field: "threads",
                                    from: "thread",
                                    entities: [entity],
                                    path: $V.api.endpoints.threads.collection,
                                })
                            }
                        >
                            <i class={$A.icons.ui.delete} />
                            {$L.l045}
                        </button>
                    </li>
                ),
            ],
            options = $U.menuOptions([record, manage]);
        return (
            !!options.length &&
            m(FloatingPopper, {
                options: { trigger: "hover", placement: "bottom-end", propagate },
                anchor: anchor || (
                    <button
                        disabled={!options.length}
                        class={`vp:btn vp:join-item vp:btn-square vp:cursor-default vp:text-base vp:btn-sm ${className}`.trim()}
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
