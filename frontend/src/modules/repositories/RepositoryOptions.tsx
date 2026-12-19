import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { $V } from "@core/values";
import { FloatingPopper } from "@elements/FloatingPopper";
import { ThreadDrawer } from "@modules/aichats/ThreadDrawer";
import { RepositoryLineage } from "@modules/repositories/RepositoryLineage";
import { RepositoryRecords } from "@modules/repositories/RepositoryRecords";

export interface RepositoryOptions {
    entity: VPTypeRepositories.RepositoryCompound;
    anchor?: m.Children;
    compact?: boolean;
    propagate?: boolean;
    callbacks?: {
        update?: () => void;
        delete?: () => void;
    };
    omit?: Array<"details" | "preview" | "semantics" | "quality" | "changes" | "permissions" | "audit" | "explorer" | "lineage">;
}

export const RepositoryOptions: m.Component<RepositoryOptions> = {
    view: ({ attrs: { entity, anchor, omit, compact, callbacks, propagate } }) => {
        const record = [
                /** Details */
                omit?.includes("details") ||
                !$U.auth.can($A.permissions.repositoryDetailsRead, $A.scopes.repositories, entity) ? undefined : (
                    <li>
                        <button
                            onclick={() => $U.dialog.open(RepositoryRecords, { entity, tab: "details", callbacks })}
                        >
                            <i class={$A.icons.ui.note} />
                            {$L.l041}
                        </button>
                    </li>
                ),
                /** Preview */
                omit?.includes("preview") ||
                !$U.auth.can($A.permissions.repositoryPreviewRead, $A.scopes.repositories, entity) ? undefined : (
                    <li>
                        <button
                            onclick={() => $U.dialog.open(RepositoryRecords, { entity, tab: "preview", callbacks })}
                        >
                            <i class={$A.icons.ui.eye} />
                            {$L.l251}
                        </button>
                    </li>
                ),
                /** Semantics */
                omit?.includes("semantics") ||
                !$U.auth.can($A.permissions.repositorySemanticsRead, $A.scopes.repositories, entity) ? undefined : (
                    <li>
                        <button
                            onclick={() => $U.dialog.open(RepositoryRecords, { entity, callbacks, tab: "semantics" })}
                        >
                            <i class={$A.icons.ui.database} />
                            {$L.l441}
                        </button>
                    </li>
                ),
                /** Quality */
                omit?.includes("quality") ||
                !$U.auth.can($A.permissions.repositoryQualityRead, $A.scopes.repositories, entity) ? undefined : (
                    <li>
                        <button
                            onclick={() => $U.dialog.open(RepositoryRecords, { entity, tab: "quality", callbacks })}
                        >
                            <i class={$A.icons.ui.award} />
                            {$L.l307}
                        </button>
                    </li>
                ),
                /** Changes (schema drift) */
                omit?.includes("changes") ||
                !(entity.type == "table" || entity.type == "view") ||
                !$U.auth.can($A.permissions.repositoryDetailsRead, $A.scopes.repositories, entity) ? undefined : (
                    <li>
                        <button
                            data-open-changes
                            onclick={() => $U.dialog.open(RepositoryRecords, { entity, tab: "changes", callbacks })}
                        >
                            <i class={$A.icons.ui.audit} />
                            Changes
                        </button>
                    </li>
                ),
                /** Permissions */
                omit?.includes("permissions") ||
                !$U.auth.can($A.permissions.repositoryPermissionsList, $A.scopes.repositories, entity) ? undefined : (
                    <li>
                        <button
                            onclick={() => $U.dialog.open(RepositoryRecords, { entity, tab: "permissions", callbacks })}
                        >
                            <i class={$A.icons.ui.key} />
                            {$L.l092}
                        </button>
                    </li>
                ),
                /** Audit */
                omit?.includes("audit") ||
                !$U.auth.can($A.permissions.repositoryAuditRead, $A.scopes.repositories, entity) ? undefined : (
                    <li>
                        <button onclick={() => $U.dialog.open(RepositoryRecords, { entity, tab: "audit", callbacks })}>
                            <i class={$A.icons.ui.audit} />
                            {$L.l043}
                        </button>
                    </li>
                ),
            ],
            operations = [
                /** AI Chat */
                !$U.auth.can($A.permissions.repositoryAIChat, $A.scopes.repositories, entity) ? undefined : (
                    <li>
                        <button
                            data-ai-chat
                            onclick={() =>
                                $U.dialog.open(ThreadDrawer, {
                                    callbacks,
                                    annex: {
                                        source: { from: "repository", entity },
                                    },
                                    hub: {
                                        url: `${$V.api.hub.endpoints.chat}?repositoyId=${entity.id}`,
                                    },
                                    payload: ({ transient, chunkAction, session }) => [
                                        {
                                            repositoryId: entity.id,
                                            sessionId: session,
                                            message: chunkAction?.prompt || transient.html,
                                        },
                                    ],
                                })
                            }
                        >
                            <i class={$A.icons.ui.aiGenerate} />
                            <span>{$L.l467}</span>
                        </button>
                    </li>
                ),
                /** Explorer */
                omit?.includes("explorer") ||
                !$U.auth.can($A.permissions.repositoryQuery, $A.scopes.repositories, entity) ? undefined : (
                    <li>
                        {m(
                            m.route.Link,
                            {
                                href: $V.routes.list.explorer,
                                params: {
                                    from: "repository",
                                    entity: entity.id,
                                },
                                onclick: () => ($V.routes.resolved.explorer = true),
                            },
                            <>
                                <i class={$A.icons.ui.codeFolder} />
                                {$L.l010}
                            </>,
                        )}
                    </li>
                ),
                /** Lineage */
                omit?.includes("lineage") ||
                !$U.auth.can($A.permissions.repositoryLineageRead, $A.scopes.repositories, entity) ? undefined : (
                    <li>
                        <button
                            onclick={() =>
                                $U.dialog.open(RepositoryLineage, { callbacks, source: { from: "repository", entity } })
                            }
                        >
                            <i class={$A.icons.ui.lineage} />
                            {$L.l161}
                        </button>
                    </li>
                ),
            ],
            manage = [
                /** Links */
                true ? undefined : ( //To be implemented later
                    <li>
                        <button
                            class="vp:text-primary"
                            /* onclick={() => $U.dialog.open(RepositoryLinks, { entity, callback: callbacks?.update })} */
                        >
                            <i class={$A.icons.ui.link} />
                            {$L.l417}
                        </button>
                    </li>
                ),
                /** Products */
                !$U.auth.can($A.permissions.productsList, $A.scopes.products) ? undefined : (
                    <li>
                        {m(
                            m.route.Link,
                            {
                                href: $V.routes.list.products,
                                params: {
                                    repository: entity.id,
                                },
                                target: "_blank",
                            },
                            <i class={$A.icons.ui.block} />,
                            $L.l006,
                        )}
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
                        class="vp:join-item vp:btn vp:btn-square vp:cursor-default vp:text-base vp:btn-sm"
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
