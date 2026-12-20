import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { $V } from "@core/values";
import { FloatingPopper } from "@elements/FloatingPopper";
import { ListDelete } from "@elements/ListDelete";
import { ConnectionUpsert } from "@modules/connections/ConnectionUpsert";
import { ConnectionRecords } from "@modules/connections/ConnectionRecords";
import { RepositoryLineage } from "@modules/repositories/lazyRepositoryLineage";

export interface ConnectionOptions {
    entity: VPTypeConnections.ConnectionLight;
    anchor?: m.Children;
    compact?: boolean;
    propagate?: boolean;
    callbacks?: {
        update?: () => void;
        delete?: () => void;
    };
    omit?: Array<"details" | "repository" | "permissions" | "audit" | "explorer">;
}

export const ConnectionOptions: m.Component<ConnectionOptions> = {
    view: ({ attrs: { entity, anchor, omit, compact, callbacks, propagate } }) => {
        const record = [
                /** Details */
                omit?.includes("details") ||
                !$U.auth.can($A.permissions.connectionDetailsRead, $A.scopes.connections, entity) ? undefined : (
                    <li>
                        <button
                            onclick={() => $U.dialog.open(ConnectionRecords, { entity, tab: "details", callbacks })}
                        >
                            <i class={$A.icons.ui.note} />
                            {$L.l041}
                        </button>
                    </li>
                ),
                /** Repository */
                omit?.includes("repository") ||
                !$U.auth.can($A.permissions.connectionRepositoryRead, $A.scopes.connections, entity) ? undefined : (
                    <li>
                        <button
                            onclick={() => $U.dialog.open(ConnectionRecords, { entity, tab: "repository", callbacks })}
                        >
                            <i class={$A.icons.ui.library} />
                            {$L.l042}
                        </button>
                    </li>
                ),
                /** Permissions */
                omit?.includes("permissions") ||
                !$U.auth.can($A.permissions.connectionPermissionsList, $A.scopes.connections, entity) ? undefined : (
                    <li>
                        <button
                            onclick={() => $U.dialog.open(ConnectionRecords, { entity, tab: "permissions", callbacks })}
                        >
                            <i class={$A.icons.ui.key} />
                            {$L.l092}
                        </button>
                    </li>
                ),
                /** Audit */
                omit?.includes("audit") ||
                !$U.auth.can($A.permissions.connectionAuditRead, $A.scopes.connections, entity) ? undefined : (
                    <li>
                        <button onclick={() => $U.dialog.open(ConnectionRecords, { entity, tab: "audit", callbacks })}>
                            <i class={$A.icons.ui.audit} />
                            {$L.l043}
                        </button>
                    </li>
                ),
            ],
            operations = [
                /** AI Chat */
                !$U.auth.can($A.permissions.connectionAIChat, $A.scopes.connections, entity) ? undefined : (
                    <li>
                        <button data-ai-chat>
                            <i class={$A.icons.ui.aiGenerate} />
                            <span>{$L.l467}</span>
                        </button>
                    </li>
                ),
                /** Explorer */
                omit?.includes("explorer") ||
                !$U.auth.can($A.permissions.connectionQuery, $A.scopes.connections, entity) ? undefined : (
                    <li>
                        {m(
                            m.route.Link,
                            {
                                href: $V.routes.list.explorer,
                                params: {
                                    from: "connection",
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
                !$U.auth.can($A.permissions.connectionLineageRead, $A.scopes.connections, entity) ? undefined : (
                    <li>
                        <button
                            onclick={() =>
                                $U.dialog.open(RepositoryLineage, { callbacks, source: { from: "connection", entity } })
                            }
                        >
                            <i class={$A.icons.ui.lineage} />
                            {$L.l161}
                        </button>
                    </li>
                ),
            ],
            manage = [
                /** Edit */
                !$U.auth.can($A.permissions.connectionUpdate, $A.scopes.connections, entity) ? undefined : (
                    <li>
                        <button
                            class="vp:text-primary"
                            onclick={() => $U.dialog.open(ConnectionUpsert, { entity, callback: callbacks?.update })}
                        >
                            <i class={$A.icons.ui.edit} />
                            {$L.l044}
                        </button>
                    </li>
                ),
                /** Delete */
                !$U.auth.can($A.permissions.connectionDelete, $A.scopes.connections, entity) ? undefined : (
                    <li>
                        <button
                            class="vp:text-error"
                            onclick={() =>
                                $U.dialog.open(ListDelete, {
                                    callback: callbacks?.delete,
                                    title: $L.l033,
                                    field: "connections",
                                    from: "connection",
                                    entities: [entity],
                                    path: $V.api.endpoints.connections.collection,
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
