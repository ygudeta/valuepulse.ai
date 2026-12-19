import m from "mithril";
import type * as echarts from "echarts";
import { $L } from "@core/locales";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { ChartBoard } from "@elements/lazyViews";
import { $U } from "@core/utilities";
import { ProductOntology } from "@modules/products/lazyProductOntology";

/**
 * The business model behind a dashboard, as a graph: the ontology entities whose data the dashboard reads
 * (solid, larger) and the entities they connect to (outlined), joined by the business relationship
 * ("Disruption —impacts→ Flight"). Compact inside the build trace; "Expand" opens it over the board with
 * zoom, hover descriptions and the relationship list.
 */

export type ModelEntity = { name: string; description?: string; table?: string; used: boolean; color?: string };
export type ModelRelationship = { from: string; verb: string; to: string; cardinality?: string; description?: string };

const usedColor = "#5070dd",
    edgeColor = "#9aa3b5";

const escapeHtml = (s = "") =>
    s.replace(/[&<>"]/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;" })[c]!);

export const buildModelGraph = (
    entities: Array<ModelEntity>,
    relationships: Array<ModelRelationship>,
    large = false,
): echarts.EChartsInitOpts => {
    const dark = !!$V.storage.theme_dark || document.documentElement.getAttribute("data-theme") == "dark",
        text = dark ? "#e5e7eb" : "#1f2937",
        muted = dark ? "#9ca3af" : "#6b7280",
        names = new Set(entities.map((e) => e.name));
    // relationships may mention an entity only by name
    relationships.forEach((r) =>
        [r.from, r.to].forEach((n) => !names.has(n) && (names.add(n), entities.push({ name: n, used: false }))),
    );
    return {
        backgroundColor: "transparent",
        tooltip: {
            trigger: "item",
            confine: true,
            backgroundColor: dark ? "#1f2430" : "#ffffff",
            borderColor: dark ? "#333a48" : "#e5e7eb",
            textStyle: { color: text, fontSize: 12 },
            extraCssText: "max-width:260px;white-space:normal;border-radius:8px;",
            formatter: (p: any) => {
                if (p.dataType == "edge") {
                    const r = p.data.rel as ModelRelationship;
                    return `<b>${escapeHtml(r.from)} ${escapeHtml(r.verb)} ${escapeHtml(r.to)}</b>${
                        r.cardinality ? ` <span style="opacity:.6">${escapeHtml(r.cardinality)}</span>` : ""
                    }${r.description ? `<br/><span style="opacity:.8">${escapeHtml(r.description)}</span>` : ""}`;
                }
                const e = p.data.entity as ModelEntity;
                return `<b>${escapeHtml(e.name)}</b> <span style="opacity:.6">${
                    e.used ? $L.l1072 : $L.l1073
                }</span>${e.description ? `<br/><span style="opacity:.8">${escapeHtml(e.description)}</span>` : ""}`;
            },
        },
        animationDurationUpdate: 300,
        series: [
            {
                type: "graph",
                layout: "force",
                roam: large,
                // inline: leave room for labels at the edges; expanded: fill the canvas
                zoom: large ? 1.6 : 0.8,
                draggable: true,
                force: {
                    repulsion: large ? 700 : 300,
                    edgeLength: large ? [120, 200] : [70, 110],
                    gravity: large ? 0.08 : 0.12,
                    layoutAnimation: true,
                },
                edgeSymbol: ["none", "arrow"],
                edgeSymbolSize: large ? 8 : 6,
                data: entities.map((e) => ({
                    id: e.name,
                    name: e.name,
                    entity: e,
                    symbolSize: e.used ? (large ? 46 : 30) : large ? 26 : 16,
                    // the entity's own ontology colour (same as the Ontology tab); read entities solid, connected outlined
                    itemStyle: e.used
                        ? {
                              color: e.color || usedColor,
                              borderColor: "#ffffff",
                              borderWidth: 2,
                              shadowBlur: 8,
                              shadowColor: "rgba(0,0,0,.18)",
                          }
                        : {
                              color: dark ? "#2a2f3b" : "#ffffff",
                              borderColor: e.color || edgeColor,
                              borderWidth: 2,
                              borderType: "dashed",
                          },
                    label: {
                        show: true,
                        position: "bottom",
                        distance: 4,
                        fontSize: large ? 13 : 10,
                        fontWeight: e.used ? 600 : 400,
                        color: e.used ? text : muted,
                    },
                })),
                links: relationships.map((r) => ({
                    source: r.from,
                    target: r.to,
                    rel: r,
                    lineStyle: { color: edgeColor, width: 1.2, curveness: 0.12, opacity: 0.9 },
                    // inline the verbs crowd a 380px panel: shown on hover there, always when expanded
                    label: {
                        show: large,
                        formatter: r.verb,
                        fontSize: large ? 11 : 8,
                        color: muted,
                        backgroundColor: dark ? "rgba(22,26,34,.85)" : "rgba(255,255,255,.85)",
                        padding: [1, 3],
                        borderRadius: 3,
                    },
                })),
                emphasis: { focus: "adjacency", lineStyle: { width: 2.5, color: usedColor } },
                blur: { itemStyle: { opacity: 0.25 }, lineStyle: { opacity: 0.1 }, label: { opacity: 0.3 } },
            } as echarts.GraphSeriesOption,
        ],
    } as echarts.EChartsInitOpts;
};

type GraphAttrs = { entities: Array<ModelEntity>; relationships: Array<ModelRelationship>; title?: string };

/** Full-size view, mounted on <body> so it sits above the board's widgets (which create their own layers). */
const Overlay = (attrs: GraphAttrs, close: () => void) => (
    <div
        class="BIOntologyOverlay"
        data-graph-overlay
        onclick={close}
        role="dialog"
        aria-modal="true"
        aria-label={attrs.title ?? $L.l1045}
    >
        <section onclick={(e: Event) => e.stopPropagation()}>
            <header>
                <b>{attrs.title ?? $L.l1045}</b>
                <span data-legend>
                    <span data-dot="used" />
                    {$L.l1072}
                    <span data-dot="related" />
                    {$L.l1073}
                </span>
                <button type="button" onclick={close} aria-label="Close">
                    <i class="vp:i-[hugeicons--cancel-01]" />
                </button>
            </header>
            <div data-body>
                {m(ChartBoard, {
                    className: "vp:h-full vp:w-full",
                    option: buildModelGraph(
                        attrs.entities.map((e) => ({ ...e })),
                        attrs.relationships,
                        true,
                    ),
                })}
                <ul>
                    {attrs.relationships.map((r) => (
                        <li>
                            <b>{r.from}</b> <i>{r.verb}</i> <b>{r.to}</b>
                            {r.cardinality && <small> {r.cardinality}</small>}
                            {r.description && <p>{r.description}</p>}
                        </li>
                    ))}
                </ul>
            </div>
        </section>
    </div>
);

export const BIOntologyGraph: m.ClosureComponent<GraphAttrs> = () => {
    let host: HTMLElement | null = null;
    const close = () => {
            if (!host) return;
            m.mount(host, null);
            host.remove();
            host = null;
            document.removeEventListener("keydown", onKey);
        },
        onKey = (e: KeyboardEvent) => e.key == "Escape" && close(),
        open = (attrs: GraphAttrs) => {
            close();
            host = document.body.appendChild(document.createElement("div"));
            document.addEventListener("keydown", onKey);
            m.mount(host, { view: () => Overlay(attrs, close) });
        };
    return {
        onremove: close,
        view: ({ attrs }) => (
            <div class="BIOntologyGraph">
                <div data-graph-frame>
                    {m(ChartBoard, {
                        className: "vp:h-64 vp:w-full",
                        option: buildModelGraph(
                            attrs.entities.map((e) => ({ ...e })),
                            attrs.relationships,
                        ),
                    })}
                    <button type="button" data-expand title={$L.l1082} onclick={() => open(attrs)}>
                        <i class={$A.icons.ui.expand} />
                        {$L.l1082}
                    </button>
                </div>
            </div>
        ),
    };
};

/* ------------------------------------------------------------------------------------------------------------
 * The same ontology view as the product's Ontology tab (ProductOntology: typed, coloured entity cards in a
 * layered layout), limited to the entities this dashboard reads and the ones they connect to.
 * ---------------------------------------------------------------------------------------------------------- */

type ModelAttrs = { productId: number | string; names: Array<string>; title?: string; fallback: GraphAttrs };

export const BIOntologyModel: m.ClosureComponent<ModelAttrs> = ({ attrs }) => {
    let host: HTMLElement | null = null,
        failed = false;
    const state = $U.http.document<VPTypeProducts.OntologyEntitiesGraph>({
            path: $V.api.endpoints.products.ontology,
            params: { id: attrs.productId },
            background: true,
        } as any),
        product = { id: attrs.productId, kit: "360" } as unknown as VPTypeProducts.ThreeSixtyLight,
        // the whole product ontology in its own layout (as on its Ontology tab): the entities this dashboard reads
        // solid, the ones they connect to faded, the rest of the model faint
        focus = () => attrs.fallback.entities.filter((e) => e.used).map((e) => e.name),
        context = () => attrs.fallback.entities.filter((e) => !e.used).map((e) => e.name),
        close = () => {
            if (!host) return;
            m.mount(host, null);
            host.remove();
            host = null;
            document.removeEventListener("keydown", onKey);
        },
        onKey = (e: KeyboardEvent) => e.key == "Escape" && close(),
        legend = () => (
            <span data-legend>
                <span data-dot="used" />
                {$L.l1072}
                <span data-dot="related" />
                {$L.l1073}
                <span data-dot="other" />
                {$L.l1395}
            </span>
        ),
        open = (title?: string) => {
            close();
            host = document.body.appendChild(document.createElement("div"));
            document.addEventListener("keydown", onKey);
            m.mount(host, {
                view: () => (
                    <div class="BIOntologyOverlay" data-graph-overlay onclick={close} role="dialog" aria-modal="true">
                        <section onclick={(e: Event) => e.stopPropagation()}>
                            <header>
                                <b>{title ?? $L.l1045}</b>
                                {legend()}
                                <button type="button" onclick={close} aria-label="Close">
                                    <i class="vp:i-[hugeicons--cancel-01]" />
                                </button>
                            </header>
                            <div data-body data-product-ontology>
                                {m(ProductOntology, {
                                    state,
                                    product,
                                    isDialog: false,
                                    free: true,
                                    mini: false,
                                    resize: "fit",
                                    readonly: true,
                                    focus: focus(),
                                    context: context(),
                                })}
                            </div>
                        </section>
                    </div>
                ),
            });
        };
    (state as any)
        .get()
        // not sliced: a subset would be laid out afresh and no longer match the product's diagram
        .then(() => m.redraw())
        .catch(() => {
            failed = true;
            m.redraw();
        });
    return {
        onremove: close,
        // the same view as the expanded one and the product's Ontology tab (icons, layout, labels), only smaller
        view: ({ attrs: { title, fallback } }) =>
            failed ? (
                m(BIOntologyGraph, fallback)
            ) : !state.data ? (
                <div class="vp:h-64 vp:w-full vp:skeleton" />
            ) : (
                <div class="BIOntologyGraph">
                    <div data-graph-frame data-product-ontology data-mini>
                        {m(ProductOntology, {
                            state,
                            product,
                            isDialog: false,
                            free: true,
                            mini: true,
                            resize: "fit",
                            readonly: true,
                            focus: focus(),
                            context: context(),
                        })}
                        <button type="button" data-expand title={$L.l1082} onclick={() => open(title)}>
                            <i class={$A.icons.ui.expand} />
                            {$L.l1082}
                        </button>
                    </div>
                </div>
            ),
    };
};
