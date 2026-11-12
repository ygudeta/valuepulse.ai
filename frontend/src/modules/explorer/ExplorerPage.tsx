import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { EntityPick } from "@elements/EntityPick";
import { PageWrapper } from "@elements/PageWrapper";
import { ScrollThumb } from "@elements/ScrollThumb";
import { FloatingPopper } from "@elements/FloatingPopper";
import { ExplorerSQL } from "@modules/explorer/ExplorerSQL";
import { ExplorerAPI } from "@modules/explorer/ExplorerAPI";
import { ExplorerFile } from "@modules/explorer/ExplorerFile";
import { QueryOptions } from "@modules/explorer/QueryOptions";
import { ExplorerDashboard } from "@modules/explorer/ExplorerDashboard";

export const ExplorerPage: m.ClosureComponent = ({}) => {
    let closeAddSource = () => {};
    const { resizeObserver, codeEditorInstance, codeEditorContainer } = $U.editor.code(),
        hub = { url: $V.api.hub.endpoints.chat },
        current = {
            tab: "", //Active query ID
            crud: "", //Upsert or delete query ID
        },
        workbenches = new Map() as Map<string, VPTypeExplorer.Workbench>,
        stores = { products: {}, connections: {}, queries: {} },
        explorerState = $U.http.collection<VPTypeExplorer.Query>({
            path: $V.api.endpoints.explorer.collection,
            params: { pinned: true, limit: 10 },
        }),
        getFreshList = () => {
            workbenches.clear();
            explorerState.get({ drop: true }).then((response) => {
                for (const query of response) {
                    workbenches.set(query.id, { entity: query });
                }
                current.tab = response[0]?.id || "";
            });
        },
        callbacks = {
            update: getFreshList,
            delete: () => deleteWorkbench(current.crud),
        },
        scrollTabsToEndOrID = async (id?: string) => {
            await $U.dom.nextFrame();
            const tabs = document.querySelector("[data-explorer-tabs]");
            tabs?.scrollTo({
                left: id ? workbenches.get(id)?.tab?.offsetLeft : tabs.scrollWidth,
                behavior: "smooth",
            });
        },
        deleteWorkbench = (id: string) => {
            workbenches.delete(id);
            current.tab == id && workbenches.values().next().value?.enter?.();
        },
        addQueryFromSource = (source: VPTypeExplorer.Query["source"]) => {
            workbenches.get(current.tab)?.leave?.();
            const id = $U.random.id();
            workbenches.set(id, {
                entity: {
                    id,
                    name:
                        $L.l257 +
                        " " +
                        (Array.from(workbenches.values()).filter(({ entity }) => entity._saved === false).length + 1),
                    input: "",
                    source,
                    _saved: false,
                },
            });
            current.tab = id;
            scrollTabsToEndOrID();
        },
        addQueryFromQuery = (entity: VPTypeExplorer.Query) => {
            const { id } = entity;
            if (workbenches.has(id)) {
                scrollTabsToEndOrID(id);
            } else {
                workbenches.set(id, { entity });
                scrollTabsToEndOrID();
            }
            if (current.tab !== id) {
                workbenches.get(current.tab)?.leave?.();
                workbenches.get(id)?.enter?.();
            }
            current.tab = id;
        },
        addQueryFromPath = () => {
            const from = $V.routes.resolved.args.from as "product" | "connection" | "repository" | "query",
                id = $V.routes.resolved.args.entity as string;
            $U.http
                .document({
                    path: {
                        product: $V.api.endpoints.products.document,
                        connection: $V.api.endpoints.connections.document,
                        query: $V.api.endpoints.explorer.document,
                        repository: $V.api.endpoints.repository.document,
                    }[from],
                    params: { id },
                })
                .get()
                .then(async (entity: any) =>
                    from == "query" ? addQueryFromQuery(entity) : addQueryFromSource({ entity, from }),
                );
            //Reset explorer coming from side modules (connection, lineage, bi, repository...)
            $V.routes.resolved.explorer = false;
        };
    $U.socket.connect(hub);
    $V.routes.resolved.args.from ? addQueryFromPath() : getFreshList();
    return {
        onremove: () => {
            $U.socket.disconnect(hub);
            resizeObserver?.disconnect();
            codeEditorInstance.dispose();
        },
        onupdate: async () => {
            await $U.dom.nextFrame();
            $V.routes.resolved.explorer && addQueryFromPath();
        },
        view: () => {
            const noQueries = !workbenches.size,
                initialLoading = !explorerState.touched && explorerState.loading,
                workbenchesList = Array.from(workbenches.values(), (workbench) => workbench),
                addSourceOptions = $U.menuOptions([
                    [
                        /** Product */
                        !$U.auth.can($A.permissions.productsList, $A.scopes.products) ? undefined : (
                            <li>
                                {m(EntityPick, {
                                    arrow: true,
                                    store: stores.products,
                                    placement: "left",
                                    path: $V.api.endpoints.products.collection,
                                    from: "product",
                                    anchor: (
                                        <button class="vp:sh-menu-arrow">
                                            <i class={$A.icons.ui.block} />
                                            {$L.l175}
                                        </button>
                                    ),
                                    profiles: {
                                        floating: {
                                            onclick: (product) => {
                                                addQueryFromSource({ from: "product", entity: product });
                                                closeAddSource();
                                            },
                                        },
                                    },
                                })}
                            </li>
                        ),
                        /** Connection */
                        !$U.auth.can($A.permissions.connectionsList, $A.scopes.connections) ? undefined : (
                            <li>
                                {m(EntityPick, {
                                    arrow: true,
                                    store: stores.connections,
                                    placement: "left",
                                    path: $V.api.endpoints.connections.collection,
                                    from: "connection",
                                    anchor: (
                                        <button class="vp:sh-menu-arrow">
                                            <i class={$A.icons.ui.cloudServer} />
                                            {$L.l038}
                                        </button>
                                    ),
                                    profiles: {
                                        floating: {
                                            onclick: (connection) => {
                                                addQueryFromSource({
                                                    from: "connection",
                                                    entity: connection,
                                                });
                                                closeAddSource();
                                            },
                                        },
                                    },
                                })}
                            </li>
                        ),
                    ],
                    !$U.auth.can($A.permissions.queriesList, $A.scopes.explorer)
                        ? []
                        : [
                              /** Saved */
                              <li>
                                  {m(EntityPick, {
                                      arrow: true,
                                      store: stores.queries,
                                      placement: "left",
                                      path: $V.api.endpoints.explorer.collection,
                                      from: "query",
                                      anchor: (
                                          <button class="vp:sh-menu-arrow">
                                              <i class={$A.icons.ui.save} />
                                              {$L.l262}
                                          </button>
                                      ),
                                      profiles: {
                                          floating: {
                                              onclick: (query: VPTypeExplorer.Query) => {
                                                  addQueryFromQuery(query);
                                                  closeAddSource();
                                              },
                                          },
                                      },
                                  })}
                              </li>,
                              /** Pinned */
                              <li>
                                  <button
                                      onclick={() => {
                                          getFreshList();
                                          closeAddSource();
                                      }}
                                  >
                                      <i class={$A.icons.ui.pin} />
                                      {$L.l273}
                                  </button>
                              </li>,
                          ],
                ]);
            workbenches.has(current.tab) || (current.tab = workbenchesList[0]?.entity.id);
            return m(
                PageWrapper,
                { scroll: false, className: "ExplorerPage" },
                <section>
                    {/** Main Workspace */}
                    <div data-explorer-workspace>
                        {/** Empty Notice */}
                        {(initialLoading || noQueries) && (
                            <div data-workbench-active class="vp:sh-empty-notice">
                                {initialLoading ? (
                                    <>
                                        <i class={$A.icons.ui.spinnerPulse} />
                                        <span>{$L.l135}</span>
                                    </>
                                ) : (
                                    <>
                                        <i class={$A.icons.ui.codeFolder} />
                                        <span>{$L.l598}</span>
                                    </>
                                )}
                            </div>
                        )}
                        {/** Workbenches */}
                        {workbenchesList?.map((workbench) => {
                            const { entity: query } = workbench,
                                isActive = query.id == current.tab,
                                queryType = $U.data.queryType(query.source),
                                props = {
                                    key: query.id,
                                    hub,
                                    query,
                                    isActive,
                                    callbacks,
                                    workbench,
                                    editor: {
                                        instance: codeEditorInstance,
                                        container: codeEditorContainer,
                                    },
                                };
                            switch (queryType) {
                                /** SQL (Tabular) */
                                case "table":
                                case "view":
                                case "procedure":
                                case "database":
                                case "schema":
                                    return m(ExplorerSQL, props);
                                /** API */
                                case "api":
                                    return m(ExplorerAPI, props);
                                /** Dashboard */
                                case "dashboard":
                                    return m(ExplorerDashboard, props);
                                /** File */
                                case "file":
                                    return m(ExplorerFile, props);
                                /* Unknown (Asset or any missiing) */
                                default:
                                    return <div key="unknown">Unknown Workbench</div>;
                            }
                        })}
                    </div>
                    {/** Tabs & Add */}
                    <div data-explorer-footer>
                        {/** Tabs */}
                        <div data-explorer-tabs>
                            <ul data-scroll-content>
                                {(initialLoading || noQueries) && (
                                    <li class="vp:px-3! vp:py-1 vp:text-xs vp:opacity-70">
                                        {initialLoading ? $L.l135 : $L.l598}
                                    </li>
                                )}
                                {workbenchesList?.map((workbench) => {
                                    const { entity: query } = workbench,
                                        { id, name, source, note, _saved } = query,
                                        isSaved = _saved !== false,
                                        queryType = $U.data.queryType(source);
                                    return (
                                        <li
                                            key={id}
                                            data-tab-active={id == current.tab}
                                            /** Set tab and fire state */
                                            onclick={() => {
                                                if (current.tab != id) {
                                                    workbenches.get(current.tab)?.leave?.();
                                                    workbenches.get(id)?.enter?.();
                                                    current.tab = id;
                                                }
                                            }}
                                            oncreate={({ dom }) => ((workbenches.get(id) as any).tab = dom)}
                                        >
                                            {/** Name & Info */}
                                            {m(FloatingPopper, {
                                                options: { mode: "tooltip" },
                                                anchor: (
                                                    <span>
                                                        <i class={$A.safe.icon("repository", queryType)} />
                                                        {name}
                                                    </span>
                                                ),
                                                content: (
                                                    <div class="vp:p-3!">
                                                        <span>
                                                            <b>{$A.safe.label("repository", queryType)}</b>
                                                            <small>{$A.safe.label("entities", source.from)}</small>
                                                        </span>
                                                        {isSaved ? (
                                                            <small>{note}</small>
                                                        ) : (
                                                            <small class="vp:text-warning vp:opacity-100!">
                                                                {$L.l267}
                                                            </small>
                                                        )}
                                                    </div>
                                                ),
                                            })}
                                            {/** Query Options */}
                                            {m(QueryOptions, { entity: query, current, workbenches, callbacks })}
                                        </li>
                                    );
                                })}
                            </ul>
                            {m(ScrollThumb, { orientation: "horizontal", invisible: true })}
                        </div>
                        {/** Add source */}
                        {!!addSourceOptions.length &&
                            m(FloatingPopper, {
                                options: { placement: "top-end", arrow: true },
                                anchor: (
                                    <button disabled={initialLoading}>
                                        <i class={$A.icons.ui.plus} />
                                        <b>{$L.l599}</b>
                                    </button>
                                ),
                                content: (close) => (
                                    <ul class="vp:sh-menu" oncreate={() => (closeAddSource = close)}>
                                        {addSourceOptions}
                                    </ul>
                                ),
                            })}
                    </div>
                </section>,
            );
        },
    };
};
