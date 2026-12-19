import m from "mithril";
import { $L } from "@core/locales";
import * as Marked from "marked";
import * as htmlToImage from "html-to-image";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { WorkIq } from "@modules/workiq/workiq";
import { pdfOfJpegs, bytesOf } from "@modules/aichats/ResearchSlides";



/** A deck or report written in Work mode (the backend's WorkDoc) */
/** a report's data visual: KPI tiles, a chart or a table (from the data product's query results) */
export type WorkVisual = {
    kind: "figures" | "chart" | "table";
    title?: string;
    note?: string;
    figures?: Array<{ value: string; label: string; note?: string }>;
    chart?: WorkChart;
    columns?: Array<string>;
    rows?: Array<Array<string>>;
};

export type WorkDoc = {
    kind: "deck" | "document" | "workbook";
    format: "pptx" | "docx" | "pdf" | "xlsx";
    title: string;
    subtitle?: string;
    date?: string;
    summary?: string;
    slides: Array<WorkSlide>;
    sections: Array<{ heading: string; markdown: string; visuals?: Array<WorkVisual> }>;
    sources: Array<{ n: number; title: string; url?: string; site?: string }>;
    /** workbooks: every tab laid out by the server, the same layout the .xlsx is written from */
    grid?: Array<GridSheet>;
    sheets?: Array<unknown>;
    researched?: Array<string>;
    seconds?: number;
    /** the WorkIQ copies saved from the chat, kept on the chat's turn by the server (so a reload still offers "Open") */
    saved?: Partial<Record<Format, { id: string; name: string }>>;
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
    /** cellColors: a colour rule's tone (hex, no #) per cell, beside the icon and text already in the cell (board decks) */
    table?: { columns: Array<string>; rows: Array<Array<string>>; cellColors?: Array<Array<string | null>> | null };
    quote?: string;
    chart?: {
        type: "column" | "bar" | "line";
        unit?: string;
        title?: string;
        categories: Array<string>;
        /** pointColors: a colour rule's tone per point; reference: a target or reference line (average, median, constant) */
        series: Array<{ name: string; values: Array<number | null>; pointColors?: Array<string | null> | null; reference?: boolean }>;
    };
    notes?: string;
};
type Format = "pptx" | "docx" | "pdf" | "xlsx";
type GridSheet = {
    name: string;
    color?: string;
    widths: Array<number>;
    freeze?: number;
    rows: number;
    /** "row,col" → [text, style, formula] */
    cells: Record<string, [string, string, string | null]>;
    charts: Array<{ col: number; row: number; cols: number; rows: number; chart: WorkSlide["chart"] }>;
};

const W = 1280,
    H = 720,
    PAGE_W = 816,
    PAGE_H = 1056;

/* ---------------------------------------------------------------- the open document (one at a time, beside the chat) */

export const keyOf = (d: WorkDoc) => `${d.title}|${d.date}|${d.slides?.length ?? 0}|${d.sections?.length ?? 0}`;

/** the work as it happens (the backend's WorkProgress), shown in the panel until the file is ready */
export type WorkProgress = {
    session?: string;
    phase: "plan" | "research" | "write" | "build";
    kind?: WorkDoc["kind"];
    format?: Format;
    title?: string;
    researched: Array<string>;
    questions: Array<{ text: string; done?: boolean; found?: number; data?: boolean; step?: string }>;
    sources: Array<{ n: number; title: string; url?: string; site?: string }>;
    tables: Array<string>;
    outline: Array<string>;
    /** while writing: the document so far */
    draft?: {
        title?: string;
        subtitle?: string;
        summary?: string;
        slides?: Array<{ layout: string; title: string; lines: Array<string> }>;
        sections?: Array<{ heading: string; markdown: string }>;
        sheets?: Array<{ name: string; title?: string; fromTable?: string; columns: Array<string>; rowCount: number; rows: Array<Array<string>> }>;
        findings?: Array<string>;
    };
    started: number;
};

export const workPanel = {
    doc: null as WorkDoc | null,
    building: null as WorkProgress | null,
    index: 0,
    saving: null as Format | null,
    downloading: null as Format | null,
    /** saved copies in WorkIQ, per document and format */
    saved: {} as Record<string, Partial<Record<Format, { id: string; name: string }>>>,
    /** the chat the open document belongs to: a save is remembered on its turn */
    threadId: null as string | null,
    /** a Work request was sent: open the panel now, with what we know of the format */
    startBuild(start: Partial<WorkProgress>) {
        this.doc = null;
        this.building = { phase: "plan", researched: [], questions: [], sources: [], tables: [], outline: [], ...start, started: Date.now() };
        m.redraw();
    },
    progress(p: Partial<WorkProgress>) {
        if (!this.building) this.building = { phase: "plan", researched: [], questions: [], sources: [], tables: [], outline: [], started: Date.now() };
        Object.assign(this.building, p, { started: this.building.started });
        m.redraw();
    },
    show(doc: WorkDoc) {
        this.building = null;
        // copies saved before (this session or an earlier one) keep showing as saved
        if (doc.saved) this.saved[keyOf(doc)] = { ...doc.saved, ...this.saved[keyOf(doc)] };
        if (this.doc && keyOf(this.doc) == keyOf(doc)) return;
        this.doc = doc;
        this.index = 0;
        m.redraw();
    },
    close() {
        this.doc = null;
        this.building = null;
        m.redraw();
    },
};

export const parseDoc = (data: unknown): WorkDoc | null => {
    try {
        const d = typeof data == "string" ? JSON.parse(data) : data;
        return d && (d.slides?.length || d.sections?.length || d.grid?.length) ? ({ slides: [], sections: [], sources: [], ...d } as WorkDoc) : null;
    } catch {
        return null;
    }
};

/** the deck's slides as shown and built (the sources slide is added at the end, as in the .pptx) */
const slidesOf = (d: WorkDoc): Array<WorkSlide> => (d.sources?.length ? [...d.slides, { layout: "sources", title: "Sources" }] : d.slides);

const kindLabel = (d: WorkDoc, f: Format = d.format) => (f == "pdf" ? "PDF" : f == "pptx" ? "PowerPoint" : f == "xlsx" ? "Excel" : "Word");
const extOf = (d: WorkDoc, f: Format) => (f == "pdf" ? "pdf" : d.kind == "deck" ? "pptx" : d.kind == "workbook" ? "xlsx" : "docx");
const fileName = (d: WorkDoc, f: Format) => `${(d.title || "PulseIQ").replace(/[^\w\- ]+/g, "").trim().slice(0, 60) || "PulseIQ"}.${extOf(d, f)}`;
const iconOf = (f: Format) =>
    f == "pdf" ? "vp:i-[hugeicons--pdf-02]" : f == "pptx" ? "vp:i-[hugeicons--ppt-02]" : f == "xlsx" ? "vp:i-[hugeicons--xls-02]" : "vp:i-[hugeicons--doc-02]";
const nativeOf = (d: WorkDoc): Format => (d.kind == "deck" ? "pptx" : d.kind == "workbook" ? "xlsx" : "docx");
/** "1 source", "3 sources" */
const nOf = (n: number, one: string, many: string) => `${n.toLocaleString()} ${n == 1 ? one : many}`;
/** what the file holds, in a few words: "12 slides", "1,800 words", "4 tabs" */
const sizeOf = (d: WorkDoc) =>
    d.kind == "deck"
        ? nOf(slidesOf(d).length, $L.l6101, $L.l2908)
        : d.kind == "workbook"
          ? nOf(d.grid?.length ?? 0, $L.l6103, $L.l1271)
          : nOf(words(d), $L.l6102, $L.l2909);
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

/** text for HTML: safe in element content and in quoted attribute values (data-type="…", href="…") */
const esc = (t: string) => t.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;").replace(/'/g, "&#39;");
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
    if (unit == "pct") return `${sign}${(Math.round(a * 1000) / 10).toLocaleString()}%`;
    if (unit?.startsWith("$")) return `${sign}$${n}${unit.slice(1)}`;
    return sign + n;
};
const SERIES = ["#3b4cca", "#e07a3f", "#9aa0b5"],
    /** target and reference lines, the same colours as the .pptx (WorkFiles.ChartXml) */
    REFS = ["#15803d", "#475569", "#0e7490", "#b45309"],
    HEX = /^[0-9a-f]{6}$/i;
type Series = NonNullable<WorkSlide["chart"]>["series"][number];
/** each series' colour: data series take the palette, reference lines their own colours (never past the end of either) */
export const seriesColours = (series: Array<Series>) => {
    let data = 0,
        refs = 0;
    return series.map((s) => (s.reference ? REFS[refs++ % REFS.length]! : SERIES[data++ % SERIES.length]!));
};
/** a colour rule's tone on one point, as a CSS colour (or null) */
export const pointTone = (s: Series, i: number) => {
    const t = s.pointColors?.[i];
    return t && HEX.test(t) ? `#${t}` : null;
};

/** the chart as it appears in the .pptx: bars on one baseline from zero, values labelled, no gridlines */
const ChartView: m.Component<{ chart: WorkChart }> = {
    view: ({ attrs: { chart: c } }) => {
        const values = c.series.flatMap((s) => s.values.filter((v): v is number => typeof v == "number")),
            max = Math.max(0, ...values),
            min = Math.min(0, ...values),
            span = max - min || 1,
            n = c.categories.length,
            // a value on every point only while they fit (a 24-month line reads from its shape, not 24 numbers)
            label = (c.series.length == 1 && n <= 12) || n <= 5,
            // long series show every k-th category so the labels don't run into each other
            every = n > 12 ? Math.ceil(n / 12) : 1,
            colours = seriesColours(c.series),
            // target and reference series are dashed lines (across the bars of a horizontal chart), never bars
            dashed = (s: Series) => !!s.reference;
        const legend = c.series.length > 1 && (
            <div data-chart-legend>
                {c.series.map((s, k) => (
                    <span>
                        <i style={dashed(s) ? { background: "transparent", borderTop: `3px dashed ${colours[k]}`, height: 0 } : { background: colours[k] }} />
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
                            <div data-bar-track style={{ position: "relative" }}>
                                {c.series.map((s, k) => {
                                    const v = s.values[i];
                                    if (dashed(s))
                                        return typeof v == "number" ? (
                                            <em
                                                data-ref-line
                                                style={{
                                                    position: "absolute",
                                                    top: "-4px",
                                                    bottom: "-4px",
                                                    // on the bars' own scale (a bar is at most 85% of the track)
                                                    left: `${Math.min(85, (Math.abs(v) / span) * 100)}%`,
                                                    borderLeft: `3px dashed ${colours[k]}`,
                                                    pointerEvents: "none",
                                                }}
                                            />
                                        ) : null;
                                    return typeof v == "number" ? (
                                        <div data-bar-line>
                                            <i style={{ width: `${(Math.abs(v) / span) * 100}%`, background: pointTone(s, i) ?? (v < 0 ? "#9aa0b5" : colours[k]) }} />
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
                                    <polyline
                                        points={pts.map((p) => `${p[0]},${p[1]}`).join(" ")}
                                        fill="none"
                                        stroke={colours[k]}
                                        stroke-width={dashed(s) ? "3" : "4"}
                                        stroke-dasharray={dashed(s) ? "12 8" : undefined}
                                        stroke-linejoin="round"
                                        stroke-linecap="round"
                                    />
                                    {!dashed(s) &&
                                        s.values.map((v, i) =>
                                            typeof v == "number" ? <circle cx={x(i)} cy={y(v)} r={pointTone(s, i) ? "9" : "6"} fill={pointTone(s, i) ?? colours[k]} /> : null,
                                        )}
                                    {label &&
                                        !dashed(s) &&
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
                        {c.categories.map((cat, i) => (
                            <span>{i % every == 0 || i == n - 1 ? cat : ""}</span>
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
                        <div data-col-group style={{ position: "relative" }}>
                            {c.series.map((s, k) => {
                                const v = s.values[i];
                                if (dashed(s)) return null;
                                return typeof v == "number" ? (
                                    <div data-col style={{ height: `${(Math.abs(v) / span) * 100}%` }}>
                                        {label && <b>{fmtNum(v, c.unit)}</b>}
                                        <i style={{ background: pointTone(s, i) ?? (v < 0 ? "#9aa0b5" : colours[k]) }} />
                                    </div>
                                ) : (
                                    <div data-col style={{ height: "0%" }} />
                                );
                            })}
                            {/* target and reference lines across the group, at their value */}
                            {c.series.map((s, k) => {
                                const v = s.values[i];
                                return dashed(s) && typeof v == "number" ? (
                                    <em
                                        data-ref-line
                                        style={{
                                            position: "absolute",
                                            left: "-2%",
                                            right: "-2%",
                                            bottom: `${(Math.abs(v) / span) * 100}%`,
                                            borderTop: `3px dashed ${colours[k]}`,
                                            pointerEvents: "none",
                                        }}
                                    />
                                ) : null;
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

/* the cover motifs, the same geometry as WorkFiles.cs (inches × 96 px) */
const PULSE: Array<[number, number]> = [
    [6.2, 5.75], [7.8, 5.75], [8.1, 5.45], [8.35, 6.0], [8.6, 5.75], [9.2, 5.75], [9.45, 4.45], [9.7, 6.25], [9.95, 5.15],
    [10.25, 5.75], [11.0, 5.75], [11.4, 5.15], [12.0, 4.8], [12.6, 4.3], [13.33, 4.0],
];
const BARS = [1.1, 1.6, 1.3, 2.2, 1.9, 2.8, 2.4, 3.4, 3.0, 3.9];
const TREND = [5.0, 4.6, 4.8, 3.9, 3.5, 3.7, 2.7, 2.2, 2.4, 1.3, 0.6];
const motifOf = (title?: string) => Array.from(title ?? "").reduce((a, ch) => a + ch.charCodeAt(0), 0) % 3;
const IN = 96;

const CoverMotif: m.Component<{ title?: string }> = {
    view: ({ attrs: { title } }) => {
        const accent = "#8e9bff",
            k = motifOf(title),
            line = (pts: Array<[number, number]>) => pts.map(([x, y]) => `${x * IN},${y * IN}`).join(" ");
        return (
            <svg data-motif viewBox="0 0 1280 720" aria-hidden="true">
                {k == 0 && [
                    <polyline points={line([[6.2, 5.75], [13.33, 5.75]])} fill="none" stroke={accent} stroke-opacity="0.25" stroke-width="1" />,
                    <polyline points={line(PULSE)} fill="none" stroke={accent} stroke-opacity="0.9" stroke-width="3" stroke-linejoin="round" stroke-linecap="round" />,
                    <circle cx={9.45 * IN} cy={4.45 * IN} r={0.16 * IN} fill={accent} fill-opacity="0.25" />,
                    <circle cx={9.45 * IN} cy={4.45 * IN} r={0.07 * IN} fill="#fff" />,
                ]}
                {k == 1 && [
                    ...BARS.map((h, i) => (
                        <rect
                            x={(9.3 + i * 0.4) * IN}
                            y={(6.1 - h) * IN}
                            width={0.26 * IN}
                            height={h * IN}
                            rx={0.13 * IN}
                            fill={accent}
                            fill-opacity={i == BARS.length - 1 ? 1 : (14 + i * 7) / 100}
                        />
                    )),
                    <rect x={9.15 * IN} y={6.1 * IN} width={4.0 * IN} height={2} fill={accent} fill-opacity="0.35" />,
                ]}
                {k == 2 && [
                    ...TREND.flatMap((_, c) => [0, 1, 2, 3, 4, 5, 6].map((r) => <circle cx={(9.2 + c * 0.38) * IN} cy={(1.4 + r * 0.7) * IN} r={0.03 * IN} fill={accent} fill-opacity="0.22" />)),
                    <polyline points={line(TREND.map((v, c) => [9.2 + c * 0.38, 1.4 + v * 0.7]))} fill="none" stroke={accent} stroke-opacity="0.85" stroke-width="2.7" stroke-linejoin="round" />,
                    ...TREND.map((v, c) => <circle cx={(9.2 + c * 0.38) * IN} cy={(1.4 + v * 0.7) * IN} r={0.07 * IN} fill={accent} />),
                    <circle cx={(9.2 + 10 * 0.38) * IN} cy={(1.4 + 0.6 * 0.7) * IN} r={0.15 * IN} fill="#fff" fill-opacity="0.9" />,
                ]}
            </svg>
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
                        {m(CoverMotif, { title: doc.title })}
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
                                    {s.chart?.title}{" "}
                                    {/* "Thrombosis rate by diagnosis, %" already names its unit: no "(%)" after it */}
                                    {s.chart?.unit && !(s.chart.title ?? "").toLowerCase().includes(s.chart.unit.toLowerCase()) ? `(${s.chart.unit})` : ""}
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
                            {(s.table?.rows ?? []).map((r, ri) => (
                                <tr>
                                    {(s.table?.columns ?? []).map((_, i) => {
                                        // a colour rule's tone: the text in that colour on a light tint (the icon and text are in the cell)
                                        const tone = s.table?.cellColors?.[ri]?.[i];
                                        return (
                                            <td
                                                data-num={i > 0 && numeric(i)}
                                                data-tone={tone && HEX.test(tone) ? tone : undefined}
                                                style={tone && HEX.test(tone) ? { color: `#${tone}`, background: `#${tone}1f`, fontWeight: 600 } : undefined}
                                            >
                                                {rich(r[i] ?? "")}
                                            </td>
                                        );
                                    })}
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

/** a chart as HTML (the same chart view as slides and workbooks), for the paged report */
const chartHtml = (c: WorkChart) => {
    const el = document.createElement("div");
    m.render(el, m(ChartView, { chart: c }));
    return el.innerHTML;
};
/** a report visual: title, the tiles / chart / table, then its "Based on" line */
const visualHtml = (v: WorkVisual) => {
    const title = v.title ? `<p data-visual-title>${esc(v.title)}</p>` : "",
        note = v.note ? `<p data-visual-note>${esc(strip(v.note))}</p>` : "";
    if (v.kind == "figures" && v.figures?.length)
        return `<div data-doc-visual data-kind="figures">${title}<div data-doc-figures>${v.figures
            .slice(0, 4)
            .map((f) => `<div><b>${esc(f.value)}</b><span>${esc(f.label)}</span>${f.note ? `<small>${esc(strip(f.note))}</small>` : ""}</div>`)
            .join("")}</div>${note}</div>`;
    if (v.kind == "chart" && v.chart?.categories?.length)
        return `<div data-doc-visual data-kind="chart">${title}<div data-doc-chart data-type="${esc(v.chart.type)}">${chartHtml(v.chart)}</div>${note}</div>`;
    if (v.kind == "table" && v.rows?.length)
        return `<div data-doc-visual data-kind="table">${title}<table><thead><tr>${(v.columns ?? []).map((c) => `<th>${esc(c)}</th>`).join("")}</tr></thead><tbody>${v.rows
            .map((r) => `<tr>${r.map((c) => `<td>${esc(c)}</td>`).join("")}</tr>`)
            .join("")}</tbody></table>${note}</div>`;
    return "";
};

const docHtml = (d: WorkDoc) => {
    const parts = [
        `<h1 data-doc-title>${esc(d.title)}</h1>`,
        d.subtitle ? `<p data-doc-subtitle>${esc(strip(d.subtitle))}</p>` : "",
        `<p data-doc-meta>${esc(d.date ?? "")} · ${$L.l2901}${d.researched?.length ? ` · ${$L.l2903}: ${esc(d.researched.join(", "))}` : ""}</p>`,
        d.summary ? `<h2>${$L.l2904}</h2><div data-doc-summary>${md(d.summary)}</div>` : "",
        ...d.sections.map((s) => `<h2>${esc(s.heading)}</h2>${md(s.markdown)}${(s.visuals ?? []).map(visualHtml).join("")}`),
        d.sources.length
            ? `<h2>${$L.l2286}</h2><ol data-doc-sources>${d.sources
                  .map((s) => `<li><b>${esc(s.site ?? "")}</b>, ${s.url ? `<a href="${esc(s.url)}" target="_blank" rel="noopener">${esc(s.title)}</a>` : esc(s.title)}</li>`)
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
    // the letter page (816 px) is scaled to the panel's width, at most 85 %: at 1440 px with the chat beside it the panel
    // is narrower than the page, which used to overflow and clip the page's right side
    let fit: ResizeObserver | undefined;
    return {
        oncreate: ({ dom }) => {
            const box = (dom.parentElement ?? dom) as HTMLElement;
            const apply = () => {
                const cs = getComputedStyle(box),
                    room = box.clientWidth - parseFloat(cs.paddingLeft) - parseFloat(cs.paddingRight);
                if (room > 0) (dom as HTMLElement).style.setProperty("--doc-zoom", String(Math.max(0.3, Math.min(0.85, room / PAGE_W))));
            };
            fit = new ResizeObserver(apply);
            fit.observe(box);
            apply();
        },
        onremove: () => fit?.disconnect(),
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

/* ---------------------------------------------------------------- a workbook, as Excel shows it */

const colName = (c: number) => {
    let s = "";
    for (; c > 0; c = Math.floor((c - 1) / 26)) s = String.fromCharCode(65 + ((c - 1) % 26)) + s;
    return s;
};
/** Excel column width (characters) → pixels */
const px = (w: number) => Math.round(w * 7 + 5);
const ROW = 22,
    HEAD = 22,
    GUTTER = 40;

const WorkbookView: m.ClosureComponent<{ doc: WorkDoc }> = () => {
    let tab = 0,
        sel: { ref: string; text: string; f: string | null } | null = null;
    return {
        view: ({ attrs: { doc } }) => {
            const grid = doc.grid ?? [],
                sh = grid[Math.min(tab, grid.length - 1)];
            if (!sh) return null;
            const widths = sh.widths.map(px),
                left = (col: number) => GUTTER + widths.slice(0, col - 1).reduce((a, b) => a + b, 0),
                rows = Math.max(sh.rows, 24);
            return (
                <div data-xl>
                    <div data-xl-bar>
                        <span data-xl-ref>{sel?.ref ?? "A1"}</span>
                        <i>fx</i>
                        <span data-xl-formula data-formula={!!sel?.f}>{sel ? (sel.f ?? sel.text) : ""}</span>
                    </div>
                    <div data-xl-scroll>
                        <div data-xl-sheet style={{ width: `${GUTTER + widths.reduce((a, b) => a + b, 0)}px` }}>
                            <table data-xl-grid style={{ width: `${GUTTER + widths.reduce((a, b) => a + b, 0)}px` }}>
                                <colgroup>
                                    <col style={{ width: `${GUTTER}px` }} />
                                    {widths.map((w) => (
                                        <col style={{ width: `${w}px` }} />
                                    ))}
                                </colgroup>
                                <thead>
                                    <tr>
                                        <th />
                                        {widths.map((_, i) => (
                                            <th>{colName(i + 1)}</th>
                                        ))}
                                    </tr>
                                </thead>
                                <tbody>
                                    {Array.from({ length: rows }, (_, k) => k + 1).map((r) => (
                                        <tr data-freeze-edge={sh.freeze == r}>
                                            <th>{r}</th>
                                            {widths.map((_, i) => {
                                                const c = i + 1,
                                                    cell = sh.cells[`${r},${c}`],
                                                    ref = `${colName(c)}${r}`;
                                                return (
                                                    <td
                                                        data-s={cell?.[1]}
                                                        data-selected={sel?.ref == ref}
                                                        onclick={() => (sel = { ref, text: cell?.[0] ?? "", f: cell?.[2] ?? null })}
                                                    >
                                                        {cell?.[0]}
                                                    </td>
                                                );
                                            })}
                                        </tr>
                                    ))}
                                </tbody>
                            </table>
                            {sh.charts.map((c) => (
                                <div
                                    data-xl-chart
                                    style={{
                                        left: `${left(c.col)}px`,
                                        top: `${HEAD + (c.row - 1) * ROW}px`,
                                        width: `${widths.slice(c.col - 1, c.col - 1 + c.cols).reduce((a, b) => a + b, 0)}px`,
                                        height: `${c.rows * ROW}px`,
                                    }}
                                >
                                    {c.chart && m(ChartView, { chart: c.chart })}
                                </div>
                            ))}
                        </div>
                    </div>
                    <nav data-xl-tabs>
                        {grid.map((s, i) => (
                            <button type="button" data-active={i == tab} style={s.color ? { "--tab": `#${s.color}` } : {}} onclick={() => ((tab = i), (sel = null))}>
                                {s.name}
                            </button>
                        ))}
                    </nav>
                </div>
            );
        },
    };
};

/* ---------------------------------------------------------------- while it is being made */

const PHASES: Array<[WorkProgress["phase"], string]> = [
    ["plan", $L.l2927],
    ["research", $L.l2928],
    ["write", $L.l2929],
    ["build", $L.l2930],
];
export const favicon = (url?: string) => {
    try {
        const host = new URL(url!).hostname;
        // our own sources (the 360 product, the catalog) link to this app: Google has no icon for localhost or a
        // private host, so every Work run logged a 404; those get no picture
        if (host == location.hostname || host == "localhost" || !host.includes(".") || /^(127\.|10\.|192\.168\.)/.test(host))
            return undefined;
        return `https://www.google.com/s2/favicons?domain=${host}&sz=32`;
    } catch {
        return undefined;
    }
};
const elapsed = (from: number) => {
    const s = Math.max(0, Math.round((Date.now() - from) / 1000));
    return s >= 60 ? `${Math.floor(s / 60)}m ${String(s % 60).padStart(2, "0")}s` : `${s}s`;
};

/** the document as it is being written: slides appearing one by one, the report's text typing in, the sheets filling */
const DraftView: m.Component<{ b: WorkProgress }> = {
    view: ({ attrs: { b } }) => {
        const d = b.draft!,
            writing = b.phase == "write";
        if (b.kind == "deck") {
            const slides = d.slides ?? [];
            return (
                <div data-build-preview data-kind="deck" data-draft>
                    {slides.map((s, i) => (
                        <div
                            data-draft-slide
                            data-layout={s.layout}
                            data-dark={s.layout == "cover" || s.layout == "closing"}
                            data-typing={writing && i == slides.length - 1}
                        >
                            <small>{i + 1}</small>
                            <b>{s.title || "…"}</b>
                            {s.lines.filter((l) => !l.startsWith("Notes: ")).slice(0, 3).map((l) => (
                                <span>{l}</span>
                            ))}
                            {s.lines.some((l) => l.startsWith("Notes: ")) && <em data-draft-notes>{s.lines.find((l) => l.startsWith("Notes: "))!.slice(7)}</em>}
                        </div>
                    ))}
                    {writing && (
                        <div data-skel-slide>
                            <i data-skel-line style={{ width: "62%" }} />
                            <i data-skel-line style={{ width: "80%" }} />
                        </div>
                    )}
                </div>
            );
        }
        if (b.kind == "workbook") {
            const sheets = d.sheets ?? [],
                sh = sheets.at(-1);
            return (
                <div data-build-preview data-kind="workbook" data-draft>
                    <div data-draft-sheet>
                        {!sh ? (
                            <div data-draft-summary data-typing={writing}>
                                <b>{d.title}</b>
                                {d.summary && <p>{d.summary}</p>}
                                {(d.findings ?? []).map((f) => (
                                    <p>{f}</p>
                                ))}
                            </div>
                        ) : (
                            [
                                <b data-draft-sheet-title>{sh.title || sh.name}</b>,
                                sh.fromTable && sh.columns.length == 0 ? (
                                    <p data-draft-note>
                                        <i class="vp:i-[hugeicons--table-02]" /> {$L.l2940}
                                    </p>
                                ) : (
                                    <table>
                                        <thead>
                                            <tr>
                                                {sh.columns.map((c) => (
                                                    <th>{c}</th>
                                                ))}
                                            </tr>
                                        </thead>
                                        <tbody>
                                            {sh.rows.map((r, i) => (
                                                <tr data-typing={writing && i == sh.rows.length - 1}>
                                                    {sh.columns.map((_, k) => (
                                                        <td>{r[k] ?? ""}</td>
                                                    ))}
                                                </tr>
                                            ))}
                                        </tbody>
                                    </table>
                                ),
                                sh.rowCount > sh.rows.length && <small data-draft-note>{`${sh.rowCount} ${$L.l2719}`}</small>,
                            ]
                        )}
                    </div>
                    <nav data-skel-tabs>
                        <span data-filled>{$L.l2708}</span>
                        {sheets.map((s, i) => (
                            <span data-filled data-active={i == sheets.length - 1}>
                                {s.name}
                            </span>
                        ))}
                    </nav>
                </div>
            );
        }
        const sections = d.sections ?? [];
        return (
            <div data-build-preview data-kind="document" data-draft>
                <div data-skel-page data-draft-page>
                    {d.title && <h1>{d.title}</h1>}
                    {d.subtitle && <p data-draft-subtitle>{d.subtitle}</p>}
                    {d.summary && [<h2>{$L.l2904}</h2>, <div data-draft-text data-typing={writing && !sections.length}>{m.trust(md(d.summary))}</div>]}
                    {sections.map((s, i) => [
                        <h2>{s.heading}</h2>,
                        s.markdown ? <div data-draft-text data-typing={writing && i == sections.length - 1}>{m.trust(md(s.markdown))}</div> : <p data-draft-folded>…</p>,
                    ])}
                </div>
            </div>
        );
    },
};

/** the document taking shape: a skeleton of its kind that fills with the real titles once they are written */
const BuildSkeleton: m.Component<{ b: WorkProgress }> = {
    view: ({ attrs: { b } }) => {
        const kind = b.kind ?? "document",
            outline = b.outline;
        if (kind == "deck")
            return (
                <div data-build-preview data-kind="deck">
                    {Array.from({ length: Math.max(6, outline.length) }, (_, i) => (
                        <div data-skel-slide data-dark={i == 0} data-filled={!!outline[i]}>
                            {outline[i] ? <b>{outline[i]}</b> : <i data-skel-line style={{ width: "62%" }} />}
                            <i data-skel-line style={{ width: "80%" }} />
                            <i data-skel-line style={{ width: "55%" }} />
                        </div>
                    ))}
                </div>
            );
        if (kind == "workbook")
            return (
                <div data-build-preview data-kind="workbook">
                    <div data-skel-grid>
                        {Array.from({ length: 14 }, (_, r) => (
                            <div data-skel-row data-head={r == 3}>
                                {Array.from({ length: 6 }, (_, c) => (
                                    <i data-skel-cell style={{ opacity: r < 2 && c > 1 ? 0 : 1 }} />
                                ))}
                            </div>
                        ))}
                    </div>
                    <nav data-skel-tabs>
                        {(outline.length ? outline : [$L.l2708, "…", "…"]).map((t) => (
                            <span data-filled={t != "…"}>{t}</span>
                        ))}
                    </nav>
                </div>
            );
        return (
            <div data-build-preview data-kind="document">
                <div data-skel-page>
                    {outline[0] ? <h1>{outline[0]}</h1> : <i data-skel-line data-title style={{ width: "70%" }} />}
                    {(outline.length ? outline.slice(1) : ["", "", ""]).map((h) => [
                        h ? <h2>{h}</h2> : <i data-skel-line data-heading style={{ width: "40%" }} />,
                        <i data-skel-line style={{ width: "96%" }} />,
                        <i data-skel-line style={{ width: "92%" }} />,
                        <i data-skel-line style={{ width: "74%" }} />,
                    ])}
                </div>
            </div>
        );
    },
};

/** The build's steps (plan, research with its questions and sources, write, build): the "thinking" of a Work request. */
export const BuildSteps: m.Component<{ b: WorkProgress; live?: string }> = {
    view: ({ attrs: { b, live } }) => {
        const at = PHASES.findIndex(([p]) => p == b.phase),
            done = b.questions.filter((q) => q.done).length;
        return (
            <ol data-build-steps>
                {PHASES.map(([phase, text], i) => (
                    <li data-state={i < at ? "done" : i == at ? "active" : "todo"}>
                        <i data-step-dot>{i < at ? <i class="vp:i-[hugeicons--tick-02]" /> : i == at ? <i class="vp:i-[svg-spinners--ring-resize]" /> : null}</i>
                        <div>
                            <b>{text}</b>
                            {phase == "plan" && i < at && b.researched.length > 0 && <small>{`${$L.l2932}: ${b.researched.join(", ")}`}</small>}
                            {phase == "research" && i <= at && b.questions.length > 0 && (
                                <div data-build-research>
                                    <small>
                                        {done} / {b.questions.length} {$L.l2933}
                                        {b.sources.length > 0 && ` · ${nOf(b.sources.length, $L.l6104, $L.l2934)}`}
                                        {b.tables.length > 0 && ` · ${nOf(b.tables.length, $L.l6105, $L.l2935)}`}
                                    </small>
                                    <ul>
                                        {b.questions.map((q) => (
                                            <li data-done={!!q.done}>
                                                <i class={q.done ? "vp:i-[hugeicons--checkmark-circle-02]" : q.data ? "vp:i-[svg-spinners--ring-resize]" : "vp:i-[svg-spinners--ring-resize]"} />
                                                <span>
                                                    {q.text}
                                                    {q.data && !q.done && (q.step || live) && <small data-build-step>{q.step || live}</small>}
                                                </span>
                                                {q.done && !q.data && <em>{q.found ?? 0}</em>}
                                            </li>
                                        ))}
                                    </ul>
                                    {b.sources.length > 0 && (
                                        <div data-build-sources>
                                            {b.sources
                                                .filter((s, i, all) => all.findIndex((x) => x.site == s.site) == i)
                                                .slice(-18)
                                                .map((s) => (
                                                <a href={s.url} target="_blank" rel="noopener" title={s.title}>
                                                    {favicon(s.url) && <img src={favicon(s.url)} alt="" />}
                                                    {s.site}
                                                </a>
                                            ))}
                                        </div>
                                    )}
                                    {b.tables.length > 0 && (
                                        <ul data-build-tables>
                                            {b.tables.map((t) => (
                                                <li>
                                                    <i class="vp:i-[hugeicons--table-02]" />
                                                    {t}
                                                </li>
                                            ))}
                                        </ul>
                                    )}
                                </div>
                            )}
                            {i == at && phase != "research" && live && <small data-build-step>{live}</small>}
                            {phase == "write" && i == at && (
                                <small>
                                    {b.kind == "deck" ? $L.l2936 : b.kind == "workbook" ? $L.l2937 : $L.l2938}
                                </small>
                            )}
                            {phase == "build" && i == at && b.outline.length > 0 && (
                                <small>
                                    {b.outline.length} {b.kind == "deck" ? $L.l2908 : b.kind == "workbook" ? $L.l1271 : $L.l2939}
                                </small>
                            )}
                        </div>
                    </li>
                ))}
            </ol>
        );
    },
};

/** The document as it is written (the draft), or its skeleton before writing starts. */
export const BuildPage: m.Component<{ b: WorkProgress }> = {
    view: ({ attrs: { b } }) => (b.draft ? m(DraftView, { b }) : m(BuildSkeleton, { b })),
};

const BuildView: m.Component<{ b: WorkProgress; live?: string }> = {
    view: ({ attrs: { b, live } }) => {
        const fmt: Format = b.format ?? (b.kind == "deck" ? "pptx" : b.kind == "workbook" ? "xlsx" : "docx"),
            at = PHASES.findIndex(([p]) => p == b.phase),
            label = PHASES[Math.max(0, at)][1];
        return (
            <aside data-work-panel data-building>
                <header data-work-head>
                    <i data-work-icon data-format={fmt} class={iconOf(fmt)} />
                    <span data-work-title>
                        <b title={b.title}>{b.title || $L.l2931}</b>
                        <small>
                            <i data-build-pulse />
                            {label} · {elapsed(b.started)}
                        </small>
                    </span>
                    <nav>
                        <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost vp:btn-square" title={$L.l2918} onclick={() => workPanel.close()}>
                            <i class="vp:i-[hugeicons--cancel-01]" />
                        </button>
                    </nav>
                </header>
                <div
                    data-build
                    data-drafting={!!b.draft}
                    onupdate={({ dom }: m.VnodeDOM) => {
                        // a report being written stays scrolled to its newest line
                        if (b.phase == "write" && b.kind != "deck" && b.draft) (dom as HTMLElement).scrollTop = (dom as HTMLElement).scrollHeight;
                    }}
                >
                    {m(BuildSteps, { b, live })}
                    {b.draft ? m(DraftView, { b }) : m(BuildSkeleton, { b })}
                </div>
            </aside>
        );
    },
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

/**
 * A deck's slides as pictures, drawn by the same slide view as the preview, off screen. Used by the board exports
 * (PulseBI → PDF / PNG) so every format looks like the WorkIQ deck.
 */
export const deckImages = async (d: WorkDoc, type: "jpeg" | "png" = "jpeg", ratio = 2) => {
    const host = document.createElement("div");
    host.setAttribute("data-pdf-slides", "");
    host.setAttribute("aria-hidden", "true");
    document.body.appendChild(host);
    const urls: Array<string> = [];
    try {
        m.render(host, d.slides.map((s, i) => m(SlideView, { slide: s, doc: d, n: i + 1 })));
        await new Promise((r) => requestAnimationFrame(() => setTimeout(r, 250)));
        for (const node of Array.from(host.querySelectorAll<HTMLElement>("[data-work-slide]"))) {
            const options = {
                quality: 0.92,
                pixelRatio: ratio,
                width: W,
                height: H,
                backgroundColor: background(node),
                style: { transform: "none", margin: "0" },
                skipFonts: true,
            };
            urls.push(type == "png" ? await htmlToImage.toPng(node, options) : await htmlToImage.toJpeg(node, options));
        }
    } finally {
        m.render(host, null);
        host.remove();
    }
    return { urls, width: W * ratio, height: H * ratio };
};

/** The deck as a PDF (each slide one 16:9 page), from {@link deckImages}. */
export const deckPdf = async (d: WorkDoc) => {
    const { urls, width, height } = await deckImages(d, "jpeg");
    return pdfOfJpegs(urls.map((u) => ({ jpeg: bytesOf(u), width, height })));
};

/** The deck as a native file from the server (.pptx with editable charts). */
export const deckFile = (d: WorkDoc, f: "pptx" | "docx" = "pptx") => nativeOfServer(d, f);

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

/** OneDrive and SharePoint: where a file can go (loaded when the person asks for SharePoint), and what was saved */
const microsoft = {
    sites: null as Array<{ id: string; name: string; url: string }> | null,
    loading: false,
    saving: false,
    saved: {} as Record<string, { name: string; link: string; where: string }>,
};
const officeName = (d: WorkDoc) => (d.kind == "deck" ? "PowerPoint" : d.kind == "workbook" ? "Excel" : "Word");
const officeIcon = (d: WorkDoc) =>
    d.kind == "deck" ? "vp:i-[vscode-icons--file-type-powerpoint]" : d.kind == "workbook" ? "vp:i-[vscode-icons--file-type-excel]" : "vp:i-[vscode-icons--file-type-word]";

/** asks to connect OneDrive & SharePoint when it isn't (409), else hands back the response */
const microsoftFetch = async (url: string, init?: RequestInit) => {
    const res = await fetch(`${$V.api.endpoints.root}${url}`, { credentials: "include", ...init });
    const body = await res.json().catch(() => null);
    if (res.status == 409) {
        $U.toast.open({ type: "info", message: body?.message ?? $L.l2955 });
        const { ConnectorsDialog } = await import("@modules/home/Connectors");
        $U.dialog.open(ConnectorsDialog, { focus: "sharepoint" } as any);
        return null;
    }
    if (!res.ok) throw new Error(body?.message ?? res.statusText);
    return body;
};

const loadSites = async () => {
    if (microsoft.loading) return;
    microsoft.loading = true;
    m.redraw();
    try {
        microsoft.sites = (await microsoftFetch("/pulseiq/work/microsoft-sites")) ?? null;
    } catch (e) {
        $U.toast.open({ type: "warning", message: (e as Error).message });
    } finally {
        microsoft.loading = false;
        m.redraw();
    }
};

/** the Office file into OneDrive (site empty) or a SharePoint site's Documents library, in a PulseIQ folder */
const saveMicrosoft = async (d: WorkDoc, site?: { id: string; name: string }) => {
    if (microsoft.saving) return;
    microsoft.saving = true;
    m.redraw();
    try {
        const body = await microsoftFetch("/pulseiq/work/save-microsoft", {
            method: "POST",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify({ doc: d, format: nativeOf(d), site: site?.id }),
        });
        if (!body) return;
        microsoft.saved[`${keyOf(d)}:${site?.id ?? "me"}`] = { name: body.name, link: body.link, where: body.where };
        $U.toast.open({ type: "success", message: `${$L.l2956} ${body.where}: ${body.name}` });
        body.link && window.open(body.link, "_blank", "noopener");
    } catch (e) {
        $U.toast.open({ type: "warning", message: `${$L.l2957}: ${(e as Error).message || e}` });
    } finally {
        microsoft.saving = false;
        m.redraw();
    }
};

/** saved copies in the person's Google Drive, per document and format */
const googleSaved: Record<string, Partial<Record<Format, { name: string; link: string }>>> = {};
let googleSaving: Format | null = null;
const googleName = (d: WorkDoc, f: Format) => (f == "pdf" ? "PDF" : d.kind == "deck" ? "Google Slides" : d.kind == "workbook" ? "Google Sheets" : "Google Docs");
const googleIcon = (d: WorkDoc, f: Format) =>
    f == "pdf"
        ? "vp:i-[hugeicons--pdf-02]"
        : d.kind == "deck"
          ? "vp:i-[simple-icons--googleslides] vp:text-[#F4B400]"
          : d.kind == "workbook"
            ? "vp:i-[simple-icons--googlesheets] vp:text-[#0F9D58]"
            : "vp:i-[simple-icons--googledocs] vp:text-[#4285F4]";

/** the deck, report or workbook into the person's Google Drive: Slides, Docs or Sheets they can keep editing (or the PDF) */
const saveGoogle = async (panel: HTMLElement | null, d: WorkDoc, f: Format) => {
    if (googleSaving) return;
    googleSaving = f;
    m.redraw();
    try {
        let res: Response;
        if (f == "pdf") {
            const blob = await pdfOf(panel!, d);
            res = await fetch(`${$V.api.endpoints.root}/pulseiq/work/save-google-file?name=${encodeURIComponent(fileName(d, f))}`, {
                method: "POST",
                credentials: "include",
                headers: { "Content-Type": "application/pdf" },
                body: blob,
            });
        } else
            res = await fetch(`${$V.api.endpoints.root}/pulseiq/work/save-google`, {
                method: "POST",
                credentials: "include",
                headers: { "Content-Type": "application/json" },
                body: JSON.stringify({ doc: d, format: f, convert: true }),
            });
        const body = await res.json().catch(() => null);
        if (res.status == 409) {
            // Google Drive isn't connected with permission to save: connect (or reconnect) it
            $U.toast.open({ type: "info", message: body?.message ?? $L.l2946 });
            const { ConnectorsDialog } = await import("@modules/home/Connectors");
            $U.dialog.open(ConnectorsDialog, { focus: "google-drive" } as any);
            return;
        }
        if (!res.ok) throw new Error(body?.message ?? res.statusText);
        (googleSaved[keyOf(d)] ??= {})[f] = { name: body.name, link: body.link };
        $U.toast.open({ type: "success", message: `${$L.l2947}: ${body.name}` });
        body.link && window.open(body.link, "_blank", "noopener");
    } catch (e) {
        console.error(e);
        $U.toast.open({ type: "warning", message: `${$L.l2948}: ${(e as Error).message || e}` });
    } finally {
        googleSaving = null;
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
            const res: any = await $U.http.query({ method: "POST", url: "/pulseiq/work/save", body: { doc: d, format: f, threadId: workPanel.threadId } } as any);
            const up = res?.data ?? res;
            file = up?.id ? { id: String(up.id), name: up.name } : undefined;
        }
        if (!file) throw new Error($L.l2906);
        (workPanel.saved[keyOf(d)] ??= {})[f] = file;
        d.saved = { ...d.saved, [f]: file };
        // the PDF is uploaded from here, so tell the chat's turn about it too (the Office formats are recorded by /save)
        if (f == "pdf" && workPanel.threadId)
            $U.http
                .query({ method: "POST", url: "/pulseiq/work/saved", body: { doc: d, format: f, threadId: workPanel.threadId, id: file.id, name: file.name }, background: true } as any)
                .catch(() => undefined);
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
            count = sizeOf(doc),
            open = workPanel.doc && keyOf(workPanel.doc) == keyOf(doc),
            // saved this session, or before (the chat's turn remembers it)
            saved = workPanel.saved[keyOf(doc)]?.[f] ?? doc.saved?.[f];
        return (
            <div data-work-card data-format={f} data-open={open}>
                <button type="button" data-work-card-main onclick={() => workPanel.show(doc)}>
                    <i data-work-icon class={iconOf(f)} />
                    <span>
                        <b>{fileName(doc, f)}</b>
                        <small>
                            {kindLabel(doc)} · {count}
                            {doc.sources.length ? ` · ${nOf(doc.sources.length, $L.l6100, $L.l2910)}` : ""}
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

/** the panel; live = the latest reasoning step in the chat (any agent's), shown under the work's current phase */
export const WorkPanel: m.ClosureComponent<{ live?: string }> = () => {
    let tick = 0,
        panel: HTMLElement | null = null,
        menu: "download" | "save" | "sites" | null = null,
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
        oncreate: () => (window.addEventListener("keydown", onkey), document.addEventListener("fullscreenchange", onfs), (tick = window.setInterval(() => workPanel.building && m.redraw(), 1000))),
        onremove: () => (window.removeEventListener("keydown", onkey), document.removeEventListener("fullscreenchange", onfs), clearInterval(tick)),
        view: ({ attrs: { live } }) => {
            const d = workPanel.doc;
            if (!d && workPanel.building) return m(BuildView, { b: workPanel.building, live });
            if (!d) return null;
            const deck = d.kind == "deck",
                slides = deck ? slidesOf(d) : [],
                saved = workPanel.saved[keyOf(d)] ?? {},
                formats: Array<Format> = d.kind == "workbook" ? ["xlsx"] : [nativeOf(d), "pdf"];
            return (
                <aside data-work-panel oncreate={({ dom }) => (panel = dom as HTMLElement)}>
                    <header data-work-head>
                        <i data-work-icon data-format={d.format} class={iconOf(d.format)} />
                        <span data-work-title>
                            <b title={d.title}>{d.title}</b>
                            <small>
                                {kindLabel(d)} · {sizeOf(d)}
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
                                {menu == "sites" && (
                                    <ul data-work-menu data-sites>
                                        <li data-menu-title>
                                            <button type="button" data-menu-back onclick={() => (menu = "save")}>
                                                <i class="vp:i-[hugeicons--arrow-left-01]" />
                                            </button>
                                            {$L.l2958}
                                        </li>
                                        {microsoft.loading && <li data-menu-note>{$L.l2959}</li>}
                                        {!microsoft.loading && microsoft.sites?.length == 0 && <li data-menu-note>{$L.l2960}</li>}
                                        {(microsoft.sites ?? []).map((site) => {
                                            const done = microsoft.saved[`${keyOf(d)}:${site.id}`];
                                            return (
                                                <li>
                                                    {done ? (
                                                        <a href={done.link} target="_blank" rel="noopener" onclick={() => (menu = null)}>
                                                            <i class={officeIcon(d)} />
                                                            {site.name} <small>{$L.l2917}</small>
                                                        </a>
                                                    ) : (
                                                        <button type="button" title={site.url} disabled={microsoft.saving} onclick={() => ((menu = null), saveMicrosoft(d, site))}>
                                                            <i class="vp:i-[hugeicons--building-03]" />
                                                            {site.name}
                                                        </button>
                                                    )}
                                                </li>
                                            );
                                        })}
                                    </ul>
                                )}
                                {menu == "save" && (
                                    <ul data-work-menu>
                                        <li data-menu-title>{$L.l2916}</li>
                                        {formats.map((f) => (
                                            <li>
                                                {saved[f] ? (
                                                    <a href={`/workiq/file/${saved[f]!.id}`} onclick={(e: Event) => (e.preventDefault(), (menu = null), m.route.set(`/workiq/file/${saved[f]!.id}?ai=1`))}>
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
                                        <li data-menu-divider />
                                        <li data-menu-title>{$L.l2949}</li>
                                        {(d.kind == "workbook" ? (["xlsx"] as Array<Format>) : ([nativeOf(d), "pdf"] as Array<Format>)).map((f) => {
                                            const g = googleSaved[keyOf(d)]?.[f];
                                            return (
                                                <li>
                                                    {g ? (
                                                        <a href={g.link} target="_blank" rel="noopener" onclick={() => (menu = null)}>
                                                            <i class={googleIcon(d, f)} />
                                                            {googleName(d, f)} <small>{$L.l2917}</small>
                                                        </a>
                                                    ) : (
                                                        <button type="button" disabled={!!googleSaving} onclick={() => ((menu = null), saveGoogle(panel, d, f))}>
                                                            <i class={googleSaving == f ? "vp:i-[svg-spinners--ring-resize]" : googleIcon(d, f)} />
                                                            {googleName(d, f)} <small>{f == "pdf" ? ".pdf" : $L.l2950}</small>
                                                        </button>
                                                    )}
                                                </li>
                                            );
                                        })}
                                        <li data-menu-divider />
                                        <li data-menu-title>{$L.l2964.replace("{format}", officeName(d))}</li>
                                        {(["me", "sites"] as const).map((dest) => {
                                            const done = dest == "me" ? microsoft.saved[`${keyOf(d)}:me`] : null;
                                            return (
                                                <li>
                                                    {done ? (
                                                        <a href={done.link} target="_blank" rel="noopener" onclick={() => (menu = null)}>
                                                            <i class={officeIcon(d)} />
                                                            {$L.l2965} <small>{$L.l2917}</small>
                                                        </a>
                                                    ) : (
                                                        <button
                                                            type="button"
                                                            disabled={microsoft.saving}
                                                            onclick={() => (dest == "me" ? ((menu = null), saveMicrosoft(d)) : ((menu = "sites"), microsoft.sites ?? loadSites()))}
                                                        >
                                                            <i class={microsoft.saving && dest == "me" ? "vp:i-[svg-spinners--ring-resize]" : dest == "me" ? "vp:i-[logos--microsoft-onedrive]" : officeIcon(d)} />
                                                            {dest == "me" ? $L.l2965 : $L.l2966} <small>{dest == "me" ? `.${nativeOf(d)}` : "›"}</small>
                                                        </button>
                                                    )}
                                                </li>
                                            );
                                        })}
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
                    ) : d.kind == "workbook" ? (
                        m(WorkbookView, { doc: d })
                    ) : (
                        <div data-work-doc>{m(DocPages, { doc: d })}</div>
                    )}
                </aside>
            );
        },
    };
};
