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
import { GraphBoard, type GraphTools } from "@elements/GraphBoard";
import { ProductProfile } from "@modules/products/ProductProfile";
import { RepositoriesTree } from "@modules/repositories/RepositoriesTree";
import { RepositoryProfile } from "@modules/repositories/RepositoryProfile";
import { RepositoryOptions } from "@modules/repositories/RepositoryOptions";
import { ColumnLineage } from "@modules/repositories/ColumnLineage";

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
        firstNodeID = undefined as string | undefined;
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
        setNodesAndEdges = ({ base, sources, targets }: VPTypeRepositories.Lineage, fresh = false) => {
            if (fresh) {
                nodes.clear();
                edges.clear();
                traverse.loaded.clear();
                traverse.loading.clear();
            }
            fresh && (base._expanded = true); //Base is expanded initially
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
                delete lineageState.data;
                lineageState.touched = false;
                delete lineageState.params.objects;
            }
            lineageState.get({ drop: true }).then((response) => response && setNodesAndEdges(response, fresh));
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
    getFreshLineage();
    return {
        view: ({ attrs: { free, mini, resize, navigation } }) => {
            const base = lineageState.data?.base;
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
                            {/* Options & Export */}
                            {m(GraphOptions, { board, tools, firstNodeID, title: `lineage_${base?.name || ""}` })}
                            {/** Dialog controls */}
                            {isDialog && m(DialogControls, { dialog: attrs, join: true })}
                        </header>
                    )}
                    <section class="vp:relative vp:flex">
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
                                edges: graphEdges,
                                links: graphLinks,
                                gaps: mini ? { x: 2, y: 2 } : board.gaps,
                                direction: board.direction,
                                curvature: board.curvature,
                                onMount: (_tools) => (tools = _tools),
                                nodes: graphNodes.map((repository) => {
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
                                                    <small class="vp:opacity-70">{$U.text.ellipsis(note, 110)}</small>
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
                                                                    <li>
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
                                }),
                            })
                        )}
                        {/** Column-level lineage of the base table */}
                        {lineageState.data && base?.type != "job" && [
                            m(ColumnLineage, {
                                key: base?.id,
                                columns: lineageState.data.columns,
                                refreshedAt: lineageState.data.refreshedAt,
                                mini,
                            }),
                        ]}
                    </section>
                </article>
            );
        },
    };
};
