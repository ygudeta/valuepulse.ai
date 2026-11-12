import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { EntityPick } from "@elements/EntityPick";
import { FloatingPopper } from "@elements/FloatingPopper";
import { RepositoriesTree } from "@modules/repositories/RepositoriesTree";
import { ConnectionProfile } from "@modules/connections/ConnectionProfile";
import type { Placement } from "@floating-ui/dom";

interface RepositoryPick extends Partial<RepositoriesTree> {
    arrow?: boolean;
    store?: Record<string, any>;
    anchor?: m.Children;
    placement?: Placement;
    onPick?: (connection: VPTypeConnections.ConnectionLight, close: () => void) => void;
}

export const RepositoryPick: m.Component<RepositoryPick> = {
    view: ({ attrs }) => {
        const { store, anchor, placement, onPick, onclick } = attrs;
        return m(EntityPick, {
            store,
            placement,
            path: $V.api.endpoints.connections.collection,
            from: "connection",
            anchor: anchor || (
                <button class="vp:sh-menu-arrow">
                    <i class={$A.icons.ui.library} />
                    {$L.l042}
                </button>
            ),
            item: (connection, close) => {
                connection._stateRepositories ||
                    (connection._stateRepositories = $U.http.collection({
                        path: $V.api.endpoints.repository.collection,
                        params: {
                            from: "connection",
                            entity: connection.id,
                        },
                    }));
                return m(FloatingPopper, {
                    options: { placement: "right", arrow: true },
                    anchor: m(ConnectionProfile, {
                        entity: connection as VPTypeConnections.ConnectionLight,
                        profile: {
                            tooltip: false,
                            link: false,
                            arrow: true,
                        },
                    }),
                    content: m(RepositoriesTree, {
                        state: connection._stateRepositories,
                        tooltip: "right",
                        options: false,
                        ...attrs,
                        onclick: (...args) => {
                            const canRunOnPick = onclick?.(...args);
                            canRunOnPick && onPick?.(connection as any, close);
                        },
                    }),
                });
            },
        });
    },
};
