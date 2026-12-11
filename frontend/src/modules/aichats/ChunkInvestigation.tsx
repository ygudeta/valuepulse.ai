import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { ChartBoard } from "@elements/ChartBoard";
import { InvestigationAnswer } from "@modules/products/OntologyInvestigation";
import { buildEvidenceGraph, niceLabel } from "@modules/products/OntologyGraph";

/**
 * A PulseIQ answer traced through the product's ontology: the headline, a KPI card for every step of the path
 * (14 ground stops → 3,958 disruptions → 3,827 flights), the ranking, the explanation and the SQL of each step,
 * then the answer as a graph (every node a row the answer counted, every line a real link between two rows).
 * Picking a step card or hovering a sentence lights up its rows in the graph.
 */
export const ChunkInvestigation: m.ClosureComponent<{
    chunk: VPTypeAIChats.ChunkInvestigation;
    action?: VPTypeAIChats.ResponseAction;
}> = ({ attrs }) => {
    const result = attrs.chunk.data;
    // the graph only needs the entities it draws (colours by order); no ontology state is required
    const entity = { _entities: [] } as unknown as VPTypeProducts.OntologyEntityNode;
    const base = buildEvidenceGraph(result, entity) as any;
    const colors = ((entity as any)._evidenceColors ?? {}) as Record<string, string>;
    /** the Graph tab's layout, made to fit a chat card: zoom/pan on, pulled together; looser when maximized */
    const optionFor = (big: boolean) => {
        // no legend: the step pills above the graph carry each entity's colour, so the graph gets the whole width
        const o = { ...base, legend: [], series: (base.series ?? []).map((x: any) => ({ ...x })) };
        const g = o.series[0];
        if (g) {
            const n = g.data?.length ?? 0;
            g.roam = true;
            g.scaleLimit = { min: 0.3, max: 4 };
            g.zoom = big ? 1 : n > 30 ? 0.7 : 0.85;
            g.force = {
                ...(g.force ?? {}),
                // a small graph spreads out: its names (up to 190px, to the right) overlapped when pulled tight
                repulsion: big ? 520 : n > 30 ? 240 : n > 16 ? 360 : 440,
                edgeLength: big ? [70, 150] : n > 16 ? [40, 100] : [50, 110],
                gravity: big ? 0.12 : n > 16 ? 0.3 : 0.24,
                // laid out before it is drawn, so names that would land on each other are hidden (hover shows them);
                // while animating, the overlap check ran on the first positions and names ended up on top of each other
                layoutAnimation: false,
            };
            g.labelLayout = { hideOverlap: true };
        }
        return o;
    };
    const option = optionFor(false);
    const relayout = () =>
        requestAnimationFrame(() => {
            if (!chart) return;
            chart.resize();
            chart.setOption(optionFor(expanded), { notMerge: true });
        });
    const onKey = (e: KeyboardEvent) => e.key == "Escape" && expanded && ((expanded = false), relayout(), m.redraw());
    let chart: any = null,
        focus: number | null = null,
        expanded = false,
        opening = false;
    const nodes = result.graph?.nodes ?? [];
    const indices = (match: (n: (typeof nodes)[number]) => boolean) => nodes.flatMap((n, i) => (match(n) ? [i] : []));
    const lightUp = (list: Array<number>) => {
        if (!chart) return;
        chart.dispatchAction({ type: "downplay", seriesIndex: 0 });
        list.length && chart.dispatchAction({ type: "highlight", seriesIndex: 0, dataIndex: list });
    };
    const onStep = (index: number) => {
        focus = focus == index ? null : index;
        lightUp(focus == null ? [] : indices((n) => n.step == index));
    };
    const onHover = (text: string | null) => {
        if (!text) return lightUp(focus == null ? [] : indices((n) => n.step == focus));
        const t = text.toLowerCase();
        lightUp(indices((n) => niceLabel(n.name).length > 2 && t.includes(niceLabel(n.name).toLowerCase())));
    };
    const openOntology = async () => {
        opening = true;
        try {
            const [{ ProductOntology }, r] = await Promise.all([
                import("@modules/products/ProductOntology"),
                $U.http.query<any>({ url: `/products/${attrs.chunk.productId}`, background: true } as any),
            ]);
            const product = r?.data ?? r;
            if (product?.id) $U.dialog.open(ProductOntology, { product, investigation: result });
        } finally {
            opening = false;
            m.redraw();
        }
    };
    return {
        oncreate: () => document.addEventListener("keydown", onKey),
        onremove: () => document.removeEventListener("keydown", onKey),
        view: ({ attrs: { chunk, action } }) => (
            <li data-chunk-investigation>
                <header data-traced>
                    <i class="vp:i-[hugeicons--hierarchy-square-03]" />
                    {chunk.title && <b>{chunk.title}</b>}
                    <span>
                        {$L.l5347.replace("%product%", chunk.productName || $L.l5348)}
                        {result.source ? ` · ${result.source}` : ""}
                    </span>
                    {result.timings?.total != null && !result.cached && (
                        <small>{(result.timings.total / 1000).toFixed(1)} s</small>
                    )}
                </header>
                {m(InvestigationAnswer, {
                    productId: chunk.productId,
                    result,
                    onAsk: (q) => action?.({ type: "followup", prompt: q, reference: q } as any),
                    onStep,
                    onHover,
                })}
                {nodes.length > 0 && (result.steps.length > 1 || !!result.ranking?.rows?.length) && (
                    <section data-answer-graph data-expanded={expanded ? "" : undefined}>
                        <div data-answer-graph-head>
                            <b>{$L.l5349}</b>
                            <span data-answer-graph-path>
                                {result.steps.map((s, i) => [
                                    i > 0 && <i class="vp:i-[hugeicons--arrow-right-01]" />,
                                    <button
                                        type="button"
                                        aria-pressed={String(focus == s.index)}
                                        onclick={() => onStep(s.index)}
                                    >
                                        <span data-dot style={{ background: colors[s.entity] ?? "currentColor" }} />
                                        {s.entityName}
                                        <small>{s.count?.toLocaleString() ?? "—"}</small>
                                    </button>,
                                ])}
                            </span>
                            <span data-spacer />
                            <button type="button" title={$L.l5350} onclick={() => ((expanded = !expanded), relayout())}>
                                <i class={expanded ? "vp:i-[hugeicons--arrow-shrink-02]" : "vp:i-[hugeicons--arrow-expand-02]"} />
                            </button>
                            <button type="button" disabled={opening} onclick={openOntology}>
                                <i class="vp:i-[hugeicons--share-08]" />
                                {$L.l5351}
                            </button>
                        </div>
                        <small data-answer-graph-note>{$L.l5352}</small>
                        {m(ChartBoard, {
                            option: option as any,
                            className: "vp:w-full vp:grow",
                            onMount: (c: any) => (chart = c),
                        })}
                    </section>
                )}
            </li>
        ),
    };
};
