import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { ChartBoard } from "@elements/ChartBoard";
import { widgetsOnPage } from "@modules/bi/BIBoardPages";

/**
 * Present (Tableau's story): the board as a sequence of slides, full screen. A title slide with the board's headline
 * and findings, the KPIs together, then one chart per slide with its insight as the caption (what the reader should
 * take from it). Arrow keys, space and the dots move between slides; Escape closes.
 */

type Slide =
    | { kind: "title" }
    | { kind: "kpis"; widgets: Array<VPTypeBI.WidgetCompound> }
    | { kind: "chart"; widget: VPTypeBI.WidgetCompound };

const slidesOf = (board: VPTypeBI.BoardFull, page?: string): Array<Slide> => {
    const widgets = widgetsOnPage(board, page) as Array<VPTypeBI.WidgetCompound>;
    const kpis = widgets.filter((w) => w.type == "kpi");
    const charts = widgets.filter(
        (w) => w.type != "kpi" && w.type != "html" && (w as any).view?.dataset?.source?.length,
    );
    return [
        { kind: "title" },
        ...(kpis.length ? [{ kind: "kpis", widgets: kpis } as Slide] : []),
        ...charts.map((widget) => ({ kind: "chart", widget }) as Slide),
    ];
};

const kpiValue = (w: VPTypeBI.WidgetCompound) => {
    const o = (w as any).option ?? {};
    const n = Number(o.value);
    return isNaN(n) ? String(o.value ?? "—") : String($U.number.formatted(n, o.format));
};

interface BIStory {
    board: VPTypeBI.BoardFull;
    page?: string;
    onClose: () => void;
}

export const BIStory: m.ClosureComponent<BIStory> = ({ attrs }) => {
    let at = 0;
    const slides = slidesOf(attrs.board, attrs.page);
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
                        <b>{board.name}</b>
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
                                        </div>
                                    ))}
                                </div>
                            </div>
                        )}
                        {slide.kind == "chart" && (
                            <div data-story-chart>
                                <h2>{slide.widget.name}</h2>
                                {(slide.widget as any).insight && <p>{(slide.widget as any).insight}</p>}
                                <div data-story-canvas>
                                    {m(ChartBoard, {
                                        key: `story-${at}`,
                                        option: $U.chart.buildOption({
                                            view: (slide.widget as any).view,
                                            option: (slide.widget as any).option,
                                            widget: slide.widget,
                                        }),
                                    })}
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
