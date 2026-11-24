import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { $V } from "@core/values";
import { ListDelete } from "@elements/ListDelete";
import { FloatingPopper } from "@elements/FloatingPopper";
import { QueryUpsert } from "@modules/explorer/QueryUpsert";
import { QueryRecords } from "@modules/explorer/QueryRecords";

export interface QueryOptions {
    entity: VPTypeExplorer.Query;
    anchor?: m.Children;
    compact?: boolean;
    propagate?: boolean;
    callbacks?: {
        update?: () => void;
        delete?: () => void;
    };
    current: {
        tab: string;
        crud: string;
    };
    workbenches: Map<string, VPTypeExplorer.Workbench>;
    omit?: Array<"permissions" | "audit">;
}

export const QueryOptions: m.Component<QueryOptions> = {
    view: ({ attrs: { entity, anchor, omit, compact, callbacks, propagate, current, workbenches } }) => {
        const isSaved = entity._saved !== false,
            record = !isSaved
                ? []
                : [
                      /** Permissions */
                      omit?.includes("permissions") ||
                      !$U.auth.can($A.permissions.queryPermissionsList, $A.scopes.explorer, entity) ? undefined : (
                          <li>
                              <button
                                  onclick={() =>
                                      $U.dialog.open(QueryRecords, { entity, tab: "permissions", callbacks })
                                  }
                              >
                                  <i class={$A.icons.ui.key} />
                                  {$L.l092}
                              </button>
                          </li>
                      ),
                      /** Audit */
                      omit?.includes("audit") ||
                      !$U.auth.can($A.permissions.queryAuditRead, $A.scopes.explorer, entity) ? undefined : (
                          <li>
                              <button onclick={() => $U.dialog.open(QueryRecords, { entity, tab: "audit", callbacks })}>
                                  <i class={$A.icons.ui.audit} />
                                  {$L.l043}
                              </button>
                          </li>
                      ),
                  ],
            manage = [
                /** Save */
                !$U.auth.can($A.permissions.querySave, $A.scopes.explorer, entity) ? undefined : (
                    <li>
                        <button
                            class="vp:text-primary"
                            onclick={() => {
                                current.crud = entity.id;
                                $U.dialog.open(QueryUpsert, {
                                    entity,
                                    callback: (query?: VPTypeExplorer.Query) => {
                                        if (query) {
                                            isSaved || workbenches.delete(current.crud);
                                            workbenches.set(query.id, {
                                                entity: query,
                                            });
                                            current.crud = current.tab = query.id;
                                        }
                                    },
                                });
                            }}
                        >
                            <i class={$A.icons.ui.save} />
                            {$L.l047}
                        </button>
                    </li>
                ),
                /** Delete */
                !isSaved || !$U.auth.can($A.permissions.queryDelete, $A.scopes.explorer, entity) ? undefined : (
                    <li>
                        <button
                            class="vp:text-error"
                            onclick={() => {
                                current.crud = entity.id;
                                $U.dialog.open(ListDelete, {
                                    callback: callbacks?.delete,
                                    title: $L.l149,
                                    field: "queries",
                                    from: "query",
                                    entities: [entity],
                                    path: $V.api.endpoints.explorer.collection,
                                });
                            }}
                        >
                            <i class={$A.icons.ui.delete} />
                            {$L.l045}
                        </button>
                    </li>
                ),
                /** Close */
                <li>
                    <button
                        onclick={() => {
                            current.crud = entity.id;
                            callbacks?.delete?.();
                        }}
                    >
                        <i class={$A.icons.ui.cancelX} />
                        {$L.l029}
                    </button>
                </li>,
            ],
            options = $U.menuOptions([record, manage]);
        return (
            !!options.length &&
            m(FloatingPopper, {
                options: { arrow: true, trigger: "hover", propagate },
                anchor: anchor || (
                    <button>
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
