import m from "mithril";
import { safeHtml } from "@core/html";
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
            /** Draw the newest answer's evidence graph when the tab opens (an answer brought over from PulseIQ) */
            show?: boolean;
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
                        if (!params.data?.rows) return "";
                        return `
                            <div class="vp:grid vp:font-robotoflex">
                                <b class="vp:text-xs vp:text-base-content">${esc(params.data.display)}</b>
                                <b class="vp:text-xsd" style="color:${params.color}">${esc(params.data.category)}</b>
                                <table class="vp:table vp:table-xs vp:[&_td]:pl-0 vp:[&_th]:pr-0">
                                    <tbody>${rowsHtml(params.data.rows)}</tbody>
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
                        /** all entities, so an entity keeps its colour whichever ones the graph shows */
                        categories: entities.map(({ name }) => ({ name })),
                        data: nodes.map(({ key, name, values, fields, entity: group }) => {
                            const node = groupMap.get(group || ""),
                                attributes = node?.attributes || [],
                                displayName = node?.[display.property] as string | undefined,
                                /** the label: a source column (the picker lists the table's columns); older choices named an attribute */
                                picked =
                                    !displayName || displayName == display.initial
                                        ? undefined
                                        : (fieldOf(fields, displayName) ??
                                          values?.[attributes.findIndex((attribute) => attribute.name == displayName)]),
                                label = niceLabel(String(picked ?? name ?? "").trim() || name) as never;
                            entity._labels.push(label);
                            return {
                                id: key,
                                rows: sourceRows(node, fields, attributes, values ?? []),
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
            entities.map(({ key }, i) => [key, graphPalette[i % graphPalette.length]]),
        );
        return option;
    };

/** A source row's value by column name (the source's casing may differ) */
const fieldOf = (fields: Record<string, unknown> | null | undefined, column: string) => {
    if (!fields) return undefined;
    if (column in fields) return fields[column];
    const k = Object.keys(fields).find((x) => x.toLowerCase() == column.toLowerCase());
    return k == undefined ? undefined : fields[k];
};

/**
 * What a node holds, as the source has it: every column of the entity's table with its catalog label
 * ("Minimum Fill Rate (%)" · MIN_FILL_RATE_PCT). Falls back to the ontology's attributes when the row isn't there.
 */
const sourceRows = (
    entity: VPTypeProducts.OntologyEntityNode | undefined,
    fields: Record<string, unknown> | null | undefined,
    attributes: Array<{ name: string }> = [],
    values: ArrayLike<unknown> = [],
) =>
    fields && entity?.columns?.length
        ? entity.columns.map((c) => ({ label: c.label || c.name, column: c.name, value: fieldOf(fields, c.name) }))
        : attributes.map((a, i) => ({ label: a.name, column: "", value: values[i] }));

const rowsHtml = (rows: ReturnType<typeof sourceRows>) =>
    rows
        .map(
            ({ label, column, value }) =>
                `<tr><td>${esc(label)}${column ? ` <small class="vp:opacity-50">${esc(column)}</small>` : ""}</td><th>${esc(niceLabel(String(value ?? "")))}</th></tr>`,
        )
        .join("");

/** "Time Off Request 1010 · 12/19/2026 12:00:00 AM" -> "Time Off Request 1010 · Dec 19, 2026" */
export const niceLabel = (text: string) =>
    text
        .replace(/\b(\d{1,2})\/(\d{1,2})\/(\d{4})(?:[\s ]+12:00:00[\s ]*AM)?/g, (_, mo, d, y) =>
            new Date(+y, +mo - 1, +d).toLocaleDateString(undefined, {
                month: "short",
                day: "numeric",
                year: "numeric",
            }),
        )
        .replace(/\b(\d{4})-(\d{2})-(\d{2})(?:[T ]00:00:00(?:\.0+)?Z?)?\b/g, (_, y, mo, d) =>
            new Date(+y, +mo - 1, +d).toLocaleDateString(undefined, {
                month: "short",
                day: "numeric",
                year: "numeric",
            }),
        );

function esc(t: unknown) {
    return String(t ?? "").replace(
        /[&<>"]/g,
        (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;" })[c] as string,
    );
}

const measureText = (n: number) =>
    Math.abs(n) >= 10_000
        ? Intl.NumberFormat(undefined, { notation: "compact", maximumFractionDigits: 1 }).format(n)
        : n.toLocaleString(undefined, { maximumFractionDigits: 2 });

/**
 * The answer as a graph: the rows the investigation counted, linked by the path's joins.
 * The rows the question is about (last step) are large and ranked; the context they hang on is small.
 */
export const buildEvidenceGraph = (
    result: VPTypeProducts.InvestigationResult,
    entity: VPTypeProducts.OntologyEntityNode,
) => {
    const isDark = $V.storage.theme_dark,
        graph = result.graph ?? { nodes: [], edges: [] },
        entities = ((entity._entities || []) as Array<VPTypeProducts.OntologyEntityNode>).map(({ key, name }) => ({
            key,
            name,
        })),
        known = new Set(entities.map((e) => e.key));
    /** an entity the explore graph doesn't list still gets a category (after the known ones, so colours don't shift) */
    graph.nodes.forEach(
        (n) =>
            n.kind == "group" ||
            known.has(n.entity) ||
            (known.add(n.entity), entities.push({ key: n.entity, name: n.entityName })),
    );
    (entity as any)._evidenceColors = Object.fromEntries(
        entities.map(({ key }, i) => {
            const c = graphPalette[i % graphPalette.length];
            return [key, isDark && c == "#505372" ? "#a3aed6" : c];
        }),
    );
    const nameOf = new Map(entities.map((e) => [e.key, e.name])),
        /** a ranking's items are the answer (they may sit early in the path); else the last step's rows */
        rankedBy = result.ranking?.label ?? result.steps.at(-1)?.rankedBy,
        last = result.ranking?.rows?.length ? result.ranking.step : Math.max(0, ...graph.nodes.map((n) => n.step)),
        measures = graph.nodes.filter((n) => n.step == last && n.measure != null).map((n) => n.measure as number),
        lo = Math.min(...measures),
        hi = Math.max(...measures),
        perStep = new Map<number, number>();
    graph.nodes.forEach((n) => perStep.set(n.step, (perStep.get(n.step) ?? 0) + 1));
    /** the slate entry is unreadable on a dark background: a lighter tone there (same order, so colours don't shift) */
    const palette = graphPalette.map((c) => (isDark && c == "#505372" ? "#a3aed6" : c));
    const size = (n: (typeof graph.nodes)[number]) =>
        n.step == last
            ? n.measure != null && hi > lo
                ? 16 + (18 * (n.measure - lo)) / (hi - lo)
                : n.rank != null
                  ? Math.max(14, 28 - n.rank * 1.5)
                  : 18
            : perStep.get(n.step) == 1
              ? 24
              : 12;
    return {
        backgroundColor: "transparent",
        color: palette,
        legend: [
            {
                orient: "vertical",
                left: "left",
                top: "middle",
                itemGap: 15,
                itemWidth: 14,
                data: [
                    ...new Set(graph.nodes.filter((n) => n.kind != "group").map((n) => nameOf.get(n.entity) as string)),
                ],
            } as echarts.LegendComponentOption,
        ],
        tooltip: {
            trigger: "item",
            backgroundColor: "var(--color-base-100)",
            borderRadius: 8,
            formatter: (params: any) => {
                const d = params.data;
                if (d?.rows)
                    return `
                    <div class="vp:grid vp:font-robotoflex">
                        <b class="vp:text-xs vp:text-base-content">${esc(d.display)}</b>
                        <b class="vp:text-xsd" style="color:${params.color}">${esc(d.category)}</b>
                        <table class="vp:table vp:table-xs vp:[&_td]:pl-0 vp:[&_th]:pr-0"><tbody>${rowsHtml(d.rows)}</tbody></table>
                    </div>`;
                if (!d?.columns) return params.data?.label?.formatter ?? "";
                return `
                    <div class="vp:grid vp:font-robotoflex">
                        <b class="vp:text-xs vp:text-base-content">${esc(d.display)}</b>
                        <b class="vp:text-xsd" style="color:${params.color}">${d.category}</b>
                        <table class="vp:table vp:table-xs vp:[&_td]:pl-0 vp:[&_th]:pr-0"><tbody>
                        ${(d.columns as Array<string>)
                            .map(
                                (c, i) =>
                                    `<tr><td>${esc(c)} : </td><th>${esc(niceLabel(String(d.values?.[i] ?? "")))}</th></tr>`,
                            )
                            .join("")}
                        </tbody></table>
                    </div>`;
            },
        },
        series: [
            {
                type: "graph",
                layout: "force",
                roam: false,
                scaleLimit: { min: 0.1, max: 7 },
                draggable: true,
                force: { layoutAnimation: true, repulsion: 650, edgeLength: [70, 160], gravity: 0.08 },
                categories: entities.map(({ name }) => ({ name })),
                data: graph.nodes.map((n) => {
                    /** a breakdown value (a disruption type...): a neutral box the rows hang on, with its count */
                    if (n.kind == "group")
                        return {
                            id: n.key,
                            name: n.key,
                            display: n.name,
                            symbol: "roundRect",
                            symbolSize: [16 + Math.min(n.count ?? 1, 10) * 2, 16 + Math.min(n.count ?? 1, 10) * 2],
                            itemStyle: { color: isDark ? "#9ca3af" : "#6b7280", borderColor: "#fff", borderWidth: 2 },
                            label: {
                                show: true,
                                position: "top",
                                fontSize: 13,
                                fontWeight: "bold",
                                fontFamily: "RobotoFlex",
                                color: isDark ? "white" : "black",
                                formatter: `${n.name} · ${n.count ?? 0}`,
                            },
                            tooltip: { formatter: `<b>${esc(n.entityName)}</b>: ${esc(n.name)} · ${n.count ?? 0}` },
                        };
                    const ent = (entity._entities as Array<VPTypeProducts.OntologyEntityNode> | undefined)?.find(
                            (e) => e.key == n.entity,
                        ),
                        /** the column the person picked under Display properties labels the node, else its name */
                        pick = ent?.[display.property] as string | undefined,
                        picked = pick && pick != display.initial ? fieldOf(n.fields, pick) : undefined,
                        /** only rows that have the ranked value stand out (an empty value isn't a top row) */
                        top = n.step == last && n.rank != null && n.rank < 3 && n.measure != null,
                        name = niceLabel(String(picked ?? "").trim() || n.name),
                        unit = (rankedBy ?? "").replace(/\s*\(.*\)\s*$/, "").toLowerCase();
                    return {
                        id: n.key,
                        name: n.key,
                        display: name,
                        columns: n.columns,
                        values: n.values,
                        rows: n.fields
                            ? sourceRows(
                                  (entity._entities as Array<VPTypeProducts.OntologyEntityNode> | undefined)?.find(
                                      (e) => e.key == n.entity,
                                  ),
                                  n.fields,
                              )
                            : undefined,
                        category: nameOf.get(n.entity),
                        symbolSize: size(n),
                        itemStyle: top ? { borderColor: isDark ? "#fff" : "#1f2937", borderWidth: 2 } : undefined,
                        label: {
                            // the answer's rows and lone context nodes are named; the rest name themselves on hover
                            show: n.step == last || perStep.get(n.step) == 1 || top,
                            position: "right",
                            fontSize: n.step == last ? 12 : 11,
                            fontWeight: top ? "bold" : "normal",
                            fontFamily: "RobotoFlex",
                            color: isDark ? (n.step == last ? "white" : "#cbd5e1") : n.step == last ? "black" : "#374151",
                            width: 190,
                            overflow: "truncate",
                            // a halo in the page colour: lines and dots passing under a name don't run through it
                            textBorderColor: isDark ? "#1d232a" : "#ffffff",
                            textBorderWidth: 3,
                            formatter:
                                top && n.measure != null
                                    ? `${name} · ${measureText(n.measure)}${unit ? ` ${unit}` : ""}`
                                    : name,
                        },
                    };
                }),
                links: graph.edges.map(({ source, target, label }) => ({
                    source,
                    target,
                    label: {
                        show: false,
                        fontSize: 9,
                        formatter: (label || "").replace(/_/g, " ").toLowerCase(),
                        fontFamily: "RobotoFlex",
                    },
                    emphasis: { label: { show: true } },
                })),
                // labels that would sit on top of each other are hidden (hover shows them)
                labelLayout: { hideOverlap: true },
                emphasis: { focus: "adjacency", label: { show: true }, lineStyle: { width: 3, opacity: 0.9 } },
                edgeSymbol: ["none", "arrow"],
                edgeSymbolSize: 6,
                lineStyle: { color: "source", opacity: 0.45, width: 1.5, curveness: 0.05 },
                blur: {
                    itemStyle: { opacity: 0.2 },
                    lineStyle: { opacity: 0.08 },
                    label: { opacity: 0.3 },
                },
            } as echarts.GraphSeriesOption,
        ],
    } as echarts.EChartsInitOpts;
};

export const OntologyGraph: m.ClosureComponent<OntologyGraph> = ({
    attrs: {
        graph: { state, entity, summary },
    },
}) => {
    let chart: echarts.ECharts, searchRetrigger: ReturnType<typeof setTimeout>;
    /** The answer on the canvas (its evidence graph) and the path step in focus */
    let evidence: VPTypeProducts.InvestigationResult | null = null,
        focusStep: number | null = null;
    // an answer opened from a PulseIQ chat: the canvas starts on the same graph the chat drew
    if (summary.show && summary.list[0]?.investigation?.graph?.nodes?.length) evidence = summary.list[0].investigation;
    summary.show = false;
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
        /** Ask the chat: the investigation answers it, and its evidence (the rows it counted) becomes the graph. */
        ask = (asked?: string): Promise<unknown> => {
            if (asked) state.params.query = asked;
            const question = String(state.params.query ?? "").trim();
            if (question) {
                state.params.query = "";
                const item = {
                    time: new Date(),
                    query: question,
                    result: "",
                    loading: true,
                } as (typeof summary.list)[number];
                summary.list.unshift(item);
                summary.opened = true;
                investigate(
                    state.params.id as string,
                    question,
                    entity.key,
                    Number(state.params.limitroot) || undefined,
                )
                    .then((res) => {
                        item.investigation = res;
                        item.result = res.summary || res.error || "";
                        res.graph?.nodes?.length && showEvidence(res);
                    })
                    .catch((e) => (item.result = e?.response?.message || $L.l104))
                    .finally(() => {
                        item.loading = false;
                        m.redraw();
                    });
                return Promise.resolve();
            }
            /** no question: rebuild the explore graph (limits changed) */
            evidence = null;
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
    const showEvidence = (res: VPTypeProducts.InvestigationResult) => {
            evidence = res;
            focusStep = null;
            chart?.setOption(buildEvidenceGraph(res, entity) as any, { notMerge: true });
        },
        exploreAll = () => {
            evidence = null;
            focusStep = null;
            chart?.setOption(getChartOptions() as any, { notMerge: true });
        },
        indicesWhere = (match: (n: VPTypeProducts.InvestigationGraph["nodes"][number]) => boolean) =>
            (evidence?.graph?.nodes ?? []).flatMap((n, i) => (match(n) ? [i] : [])),
        lightUp = (indices: Array<number>) => {
            if (!chart) return;
            chart.dispatchAction({ type: "downplay", seriesIndex: 0 });
            indices.length && chart.dispatchAction({ type: "highlight", seriesIndex: 0, dataIndex: indices });
        },
        /** a path step picked (ribbon or answer card): its rows stand out, the rest fades */
        onStep = (index: number) => {
            if (!evidence) return;
            focusStep = focusStep == index ? null : index;
            lightUp(focusStep == null ? [] : indicesWhere((n) => n.step == index));
        },
        /** a sentence hovered: the rows it names light up */
        onHover = (text: string | null) => {
            if (!evidence) return;
            if (!text) return lightUp(focusStep == null ? [] : indicesWhere((n) => n.step == focusStep));
            const t = text.toLowerCase();
            lightUp(
                indicesWhere((n) => {
                    const name = niceLabel(n.name).toLowerCase();
                    return name.length > 2 && t.includes(name);
                }),
            );
        };
    const redrawOnFullscreen = () => m.redraw();
    /**
     * A limit slider was released. The explore graph reloads with the new limits; an answer on screen is asked again so
     * its graph starts from that many top rows (the counts don't change: they always cover all the data).
     */
    const applyLimits = (root: boolean) => {
        if (evidence) {
            if (root) ask(evidence.question);
            return;
        }
        state.params.query = "";
        getGraph().then(() => chart?.setOption(getChartOptions() as any, { notMerge: true }));
    };
    state.touched || getGraph();
    return {
        oncreate: () => document.addEventListener("fullscreenchange", redrawOnFullscreen),
        onremove: () => {
            clearTimeout(searchRetrigger);
            document.removeEventListener("fullscreenchange", redrawOnFullscreen);
            document.fullscreenElement && document.exitFullscreen();
        },
        view: () => {
            const side = summary.opened && summary.list.length > 0,
                asking = summary.list.find((i) => i.loading),
                colors = ((entity as any)._evidenceColors ?? {}) as Record<string, string>;
            return (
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
                            <div
                                class={`vp:absolute vp:left-1/2 vp:z-1 vp:-translate-x-1/2 vp:rounded-lg ${evidence ? "vp:hidden" : ""}`}
                            >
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
                            {/** The answer's path over its graph: pick a step to focus it, or go back to exploring */}
                            {/** While a question runs: say so on the graph, and fade the graph that's about to be replaced */}
                            {asking && (
                                <div data-evidence-bar data-loading data-side={side ? "" : undefined}>
                                    <span data-eyebrow>
                                        <i class={$A.icons.ui.spinnerRing} />
                                        {$L.l5233}
                                    </span>
                                    <b>{asking.query}</b>
                                    <small>{$L.l5234}</small>
                                </div>
                            )}
                            {evidence && !asking && (
                                <div data-evidence-bar data-side={side ? "" : undefined}>
                                    <span data-eyebrow>
                                        <i class={$A.icons.ui.sparkleFill} />
                                        {$L.l5220}
                                    </span>
                                    <div data-evidence-path>
                                        {evidence.steps.map((s, i) => [
                                            i > 0 && (
                                                <i class={`${$A.icons.ui.arrowRight} vp:shrink-0 vp:text-ash/60`} />
                                            ),
                                            <button
                                                type="button"
                                                aria-pressed={String(focusStep == s.index)}
                                                title={s.filters.join(" · ")}
                                                onclick={() => onStep(s.index)}
                                            >
                                                <em
                                                    style={`background:${colors[s.entity] ?? "var(--color-primary)"}`}
                                                />
                                                {s.entityName}
                                                <b>{(s.count ?? 0).toLocaleString()}</b>
                                            </button>,
                                        ])}
                                        <button type="button" data-explore-all onclick={exploreAll}>
                                            <i class="vp:i-[hugeicons--hierarchy-circle-01]" />
                                            {$L.l5221}
                                        </button>
                                    </div>
                                    <small>{$L.l5226}</small>
                                </div>
                            )}
                            {/** Full screen: the graph and its answer panel take the whole screen (Esc leaves) */}
                            {m(FloatingPopper, {
                                options: { mode: "tooltip", placement: "right" },
                                anchor: (
                                    <button
                                        type="button"
                                        data-graph-fullscreen
                                        class="vp:btn vp:btn-square vp:btn-ghost vp:btn-sm"
                                        aria-label={document.fullscreenElement ? $L.l3465 : $L.l2158}
                                        onclick={(event: Event) => {
                                            const panel = (event.currentTarget as HTMLElement).closest(
                                                "[data-entity-preview]",
                                            );
                                            if (document.fullscreenElement) document.exitFullscreen();
                                            else panel?.requestFullscreen?.();
                                        }}
                                    >
                                        <i
                                            class={
                                                document.fullscreenElement
                                                    ? "vp:i-[hugeicons--arrow-shrink-02]"
                                                    : "vp:i-[hugeicons--arrow-expand-02]"
                                            }
                                        />
                                    </button>
                                ),
                                content: document.fullscreenElement ? $L.l3465 : $L.l2158,
                            })}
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
                                option: evidence ? buildEvidenceGraph(evidence, entity) : getChartOptions(),
                                className: `vp:grow vp:transition-opacity ${side ? "vp:mr-[min(32rem,46%)]" : ""} ${asking ? "vp:opacity-25" : ""}`,
                            })}
                            {/** Bottom tools */}
                            <div data-graph-tools data-side={side ? "" : undefined}>
                                {!!summary.list.length && (
                                    <div data-graph-summary data-expanded={summary.expanded ? "" : undefined}>
                                        {/** Grow / shrink the chat */}
                                        {summary.opened &&
                                            !side &&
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
                                                            summary.opened
                                                                ? side
                                                                    ? $A.icons.ui.chevronRight
                                                                    : $A.icons.ui.chevronDown
                                                                : $A.icons.ui.chevronUp
                                                        }
                                                    />
                                                </button>
                                            ),
                                            content: summary.opened ? $L.l5231 : $L.l5232,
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
                                                            [
                                                                investigation !== evidence &&
                                                                !!investigation.graph?.nodes?.length ? (
                                                                    <button
                                                                        type="button"
                                                                        data-show-graph
                                                                        class="vp:btn vp:w-fit vp:btn-soft vp:btn-primary vp:btn-xs"
                                                                        onclick={() => showEvidence(investigation)}
                                                                    >
                                                                        <i class="vp:i-[hugeicons--hierarchy-circle-01]" />
                                                                        {$L.l5224}
                                                                    </button>
                                                                ) : null,
                                                                m(InvestigationAnswer, {
                                                                    productId: state.params.id as string,
                                                                    result: investigation,
                                                                    onAsk: (q: string) => ask(q),
                                                                    onStep: (i: number) => {
                                                                        investigation !== evidence &&
                                                                            investigation.graph?.nodes?.length &&
                                                                            showEvidence(investigation);
                                                                        onStep(i);
                                                                    },
                                                                    onHover: (t: string | null) =>
                                                                        investigation === evidence && onHover(t),
                                                                }),
                                                            ]
                                                        ) : (
                                                            <div class="vp:sh-prose vp:text-sm vp:[&_*:last-child]:mb-0">
                                                                {m.trust(safeHtml(Marked.parse(result, { async: false })))}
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
                                                        {(
                                                            entity._entities as Array<VPTypeProducts.OntologyEntityNode>
                                                        ).map((group) => {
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
                                                                                ...(group.columns?.length
                                                                                    ? group.columns.map((c) => ({
                                                                                          id: c.name,
                                                                                          name: c.label
                                                                                              ? `${c.name} · ${c.label}`
                                                                                              : c.name,
                                                                                      }))
                                                                                    : group.attributes.map(
                                                                                          ({ name }) => ({
                                                                                              id: name,
                                                                                              name,
                                                                                          }),
                                                                                      )),
                                                                            ],
                                                                            /** relabel the graph on screen: the answer's evidence, or the explore graph */
                                                                            onChange: () =>
                                                                                evidence
                                                                                    ? chart.setOption(
                                                                                          buildEvidenceGraph(
                                                                                              evidence,
                                                                                              entity,
                                                                                          ) as any,
                                                                                          { notMerge: true },
                                                                                      )
                                                                                    : chart.setOption(
                                                                                          getChartOptions(),
                                                                                      ),
                                                                        })}
                                                                    </div>
                                                                ),
                                                            });
                                                        })}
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
                                                                /** released: the graph on screen follows the new limit */
                                                                onchange={() => applyLimits(true)}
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
                                                                /** released: the graph on screen follows the new limit */
                                                                onchange={() => applyLimits(false)}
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
                                                        state.loading
                                                            ? $A.icons.ui.spinnerRing
                                                            : $A.icons.ui.sparkleFill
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
            );
        },
    };
};
