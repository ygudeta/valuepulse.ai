import m from "mithril";
import { $L } from "@core/locales";
import * as Marked from "marked";
import * as htmlToImage from "html-to-image";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { WorkIq } from "@modules/workiq/workiq";
import { pdfOfJpegs, bytesOf } from "@modules/aichats/ResearchSlides";



/** A deck or report written in Work mode (the backend's WorkDoc) */
export type WorkDoc = {
    kind: "deck" | "document";
    format: "pptx" | "docx" | "pdf";
    title: string;
    subtitle?: string;
    date?: string;
    summary?: string;
    slides: Array<WorkSlide>;
    sections: Array<{ heading: string; markdown: string }>;
    sources: Array<{ n: number; title: string; url?: string; site?: string }>;
    researched?: Array<string>;
    seconds?: number;
};
type WorkSlide = {
    layout: string;
    kicker?: string;
    title: string;
    lead?: string;
    bullets?: Array<string>;
    stats?: Array<{ value: string; label: string; note?: string }>;
    columns?: Array<{ heading: string; bullets: Array<string> }>;
    steps?: Array<{ title: string; text?: string }>;
    table?: { columns: Array<string>; rows: Array<Array<string>> };
    quote?: string;
    chart?: { type: "column" | "bar" | "line"; unit?: string; title?: string; categories: Array<string>; series: Array<{ name: string; values: Array<number | null> }> };
    notes?: string;
};
type Format = "pptx" | "docx" | "pdf";

const W = 1280,
    H = 720,
    PAGE_W = 816,
    PAGE_H = 1056;

/* ---------------------------------------------------------------- the open document (one at a time, beside the chat) */

const keyOf = (d: WorkDoc) => `${d.title}|${d.date}|${d.slides?.length ?? 0}|${d.sections?.length ?? 0}`;

export const workPanel = {
    doc: null as WorkDoc | null,
    index: 0,
    saving: null as Format | null,
    downloading: null as Format | null,
    /** saved copies in WorkIQ, per document and format */
    saved: {} as Record<string, Partial<Record<Format, { id: string; name: string }>>>,
    show(doc: WorkDoc) {
        if (this.doc && keyOf(this.doc) == keyOf(doc)) return;
        this.doc = doc;
        this.index = 0;
        m.redraw();
    },
    close() {
        this.doc = null;
        m.redraw();
    },
};

export const parseDoc = (data: unknown): WorkDoc | null => {
    try {
        const d = typeof data == "string" ? JSON.parse(data) : data;
        return d && (d.slides?.length || d.sections?.length) ? ({ slides: [], sections: [], sources: [], ...d } as WorkDoc) : null;
    } catch {
        return null;
    }
};

/** the deck's slides as shown and built (the sources slide is added at the end, as in the .pptx) */
const slidesOf = (d: WorkDoc): Array<WorkSlide> => (d.sources?.length ? [...d.slides, { layout: "sources", title: "Sources" }] : d.slides);

const kindLabel = (d: WorkDoc, f: Format = d.format) => (f == "pdf" ? "PDF" : f == "pptx" ? "PowerPoint" : "Word");
const extOf = (d: WorkDoc, f: Format) => (f == "pdf" ? "pdf" : d.kind == "deck" ? "pptx" : "docx");
const fileName = (d: WorkDoc, f: Format) => `${(d.title || "PulseIQ").replace(/[^\w\- ]+/g, "").trim().slice(0, 60) || "PulseIQ"}.${extOf(d, f)}`;
const iconOf = (f: Format) => (f == "pdf" ? "vp:i-[hugeicons--pdf-02]" : f == "pptx" ? "vp:i-[hugeicons--ppt-02]" : "vp:i-[hugeicons--doc-02]");
const nativeOf = (d: WorkDoc): Format => (d.kind == "deck" ? "pptx" : "docx");
const words = (d: WorkDoc) => `${d.summary ?? ""} ${d.sections.map((s) => `${s.heading} ${s.markdown}`).join(" ")}`.split(/\s+/).filter(Boolean).length;

/* ---------------------------------------------------------------- text */

const CITES = /\s*(\[\d{1,2}\])+/g;
const strip = (t?: string) => (t ?? "").replace(CITES, "");
/** "**Lead.** text [2]" → a bold lead-in, citations left out (the slide footer names the sources) */
const rich = (t?: string) =>
    strip(t)
        .split(/(\*\*[^*]+\*\*)/)
        .filter(Boolean)
        .map((p) => (/^\*\*.+\*\*$/.test(p) ? <b>{p.slice(2, -2)}</b> : p.replace(/\*\*/g, "")));
const citesIn = (s: unknown) => Array.from(new Set(Array.from(JSON.stringify(s ?? "").matchAll(/\[(\d{1,2})\]/g)).map((x) => +x[1]))).sort((a, b) => a - b);

const esc = (t: string) => t.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;");
/** model-written markdown → html: no raw html, no links, citations as small raised numbers */
const md = (t?: string) =>
    (Marked.parse(esc(t ?? "").replace(/\[([^\]]+)\]\(([^)]*)\)/g, "$1"), { async: false }) as string).replace(
        /\[(\d{1,2})\]/g,
        "<sup data-cite>$1</sup>",
    ).replace(/<\/sup><sup data-cite>/g, ",");

/* ---------------------------------------------------------------- a slide (same design as the .pptx) */

type WorkChart = NonNullable<WorkSlide["chart"]>;
const fmtNum = (v: number, unit?: string) => {
    const a = Math.abs(v),
        n = a >= 1000 ? a.toLocaleString(undefined, { maximumFractionDigits: 0 }) : String(Math.round(a * 100) / 100),
        sign = v < 0 ? "-" : "";
    if (unit == "%") return `${sign}${n}%`;
    if (unit?.startsWith("$")) return `${sign}$${n}${unit.slice(1)}`;
    return sign + n;
};
const SERIES = ["#3b4cca", "#e07a3f", "#9aa0b5"];

/** the chart as it appears in the .pptx: bars on one baseline from zero, values labelled, no gridlines */
const ChartView: m.Component<{ chart: WorkChart }> = {
    view: ({ attrs: { chart: c } }) => {
        const values = c.series.flatMap((s) => s.values.filter((v): v is number => typeof v == "number")),
            max = Math.max(0, ...values),
            min = Math.min(0, ...values),
            span = max - min || 1,
            n = c.categories.length,
            label = c.series.length == 1 || n <= 5;
        const legend = c.series.length > 1 && (
            <div data-chart-legend>
                {c.series.map((s, k) => (
                    <span>
                        <i style={{ background: SERIES[k] }} />
                        {s.name}
                    </span>
                ))}
            </div>
        );
        if (c.type == "bar")
            return (
                <div data-chart="bar">
                    {legend}
                    {c.categories.map((cat, i) => (
                        <div data-bar-row>
                            <span data-cat>{cat}</span>
                            <div data-bar-track>
                                {c.series.map((s, k) => {
                                    const v = s.values[i];
                                    return typeof v == "number" ? (
                                        <div data-bar-line>
                                            <i style={{ width: `${(Math.abs(v) / span) * 100}%`, background: v < 0 ? "#9aa0b5" : SERIES[k] }} />
                                            {label && <b>{fmtNum(v, c.unit)}</b>}
                                        </div>
                                    ) : null;
                                })}
                            </div>
                        </div>
                    ))}
                </div>
            );
        if (c.type == "line") {
            const W2 = 1000,
                H2 = 340,
                x = (i: number) => (n == 1 ? W2 / 2 : 40 + (i * (W2 - 80)) / (n - 1)),
                y = (v: number) => H2 - 30 - ((v - min) / span) * (H2 - 70);
            return (
                <div data-chart="line">
                    {legend}
                    <svg viewBox={`0 0 ${W2} ${H2}`} preserveAspectRatio="none" aria-label={c.title ?? "chart"}>
                        <line x1="0" x2={W2} y1={y(min)} y2={y(min)} stroke="#5f6676" stroke-width="1.5" />
                        {c.series.map((s, k) => {
                            const pts = s.values.map((v, i) => (typeof v == "number" ? [x(i), y(v), v] : null)).filter(Boolean) as Array<[number, number, number]>;
                            return (
                                <g>
                                    <polyline points={pts.map((p) => `${p[0]},${p[1]}`).join(" ")} fill="none" stroke={SERIES[k]} stroke-width="4" stroke-linejoin="round" stroke-linecap="round" />
                                    {pts.map((p) => (
                                        <circle cx={p[0]} cy={p[1]} r="6" fill={SERIES[k]} />
                                    ))}
                                    {label &&
                                        pts.map((p) => (
                                            <text x={p[0]} y={p[1] - 16} text-anchor="middle">
                                                {fmtNum(p[2], c.unit)}
                                            </text>
                                        ))}
                                </g>
                            );
                        })}
                    </svg>
                    <div data-line-cats>
                        {c.categories.map((cat) => (
                            <span>{cat}</span>
                        ))}
                    </div>
                </div>
            );
        }
        return (
            <div data-chart="column">
                {legend}
                <div data-col-track>
                    {c.categories.map((_, i) => (
                        <div data-col-group>
                            {c.series.map((s, k) => {
                                const v = s.values[i];
                                return typeof v == "number" ? (
                                    <div data-col style={{ height: `${(Math.abs(v) / span) * 100}%` }}>
                                        {label && <b>{fmtNum(v, c.unit)}</b>}
                                        <i style={{ background: v < 0 ? "#9aa0b5" : SERIES[k] }} />
                                    </div>
                                ) : (
                                    <div data-col style={{ height: "0%" }} />
                                );
                            })}
                        </div>
                    ))}
                </div>
                <div data-col-cats>
                    {c.categories.map((cat) => (
                        <span>{cat}</span>
                    ))}
                </div>
            </div>
        );
    },
};

const SlideView: m.Component<{ slide: WorkSlide; doc: WorkDoc; n: number }> = {
    view: ({ attrs: { slide: s, doc, n } }) => {
        const used = Array.from(
                new Set(
                    citesIn(s)
                        .map((k) => doc.sources.find((x) => x.n == k)?.site)
                        .filter(Boolean),
                ),
            ),
            footer = (
                <footer>
                    <span>{used.length ? `${$L.l2623}: ${used.join(", ")}` : ""}</span>
                    <span>{n}</span>
                </footer>
            ),
            head = (
                <header>
                    {s.kicker && <small data-kicker>{s.kicker}</small>}
                    <h2 data-long={strip(s.title).length > 60}>{rich(s.title)}</h2>
                    {s.lead && <p data-lead>{rich(s.lead)}</p>}
                </header>
            ),
            list = (items?: Array<string>) => <ul>{(items ?? []).filter(Boolean).map((b) => <li>{rich(b)}</li>)}</ul>,
            numeric = (c: number) =>
                (s.table?.rows ?? []).length > 0 &&
                (s.table?.rows ?? []).every((r) => c >= r.length || /^[-+(]?[$€£]?[-+]?[\d.,]+\s*(%|[KMBT]|bn|m|pts?|x)?\)?$|^(n\/?a|-)$/i.test(strip(r[c]).trim()));
        let body: m.Children;
        switch (s.layout) {
            case "cover":
                return (
                    <div data-work-slide data-layout="cover" data-dark>
                        <div data-ripples>
                            {[0, 1, 2, 3, 4].map(() => (
                                <i />
                            ))}
                        </div>
                        <i data-bar />
                        <h1 data-long={(s.title || doc.title).length > 40}>{rich(s.title || doc.title)}</h1>
                        {(s.lead || doc.subtitle) && <p data-lead>{rich(s.lead || doc.subtitle)}</p>}
                        <small data-meta>
                            {doc.date} · {$L.l2901}
                        </small>
                    </div>
                );
            case "quote":
                return (
                    <div data-work-slide data-layout="quote" data-dark>
                        {s.title && <small data-kicker>{s.title}</small>}
                        <blockquote data-size={(s.quote ?? "").length < 90 ? "l" : (s.quote ?? "").length < 140 ? "m" : "s"}>{rich(s.quote)}</blockquote>
                        {footer}
                    </div>
                );
            case "stats":
                body = [
                    <div data-stats data-count={s.stats?.length} data-alone={!s.bullets?.length}>
                        {(s.stats ?? []).map((x) => (
                            <div>
                                <i />
                                <b>{x.value}</b>
                                <span>{rich(x.label)}</span>
                                {x.note && <small>{rich(x.note)}</small>}
                            </div>
                        ))}
                    </div>,
                    !!s.bullets?.length && <div data-after-stats>{list(s.bullets.slice(0, 2))}</div>,
                ];
                break;
            case "chart":
                body = (
                    <div data-chart-slide data-side={!!s.bullets?.length}>
                        <div data-chart-box>
                            {(s.chart?.title || s.chart?.unit) && (
                                <p data-chart-title>
                                    {s.chart?.title} {s.chart?.unit ? `(${s.chart.unit})` : ""}
                                </p>
                            )}
                            {s.chart && m(ChartView, { chart: s.chart })}
                        </div>
                        {!!s.bullets?.length && (
                            <div data-chart-notes>
                                {s.bullets.slice(0, 3).map((b) => (
                                    <p>{rich(b)}</p>
                                ))}
                            </div>
                        )}
                    </div>
                );
                break;
            case "columns":
                body = (
                    <div data-columns>
                        {(s.columns ?? []).map((c) => (
                            <div>
                                <h3>{c.heading}</h3>
                                {list(c.bullets)}
                            </div>
                        ))}
                    </div>
                );
                break;
            case "steps":
                body = (
                    <ol data-steps style={{ "--n": String(s.steps?.length ?? 4) }}>
                        {(s.steps ?? []).map((x, i) => (
                            <li>
                                <span>{i + 1}</span>
                                <b>{x.title}</b>
                                {x.text && <p>{rich(x.text)}</p>}
                            </li>
                        ))}
                    </ol>
                );
                break;
            case "table":
                body = (
                    <table>
                        <thead>
                            <tr>
                                {(s.table?.columns ?? []).map((c, i) => (
                                    <th data-num={i > 0 && numeric(i)}>{c}</th>
                                ))}
                            </tr>
                        </thead>
                        <tbody>
                            {(s.table?.rows ?? []).map((r) => (
                                <tr>
                                    {(s.table?.columns ?? []).map((_, i) => (
                                        <td data-num={i > 0 && numeric(i)}>{rich(r[i] ?? "")}</td>
                                    ))}
                                </tr>
                            ))}
                        </tbody>
                    </table>
                );
                break;
            case "closing":
                return (
                    <div data-work-slide data-layout="closing" data-dark>
                        {head}
                        <div data-slide-body>
                            <ol data-actions>
                                {(s.bullets ?? []).filter(Boolean).map((b, i) => (
                                    <li>
                                        <span>{String(i + 1).padStart(2, "0")}</span>
                                        <p>{rich(b)}</p>
                                    </li>
                                ))}
                            </ol>
                        </div>
                        {footer}
                    </div>
                );
            case "sources":
                return (
                    <div data-work-slide data-layout="sources">
                        <header>
                            <h2>{$L.l2286}</h2>
                        </header>
                        <ol data-source-list data-two={doc.sources.length > 8}>
                            {doc.sources.slice(0, 18).map((x) => (
                                <li>
                                    <b>{x.n}</b>
                                    <span>
                                        <strong>{x.site}</strong>, {x.url ? <a href={x.url} target="_blank" rel="noopener">{x.title}</a> : x.title}
                                    </span>
                                </li>
                            ))}
                        </ol>
                        <footer>
                            <span />
                            <span>{n}</span>
                        </footer>
                    </div>
                );
            default: {
                // parallel bold lead-ins read better as a grid of short blocks (as in the .pptx)
                const items = (s.bullets ?? []).filter(Boolean).slice(0, 5),
                    leads = items.map((b) => /^\*\*(.+?)\*\*[\s.:,-]*(.*)$/.exec(strip(b)));
                body =
                    items.length >= 2 && items.length <= 4 && leads.every((l) => l && l[1].length <= 40) ? (
                        <div data-blocks data-count={items.length}>
                            {leads.map((l) => (
                                <div>
                                    <h3>{l![1].replace(/[.:]$/, "")}</h3>
                                    <p>{l![2]}</p>
                                </div>
                            ))}
                        </div>
                    ) : (
                        <div data-bullets>{list(items)}</div>
                    );
            }
        }
        return (
            <div data-work-slide data-layout={s.layout}>
                {head}
                <div data-slide-body>{body}</div>
                {footer}
            </div>
        );
    },
};

/** a slide scaled into its box (the slide itself stays 1280×720, so the PDF is captured at full size) */
const Scaled: m.ClosureComponent<{ slide: WorkSlide; doc: WorkDoc; n: number; width?: number }> = () => {
    let box = 0;
    const ro = new ResizeObserver((e) => {
        const w = Math.round(e[0].contentRect.width);
        if (w != box) {
            box = w;
            m.redraw();
        }
    });
    return {
        oncreate: ({ dom }) => ro.observe(dom),
        onremove: () => ro.disconnect(),
        view: ({ attrs }) => {
            const w = attrs.width ?? box,
                k = w / W;
            return (
                <div data-scaled style={{ height: `${H * k}px` }}>
                    <div data-scaled-inner style={{ transform: `scale(${k})` }}>
                        {m(SlideView, attrs)}
                    </div>
                </div>
            );
        },
    };
};

/* ---------------------------------------------------------------- a report, laid out on letter pages */

const docHtml = (d: WorkDoc) => {
    const parts = [
        `<h1 data-doc-title>${esc(d.title)}</h1>`,
        d.subtitle ? `<p data-doc-subtitle>${esc(strip(d.subtitle))}</p>` : "",
        `<p data-doc-meta>${esc(d.date ?? "")} · ${$L.l2901}${d.researched?.length ? ` · ${$L.l2903}: ${esc(d.researched.join(", "))}` : ""}</p>`,
        d.summary ? `<h2>${$L.l2904}</h2><div data-doc-summary>${md(d.summary)}</div>` : "",
        ...d.sections.map((s) => `<h2>${esc(s.heading)}</h2>${md(s.markdown)}`),
        d.sources.length
            ? `<h2>${$L.l2286}</h2><ol data-doc-sources>${d.sources
                  .map((s) => `<li><b>${esc(s.site ?? "")}</b> — ${s.url ? `<a href="${esc(s.url)}" target="_blank" rel="noopener">${esc(s.title)}</a>` : esc(s.title)}</li>`)
                  .join("")}</ol>`
            : "",
    ];
    return parts.join("");
};

/** the report split into pages where it fits (a heading never ends a page) */
const DocPages: m.ClosureComponent<{ doc: WorkDoc }> = () => {
    let pages: Array<string> = [],
        laidOut = "";
    const layout = (measure: HTMLElement, html: string) => {
        if (laidOut == html) return;
        laidOut = html;
        const kids = Array.from(measure.children) as Array<HTMLElement>,
            room = PAGE_H - 96 * 2 - 24,
            out: Array<Array<string>> = [[]];
        let start = 0;
        kids.forEach((el, i) => {
            const end = i + 1 < kids.length ? kids[i + 1].offsetTop : measure.scrollHeight;
            if (end - start > room && out.at(-1)!.length) {
                const carry: Array<string> = [];
                // keep a heading with what follows it
                while (out.at(-1)!.length && /^<h[23]/.test(out.at(-1)!.at(-1)!)) carry.unshift(out.at(-1)!.pop()!);
                out.push(carry);
                start = carry.length ? kids[i - carry.length].offsetTop : el.offsetTop;
            }
            out.at(-1)!.push(el.outerHTML);
        });
        pages = out.filter((p) => p.length).map((p) => p.join(""));
        m.redraw();
    };
    return {
        view: ({ attrs: { doc } }) => {
            const html = docHtml(doc);
            return (
                <div data-doc-pages>
                    <div
                        data-doc-body
                        data-doc-measure
                        oncreate={({ dom }) => layout(dom as HTMLElement, html)}
                        onupdate={({ dom }) => layout(dom as HTMLElement, html)}
                    >
                        {m.trust(html)}
                    </div>
                    {(pages.length ? pages : [html]).map((p, i) => (
                        <div data-doc-page key={`${i}:${pages.length}`}>
                            <div data-doc-body>{m.trust(p)}</div>
                            <footer>
                                <span>{doc.title}</span>
                                <span>{i + 1}</span>
                            </footer>
                        </div>
                    ))}
                </div>
            );
        },
    };
};

/* ---------------------------------------------------------------- files */

const background = (el: HTMLElement) => getComputedStyle(el).backgroundColor || "#ffffff";

const pdfOf = async (panel: HTMLElement, d: WorkDoc) => {
    const deck = d.kind == "deck",
        nodes = Array.from(panel.querySelectorAll<HTMLElement>(deck ? "[data-pdf-slides] [data-work-slide]" : "[data-doc-page]")),
        pages: Array<{ jpeg: Uint8Array; width: number; height: number }> = [];
    for (const node of nodes) {
        const w = deck ? W : PAGE_W,
            h = deck ? H : PAGE_H,
            url = await htmlToImage.toJpeg(node, {
                quality: 0.92,
                pixelRatio: 2,
                width: w,
                height: h,
                backgroundColor: background(node),
                style: { transform: "none", margin: "0" },
                // the same system fonts as on screen, so the text wraps where it does in the preview
                skipFonts: true,
            });
        pages.push({ jpeg: bytesOf(url), width: w * 2, height: h * 2 });
    }
    return deck ? pdfOfJpegs(pages) : pdfOfJpegs(pages, 612, 792);
};

const nativeOfServer = async (d: WorkDoc, f: Format) => {
    const res = await fetch($V.api.endpoints.root + "/pulseiq/work/file", {
        method: "POST",
        credentials: "include",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ doc: d, format: f }),
    });
    if (!res.ok) throw new Error((await res.json().catch(() => null))?.message ?? res.statusText);
    return res.blob();
};

const download = async (panel: HTMLElement | null, d: WorkDoc, f: Format) => {
    if (workPanel.downloading) return;
    workPanel.downloading = f;
    m.redraw();
    try {
        const blob = f == "pdf" ? await pdfOf(panel!, d) : await nativeOfServer(d, f);
        const a = document.createElement("a");
        a.href = URL.createObjectURL(blob);
        a.download = fileName(d, f);
        a.click();
        setTimeout(() => URL.revokeObjectURL(a.href), 2000);
    } catch (e) {
        console.error(e);
        $U.toast.open({ type: "warning", message: `${$L.l2905}: ${(e as Error).message || e}` });
    } finally {
        workPanel.downloading = null;
        m.redraw();
    }
};

const save = async (panel: HTMLElement | null, d: WorkDoc, f: Format) => {
    if (workPanel.saving) return;
    workPanel.saving = f;
    m.redraw();
    try {
        let file: { id: string; name: string } | undefined;
        if (f == "pdf") {
            const blob = await pdfOf(panel!, d);
            const [up] = await WorkIq.api.upload([new File([blob], fileName(d, f), { type: "application/pdf" })]);
            file = up ? { id: String(up.id), name: up.name } : undefined;
        } else {
            const res: any = await $U.http.query({ method: "POST", url: "/pulseiq/work/save", body: { doc: d, format: f } } as any);
            const up = res?.data ?? res;
            file = up?.id ? { id: String(up.id), name: up.name } : undefined;
        }
        if (!file) throw new Error($L.l2906);
        (workPanel.saved[keyOf(d)] ??= {})[f] = file;
        $U.toast.open({ type: "success", message: `${$L.l2907}: ${file.name}` });
    } catch (e) {
        console.error(e);
        $U.toast.open({ type: "warning", message: `${$L.l2848}: ${(e as Error).message || e}` });
    } finally {
        workPanel.saving = null;
        m.redraw();
    }
};

/* ---------------------------------------------------------------- the card in the answer */

export const WorkFileCard: m.Component<{ doc: WorkDoc }> = {
    view: ({ attrs: { doc } }) => {
        const f = doc.format,
            count = doc.kind == "deck" ? `${slidesOf(doc).length} ${$L.l2908}` : `${words(doc).toLocaleString()} ${$L.l2909}`,
            open = workPanel.doc && keyOf(workPanel.doc) == keyOf(doc),
            saved = workPanel.saved[keyOf(doc)]?.[f];
        return (
            <div data-work-card data-format={f} data-open={open}>
                <button type="button" data-work-card-main onclick={() => workPanel.show(doc)}>
                    <i data-work-icon class={iconOf(f)} />
                    <span>
                        <b>{fileName(doc, f)}</b>
                        <small>
                            {kindLabel(doc)} · {count}
                            {doc.sources.length ? ` · ${doc.sources.length} ${$L.l2910}` : ""}
                        </small>
                    </span>
                    <em>{open ? $L.l1968 : $L.l1445}</em>
                </button>
                {saved ? (
                    <a class="vp:btn vp:btn-sm vp:btn-ghost vp:text-success" href={`/workiq/file/${saved.id}`} onclick={(e: Event) => (e.preventDefault(), m.route.set(`/workiq/file/${saved.id}`))}>
                        <i class="vp:i-[hugeicons--checkmark-circle-02]" />
                        {$L.l2849}
                    </a>
                ) : (
                    <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" disabled={!!workPanel.saving} onclick={() => (workPanel.show(doc), requestAnimationFrame(() => save(document.querySelector("[data-work-panel]"), doc, f)))}>
                        <i class={workPanel.saving == f ? "vp:i-[svg-spinners--ring-resize]" : "vp:i-[hugeicons--folder-add]"} />
                        {$L.l2523}
                    </button>
                )}
            </div>
        );
    },
};

/* ---------------------------------------------------------------- the panel beside the chat */

export const WorkPanel: m.ClosureComponent = () => {
    let panel: HTMLElement | null = null,
        menu: "download" | "save" | null = null,
        presenting = false;
    const go = (i: number) => {
            const d = workPanel.doc;
            if (!d) return;
            workPanel.index = Math.max(0, Math.min(slidesOf(d).length - 1, i));
            panel?.querySelector(`[data-thumb="${workPanel.index}"]`)?.scrollIntoView({ block: "nearest", behavior: "smooth" });
            m.redraw();
        },
        onkey = (e: KeyboardEvent) => {
            const d = workPanel.doc;
            if (!d || d.kind != "deck" || (e.target as HTMLElement)?.closest?.("textarea, input, [contenteditable]")) return;
            if (["ArrowRight", "ArrowDown", "PageDown", " "].includes(e.key) && (presenting || panel?.matches(":hover"))) (e.preventDefault(), go(workPanel.index + 1));
            if (["ArrowLeft", "ArrowUp", "PageUp"].includes(e.key) && (presenting || panel?.matches(":hover"))) (e.preventDefault(), go(workPanel.index - 1));
            if (e.key == "Escape" && menu) (menu = null), m.redraw();
        },
        onfs = () => {
            presenting = !!document.fullscreenElement && !!panel?.contains(document.fullscreenElement);
            m.redraw();
        },
        present = () => panel?.querySelector<HTMLElement>("[data-work-stage]")?.requestFullscreen?.().catch(() => {});
    return {
        oncreate: () => (window.addEventListener("keydown", onkey), document.addEventListener("fullscreenchange", onfs)),
        onremove: () => (window.removeEventListener("keydown", onkey), document.removeEventListener("fullscreenchange", onfs)),
        view: () => {
            const d = workPanel.doc;
            if (!d) return null;
            const deck = d.kind == "deck",
                slides = deck ? slidesOf(d) : [],
                saved = workPanel.saved[keyOf(d)] ?? {},
                formats: Array<Format> = [nativeOf(d), "pdf"];
            return (
                <aside data-work-panel oncreate={({ dom }) => (panel = dom as HTMLElement)}>
                    <header data-work-head>
                        <i data-work-icon data-format={d.format} class={iconOf(d.format)} />
                        <span data-work-title>
                            <b title={d.title}>{d.title}</b>
                            <small>
                                {kindLabel(d)} · {deck ? `${slides.length} ${$L.l2908}` : `${words(d).toLocaleString()} ${$L.l2909}`}
                                {d.seconds ? ` · ${$L.l2911} ${d.seconds >= 60 ? `${Math.floor(d.seconds / 60)}m ${Math.round(d.seconds % 60)}s` : `${Math.round(d.seconds)}s`}` : ""}
                            </small>
                        </span>
                        <nav>
                            {deck && (
                                <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={present} title={$L.l2912}>
                                    <i class="vp:i-[hugeicons--presentation-07]" />
                                    {$L.l2913}
                                </button>
                            )}
                            <div data-work-menu-wrap>
                                <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" title={$L.l2036} onclick={() => (menu = menu == "download" ? null : "download")}>
                                    <i class={workPanel.downloading ? "vp:i-[svg-spinners--ring-resize]" : "vp:i-[hugeicons--download-04]"} />
                                </button>
                                {menu == "download" && (
                                    <ul data-work-menu>
                                        <li data-menu-title>{$L.l2914}</li>
                                        {formats.map((f) => (
                                            <li>
                                                <button type="button" onclick={() => ((menu = null), download(panel, d, f))}>
                                                    <i data-format={f} class={iconOf(f)} />
                                                    {kindLabel(d, f)} <small>.{extOf(d, f)}</small>
                                                </button>
                                            </li>
                                        ))}
                                    </ul>
                                )}
                            </div>
                            <div data-work-menu-wrap data-save>
                                {saved[d.format] ? (
                                    <a class="vp:btn vp:btn-sm vp:btn-success vp:btn-soft" href={`/workiq/file/${saved[d.format]!.id}`} onclick={(e: Event) => (e.preventDefault(), m.route.set(`/workiq/file/${saved[d.format]!.id}`))}>
                                        <i class="vp:i-[hugeicons--checkmark-circle-02]" />
                                        {$L.l2849}
                                    </a>
                                ) : (
                                    <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" disabled={!!workPanel.saving} onclick={() => save(panel, d, d.format)}>
                                        <i class={workPanel.saving ? "vp:i-[svg-spinners--ring-resize]" : "vp:i-[hugeicons--folder-add]"} />
                                        {$L.l2523}
                                    </button>
                                )}
                                <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost vp:px-1.5" title={$L.l2915} onclick={() => (menu = menu == "save" ? null : "save")}>
                                    <i class="vp:i-[hugeicons--arrow-down-01]" />
                                </button>
                                {menu == "save" && (
                                    <ul data-work-menu>
                                        <li data-menu-title>{$L.l2916}</li>
                                        {formats.map((f) => (
                                            <li>
                                                {saved[f] ? (
                                                    <a href={`/workiq/file/${saved[f]!.id}`} onclick={(e: Event) => (e.preventDefault(), (menu = null), m.route.set(`/workiq/file/${saved[f]!.id}`))}>
                                                        <i data-format={f} class={iconOf(f)} />
                                                        {kindLabel(d, f)} <small>{$L.l2917}</small>
                                                    </a>
                                                ) : (
                                                    <button type="button" onclick={() => ((menu = null), save(panel, d, f))}>
                                                        <i data-format={f} class={iconOf(f)} />
                                                        {kindLabel(d, f)} <small>.{extOf(d, f)}</small>
                                                    </button>
                                                )}
                                            </li>
                                        ))}
                                    </ul>
                                )}
                            </div>
                            <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost vp:btn-square" title={$L.l2918} onclick={() => workPanel.close()}>
                                <i class="vp:i-[hugeicons--cancel-01]" />
                            </button>
                        </nav>
                    </header>
                    {deck ? (
                        <div data-work-deck>
                            <ol data-work-thumbs>
                                {slides.map((s, i) => (
                                    <li data-thumb={i} data-active={i == workPanel.index} onclick={() => go(i)}>
                                        <small>{i + 1}</small>
                                        {m(Scaled, { slide: s, doc: d, n: i + 1, width: 150 })}
                                    </li>
                                ))}
                            </ol>
                            <div data-work-stage data-presenting={presenting} onclick={(e: MouseEvent) => presenting && go(workPanel.index + (e.clientX > window.innerWidth / 3 ? 1 : -1))}>
                                {m(Scaled, { slide: slides[workPanel.index], doc: d, n: workPanel.index + 1 })}
                                {!presenting && slides[workPanel.index]?.notes && (
                                    <details data-work-notes>
                                        <summary>{$L.l2164}</summary>
                                        <p>{strip(slides[workPanel.index].notes)}</p>
                                    </details>
                                )}
                                {!presenting && (
                                    <nav data-work-pager>
                                        <button type="button" class="vp:btn vp:btn-xs vp:btn-ghost vp:btn-circle" disabled={workPanel.index == 0} onclick={() => go(workPanel.index - 1)}>
                                            <i class="vp:i-[hugeicons--arrow-left-01]" />
                                        </button>
                                        <small>
                                            {workPanel.index + 1} / {slides.length}
                                        </small>
                                        <button type="button" class="vp:btn vp:btn-xs vp:btn-ghost vp:btn-circle" disabled={workPanel.index == slides.length - 1} onclick={() => go(workPanel.index + 1)}>
                                            <i class="vp:i-[hugeicons--arrow-right-01]" />
                                        </button>
                                    </nav>
                                )}
                            </div>
                            {/* every slide at full size, off screen: what the PDF is made from */}
                            <div data-pdf-slides aria-hidden="true">
                                {slides.map((s, i) => m(SlideView, { slide: s, doc: d, n: i + 1 }))}
                            </div>
                        </div>
                    ) : (
                        <div data-work-doc>{m(DocPages, { doc: d })}</div>
                    )}
                </aside>
            );
        },
    };
};
