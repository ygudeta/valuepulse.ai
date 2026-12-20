import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { createCodeEditor } from "@core/monacoEditor";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { EntityPick } from "@elements/EntityPick";
import { PageWrapper } from "@elements/PageWrapper";
import { FloatingPopper } from "@elements/FloatingPopper";
import { ExplorerSQL } from "@modules/explorer/ExplorerSQL";
import { ExplorerAPI } from "@modules/explorer/ExplorerAPI";
import { ExplorerFile } from "@modules/explorer/ExplorerFile";
import { QueryOptions } from "@modules/explorer/QueryOptions";
import { ExplorerDashboard } from "@modules/explorer/ExplorerDashboard";
import { ExplorerQueries } from "@modules/explorer/ExplorerQueries";
import { QueryUpsert } from "@modules/explorer/QueryUpsert";
import { deprecationWarning } from "@modules/products/Trust";
import { AccessNeeded, accessState } from "@modules/access/AccessNeeded";

/** Explorer opened on a product or table the person cannot read: the access panel shows instead */
let locked: null | { productId?: string; tableId?: string } = null;

/** the left panel: the source's tables, or the saved queries (as Snowflake's Databases / Workspaces) */
const LEFT_KEY = "vp.explorer.left";

/** long names keep both ends ("Multi-query test · Snowflake" → "Multi-query…Snowflake"): the end tells tabs apart */
const shortName = (name: string, max = 24) =>
    !name || name.length <= max
        ? name
        : `${name.slice(0, Math.ceil(max / 2) - 1).trimEnd()}…${name.slice(-Math.floor(max / 2)).trimStart()}`;

export const ExplorerPage: m.ClosureComponent = ({}) => {
    let closeAddSource = () => {},
        /** Schema (tables) or Queries (saved) in the left panel, shared by every tab */
        left: "schema" | "queries" = (() => {
            try {
                return localStorage.getItem(LEFT_KEY) == "queries" ? "queries" : "schema";
            } catch {
                return "schema";
            }
        })(),
        /** bumped when a query is saved or deleted: the Queries panel reads the list again */
        queriesVersion = 0,
        /** the tab being dragged (reorder) */
        dragging = "";
    const { resizeObserver, codeEditorInstance, codeEditorContainer } = createCodeEditor(),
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
            update: () => (queriesVersion++, getFreshList()),
            delete: () => (queriesVersion++, deleteWorkbench(current.crud)),
        },
        setLeft = (v: "schema" | "queries") => {
            left = v;
            try {
                localStorage.setItem(LEFT_KEY, v);
            } catch {
                /* still switches */
            }
        },
        /** switch to an open tab */
        showTab = (id: string) => {
            if (current.tab == id) return;
            workbenches.get(current.tab)?.leave?.();
            workbenches.get(id)?.enter?.();
            current.tab = id;
        },
        /** close a tab (a saved query stays saved; it reopens from Queries) */
        closeTab = (id: string) => {
            const ids = [...workbenches.keys()],
                at = ids.indexOf(id);
            if (current.tab == id) {
                const next = ids[at + 1] ?? ids[at - 1];
                workbenches.get(id)?.leave?.();
                workbenches.delete(id);
                current.tab = next ?? "";
                next && workbenches.get(next)?.enter?.();
            } else workbenches.delete(id);
        },
        /** drag a tab onto another: it takes that place */
        moveTab = (from: string, to: string) => {
            if (!from || from == to) return;
            const entries = [...workbenches.entries()],
                moving = entries.find(([k]) => k == from);
            if (!moving) return;
            const rest = entries.filter(([k]) => k != from),
                at = rest.findIndex(([k]) => k == to);
            rest.splice(at < 0 ? rest.length : at, 0, moving);
            workbenches.clear();
            rest.forEach(([k, v]) => workbenches.set(k, v));
        },
        scrollTabsToEndOrID = async (id?: string) => {
            await $U.dom.nextFrame();
            const tabs = document.querySelector("[data-query-tabs] > ul");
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
        addQueryFromPath = async () => {
            const from = $V.routes.resolved.args.from as "product" | "connection" | "repository" | "query",
                id = $V.routes.resolved.args.entity as string;
            // data the person cannot read yet: show what it is, why, and how to get it (instead of a 403 toast)
            locked = null;
            if (from == "product" || from == "repository") {
                const q = from == "product" ? { productId: id } : { tableId: id };
                const st = await accessState(q).catch(() => null);
                if (st && !st.canRead && st.state != "ok") {
                    locked = q;
                    $V.routes.resolved.explorer = false;
                    m.redraw();
                    return;
                }
            }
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
    /** the tab menu's search: open tabs filter as you type; saved queries come from the server (name, note, SQL) */
    const tabSearch = {
        text: "",
        results: null as null | Array<VPTypeExplorer.Query>,
        loading: false,
        timer: 0 as any,
        seq: 0,
    };
    const searchSaved = (text: string) => {
        tabSearch.text = text;
        clearTimeout(tabSearch.timer);
        tabSearch.timer = setTimeout(() => {
            const seq = ++tabSearch.seq;
            tabSearch.loading = true;
            m.redraw();
            $U.http
                .query<any>({
                    url: $V.api.endpoints.explorer.collection,
                    method: "GET",
                    params: { limit: 15, ...(text.trim() ? { search: text.trim() } : {}) },
                    background: true,
                })
                .then(
                    (r: any) =>
                        seq == tabSearch.seq && (tabSearch.results = (r?.data ?? r) as Array<VPTypeExplorer.Query>),
                )
                .catch(() => seq == tabSearch.seq && (tabSearch.results = []))
                .finally(() => {
                    if (seq == tabSearch.seq) tabSearch.loading = false;
                    m.redraw();
                });
        }, 250);
    };
    searchSaved("");
    locked = null;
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
                                    // certified and much-used assets first, deprecated ones last (and marked)
                                    params: { rank: "trust" },
                                    from: "product",
                                    anchor: (
                                        <button class="vp:sh-menu-arrow">
                                            <i class={$A.icons.ui.block} />
                                            {$L.l175}
                                        </button>
                                    ),
                                    profiles: {
                                        floating: {
                                            // shows Certified / Deprecated and the 30-day usage line on each row
                                            extended: true,
                                            onclick: (product) => {
                                                // a deprecated asset still opens, with the reason and what to use instead
                                                const dep = (product as any)?.certification?.deprecated;
                                                dep &&
                                                    $U.toast.open({
                                                        type: "warning",
                                                        message: deprecationWarning((product as any).name, dep),
                                                    });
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
            /** "+": a new query on a data product, a connection, or a saved query */
            const newQuery = (placement: "bottom-start" | "bottom-end") =>
                !!addSourceOptions.length &&
                m(FloatingPopper, {
                    options: { placement, arrow: true },
                    anchor: (
                        <button type="button" data-new-query disabled={initialLoading} title={$L.l3155}>
                            <i class={$A.icons.ui.plus} />
                        </button>
                    ),
                    content: (close) => (
                        <ul class="vp:sh-menu" oncreate={() => (closeAddSource = close)}>
                            <li data-menu-title>{$L.l3156}</li>
                            {addSourceOptions}
                        </ul>
                    ),
                });
            /** open queries, at the top of the editor (Snowflake, Databricks) */
            const tabStrip = () => (
                <nav data-query-tabs>
                    <ul data-scroll-content>
                        {workbenchesList.map((workbench) => {
                            const { entity: query } = workbench,
                                { id, name, source, _saved } = query,
                                isSaved = _saved !== false,
                                queryType = $U.data.queryType(source);
                            return (
                                <li
                                    key={id}
                                    data-tab-active={id == current.tab}
                                    data-unsaved={!isSaved}
                                    data-dragging={dragging == id}
                                    draggable={true}
                                    title={isSaved ? name : `${name} · ${$L.l267}`}
                                    onclick={() => showTab(id)}
                                    // middle click closes, as in a browser
                                    onauxclick={(e: MouseEvent) => e.button == 1 && (e.preventDefault(), closeTab(id))}
                                    ondragstart={(e: DragEvent) => {
                                        dragging = id;
                                        e.dataTransfer?.setData("text/plain", id);
                                    }}
                                    ondragover={(e: DragEvent) => e.preventDefault()}
                                    ondrop={(e: DragEvent) => {
                                        e.preventDefault();
                                        moveTab(dragging, id);
                                        dragging = "";
                                    }}
                                    ondragend={() => (dragging = "")}
                                    oncreate={({ dom }) => {
                                        (workbenches.get(id) as any).tab = dom;
                                        id == current.tab &&
                                            dom.scrollIntoView({ block: "nearest", inline: "nearest" });
                                    }}
                                    // the tab on screen is always visible in the strip
                                    onupdate={({ dom }) =>
                                        id == current.tab && dom.scrollIntoView({ block: "nearest", inline: "nearest" })
                                    }
                                >
                                    {/* the warehouse's logo tells tabs apart at a glance (Snowflake, Databricks, …) */}
                                    {(query.source?.entity as any)?.platform?.image ? (
                                        <img src={(query.source.entity as any).platform.image} alt="" />
                                    ) : (
                                        <i class={$A.safe.icon("repository", queryType)} />
                                    )}
                                    <span>{shortName(name)}</span>
                                    {!isSaved && <em data-unsaved-dot title={$L.l267} />}
                                    {m(QueryOptions, { entity: query, current, workbenches, callbacks })}
                                    <button
                                        type="button"
                                        data-tab-close
                                        title={$L.l029}
                                        onclick={(e: Event) => (e.stopPropagation(), closeTab(id))}
                                    >
                                        <i class={$A.icons.ui.cancelX} />
                                    </button>
                                </li>
                            );
                        })}
                    </ul>
                    {newQuery("bottom-start")}
                    <span class="vp:grow" />
                    {/** every open tab, and search across open tabs and saved queries */}
                    {workbenchesList.length > 0 &&
                        m(FloatingPopper, {
                            options: { placement: "bottom-end", arrow: true },
                            anchor: (
                                <button type="button" data-tab-list title={$L.l3948}>
                                    <i class={$A.icons.ui.chevronDown} />
                                    <small>{workbenchesList.length}</small>
                                </button>
                            ),
                            content: (close) => {
                                const q = tabSearch.text.trim().toLowerCase(),
                                    words = q.split(/\s+/).filter(Boolean),
                                    hit = (x: VPTypeExplorer.Query) =>
                                        words.every((w) =>
                                            `${x.name} ${x.note ?? ""} ${x.input ?? ""}`.toLowerCase().includes(w),
                                        ),
                                    openIds = new Set(workbenchesList.map(({ entity }) => String(entity.id))),
                                    tabs = workbenchesList.filter(({ entity }) => hit(entity)),
                                    saved = (tabSearch.results ?? []).filter((x) => !openIds.has(String(x.id)));
                                return (
                                    <div data-tab-search>
                                        <label class="vp:input vp:w-full vp:input-sm">
                                            <i class={$A.icons.ui.searchBold} />
                                            <input
                                                type="search"
                                                placeholder={$L.l3949}
                                                value={tabSearch.text}
                                                oncreate={({ dom }) =>
                                                    setTimeout(() => (dom as HTMLInputElement).focus(), 30)
                                                }
                                                oninput={(e: Event) =>
                                                    searchSaved((e.target as HTMLInputElement).value)
                                                }
                                                onkeydown={(e: KeyboardEvent) => {
                                                    if (e.key != "Enter") return;
                                                    const first = tabs[0]?.entity ?? saved[0];
                                                    if (!first) return;
                                                    tabs[0]
                                                        ? (showTab(first.id), scrollTabsToEndOrID(first.id))
                                                        : addQueryFromQuery(first);
                                                    close();
                                                }}
                                            />
                                        </label>
                                        <ul class="vp:sh-menu vp:max-h-96 vp:overflow-auto">
                                            <li data-menu-title>{$L.l3157}</li>
                                            {tabs.length == 0 && <li data-tab-empty>{$L.l3950}</li>}
                                            {tabs.map(({ entity: t }) => (
                                                <li>
                                                    <button
                                                        type="button"
                                                        data-menu-active={t.id == current.tab}
                                                        onclick={() => (
                                                            showTab(t.id),
                                                            scrollTabsToEndOrID(t.id),
                                                            close()
                                                        )}
                                                    >
                                                        <i
                                                            class={$A.safe.icon(
                                                                "repository",
                                                                $U.data.queryType(t.source),
                                                            )}
                                                        />
                                                        {t.name}
                                                    </button>
                                                </li>
                                            ))}
                                            <li data-menu-title>
                                                {$L.l3951}
                                                {tabSearch.loading && (
                                                    <i class={`${$A.icons.ui.spinnerRing} vp:ml-1`} />
                                                )}
                                            </li>
                                            {!tabSearch.loading && saved.length == 0 && (
                                                <li data-tab-empty>{q ? $L.l3952 : $L.l3953}</li>
                                            )}
                                            {saved.map((x) => (
                                                <li>
                                                    <button
                                                        type="button"
                                                        onclick={() => (addQueryFromQuery(x), close())}
                                                        title={x.note ?? ""}
                                                    >
                                                        <i
                                                            class={$A.safe.icon(
                                                                "repository",
                                                                $U.data.queryType(x.source),
                                                            )}
                                                        />
                                                        <span data-saved-query>
                                                            <span>{x.name}</span>
                                                            <small>
                                                                {(x.source?.entity as any)?.name ??
                                                                    (x.source?.entity as any)?.path ??
                                                                    ""}
                                                            </small>
                                                        </span>
                                                    </button>
                                                </li>
                                            ))}
                                        </ul>
                                    </div>
                                );
                            },
                        })}
                </nav>
            );
            const queriesPanel = () =>
                m(ExplorerQueries, {
                    open: new Set(workbenchesList.map(({ entity }) => String(entity.id))),
                    active: current.tab,
                    version: queriesVersion,
                    onOpen: (q: VPTypeExplorer.Query) => addQueryFromQuery(q),
                });
            // functions: only the tab on screen builds them (a vnode can't be mounted in two places)
            const chrome = {
                tabs: tabStrip,
                queries: queriesPanel,
                left,
                setLeft,
                newQuery: () => newQuery("bottom-end"),
                /** a query never saved: the save dialog (name, note), then its tab is the saved query */
                saveNew: (query: VPTypeExplorer.Query) => {
                    current.crud = query.id;
                    $U.dialog.open(QueryUpsert, {
                        entity: query,
                        callback: (saved?: VPTypeExplorer.Query) => {
                            if (!saved) return;
                            workbenches.delete(current.crud);
                            workbenches.set(saved.id, { entity: saved });
                            current.crud = current.tab = saved.id;
                            queriesVersion++;
                        },
                    });
                },
            };
            const activeSource = workbenches.get(current.tab)?.entity.source;
            // no tab yet (loading, or none open): the strip shows above the empty page
            const activeIsSql =
                !!activeSource &&
                ["table", "view", "procedure", "database", "schema"].includes(
                    $U.data.queryType(activeSource as any) as string,
                );
            return m(
                PageWrapper,
                { scroll: false, className: "ExplorerPage" },
                <section>
                    {/** non-SQL tabs (API, file, dashboard) and the empty page keep the strip above them */}
                    {(!activeIsSql || noQueries) && <div data-query-tabs-page>{tabStrip()}</div>}
                    {/** Main Workspace */}
                    <div data-explorer-workspace>
                        {/** Empty Notice */}
                        {locked && noQueries ? (
                            <div data-workbench-active class="vp:grid vp:h-full vp:w-full vp:place-items-center">
                                {[
                                    m(AccessNeeded, {
                                        key: JSON.stringify(locked),
                                        ...locked,
                                        onok: () => {
                                            locked = null;
                                            addQueryFromPath();
                                        },
                                    }),
                                ]}
                            </div>
                        ) : (
                            (initialLoading || noQueries) && (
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
                            )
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
                                    chrome,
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
                </section>,
            );
        },
    };
};
