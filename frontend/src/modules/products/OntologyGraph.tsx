import m from "mithril";
import * as Marked from "marked";
import * as echarts from "echarts";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { ChartBoard } from "@elements/ChartBoard";
import { FormRadios } from "@elements/FormRadios";
import { FloatingPopper } from "@elements/FloatingPopper";
import { SkeletonOntology } from "@modules/products/ProductOntology";
import { InvestigationAnswer, investigate } from "@modules/products/OntologyInvestigation";

interface OntologyGraph {
    graph: {
        summary: {
            list: Array<{
                query?: string;
                result: string;
                time: VPTypeApp.DateTime;
                /** A question is answered as an investigation path (bottom line + traced steps). */
                investigation?: VPTypeProducts.InvestigationResult;
                loading?: boolean;
            }>;
            opened: boolean;
            /** Chat panel grown to most of the graph's height */
            expanded?: boolean;
        };
        entity: VPTypeProducts.OntologyEntityNode;
        state: VPTypeApp.ArchetypeState<VPTypeProducts.OntologyItemsGraph>;
    };
}

const display = {
        property: "_display",
        initial: "name",
        label: $L.l064,
    },
    /** ECharts v6 theme palette (same for default & dark) */
    graphPalette = [
        "#5070dd",
        "#b6d634",
        "#505372",
        "#ff994d",
        "#0ca8df",
        "#ffd10a",
        "#fb628b",
        "#785db0",
        "#3fbe95",
    ] as const,
    buildGraph = ({
        graph,
        entity,
        circle = 4,
    }: {
        graph: VPTypeProducts.OntologyItemsGraph;
        entity: VPTypeProducts.OntologyEntityNode;
        circle?: number;
    }) => {
        entity._labels = [];
        const isDark = $V.storage.theme_dark,
            { nodes, edges } = graph,
            entities = (entity._entities || []) as Array<VPTypeProducts.OntologyEntityNode>,
            present = new Set(nodes.map((node) => node.entity)),
            groups = entities.filter((group) => present.has(group.key)),
            groupMap = new Map(groups.map((group) => [group.key, group])),
            option = {
                backgroundColor: "transparent",
                toolbox: {
                    left: 0,
                    bottom: 0,
                    orient: "horizontal",
                    feature: {
                        restore: { title: $L.l495 },
                    },
                },
                legend: [
                    {
                        //icon: "circle",
                        orient: "vertical",
                        left: "left",
                        top: "middle",
                        itemGap: 15,
                        type: "scroll",
                        itemWidth: 14,
                        data: groups.map(({ name }) => name),
                        bottom: 50,
                    } as echarts.LegendComponentOption,
                ],
                tooltip: {
                    trigger: "item",
                    backgroundColor: "var(--color-base-100)",
                    borderRadius: 8,
                    formatter: (params: any) => {
                        if (!params.data) return "";
                        const attributes = params.data.attributes as Array<{
                            name: string;
                            value: VPTypeProducts.OntologyItemValues;
                        }>;
                        if (!attributes) return "";
                        return `
                            <div class="vp:grid vp:font-robotoflex">
                                <b class="vp:text-xs vp:text-base-content">${params.data.display}</b>
                                <b class="vp:text-xsd" style="color:${params.color}">${params.data.category}</b>
                                <table class="vp:table vp:table-xs vp:[&_td]:pl-0 vp:[&_th]:pr-0">
                                    <tbody>
                                        ${attributes
                                            .map(
                                                ({ name, value }) => `
                                                <tr>
                                                    <td>${name} : </td>
                                                    <th>${value}</th>
                                                </tr>
                                        `,
                                            )
                                            .join("")}
                                    </tbody>  
                                </table>
                            </div>
                        `;
                    },
                },
                series: [
                    {
                        type: "graph",
                        layout: "force",
                        /** Built-in roam only activates inside the series view rect (containPoint),
                         *  leaving dead zones on empty canvas. Disabled here and driven manually from
                         *  canvas-level events in onMount so zoom/pan works on the whole canvas.
                         *  scaleLimit is still honored by the dispatched graphRoam action. */
                        roam: false,
                        scaleLimit: { min: 0.1, max: 7 },
                        draggable: true,
                        force: {
                            layoutAnimation: nodes.length < 500 && edges.length < 200,
                            repulsion: 800,
                            edgeLength: [80, 180],
                            gravity: 0.05,
                        },
                        categories: groups.map(({ name }) => ({ name })),
                        data: nodes.map(({ key, name, values, entity: group }) => {
                            const node = groupMap.get(group || ""),
                                attributes = node?.attributes || [],
                                displayName = node?.[display.property] as string | undefined,
                                column =
                                    displayName && displayName != display.initial
                                        ? attributes.findIndex((attribute) => attribute.name == displayName)
                                        : -1,
                                label = String((column >= 0 ? values?.[column] : name) || name).trim() as never;
                            entity._labels.push(label);
                            return {
                                id: key,
                                attributes: attributes.map(({ name }, index) => ({ name, value: values?.[index] })),
                                name: label,
                                display: name,
                                symbolSize: circle * 3,
                                category: node?.name,
                                label: {
                                    show: true,
                                    position: "right",
                                    fontSize: 12,
                                    fontFamily: "RobotoFlex",
                                    color: isDark ? "white" : "black",
                                },
                            };
                        }),
                        links: edges.map(({ source, target, label }) => ({
                            source,
                            target,
                            label: {
                                show: true,
                                fontSize: 8,
                                formatter: label,
                                fontFamily: "RobotoFlex",
                                distance: 4,
                            },
                        })),
                        emphasis: {
                            focus: "adjacency",
                            lineStyle: { width: 3 },
                        },
                        blur: {
                            itemStyle: { color: isDark ? "#333" : "#ccc", opacity: 0.3 },
                            lineStyle: { opacity: 0.1 },
                            label: { show: false },
                        },
                    } as echarts.GraphSeriesOption,
                ],
            } as echarts.EChartsInitOpts;
        entity._groupColors = Object.fromEntries(
            groups.map(({ key }, i) => [key, graphPalette[i % graphPalette.length]]),
        );
        return option;
    };

export const OntologyGraph: m.ClosureComponent<OntologyGraph> = ({
    attrs: {
        graph: { state, entity, summary },
    },
}) => {
    let chart: echarts.ECharts, searchRetrigger: ReturnType<typeof setTimeout>;
    const getChartOptions = () => (state.data ? buildGraph({ graph: state.data, entity }) : {}),
        getGraph = () =>
            state.get().then((response) => {
                response.summary &&
                    summary.list.unshift({
                        time: new Date(),
                        query: state.params.query as string,
                        result: response.summary,
                    });
                /** Cleanup duplicates & missing */
                const nodesMap = new Map() as Map<string, VPTypeProducts.OntologyItemNode>,
                    edgesMap = new Map() as Map<string, VPTypeProducts.OntologyEdge>;
                response.nodes.forEach((node) => nodesMap.set(node.key, node));
                response.edges.forEach((edge) => {
                    const { source, target } = edge;
                    nodesMap.has(source) && nodesMap.has(target) && edgesMap.set(source + $V.separator + target, edge);
                });
                response.nodes = Array.from(nodesMap.values());
                response.edges = Array.from(edgesMap.values());
                /** Initialize display property per related entity (group) */
                (entity._entities as Array<VPTypeProducts.OntologyEntityNode>)?.forEach(
                    (group) => (group[display.property] ??= display.initial),
                );
                /** Clean query */
                delete state.params.query;
            }),
        /** Ask the chat: investigation (bottom line + traced path) alongside the graph. */
        ask = (asked?: string) => {
            if (asked) state.params.query = asked;
            const question = String(state.params.query ?? "").trim();
            if (question) {
                const item = {
                    time: new Date(),
                    query: question,
                    result: "",
                    loading: true,
                } as (typeof summary.list)[number];
                summary.list.unshift(item);
                summary.opened = true;
                investigate(state.params.id as string, question, entity.key)
                    .then((res) => {
                        item.investigation = res;
                        item.result = res.summary || res.error || "";
                    })
                    .catch((e) => (item.result = e?.response?.message || $L.l104))
                    .finally(() => {
                        item.loading = false;
                        m.redraw();
                    });
            }
            return getGraph().then(() => {
                search.clear();
                chart.dispatchAction({
                    type: "legendAllSelect",
                });
                chart.setOption(getChartOptions(), {
                    notMerge: true,
                    lazyUpdate: true,
                });
            });
        },
        search = {
            execute: () => {
                const value = entity._search.trim().toLocaleLowerCase(),
                    isEmpty = value == "";
                if (isEmpty) return search.clear();
                const labels = entity._labels,
                    matchedNodeIndices = [];
                for (let i = 0; i < labels.length; i++) {
                    labels[i].toLowerCase().includes(value) && matchedNodeIndices.push(i);
                }
                chart.dispatchAction({
                    type: "highlight",
                    seriesIndex: 0,
                    batch: [
                        {
                            dataType: "node",
                            dataIndex: matchedNodeIndices,
                        },
                    ],
                });
            },
            clear: () => {
                entity._search = "";
                chart.dispatchAction({
                    type: "downplay",
                    seriesIndex: 0,
                });
            },
        };
    state.touched || getGraph();
    return {
        onremove: () => clearTimeout(searchRetrigger),
        view: () => (
            <div data-preview-body>
                {!state.touched ? (
                    /** Skeleton List */
                    m(SkeletonOntology, { mini: true })
                ) : !state.data ? (
                    /** No Data */
                    m(NoData, { state: state })
                ) : (
                    <>
                        {/** Find nodes (search) */}
                        <div class="vp:absolute vp:left-1/2 vp:z-1 vp:-translate-x-1/2 vp:rounded-lg">
                            <label class="ListSearch vp:input vp:max-w-48 vp:border-dashed vp:bg-base-200! vp:input-sm">
                                <i class={$A.icons.ui.searchLens} />
                                <input
                                    type="text"
                                    value={entity._search}
                                    placeholder={$L.l732}
                                    oninput={(event: Event) => {
                                        entity._search = (event.target as HTMLInputElement).value;
                                        search.execute();
                                    }}
                                />
                                {entity._search ? (
                                    m(FloatingPopper, {
                                        options: { mode: "tooltip" },
                                        anchor: <button class={$A.icons.ui.cancelX} onclick={search.clear} />,
                                        content: $L.l098,
                                    })
                                ) : (
                                    <i class={`${$A.icons.ui.circle} vp:opacity-0`} />
                                )}
                            </label>
                        </div>
                        {/** Graph chart */}
                        {m(ChartBoard, {
                            onMount: (_chart) => {
                                chart = _chart;
                                const onInitialRender = () => {
                                    if (!(chart.getOption() as any)?.series?.[0]?.data?.length) return; //Skip the empty pre-render
                                    chart.off("finished", onInitialRender);
                                    search.execute();
                                };
                                chart.on("finished", onInitialRender);
                                chart.on("mouseout", () => {
                                    if (!entity._search.trim()) return;
                                    clearTimeout(searchRetrigger);
                                    searchRetrigger = setTimeout(() => search.execute(), 150);
                                });
                                /** Manual roam: dispatch graphRoam from raw canvas events so wheel-zoom
                                 *  and grab-pan work on every part of the canvas (no containPoint gate).
                                 *  Node dragging is left to ECharts (event.target set on a node).
                                 */
                                const zr = chart.getZr();
                                let panning = false,
                                    lastX = 0,
                                    lastY = 0;
                                zr.on("mousewheel", (event: any) => {
                                    chart.dispatchAction({
                                        type: "graphRoam",
                                        seriesIndex: 0,
                                        zoom: (event.wheelDelta || -event.event.deltaY) > 0 ? 1.1 : 1 / 1.1,
                                        originX: event.offsetX,
                                        originY: event.offsetY,
                                    });
                                    event.event.preventDefault?.();
                                });
                                zr.on("mousedown", (event: any) => {
                                    if (event.target) return; //On a node/edge → let ECharts drag it
                                    panning = true;
                                    lastX = event.offsetX;
                                    lastY = event.offsetY;
                                });
                                zr.on("mousemove", (event: any) => {
                                    if (!panning) return;
                                    if (!event.event.buttons) {
                                        panning = false; //Button released outside the canvas
                                        return;
                                    }
                                    chart.dispatchAction({
                                        type: "graphRoam",
                                        seriesIndex: 0,
                                        dx: event.offsetX - lastX,
                                        dy: event.offsetY - lastY,
                                    });
                                    lastX = event.offsetX;
                                    lastY = event.offsetY;
                                });
                                const endPan = () => (panning = false);
                                zr.on("mouseup", endPan);
                                zr.on("globalout", endPan);
                            },
                            option: getChartOptions(),
                            className: "vp:grow",
                        })}
                        {/** Bottom tools */}
                        <div data-graph-tools>
                            {!!summary.list.length && (
                                <div data-graph-summary data-expanded={summary.expanded ? "" : undefined}>
                                    {/** Grow / shrink the chat */}
                                    {summary.opened &&
                                        m(FloatingPopper, {
                                            options: { mode: "tooltip" },
                                            anchor: (
                                                <button
                                                    data-chat-size
                                                    class="vp:btn vp:btn-square vp:btn-ghost vp:btn-xs"
                                                    aria-label={summary.expanded ? $L.l853 : $L.l852}
                                                    onclick={() => (summary.expanded = !summary.expanded)}
                                                >
                                                    <i
                                                        class={
                                                            summary.expanded
                                                                ? "vp:i-[hugeicons--arrow-shrink-02]"
                                                                : "vp:i-[hugeicons--arrow-expand-02]"
                                                        }
                                                    />
                                                </button>
                                            ),
                                            content: summary.expanded ? $L.l853 : $L.l852,
                                        })}
                                    {/** Expand / Collapse */}
                                    {m(FloatingPopper, {
                                        options: { mode: "tooltip" },
                                        anchor: (
                                            <button
                                                class="vp:join-item vp:btn vp:btn-square vp:btn-sm"
                                                onclick={() => (summary.opened = !summary.opened)}
                                            >
                                                <i
                                                    class={
                                                        summary.opened ? $A.icons.ui.chevronDown : $A.icons.ui.chevronUp
                                                    }
                                                />
                                            </button>
                                        ),
                                        content: `${summary.opened ? $L.l680 : $L.l679} ${$L.l356}`,
                                    })}
                                    {summary.opened && (
                                        <ul>
                                            {summary.list.map(({ query, result, time, investigation, loading }) => (
                                                <li>
                                                    {query && (
                                                        <div data-question>
                                                            <q>{query}</q>
                                                            <time>{$U.date.local(time)}</time>
                                                        </div>
                                                    )}
                                                    {loading ? (
                                                        <div data-thinking>
                                                            <i class={$A.icons.ui.spinnerRing} />
                                                            {$L.l837}
                                                        </div>
                                                    ) : investigation ? (
                                                        m(InvestigationAnswer, {
                                                            productId: state.params.id as string,
                                                            result: investigation,
                                                            onAsk: (q: string) => ask(q),
                                                        })
                                                    ) : (
                                                        <div class="vp:sh-prose vp:text-sm vp:[&_*:last-child]:mb-0">
                                                            {m.trust(Marked.parse(result, { async: false }))}
                                                        </div>
                                                    )}
                                                </li>
                                            ))}
                                        </ul>
                                    )}
                                </div>
                            )}
                            <fieldset disabled={state.loading} class="vp:join">
                                {m(FloatingPopper, {
                                    anchor: (
                                        <button class="vp:join-item vp:btn vp:btn-square">
                                            <i class={$A.icons.ui.config} />
                                        </button>
                                    ),
                                    items: [
                                        { id: "tooltip", mode: "tooltip", content: $L.l061 },
                                        {
                                            id: "menu",
                                            arrow: true,
                                            //opened: true,
                                            placement: "top-start",
                                            content: (
                                                <div class="vp:grid vp:gap-4 vp:p-4 vp:text-sm vp:[&_input]:radio-sm vp:[&_span]:flex vp:[&_span]:justify-between vp:[&_span]:gap-2 vp:[&_span]:text-xsd! vp:[&_span]:opacity-70">
                                                    {/** Entities' Disaply */}
                                                    <span>{$L.l728}</span>
                                                    {(entity._entities as Array<VPTypeProducts.OntologyEntityNode>).map(
                                                        (group) => {
                                                            const property = group[display.property];
                                                            return m(FloatingPopper, {
                                                                options: {
                                                                    trigger: "hover",
                                                                    placement: "right",
                                                                    arrow: true,
                                                                },
                                                                anchor: (
                                                                    <button class="vp:btn vp:-mt-2 vp:btn-block vp:px-2 vp:btn-sm">
                                                                        <em
                                                                            class="vp:size-3 vp:rounded-full"
                                                                            style={`background-color: ${entity._groupColors?.[group.key] ?? group.color};`}
                                                                        ></em>
                                                                        {group.name}
                                                                        {property == display.initial || (
                                                                            <span class="vp:font-normal vp:text-ash vp:font-stretch-ultra-condensed">
                                                                                / {$U.text.ellipsis(property, 17)}
                                                                            </span>
                                                                        )}
                                                                        <i
                                                                            class={`${$A.icons.ui.chevronRight} vp:ml-auto`}
                                                                        />
                                                                    </button>
                                                                ),
                                                                content: (
                                                                    <div class="vp:p-3 vp:text-sm vp:[&_input]:radio-sm">
                                                                        {m(FormRadios, {
                                                                            target: group,
                                                                            field: display.property,
                                                                            className: "vp:[&_div]:flex-col",
                                                                            options: [
                                                                                {
                                                                                    id: display.initial,
                                                                                    name: display.label,
                                                                                },
                                                                                ...group.attributes.map(({ name }) => ({
                                                                                    id: name,
                                                                                    name,
                                                                                })),
                                                                            ],
                                                                            onChange: () =>
                                                                                chart.setOption(getChartOptions()),
                                                                        })}
                                                                    </div>
                                                                ),
                                                            });
                                                        },
                                                    )}
                                                    {/** Limit of root nodes */}
                                                    <div class="FormControl">
                                                        <span>
                                                            {$L.l726}
                                                            <b class="vp:ml-auto">{state.params.limitroot}</b>
                                                        </span>
                                                        <input
                                                            type="range"
                                                            class="vp:range vp:range-sm"
                                                            value={state.params.limitroot}
                                                            min={1}
                                                            max={20}
                                                            step={1}
                                                            oninput={(event: Event) =>
                                                                (state.params.limitroot = (
                                                                    event.target as HTMLInputElement
                                                                ).value)
                                                            }
                                                        />
                                                    </div>
                                                    {/** Limit of branch nodes */}
                                                    <div class="FormControl">
                                                        <span>
                                                            {$L.l727}
                                                            <b class="vp:ml-auto">{state.params.limitbranch}</b>
                                                        </span>
                                                        <input
                                                            type="range"
                                                            class="vp:range vp:range-sm"
                                                            value={state.params.limitbranch}
                                                            min={1}
                                                            max={20}
                                                            step={1}
                                                            oninput={(event: Event) =>
                                                                (state.params.limitbranch = (
                                                                    event.target as HTMLInputElement
                                                                ).value)
                                                            }
                                                        />
                                                    </div>
                                                </div>
                                            ),
                                        },
                                    ],
                                })}
                                <input
                                    type="text"
                                    class="vp:join-item vp:input vp:outline-0!"
                                    placeholder={$L.l725}
                                    value={state.params.query}
                                    oninput={(event: Event) =>
                                        (state.params.query = (event.target as HTMLInputElement).value)
                                    }
                                />
                                {m(FloatingPopper, {
                                    options: { mode: "tooltip" },
                                    anchor: (
                                        <button class="vp:join-item vp:btn vp:btn-square" onclick={() => ask()}>
                                            <i
                                                class={
                                                    state.loading ? $A.icons.ui.spinnerRing : $A.icons.ui.sparkleFill
                                                }
                                            />
                                        </button>
                                    ),
                                    content: $L.l731,
                                })}
                            </fieldset>
                        </div>
                    </>
                )}
            </div>
        ),
    };
};
