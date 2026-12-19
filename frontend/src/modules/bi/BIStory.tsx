import m from "mithril";
import { valueColors } from "@modules/bi/BIEditColors";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { ChartBoard } from "@elements/ChartBoard";
import { widgetsOnPage } from "@modules/bi/BIBoardPages";
import { MapBoard } from "@elements/MapBoard";
import { prepareChartView, tableCellText } from "@modules/bi/BIWidgetTools";
import { tableCell } from "@modules/bi/tableRules";
import { ruleLegend } from "@modules/bi/BIWidgetsGrid";

/**
 * Present (Tableau's story): the board as a sequence of slides, full screen. A title slide with the board's headline
 * and findings, then for every page its KPIs together and one chart, map or table per slide with its insight as the caption (what the reader should
 * take from it). Arrow keys, space and the dots move between slides; Escape closes.
 */

type Slide =
    | { kind: "title" }
    | { kind: "kpis"; widgets: Array<VPTypeBI.WidgetCompound>; page?: string }
    | { kind: "chart" | "map" | "table"; widget: VPTypeBI.WidgetCompound; page?: string };

/** Every page of the board in order (the current one first is the caller's choice): KPIs together, then one slide per
 * chart, map and table. Text widgets are the board's own captions and stay out. */
const slidesOf = (board: VPTypeBI.BoardFull): Array<Slide> => {
    const pages = board.pages?.length ? board.pages : [{ id: undefined as string | undefined, name: "" }];
    const out: Array<Slide> = [{ kind: "title" }];
    for (const pg of pages) {
        const name = board.pages && board.pages.length > 1 ? pg.name : undefined;
        const widgets = (widgetsOnPage(board, pg.id) as Array<VPTypeBI.WidgetCompound>)
            .slice()
            .sort((a, b) => (a.grid?.y ?? 0) - (b.grid?.y ?? 0) || (a.grid?.x ?? 0) - (b.grid?.x ?? 0));
        const kpis = widgets.filter((w) => w.type == "kpi");
        if (kpis.length) out.push({ kind: "kpis", widgets: kpis, page: name });
        for (const w of widgets) {
            const view = (w as any).view,
                option = (w as any).option;
            if (w.type == "map" && option) out.push({ kind: "map", widget: w, page: name });
            else if (w.type == "table" && option?.rows?.length) out.push({ kind: "table", widget: w, page: name });
            else if (
                $U.data.isChart(w.type) &&
                (view?.dataset?.source?.length || view?.tree?.length || view?.graph?.nodes?.length)
            )
                out.push({ kind: "chart", widget: w, page: name });
        }
    }
    return out;
};

const NUM = /^[-+−]?[$€£]?\s?\d[\d,.]*\s?(%|[KMBkmb])?$/;

const kpiValue = (w: VPTypeBI.WidgetCompound) => {
    const o = (w as any).option ?? {};
    const n = Number(o.value);
    return isNaN(n) ? String(o.value ?? "—") : String($U.number.formatted(n, o.format));
};
/** "▲ 5.3% vs previous 30 days", as the board's KPI card says it */
const kpiChange = (w: VPTypeBI.WidgetCompound) => {
    const c = (w as any).option?.compare;
    if (!c || c.current == null || !c.previous) return null;
    const pct = ((c.current - c.previous) / Math.abs(c.previous)) * 100;
    if (!isFinite(pct)) return null;
    const good = pct >= 0 == ((c.betterWhen ?? "higher") == "higher");
    return {
        text: `${pct >= 0 ? "▲" : "▼"} ${Math.abs(pct).toFixed(1)}% vs ${$L.l3722.replace("%d%", String(c.days ?? 30))}`,
        good: Math.abs(pct) < 0.05 ? null : good,
    };
};

/** The body of a chart, map or table slide */
const slideBody = (slide: Extract<Slide, { widget: any }>, colorStore: VPTypeApp.ColorStore) => {
    if (slide.kind == "chart") {
        prepareChartView(slide.widget);
        return [
            m(ChartBoard, {
                option: $U.chart.buildOption({
                    colorStore,
                    view: (slide.widget as any).view,
                    option: (slide.widget as any).option,
                    widget: slide.widget,
                }),
            }),
            // the same icons and words as the board: colour is never the only signal
            ruleLegend(slide.widget),
        ];
    }
    if (slide.kind == "map")
        return m(MapBoard, { option: (slide.widget as any).option, display: slide.widget.display?.map });
    const o = (slide.widget as any).option as { columns?: Array<string>; rows?: Array<Array<string>> };
    const rows = (o.rows ?? []).slice(0, 15);
    const num = (o.columns ?? []).map((_, c) =>
        rows.every((r) => r[c] == null || r[c] === "" || NUM.test(String(r[c]).trim())),
    );
    return (
        <div data-story-table>
            <table class="vp:table">
                <thead>
                    <tr>
                        <th>#</th>
                        {(o.columns ?? []).map((c, i) => (
                            <th data-num={num[i] ? "" : undefined}>{c}</th>
                        ))}
                    </tr>
                </thead>
                <tbody>
                    {rows.map((r, i) => (
                        <tr>
                            <td>{i + 1}</td>
                            {r.map((cell, c) => {
                                const ruled = tableCell(
                                    slide.widget.display,
                                    o.columns ?? [],
                                    o.rows ?? [],
                                    i,
                                    c,
                                    tableCellText(
                                        cell,
                                        o.columns?.[c] ?? "",
                                        rows.map((x) => x[c]),
                                    ),
                                );
                                return (
                                    <td data-num={num[c] ? "" : undefined} {...ruled.attrs}>
                                        {ruled.content}
                                    </td>
                                );
                            })}
                        </tr>
                    ))}
                </tbody>
            </table>
            {(o.rows?.length ?? 0) > rows.length && (
                <small>
                    {rows.length} / {o.rows!.length}
                </small>
            )}
        </div>
    );
};

interface BIStory {
    board: VPTypeBI.BoardFull;
    /** start on this page's first slide */
    page?: string;
    onClose: () => void;
}

export const BIStory: m.ClosureComponent<BIStory> = ({ attrs }) => {
    const slides = slidesOf(attrs.board);
    const colorStore: VPTypeApp.ColorStore = { stop: 0, palette: (attrs as any).board?.palette, fixed: valueColors((attrs as any).board) };
    const startName = attrs.board.pages?.find((p) => p.id == attrs.page)?.name;
    let at = Math.max(
        0,
        attrs.board.pages && attrs.board.pages.length > 1 && attrs.page != attrs.board.pages[0]?.id
            ? slides.findIndex((s) => s.kind != "title" && s.page == startName)
            : 0,
    );
    const go = (i: number) => ((at = Math.max(0, Math.min(slides.length - 1, i))), m.redraw());
    const onKey = (e: KeyboardEvent) => {
        if (e.key == "Escape") attrs.onClose();
        else if (e.key == "ArrowRight" || e.key == " " || e.key == "PageDown") (e.preventDefault(), go(at + 1));
        else if (e.key == "ArrowLeft" || e.key == "PageUp") (e.preventDefault(), go(at - 1));
    };
    return {
        oncreate: () => document.addEventListener("keydown", onKey),
        onremove: () => document.removeEventListener("keydown", onKey),
        view: ({ attrs: { board, onClose } }) => {
            const slide = slides[at]!;
            const analysis = (board as any).analysis ?? {};
            return (
                <div data-bi-story>
                    <header>
                        <b>
                            {board.name}
                            {slide.kind != "title" && slide.page && <span data-story-page>{slide.page}</span>}
                        </b>
                        <small>
                            {at + 1} / {slides.length}
                        </small>
                        <button type="button" class="vp:btn vp:btn-ghost vp:btn-sm" onclick={onClose} title={$L.l3092}>
                            ✕
                        </button>
                    </header>
                    <section data-slide={slide.kind}>
                        {slide.kind == "title" && (
                            <div data-story-title>
                                <h1>{board.name}</h1>
                                {analysis.headline && <p>{analysis.headline}</p>}
                                {(analysis.findings ?? []).length > 0 && (
                                    <ul>
                                        {(analysis.findings as Array<string>).slice(0, 4).map((f) => (
                                            <li>{f}</li>
                                        ))}
                                    </ul>
                                )}
                            </div>
                        )}
                        {slide.kind == "kpis" && (
                            <div data-story-kpis>
                                <h2>{$L.l3093}</h2>
                                <div>
                                    {slide.widgets.map((w) => (
                                        <div>
                                            <small>{w.name}</small>
                                            <b>{kpiValue(w)}</b>
                                            {(() => {
                                                const ch = kpiChange(w);
                                                return (
                                                    ch && (
                                                        <em data-good={ch.good == null ? undefined : String(ch.good)}>
                                                            {ch.text}
                                                        </em>
                                                    )
                                                );
                                            })()}
                                        </div>
                                    ))}
                                </div>
                            </div>
                        )}
                        {(slide.kind == "chart" || slide.kind == "map" || slide.kind == "table") && (
                            <div data-story-chart>
                                <h2>{slide.widget.name}</h2>
                                {(slide.widget as any).insight && <p>{(slide.widget as any).insight}</p>}
                                <div data-story-canvas data-kind={slide.kind}>
                                    {/* one keyed child: every slide mounts its own chart / map */}
                                    {[m.fragment({ key: `story-${at}` }, [slideBody(slide, colorStore)])]}
                                </div>
                            </div>
                        )}
                    </section>
                    <footer>
                        <button type="button" class="vp:btn vp:btn-sm" disabled={at == 0} onclick={() => go(at - 1)}>
                            ←
                        </button>
                        <span data-story-dots>
                            {slides.map((_, i) => (
                                <button
                                    type="button"
                                    data-active={i == at}
                                    onclick={() => go(i)}
                                    aria-label={`${i + 1}`}
                                />
                            ))}
                        </span>
                        <button
                            type="button"
                            class="vp:btn vp:btn-primary vp:btn-sm"
                            disabled={at == slides.length - 1}
                            onclick={() => go(at + 1)}
                        >
                            →
                        </button>
                    </footer>
                </div>
            );
        },
    };
};
