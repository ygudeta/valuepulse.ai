import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { GraphOptions } from "@elements/GraphOptions";
import { EntityAvatar } from "@elements/EntityAvatar";
import { EntityProfile } from "@elements/EntityProfile";
import { FloatingPopper } from "@elements/FloatingPopper";
import { DialogControls } from "@elements/DialogControls";
import { LineageUsage } from "@modules/workiq/LineageUsage";
import { WorkIq } from "@modules/workiq/workiq";
import { GraphBoard } from "@elements/lazyViews";
import type { GraphTools } from "@elements/GraphBoard";
import { ProductProfile } from "@modules/products/ProductProfile";
import { RepositoriesTree } from "@modules/repositories/RepositoriesTree";
import { RepositoryProfile } from "@modules/repositories/RepositoryProfile";
import { RepositoryOptions } from "@modules/repositories/RepositoryOptions";

const SkeletonLineage = {
    view: () => {
        const edgeValues = [`2${$V.separator}1`, `3${$V.separator}1`, `1${$V.separator}4`, `1${$V.separator}5`];
        return m(GraphBoard, {
            edges: edgeValues,
            links: edgeValues.map((id) => ({ id })),
            nodes: Array(5)
                .fill(1)
                .map((item, index) => {
                    const id = item + index;
                    return {
                        id: id.toString(),
                        element: (
                            <div data-node-base={id == 1}>
                                <button disabled data-anchor-tail={id}>
                                    <i class={$A.icons.ui.dot} />
                                </button>
                                <button disabled data-anchor-head={id}>
                                    <i class={$A.icons.ui.dot} />
                                </button>
                                <div class="vp:h-36 vp:space-y-4">
                                    <div class="vp:flex vp:justify-between">
                                        <span class="vp:size-8 vp:skeleton vp:bg-base-300"></span>
                                        <button class="vp:btn vp:btn-square vp:btn-sm"></button>
                                    </div>
                                    <div class="vp:h-5 vp:skeleton" style={`width:${$U.random.between(30, 80)}%`}></div>
                                    <div class="vp:h-2 vp:skeleton" style={`width:${$U.random.between(20, 99)}%`}></div>
                                    <div class="vp:h-2 vp:skeleton" style={`width:${$U.random.between(20, 99)}%`}></div>
                                    <div class="vp:h-2 vp:skeleton" style={`width:${$U.random.between(20, 99)}%`}></div>
                                </div>
                            </div>
                        ),
                    };
                }),
        });
    },
};

interface RepositoryLineage extends VPTypeApp.DialogAttributes {
    source: VPTypeApp.ExtendWithin<VPTypeEntities.Source, "from", "repository" | "product" | "connection">;
    mini?: boolean;
    free?: boolean;
    isDialog?: boolean;
    navigation?: GraphBoard["navigation"];
    resize?: GraphBoard["resize"];
    callbacks?: {
        update?: () => void;
        delete?: () => void;
    };
}

export const RepositoryLineage: m.ClosureComponent<RepositoryLineage> = ({ attrs }) => {
    let tools: GraphTools,
        drawAfterTraverse = () => {},
        graphEdges = [] as string[],
        graphLinks = [] as NonNullable<GraphBoard["links"]>,
        graphNodes = [] as VPTypeRepositories.RepositoryCompound[],
        firstNodeID = undefined as string | undefined,
        /** Column-level lineage: draw every column wire (toggle) or the end-to-end path of one picked column */
        wiresAll = false,
        traced = undefined as { table: string; column: string } | undefined;
    const {
            isDialog = true,
            source: { entity, from },
        } = attrs,
        callbacks = {
            update: () => {
                getFreshLineage(); //Update self
                attrs.callbacks?.update?.(); //Update incoming
            },
            delete: () => {
                isDialog && $U.dialog.close(attrs); //Close dialog
                attrs.callbacks?.delete?.(); //Delete incoming
            },
        },
        traverse = {
            loaded: new Set() as Set<string>,
            loading: new Set() as Set<string>,
            state: $U.http.document<VPTypeRepositories.Lineage>({
                path: $V.api.endpoints.repository.lineage,
            }),
            Anchor: {
                view: ({ attrs: { id, objects } }) => {
                    const objectID = objects + id,
                        isLoading = traverse.loading.has(objectID);
                    return m(FloatingPopper, {
                        options: { mode: "tooltip" },
                        anchor: (
                            <button
                                {...{ [objects == "sources" ? "data-anchor-tail" : "data-anchor-head"]: id }}
                                disabled={traverse.loaded.has(objectID)}
                                onclick={() => {
                                    if (isLoading) return;
                                    traverse.state.params.id = id;
                                    traverse.state.params.objects = objects;
                                    traverse.loading.add(objectID);
                                    traverse.state
                                        .get({ drop: true })
                                        .then((response) => {
                                            if (!response) return;
                                            setNodesAndEdges(response, false);
                                            traverse.loaded.add(objectID);
                                            drawAfterTraverse = () => {
                                                tools.draw(id); //Draw
                                                drawAfterTraverse = () => {}; //Reset
                                            };
                                        })
                                        .finally(() => traverse.loading.delete(objectID));
                                }}
                            >
                                <i
                                    class={
                                        traverse.loaded.has(objectID)
                                            ? $A.icons.ui.dot
                                            : isLoading
                                              ? `${$A.icons.ui.loader} vp:animate-spin`
                                              : $A.icons.ui.addBold
                                    }
                                />
                            </button>
                        ),
                        content: objects == "sources" ? $L.l237 : $L.l238,
                    });
                },
            } as m.Component<{ id: string; objects: "targets" | "sources" }>,
        },
        board = {
            direction: "LR" as "TB" | "LR",
            curvature: 0.7,
            gaps: { x: 4, y: 3 },
        },
        isFrom = {
            repository: from == "repository",
            connection: from == "connection",
            asset: from == "product" && entity.kit == "asset",
            threeSixty: from == "product" && entity.kit == "360",
            picker: from == "connection" || (from == "product" && entity.kit == "360"),
        },
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        nodes = new Map() as Map<string, VPTypeRepositories.RepositoryCompound>,
        edges = new Set() as Set<string>,
        repositoriesState = $U.http.collection<VPTypeRepositories.RepositoryCompound>({
            path: $V.api.endpoints.repository.collection,
            params: { from: "connection", entity: entity.id },
        }),
        lineageState = $U.http.document<VPTypeRepositories.Lineage>({
            path: $V.api.endpoints.repository.lineage,
        }),
        mergeRepository = (repository: VPTypeRepositories.RepositoryCompound) => {
            const existingRepository = nodes.get(repository.id);
            if (existingRepository && "_expanded" in existingRepository) {
                repository._expanded = existingRepository._expanded;
            }
            nodes.set(repository.id, repository);
        },
        setNodesAndEdges = (lineage: VPTypeRepositories.Lineage, fresh = false) => {
            const { base, sources, targets } = lineage;
            if (fresh) {
                nodes.clear();
                edges.clear();
                traverse.loaded.clear();
                traverse.loading.clear();
            }
            fresh && (base._expanded = true); //Base is expanded initially
            mergeFlows(lineage.columns);
            mergeRepository(base);
            sources.forEach((source) => {
                mergeRepository(source);
                edges.add(`${source.id}${$V.separator}${base.id}`);
            });
            targets.forEach((target) => {
                mergeRepository(target);
                edges.add(`${base.id}${$V.separator}${target.id}`);
            });
            graphNodes = Array.from(nodes.values());
            graphEdges = Array.from(edges);
            graphLinks = graphEdges.map((id) => ({ id }));
            firstNodeID = graphNodes[0]?.id;
        },
        loadLineage = (id: string, fresh = true) => {
            lineageState.params.id = id;
            if (fresh) {
                traced = undefined;
                flows.clear();
                delete lineageState.data;
                lineageState.touched = false;
                delete lineageState.params.objects;
            }
            lineageState.get({ drop: true }).then((response) => response && setNodesAndEdges(response, fresh));
        },
        /** Column flows of every table loaded on the graph (base + expanded neighbours), so paths can run end to end */
        flows = new Map<string, VPTypeRepositories.ColumnFlow>(),
        columnID = (table?: string, column?: string) =>
            `c~${(table || "").toLowerCase()}~${(column || "").toLowerCase()}`,
        flowLinkID = (flow: VPTypeRepositories.ColumnFlow) =>
            `${columnID(flow.sourceTable, flow.sourceColumn)}${$V.separator}${columnID(flow.targetTable, flow.targetColumn)}`,
        mergeFlows = (columns?: VPTypeRepositories.ColumnFlow[]) =>
            (columns || []).forEach((flow) => flows.set(flowLinkID(flow), flow)),
        /** The picked column's whole path: everything it is computed from (upstream) and feeds (downstream), hop by hop */
        tracedFlows = () => {
            if (!traced) return [] as VPTypeRepositories.ColumnFlow[];
            const all = Array.from(flows.values()),
                found = new Set<VPTypeRepositories.ColumnFlow>(),
                walk = (start: string, down: boolean) => {
                    const queue = [start],
                        seen = new Set(queue);
                    while (queue.length) {
                        const at = queue.shift()!;
                        all.forEach((flow) => {
                            const from = columnID(flow.sourceTable, flow.sourceColumn),
                                to = columnID(flow.targetTable, flow.targetColumn);
                            if ((down ? from : to) != at) return;
                            found.add(flow);
                            const next = down ? to : from;
                            !seen.has(next) && (seen.add(next), queue.push(next));
                        });
                    }
                };
            const start = columnID(traced.table, traced.column);
            walk(start, true);
            walk(start, false);
            return Array.from(found);
        },
        activeFlows = () => (traced ? tracedFlows() : wiresAll ? Array.from(flows.values()) : []),
        /** Columns on the traced path (marked, nothing else is dimmed) */
        tracedColumns = () => {
            const ids = new Set<string>();
            if (!traced) return ids;
            ids.add(columnID(traced.table, traced.column));
            tracedFlows().forEach((flow) => {
                ids.add(columnID(flow.sourceTable, flow.sourceColumn));
                ids.add(columnID(flow.targetTable, flow.targetColumn));
            });
            return ids;
        },
        /** Open the tables that hold a wired column (their column lists carry the wire anchors), then redraw */
        rewire = () => {
            const ends = new Set<string>();
            activeFlows().forEach((flow) => {
                ends.add(columnID(flow.sourceTable, flow.sourceColumn));
                ends.add(columnID(flow.targetTable, flow.targetColumn));
            });
            nodes.forEach((node) => {
                if ((node as any).definitions?.some((d: any) => ends.has(columnID(node.path, d?.name))))
                    node._expanded = true;
            });
            m.redraw.sync();
            tools?.draw(); // re-layout with the wider gaps and fit the graph
        },
        traceColumn = (table: string | undefined, column: string | undefined) => {
            if (!table || !column) return;
            traced =
                traced && columnID(traced.table, traced.column) == columnID(table, column)
                    ? undefined
                    : { table, column };
            rewire();
        },
        toggleWires = () => {
            wiresAll = !wiresAll;
            traced = undefined;
            rewire();
        },
        getFreshLineage = () =>
            (isFrom.repository || isFrom.asset) &&
            loadLineage(isFrom.repository ? entity.id : (entity as VPTypeProducts.AssetLight).repository.id, true);
    if (isDialog) {
        dialog._screen.size = "mega";
        dialog._screen.max = true;
        dialog._screen.controls = true;
        dialog._screen.className = "RepositoryLineage";
    }
    /** Downstream beyond tables: what was built on this product / table (only what the viewer can open). */
    let usage: Array<WorkIq.UsageItem> = [],
        usageKey = "";
    const loadUsage = (baseId?: string) => {
        const productId = from == "product" && entity?.id != null ? String(entity.id) : "";
        const key = `${productId}|${baseId ?? ""}`;
        if (key == usageKey) return;
        usageKey = key;
        Promise.all([
            productId ? WorkIq.api.usage("product", productId).catch(() => []) : [],
            baseId ? WorkIq.api.usage("table", baseId).catch(() => []) : [],
        ]).then(([a, b]) => {
            const seen = new Set<string>();
            usage = [...a, ...b].filter((i) => !seen.has(`${i.kind}:${i.id}`) && !!seen.add(`${i.kind}:${i.id}`));
            m.redraw();
            // the graph was laid out before these arrived: lay it out again with them (else they all sit at the origin,
            // stacked over each other, as in chat where the first draw doesn't wait for a dialog's animation)
            // keep full size and centre the base table (a short chat panel can't fit a long column of files readably)
            if (usage.length) tools?.draw().then(() => tools?.move());
        });
    };
    const usageID = (i: WorkIq.UsageItem) => `usage:${i.kind}:${i.id}`;
    const usageLabel = (i: WorkIq.UsageItem) =>
        ({
            dashboard: $L.l2460,
            wiki: $L.l2461,
            document: $L.l1952,
            spreadsheet: $L.l1953,
            presentation: $L.l1954,
            pdf: $L.l1955,
            saved_view: "View",
            saved_table: "Table",
        })[i.kind] ?? i.kind;
    const usageIcon = (k: string) =>
        k == "dashboard"
            ? "vp:i-[solar--chart-square-bold-duotone]"
            : k == "wiki"
              ? "vp:i-[solar--book-bookmark-bold-duotone]"
              : k == "saved_view" || k == "saved_table"
                ? "vp:i-[solar--database-bold-duotone]"
                : (WorkIq.kindIcon[k as WorkIq.Kind] ?? "vp:i-[solar--document-bold-duotone]");
    getFreshLineage();
    return {
        view: ({ attrs: { free, mini, resize, navigation } }) => {
            loadUsage(lineageState.data?.base?.id); // once per product / table
            const base = lineageState.data?.base,
                usageEdges =
                    base && lineageState.data ? usage.map((i) => `${base.id}${$V.separator}${usageID(i)}`) : [],
                hits = tracedColumns(),
                wires = activeFlows().map((flow) => ({
                    id: flowLinkID(flow),
                    className: traced ? "col-wire col-wire-traced" : "col-wire",
                }));
            return (
                <article
                    class={isDialog ? "vp:z-1" : "RepositoryLineage"}
                    data-lineage-free={free}
                    data-lineage-mini={mini}
                >
                    {mini || (
                        <header>
                            {/** Title and from */}
                            <h3 class="vp:text-xl">
                                <span class="vp:sh-text-gradient-linear">{$L.l161}</span>
                                <span class="vp:font-extralight vp:text-ash/80 vp:font-stretch-ultra-condensed">
                                    {" "}
                                    / {$A.safe.label("entities", from)}
                                </span>
                            </h3>
                            {/** Source and Repository */}
                            <div data-lineage-source>
                                {m(EntityProfile, {
                                    source: attrs.source,
                                    profile: { callbacks, mini: true, tooltip: "top" },
                                })}
                                {base &&
                                    !isFrom.repository &&
                                    m(RepositoryProfile, {
                                        entity: base,
                                        profile: { callbacks, mini: true, tooltip: "top", alternate: true },
                                    })}
                            </div>
                            {isFrom.threeSixty
                                ? /** Choose asset from 360 */
                                  m(FloatingPopper, {
                                      options: { placement: "bottom-end" },
                                      anchor: (
                                          <button class="vp:btn vp:btn-sm">
                                              {$L.l304}
                                              <i class={$A.icons.ui.chevronDown} />
                                          </button>
                                      ),
                                      content: (close) => (
                                          <ul class="vp:sh-menu">
                                              {(entity as VPTypeProducts.ThreeSixtyLight).assets.map((asset) => (
                                                  <li data-menu-active-item={asset?.repository?.id == base?.id}>
                                                      {m(ProductProfile, {
                                                          entity: asset,
                                                          profile: {
                                                              link: false,
                                                              onclick: () => {
                                                                  loadLineage(asset?.repository?.id, true);
                                                                  close();
                                                              },
                                                          },
                                                      })}
                                                  </li>
                                              ))}
                                          </ul>
                                      ),
                                  })
                                : /** Choose respository from connection */
                                  isFrom.connection
                                  ? m(FloatingPopper, {
                                        options: { placement: "bottom-end" },
                                        anchor: (
                                            <button class="vp:btn vp:btn-sm">
                                                {$L.l305} <i class={$A.icons.ui.chevronDown} />
                                            </button>
                                        ),
                                        content: (close) =>
                                            m(RepositoriesTree, {
                                                state: repositoriesState,
                                                tooltip: "right",
                                                options: false,
                                                active: (repository) => repository.id == base?.id,
                                                onclick: (repository, { isFoundation }) => {
                                                    if (isFoundation) {
                                                        loadLineage(repository.id, true);
                                                        close();
                                                    }
                                                },
                                            }),
                                    })
                                  : null}
                            {/** Column-level lineage: draw every column-to-column wire */}
                            {!!lineageState.data?.columns?.length && (
                                <label data-col-toggle title={$L.l1844}>
                                    <input
                                        type="checkbox"
                                        class="vp:toggle vp:toggle-primary vp:toggle-xs"
                                        checked={wiresAll}
                                        onchange={toggleWires}
                                    />
                                    {$L.l1834}
                                </label>
                            )}
                            {/** Downstream beyond tables: WorkIQ documents, wiki pages and PulseBI dashboards built on this */}
                            {from == "product" && entity?.id != null
                                ? m(LineageUsage, { kind: "product", id: String(entity.id) })
                                : base?.id && m(LineageUsage, { kind: "table", id: String(base.id) })}
                            {/* Options & Export */}
                            {m(GraphOptions, { board, tools, firstNodeID, title: `lineage_${base?.name || ""}` })}
                            {/** Dialog controls */}
                            {isDialog && m(DialogControls, { dialog: attrs, join: true })}
                        </header>
                    )}
                    {lineageState.data?.unavailable && (
                        <div role="alert" data-lineage-unavailable class="vp:alert vp:alert-warning vp:m-2">
                            {$L.l14462}
                        </div>
                    )}
                    <section class="vp:relative vp:flex" data-col-wires={wires.length ? "on" : undefined}>
                        {isFrom.picker && !lineageState.touched ? (
                            lineageState.loading ? (
                                m(SkeletonLineage)
                            ) : (
                                <div class="vp:sh-empty-notice">
                                    <i class={`${$A.icons.ui.lineage} vp:rotate-90`} />
                                    <span>{$L.l306}</span>
                                </div>
                            )
                        ) : !lineageState.touched ? (
                            /** Skeleton List */
                            m(SkeletonLineage)
                        ) : !lineageState.data ? (
                            /** No Data */
                            m(NoData, { state: lineageState, action: (response) => setNodesAndEdges(response, true) })
                        ) : (
                            m(GraphBoard, {
                                resize,
                                navigation,
                                edges: [...graphEdges, ...usageEdges],
                                links: [
                                    ...graphLinks,
                                    ...usageEdges.map((id) => ({ id, className: "usage-wire" })),
                                    ...wires,
                                ],
                                // column wires need room between the tables to fan out readably
                                fitScale: wires.length > 0, // expanded tables are tall: zoom out so every wire end shows
                                gaps: wires.length
                                    ? { x: mini ? 8 : 14, y: board.gaps.y }
                                    : mini
                                      ? { x: 2, y: 2 }
                                      : board.gaps,
                                direction: board.direction,
                                curvature: board.curvature,
                                onMount: (_tools) => (tools = _tools),
                                nodes: graphNodes
                                    .map((repository) => {
                                        const isBase = repository.id == base?.id,
                                            { id, type, note, platform, definitions } = repository,
                                            { icons, items } = $A.computed.repository(type),
                                            isTypeJob = type == "job";
                                        return {
                                            id,
                                            isBase,
                                            element: (
                                                <div data-node-base={isBase} oncreate={drawAfterTraverse}>
                                                    {isBase && <b>{$L.l236}</b>}
                                                    {/** Sources (tail) */}
                                                    {m(traverse.Anchor, { id, objects: "sources" })}
                                                    {/** Targets (head) */}
                                                    {m(traverse.Anchor, { id, objects: "targets" })}
                                                    {/** Repository avatar and type */}
                                                    {mini || (
                                                        <div data-repository-header>
                                                            {m(EntityAvatar, {
                                                                src: platform?.image,
                                                                color: `var(${$A.safe.color("repository", type)});`,
                                                                symbol: $A.safe.icon(
                                                                    "repository",
                                                                    type,
                                                                    $A.icons.ui.archive,
                                                                ),
                                                                className: "vp:size-7!",
                                                                border: !platform?.image,
                                                            })}
                                                            <small>{$A.safe.label("repository", type)}</small>
                                                            {isTypeJob ||
                                                                m(RepositoryOptions, {
                                                                    entity: repository,
                                                                    omit: ["lineage"],
                                                                })}
                                                        </div>
                                                    )}
                                                    {/** Repository profile */}
                                                    {m(RepositoryProfile, {
                                                        entity: repository,
                                                        profile: {
                                                            tooltip: "top",
                                                            bold: true,
                                                            avatar: !!mini,
                                                            alternate: !!mini,
                                                        },
                                                    })}
                                                    {/** Note */}
                                                    {mini || (
                                                        <small class="vp:opacity-70">
                                                            {$U.text.ellipsis(note, 110)}
                                                        </small>
                                                    )}
                                                    {/** Repository definitions */}
                                                    {mini || isTypeJob || (
                                                        <div data-repository-definitions>
                                                            <button
                                                                onclick={() => {
                                                                    repository._expanded = !repository._expanded;
                                                                    tools.draw(id);
                                                                }}
                                                            >
                                                                <span>
                                                                    {items} :<b>{definitions?.length}</b>
                                                                </span>
                                                                <i
                                                                    class={
                                                                        repository._expanded
                                                                            ? $A.icons.ui.chevronDown
                                                                            : $A.icons.ui.chevronRight
                                                                    }
                                                                />
                                                            </button>
                                                            {repository._expanded && (
                                                                <ul>
                                                                    {definitions?.map((definition) => (
                                                                        <li
                                                                            data-col-hit={
                                                                                hits.has(
                                                                                    columnID(
                                                                                        repository.path,
                                                                                        definition?.name,
                                                                                    ),
                                                                                )
                                                                                    ? "on"
                                                                                    : undefined
                                                                            }
                                                                            onclick={() =>
                                                                                traceColumn(
                                                                                    repository.path,
                                                                                    definition?.name,
                                                                                )
                                                                            }
                                                                        >
                                                                            {/** wire anchors: fed on the left, feeds on the right */}
                                                                            <span
                                                                                data-col-anchor="in"
                                                                                data-anchor-tail={columnID(
                                                                                    repository.path,
                                                                                    definition?.name,
                                                                                )}
                                                                            />
                                                                            <span
                                                                                data-col-anchor="out"
                                                                                data-anchor-head={columnID(
                                                                                    repository.path,
                                                                                    definition?.name,
                                                                                )}
                                                                            />
                                                                            <i
                                                                                class={
                                                                                    (icons as any)[definition.type] ||
                                                                                    $A.icons.ui.pulseDT
                                                                                }
                                                                            />
                                                                            {definition?.name}
                                                                        </li>
                                                                    ))}
                                                                </ul>
                                                            )}
                                                        </div>
                                                    )}
                                                </div>
                                            ),
                                        };
                                    })
                                    .concat(
                                        /** Built on this: WorkIQ documents, wiki pages and PulseBI dashboards made from it */
                                        base
                                            ? usage.map((i) => ({
                                                  id: usageID(i),
                                                  isBase: false,
                                                  element: (
                                                      <div
                                                          data-usage-node={i.kind}
                                                          onclick={() => WorkIq.openRoute(i.route)}
                                                      >
                                                          <button disabled data-anchor-tail={usageID(i)}>
                                                              <i class={$A.icons.ui.dot} />
                                                          </button>
                                                          <div data-usage-header>
                                                              <span data-usage-icon>
                                                                  <i class={usageIcon(i.kind)} />
                                                              </span>
                                                              <small>{usageLabel(i)}</small>
                                                          </div>
                                                          <b>{i.name}</b>
                                                          <small>
                                                              {i.kind == "dashboard"
                                                                  ? $L.l2463
                                                                  : i.kind.startsWith("saved_")
                                                                    ? `${$L.l2516} ${i.kind == "saved_view" ? "view" : "table"}`
                                                                    : i.how == "research"
                                                                      ? $L.l2451
                                                                      : i.how == "dataset"
                                                                        ? $L.l2452
                                                                        : i.how == "linked"
                                                                          ? $L.l2462
                                                                          : $L.l2453}
                                                              {i.via ? ` · ${$L.l2457} ${i.via}` : ""}
                                                          </small>
                                                          {i.owner && <small class="vp:opacity-60">{i.owner}</small>}
                                                      </div>
                                                  ),
                                              }))
                                            : [],
                                    ),
                            })
                        )}
                    </section>
                </article>
            );
        },
    };
};
