import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { DialogControls } from "@elements/DialogControls";

/** GridCraft's API (window.gridcraft). */
type Sheet = { execute: (command: string, params?: unknown) => Promise<any> };

type Chart = {
    /** PulseBI chart type (VPTypeData.ChartType) or an Excel variant */
    id: string;
    label: string;
    icon: string;
    /** native: an Excel chart (editable, follows the data); format: conditional formatting; visual: a PulseBI picture */
    how: "native" | "format" | "visual";
    type?: string;
    subtype?: string;
    /** what the selected range should look like */
    hint: string;
};

/** Every PulseBI chart type, mapped onto what a spreadsheet can hold. */
export const CHARTS: Array<Chart> = [
    {
        id: "column",
        label: "Column",
        icon: "vp:i-[solar--chart-2-bold-duotone]",
        how: "native",
        type: "column",
        subtype: "clustered",
        hint: "Categories in the first column, one or more value columns",
    },
    {
        id: "columnStacked",
        label: "Stacked column",
        icon: "vp:i-[solar--chart-2-bold-duotone]",
        how: "native",
        type: "column",
        subtype: "stacked",
        hint: "Categories, then the parts that add up",
    },
    {
        id: "bar",
        label: "Bar",
        icon: "vp:i-[solar--chart-square-bold-duotone]",
        how: "native",
        type: "bar",
        subtype: "clustered",
        hint: "Categories in the first column, one or more value columns",
    },
    {
        id: "barStacked",
        label: "Stacked bar",
        icon: "vp:i-[solar--chart-square-bold-duotone]",
        how: "native",
        type: "bar",
        subtype: "stacked",
        hint: "Categories, then the parts that add up",
    },
    {
        id: "line",
        label: "Line",
        icon: "vp:i-[solar--graph-up-bold-duotone]",
        how: "native",
        type: "line",
        subtype: "markers",
        hint: "Dates or periods in the first column, then series",
    },
    {
        id: "area",
        label: "Area",
        icon: "vp:i-[solar--graph-bold-duotone]",
        how: "native",
        type: "area",
        hint: "Periods in the first column, then series",
    },
    {
        id: "areaStacked",
        label: "Stacked area",
        icon: "vp:i-[solar--graph-bold-duotone]",
        how: "native",
        type: "area",
        subtype: "stacked",
        hint: "Periods, then the parts that add up",
    },
    {
        id: "combo",
        label: "Combo",
        icon: "vp:i-[solar--presentation-graph-bold-duotone]",
        how: "native",
        type: "combo",
        hint: "Categories, a value column (bars) and a second one (line)",
    },
    {
        id: "pie",
        label: "Pie",
        icon: "vp:i-[solar--pie-chart-2-bold-duotone]",
        how: "native",
        type: "pie",
        hint: "Labels and one value column",
    },
    {
        id: "donut",
        label: "Donut",
        icon: "vp:i-[solar--pie-chart-3-bold-duotone]",
        how: "native",
        type: "doughnut",
        hint: "Labels and one value column",
    },
    {
        id: "scatter",
        label: "Scatter",
        icon: "vp:i-[solar--graph-new-bold-duotone]",
        how: "native",
        type: "scatter",
        hint: "An X column and one or more Y columns",
    },
    {
        id: "bubble",
        label: "Bubble",
        icon: "vp:i-[solar--atom-bold-duotone]",
        how: "native",
        type: "bubble",
        hint: "X, Y and bubble size columns",
    },
    {
        id: "radar",
        label: "Radar",
        icon: "vp:i-[solar--radar-bold-duotone]",
        how: "native",
        type: "radar",
        hint: "Dimensions in the first column, a column per series",
    },
    {
        id: "funnel",
        label: "Funnel",
        icon: "vp:i-[solar--filter-bold-duotone]",
        how: "native",
        type: "funnel",
        hint: "Stages and their values, largest first",
    },
    {
        id: "treemap",
        label: "Treemap",
        icon: "vp:i-[solar--widget-4-bold-duotone]",
        how: "native",
        type: "treemap",
        hint: "Category (and sub-category) columns, then a value",
    },
    {
        id: "sunburst",
        label: "Sunburst",
        icon: "vp:i-[solar--sun-2-bold-duotone]",
        how: "native",
        type: "sunburst",
        hint: "Level columns (outer to inner), then a value",
    },
    {
        id: "boxplot",
        label: "Box plot",
        icon: "vp:i-[solar--align-vertical-spacing-bold-duotone]",
        how: "native",
        type: "boxWhisker",
        hint: "One column of values per group",
    },
    {
        id: "candle",
        label: "Candlestick",
        icon: "vp:i-[solar--chart-bold-duotone]",
        how: "native",
        type: "stock",
        hint: "Date, Open, High, Low, Close",
    },
    {
        id: "heatmap",
        label: "Heatmap",
        icon: "vp:i-[solar--widget-5-bold-duotone]",
        how: "format",
        hint: "A grid of numbers with row and column labels: colour shows the value",
    },
    {
        id: "gauge",
        label: "Gauge",
        icon: "vp:i-[solar--round-graph-bold-duotone]",
        how: "visual",
        hint: "A label and one value (a share like 0.82 shows as %)",
    },
    {
        id: "sankey",
        label: "Sankey",
        icon: "vp:i-[solar--routing-2-bold-duotone]",
        how: "visual",
        hint: "Source, Target and Value columns",
    },
    {
        id: "chord",
        label: "Chord",
        icon: "vp:i-[solar--refresh-circle-bold-duotone]",
        how: "visual",
        hint: "Source, Target and Value columns",
    },
    {
        id: "graph",
        label: "Network graph",
        icon: "vp:i-[solar--share-circle-bold-duotone]",
        how: "visual",
        hint: "Source and Target columns (Value optional)",
    },
    {
        id: "tree",
        label: "Tree",
        icon: "vp:i-[solar--structure-bold-duotone]",
        how: "visual",
        hint: "Parent and Child columns, or one column per level",
    },
];

const colLetters = (n: number) => {
    let s = "";
    for (n += 1; n > 0; n = Math.floor((n - 1) / 26)) s = String.fromCharCode(65 + ((n - 1) % 26)) + s;
    return s;
};
const colIndex = (letters: string) => letters.split("").reduce((v, c) => v * 26 + c.charCodeAt(0) - 64, 0) - 1;
const parse = (range: string) => {
    const [a, b = a] = range.replace(/\$/g, "").split(":");
    const ca = a!.match(/([A-Z]+)(\d+)/)!,
        cb = b!.match(/([A-Z]+)(\d+)/)!;
    return { c1: colIndex(ca[1]!), r1: +ca[2]!, c2: colIndex(cb[1]!), r2: +cb[2]! };
};
const num = (v: unknown) =>
    typeof v == "number" ? v : typeof v == "string" && v.trim() !== "" && !isNaN(+v) ? +v : null;

/** The selected range (or, for a single cell, the data around it). */
const selectedRange = async (ed: Sheet) => {
    let sel = String((await ed.execute("document.inspect", {}))?.selection ?? "A1").split(",")[0]!;
    if (!sel.includes(":")) {
        await ed.execute("selection.currentRegion", {}).catch(() => undefined);
        sel = String((await ed.execute("document.inspect", {}))?.selection ?? sel).split(",")[0]!;
    }
    const read = await ed.execute("sheet.read", { range: sel });
    return {
        range: sel,
        rows: ((read?.values ?? read ?? []) as Array<Array<unknown>>).filter((r) =>
            r.some((v) => v !== null && v !== ""),
        ),
    };
};

/** ECharts option for the PulseBI visuals a spreadsheet can't draw itself. */
const visualOption = (id: string, rows: Array<Array<unknown>>, title: string): any => {
    const head = rows[0] ?? [],
        body = rows.slice(1);
    const numCol = head.findIndex((_, i) => body.length > 0 && body.every((r) => num(r[i]) !== null));
    const textCols = head.map((_, i) => i).filter((i) => i != numCol);
    const base = {
        animation: false,
        backgroundColor: "#fff",
        title: { text: title, left: "center", textStyle: { fontSize: 16 } },
    };
    if (id == "gauge") {
        const v = num(body[0]?.[numCol >= 0 ? numCol : 1]) ?? num(head.find((x) => num(x) !== null)) ?? 0;
        const pct = v <= 1;
        const value = pct ? Math.round(v * 1000) / 10 : v;
        const max = pct ? 100 : Math.pow(10, Math.ceil(Math.log10(Math.max(1, value * 1.2))));
        return {
            ...base,
            series: [
                {
                    type: "gauge",
                    max,
                    progress: { show: true, width: 14 },
                    axisLine: { lineStyle: { width: 14 } },
                    detail: { formatter: pct ? "{value}%" : "{value}", fontSize: 28 },
                    data: [{ value, name: String(body[0]?.[textCols[0] ?? 0] ?? head[0] ?? "") }],
                },
            ],
        };
    }
    const [s, t] = [textCols[0] ?? 0, textCols[1] ?? 1];
    const links = body
        .filter((r) => r[s] != null && r[t] != null && String(r[s]) !== "" && String(r[t]) !== "")
        .map((r) => ({ source: String(r[s]), target: String(r[t]), value: numCol >= 0 ? (num(r[numCol]) ?? 1) : 1 }));
    const names = [...new Set(links.flatMap((l) => [l.source, l.target]))];
    if (!links.length) throw new Error($L.l2486);
    if (id == "sankey")
        return {
            ...base,
            tooltip: {},
            series: [
                {
                    type: "sankey",
                    top: 50,
                    data: names.map((name) => ({ name })),
                    links: links.filter((l) => l.source != l.target),
                    emphasis: { focus: "adjacency" },
                    lineStyle: { color: "gradient", curveness: 0.5 },
                },
            ],
        };
    if (id == "chord")
        return {
            ...base,
            tooltip: {},
            legend: { bottom: 0 },
            series: [
                {
                    type: "chord",
                    center: ["50%", "52%"],
                    radius: ["58%", "64%"],
                    label: { show: true },
                    data: names.map((name) => ({ name })),
                    links,
                },
            ],
        };
    if (id == "graph") {
        const weight = new Map<string, number>();
        links.forEach(
            (l) => (
                weight.set(l.source, (weight.get(l.source) ?? 0) + l.value),
                weight.set(l.target, (weight.get(l.target) ?? 0) + l.value)
            ),
        );
        const top = Math.max(...weight.values());
        return {
            ...base,
            tooltip: {},
            series: [
                {
                    type: "graph",
                    layout: "force",
                    roam: false,
                    top: 50,
                    label: { show: true, position: "right" },
                    force: { repulsion: 220, edgeLength: [60, 140] },
                    data: names.map((name) => ({ name, symbolSize: 12 + 30 * ((weight.get(name) ?? 0) / top) })),
                    links: links.map((l) => ({ source: l.source, target: l.target })),
                    lineStyle: { color: "source", curveness: 0.2, opacity: 0.6 },
                },
            ],
        };
    }
    // tree: parent/child pairs, or one column per level
    type Node = { name: string; children: Array<Node> };
    const nodes = new Map<string, Node>();
    const node = (n: string) => nodes.get(n) ?? (nodes.set(n, { name: n, children: [] }), nodes.get(n)!);
    const children = new Set<string>();
    if (textCols.length > 2)
        body.forEach((r) => {
            let parent: Node | null = null,
                path = "";
            for (const c of textCols) {
                if (r[c] == null || String(r[c]) === "") break;
                path = `${path}›${r[c]}`;
                const n = nodes.get(path) ?? (nodes.set(path, { name: String(r[c]), children: [] }), nodes.get(path)!);
                if (parent && !parent.children.includes(n)) (parent.children.push(n), children.add(path));
                parent = n;
            }
        });
    else links.forEach((l) => (node(l.source).children.push(node(l.target)), children.add(l.target)));
    const roots = [...nodes.entries()].filter(([k]) => !children.has(k)).map(([, n]) => n);
    const root = roots.length == 1 ? roots[0]! : { name: title, children: roots };
    return {
        ...base,
        tooltip: {},
        series: [
            {
                type: "tree",
                data: [root],
                top: 50,
                left: "12%",
                bottom: 20,
                right: "22%",
                symbolSize: 9,
                initialTreeDepth: -1,
                label: { position: "left", verticalAlign: "middle", align: "right" },
                leaves: { label: { position: "right", align: "left" } },
            },
        ],
    };
};

/** Renders a PulseBI visual off screen and returns a PNG (base64). */
const renderPng = async (option: any) => {
    const echarts = await import("echarts");
    const div = document.createElement("div");
    div.style.cssText = "position:fixed;left:-10000px;top:0;width:960px;height:600px";
    document.body.append(div);
    try {
        const chart = echarts.init(div, null, { renderer: "canvas" });
        chart.setOption(option);
        if (option.series?.[0]?.layout == "force") await new Promise((r) => setTimeout(r, 1500)); // let the layout settle
        const url = chart.getDataURL({ type: "png", pixelRatio: 2, backgroundColor: "#fff" });
        chart.dispose();
        return url.split(",")[1]!;
    } finally {
        div.remove();
    }
};

/** Adds the chart for the selected range. Returns a short description of what was added. */
export const insertChart = async (ed: Sheet, c: Chart) => {
    const { range, rows } = await selectedRange(ed);
    if (rows.length < 2) throw new Error($L.l2487);
    const b = parse(range);
    const title = String(rows[0]?.[rows[0].length - 1] ?? c.label);
    // next to the data, below the charts and pictures already on the sheet (about 18 rows each)
    const ins = await ed.execute("document.inspect", {}).catch(() => null);
    const sheet = (ins?.sheets ?? []).find((x: any) => x.name == ins?.activeSheet) ?? ins?.sheets?.[0];
    const objects = (sheet?.charts?.length ?? 0) + (typeof sheet?.images == "number" ? sheet.images : (sheet?.images?.length ?? 0));
    const at = `${colLetters(b.c2 + 2)}${b.r1 + objects * 18}`;
    if (c.how == "native") {
        await ed.execute("insert.chart", {
            range,
            type: c.type,
            ...(c.subtype ? { subtype: c.subtype } : {}),
            title: `${c.label}: ${title}`,
            at,
        });
        return `${c.label} · ${range}`;
    }
    if (c.how == "format") {
        // heatmap: a three-colour scale over the numbers (labels in the first row and column stay as they are)
        const values = `${colLetters(b.c1 + 1)}${b.r1 + 1}:${colLetters(b.c2)}${b.r2}`;
        await ed.execute("home.conditionalFormat", {
            range: values,
            rule: { type: "colorScale", colors: ["#63BE7B", "#FFEB84", "#F8696B"] },
        });
        return `${c.label} · ${values}`;
    }
    const png = await renderPng(visualOption(c.id, rows, `${c.label}: ${title}`));
    await ed.execute("insert.picture", {
        base64: png,
        mime: "image/png",
        at,
        width: 480,
        height: 300,
        alt: `${c.label} (PulseBI) of ${range}`,
    });
    return `${c.label} · ${range}`;
};

interface WorkIqChartGallery extends VPTypeApp.DialogAttributes {
    editor: () => Sheet | undefined;
}

/** Insert › Chart: every PulseBI chart type for the selected cells. */
export const WorkIqChartGallery: m.ClosureComponent<WorkIqChartGallery> = ({ attrs }) => {
    (attrs as Required<VPTypeApp.DialogAttributes>)._screen.size = "large";
    let busy = "";
    const pick = async (c: Chart) => {
        const ed = attrs.editor();
        if (!ed || busy) return;
        busy = c.id;
        m.redraw();
        try {
            const done = await insertChart(ed, c);
            $U.dialog.close(attrs);
            $U.toast.open({ type: "success", message: `${$L.l2488} ${done}` });
        } catch (e: any) {
            $U.toast.open({ type: "error", message: e?.message ?? $L.l104 });
        } finally {
            busy = "";
            m.redraw();
        }
    };
    const group = (title: string, note: string, list: Array<Chart>) => (
        <section>
            <h4>
                {title} <small>{note}</small>
            </h4>
            <div data-chart-grid>
                {list.map((c) => (
                    <button
                        type="button"
                        data-chart={c.id}
                        data-busy={busy == c.id}
                        disabled={!!busy}
                        title={c.hint}
                        onclick={() => pick(c)}
                    >
                        <i class={busy == c.id ? "vp:i-[svg-spinners--ring-resize]" : c.icon} />
                        <b>{c.label}</b>
                        <small>{c.hint}</small>
                    </button>
                ))}
            </div>
        </section>
    );
    return {
        view: () => (
            <article data-chart-gallery>
                <header>
                    <h3 class="vp:sh-text-gradient-linear vp:text-xl">{$L.l2480}</h3>
                    {m(DialogControls, { dialog: attrs })}
                </header>
                <div>
                    <p>{$L.l2481}</p>
                    {group(
                        $L.l2482,
                        $L.l2483,
                        CHARTS.filter((c) => c.how != "visual"),
                    )}
                    {group(
                        $L.l2484,
                        $L.l2485,
                        CHARTS.filter((c) => c.how == "visual"),
                    )}
                </div>
            </article>
        ),
    };
};
