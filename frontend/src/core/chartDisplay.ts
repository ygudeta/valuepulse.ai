/**
 * Widget display settings (labels, legend, sort, top N, number format, goal), applied when a chart is drawn so a
 * change never re-runs the query. `before` reshapes the dataset the chart builder reads; `after` adjusts the built
 * ECharts option. Also: which chart types fit a widget's data, for the editor's chart picker.
 */

import { ruleIcon, ruleMatches, ruleSentence, ruleText, toneColor, type Rule } from "./boardRules";

type Display = VPTypeBI.WidgetDisplay;
type Fmt = (value: any, format?: string | null) => string | number;

const ISO_TIME = /^\d{4}-\d{2}/;

const isAuto = (v: any) => v === undefined || v === null || v === "" || v === "auto";

/** True when the chart's first column is time (months, days): sorting and "top N" don't apply there. */
export const isTimeAxis = (dataset?: VPTypeData.ChartView["dataset"]) => {
    const first = (dataset?.dimensions?.[0] ?? {}) as any,
        labels = (dataset?.source ?? []).slice(0, 5).map((row: any) => String(row?.[0] ?? ""));
    return (
        first.type == "time" ||
        (labels.length > 0 && labels.every((l: string) => ISO_TIME.test(l))) ||
        // seasons and fiscal years: a column of plain years (1950, 1951…) reads as time too
        (labels.length > 1 && labels.every((l: string) => /^(19|20)\d{2}$/.test(l.trim())))
    );
};

/**
 * The format a value is shown in: the detected one ("percent" = 0..1, "percent100" = 0..100, "currency",
 * "number" = 1.2K) unless the user chose another; "exact" = 1,234.5. Decimals ride along as "format|decimals".
 */
export const effectiveFormat = (detected?: string | null, display?: Display, sample: Array<number> = []) => {
    const base = String(detected ?? "").split("|")[0] || "number";
    let format = base;
    switch (isAuto(display?.format) ? null : display!.format) {
        case "percent":
            format =
                base == "percent" || base == "percent100"
                    ? base
                    : sample.length && sample.every((v) => Math.abs(v) <= 1.5)
                      ? "percent"
                      : "percent100";
            break;
        case "currency":
            format = "currency";
            break;
        case "number":
            format = "exact";
            break;
        case "compact":
            format = "number";
            break;
    }
    return display?.decimals === null || display?.decimals === undefined ? format : `${format}|${display.decimals}`;
};

/** A goal typed the way it reads ("85" on a percentage chart) in the data's own units (0.85 when stored 0..1). */
export const goalInDataUnits = (goal: number, format?: string | null) =>
    String(format ?? "").startsWith("percent|") || format == "percent" ? (goal > 1.5 ? goal / 100 : goal) : goal;

const valueColumns = (dataset: any) =>
    (dataset?.dimensions ?? []).slice(1).map((_: any, i: number) => i + 1) as Array<number>;

/* ------------------------------------------------------------------------------------------------------------
 * Quick table calculations, what-if, trend and forecast (Tableau's quick table calcs and analytics pane): computed
 * from the dataset in the browser, so a change never re-runs the query.
 * ---------------------------------------------------------------------------------------------------------- */

/** Board parameter values (the viewer's sliders), read when a chart is drawn. */
export const boardParams: Record<string, { name: string; value: number }> = {};
/** What the viewer set with a parameter's slider (until the board is opened again). */
export const paramValues: Record<string, number> = {};
/** The board's parameters as the charts read them: the viewer's value, else the saved starting value. */
export const syncBoardParams = (board?: { parameters?: Array<{ id: string; name: string; value: number }> }) => {
    for (const p of board?.parameters ?? [])
        boardParams[p.id] = { name: p.name, value: paramValues[p.id] ?? Number(p.value) };
};

const CARTESIAN = new Set(["bar", "line", "area", "combo"]);
const CALC_LABEL: Record<string, string> = {
    running: "running total",
    pctTotal: "% of total",
    diff: "difference",
    pctDiff: "% difference",
    movingAvg: "moving average",
    rank: "rank",
    index: "index",
};

/** One value column through a quick table calculation (in the rows' own order, like Tableau's "table across"). */
const quickCalc = (values: Array<number | null>, calc: string): Array<number | null> => {
    const n = (v: any) => (v == null || isNaN(Number(v)) ? null : Number(v));
    const xs = values.map(n);
    switch (calc) {
        case "running": {
            let t = 0;
            return xs.map((v) => (v == null ? null : (t += v)));
        }
        case "pctTotal": {
            const t = xs.reduce<number>((a, v) => a + (v ?? 0), 0);
            return xs.map((v) => (v == null || !t ? null : v / t));
        }
        case "diff":
            return xs.map((v, i) => (i == 0 || v == null || xs[i - 1] == null ? null : v - xs[i - 1]!));
        case "pctDiff":
            return xs.map((v, i) =>
                i == 0 || v == null || !xs[i - 1] ? null : (v - xs[i - 1]!) / Math.abs(xs[i - 1]!),
            );
        case "movingAvg":
            return xs.map((_, i) => {
                const w = xs.slice(Math.max(0, i - 2), i + 1).filter((v): v is number => v != null);
                return w.length ? w.reduce((a, b) => a + b, 0) / w.length : null;
            });
        case "rank": {
            const sorted = [...new Set(xs.filter((v): v is number => v != null))].sort((a, b) => b - a);
            return xs.map((v) => (v == null ? null : sorted.indexOf(v) + 1));
        }
        case "index": {
            const base = xs.find((v) => v != null && v != 0);
            return xs.map((v) => (v == null || !base ? null : (v / base) * 100));
        }
    }
    return xs;
};

/** Least-squares line (or exponential curve) through the points, at x = 0..n-1+ahead. */
const trendOf = (ys: Array<number | null>, kind: "linear" | "exponential", length: number) => {
    const pts = ys.map((y, x) => [x, y] as const).filter(([, y]) => y != null && (kind == "linear" || y! > 0)) as Array<
        [number, number]
    >;
    if (pts.length < 3) return null;
    const tx = (y: number) => (kind == "exponential" ? Math.log(y) : y),
        n = pts.length,
        sx = pts.reduce((a, [x]) => a + x, 0),
        sy = pts.reduce((a, [, y]) => a + tx(y), 0),
        sxy = pts.reduce((a, [x, y]) => a + x * tx(y), 0),
        sxx = pts.reduce((a, [x]) => a + x * x, 0),
        b = (n * sxy - sx * sy) / (n * sxx - sx * sx || 1),
        a = (sy - b * sx) / n;
    return Array.from({ length }, (_, x) => (kind == "exponential" ? Math.exp(a + b * x) : a + b * x));
};

/** Holt's linear exponential smoothing: the next `ahead` values. */
const holt = (ys: Array<number>, ahead: number, alpha = 0.5, beta = 0.3) => {
    let level = ys[0]!,
        trend = ys.length > 1 ? ys[1]! - ys[0]! : 0;
    for (let i = 1; i < ys.length; i++) {
        const prev = level;
        level = alpha * ys[i]! + (1 - alpha) * (level + trend);
        trend = beta * (level - prev) + (1 - beta) * trend;
    }
    return Array.from({ length: ahead }, (_, h) => level + (h + 1) * trend);
};

/** The dates after the last one, one period apart (months when the data is monthly, else the typical gap in days). */
const nextDates = (labels: Array<string>, ahead: number) => {
    // plain years continue as plain years
    if (labels.length && labels.every((l) => /^(19|20)\d{2}$/.test(l.trim()))) {
        const last = Number(labels[labels.length - 1]);
        return Array.from({ length: ahead }, (_, h) => String(last + h + 1));
    }
    const ds = labels.map((l) => new Date(l)).filter((d) => !isNaN(+d));
    if (ds.length < 2) return [];
    const last = ds[ds.length - 1]!,
        gaps = ds
            .slice(1)
            .map((d, i) => (+d - +ds[i]!) / 864e5)
            .sort((a, b) => a - b),
        gap = gaps[Math.floor(gaps.length / 2)]!,
        monthly = gap >= 27 && gap <= 32,
        yearly = gap >= 360 && gap <= 370,
        out: Array<string> = [];
    for (let h = 1; h <= ahead; h++) {
        const d = new Date(last);
        if (yearly) d.setUTCFullYear(d.getUTCFullYear() + h);
        else if (monthly) d.setUTCMonth(d.getUTCMonth() + h);
        else d.setTime(+last + gap * h * 864e5);
        out.push(d.toISOString().slice(0, 10));
    }
    return out;
};

/** The bucket a date falls in at a grain: ISO dates for day/week/month (the axis prints them), labels for quarter/year. */
const bucketOf = (label: string, grain: string) => {
    const d = new Date(String(label).slice(0, 10) + "T00:00:00Z");
    if (isNaN(+d)) return String(label);
    const y = d.getUTCFullYear(),
        m = d.getUTCMonth();
    if (grain == "year") return String(y);
    if (grain == "quarter") return `${y} Q${Math.floor(m / 3) + 1}`;
    if (grain == "month") return `${y}-${String(m + 1).padStart(2, "0")}-01`;
    if (grain == "week") {
        const monday = new Date(d);
        monday.setUTCDate(d.getUTCDate() - ((d.getUTCDay() + 6) % 7));
        return monday.toISOString().slice(0, 10);
    }
    return d.toISOString().slice(0, 10);
};

/** Rates and averages are averaged when rolled up; counts and amounts are added. */
const averaged = (dim: any) =>
    String(dim?.format ?? "").startsWith("percent") ||
    /avg|average|rate|ratio|pct|percent|mean|per_/i.test(String(dim?.name ?? ""));

/** Date drill: rows rolled up (or kept) at the chosen grain, in date order. */
export const regrain = (view: VPTypeData.ChartView, grain?: string): VPTypeData.ChartView => {
    if (!grain || grain == "auto" || !view?.dataset) return view;
    const dataset = view.dataset as any,
        rows = (dataset.source ?? []) as Array<Array<any>>;
    if (!rows.length || !rows.every((r) => /^\d{4}-\d{2}-\d{2}/.test(String(r?.[0] ?? "")))) return view;
    const dims = dataset.dimensions ?? [],
        groups = new Map<string, Array<Array<any>>>();
    for (const r of rows) {
        const k = bucketOf(String(r[0]), grain);
        groups.set(k, [...(groups.get(k) ?? []), r]);
    }
    const out = [...groups.entries()]
        .sort((a, b) => a[0].localeCompare(b[0]))
        .map(([k, rs]) => [
            k,
            ...dims.slice(1).map((d: any, j: number) => {
                const vals = rs.map((r) => Number(r[j + 1])).filter((v) => !isNaN(v) && v !== null);
                if (!vals.length) return null;
                const sum = vals.reduce((a, b) => a + b, 0);
                return averaged(d) ? sum / vals.length : sum;
            }),
        ]);
    const first = typeof dims[0] == "object" ? dims[0] : { name: String(dims[0]) };
    return {
        ...view,
        dataset: {
            ...dataset,
            source: out,
            dimensions: [
                grain == "quarter" || grain == "year" ? { ...first, type: "ordinal" } : first,
                ...dims.slice(1),
            ],
        },
    } as VPTypeData.ChartView;
};

/** Calcs, what-if, trend and forecast as dataset changes: new columns are tagged with a role the chart styles. */
const analyticsBefore = (view: VPTypeData.ChartView, display: Display): VPTypeData.ChartView => {
    if (!CARTESIAN.has(String(view.type)) || !view.dataset) return view;
    const dataset = view.dataset as any;
    let dims = [...(dataset.dimensions ?? [])] as Array<any>,
        rows = (dataset.source ?? []).map((r: any) => [...r]) as Array<Array<any>>;
    const cols = valueColumns({ dimensions: dims });
    if (!cols.length || !rows.length) return view;
    // quick table calculation on every value column
    if (display.calc && display.calc != "none") {
        cols.forEach((c) => {
            const out = quickCalc(
                rows.map((r) => r[c]),
                display.calc!,
            );
            rows.forEach((r, i) => (r[c] = out[i]));
            const d = typeof dims[c] == "object" ? dims[c] : { name: String(dims[c]) };
            dims[c] = {
                ...d,
                displayName: `${d.displayName ?? d.name} (${CALC_LABEL[display.calc!]})`,
                format:
                    display.calc == "pctTotal" || display.calc == "pctDiff"
                        ? "percent"
                        : display.calc == "rank" || display.calc == "index"
                          ? "exact"
                          : d.format,
            };
        });
    }
    const first = cols[0]!,
        firstDim = typeof dims[first] == "object" ? dims[first] : { name: String(dims[first]) },
        add = (name: string, role: string, values: Array<number | null>) => {
            dims = [
                ...dims,
                { name: `${role}_${dims.length}`, displayName: name, type: "number", format: firstDim.format, role },
            ];
            rows.forEach((r, i) => r.push(values[i] ?? null));
        };
    // what-if: a board parameter applied to the first measure
    const wi = display.whatIf,
        p = wi ? boardParams[wi.param] : undefined;
    if (wi && p) {
        const f = (v: number) =>
            wi.mode == "multiply" ? v * p.value : wi.mode == "add" ? v + p.value : v * (1 + p.value / 100);
        add(
            wi.label || `What-if: ${p.name} ${wi.mode == "percent" ? `${p.value > 0 ? "+" : ""}${p.value}%` : p.value}`,
            "whatif",
            rows.map((r) => (r[first] == null ? null : f(Number(r[first])))),
        );
    }
    const a = display.analytics,
        time = isTimeAxis(dataset);
    const actual = rows.map((r) => (r[first] == null ? null : Number(r[first])));
    // forecast: future periods on a time axis (the line joins the last actual point)
    const ahead = time && a?.forecast && a.forecast > 0 ? Math.min(24, Math.round(a.forecast)) : 0;
    const known = actual.filter((v): v is number => v != null);
    // like Tableau, no forecast from a handful of points (four days of data would extrapolate a guess)
    if (ahead && known.length >= 6) {
        const future = holt(known, ahead),
            dates = nextDates(
                rows.map((r) => String(r[0])),
                ahead,
            );
        if (dates.length == ahead) {
            const width = dims.length;
            const fc = rows.map((_, i) => (i == rows.length - 1 ? actual[i] : null)) as Array<number | null>;
            dates.forEach((d, h) => {
                const row = Array(width).fill(null);
                row[0] = d;
                rows.push(row);
                fc.push(future[h]!);
            });
            add(`Forecast (${ahead} periods)`, "forecast", fc);
        }
    }
    // trend line over the actual points (extends over forecast periods)
    if (a?.trend && a.trend != "none") {
        const t = trendOf(actual, a.trend, rows.length);
        t && add(`Trend (${a.trend})`, "trend", t);
    }
    return { ...view, dataset: { ...dataset, dimensions: dims, source: rows } } as VPTypeData.ChartView;
};

/** Dataset as the user wants to see it: sorted, cut to the top N, values in the chosen format. */
export const displayBefore = (view: VPTypeData.ChartView, display?: Display): VPTypeData.ChartView => {
    if (!display || !view?.dataset) return view;
    view = regrain(view, display.grain);
    // years stored as numbers (1950…): labels on the axis, not "2K"
    const raw = (view.dataset as any).source as Array<Array<any>> | undefined;
    if (raw?.length && raw.every((r) => /^(19|20)\d{2}(\.0+)?$/.test(String(r?.[0] ?? "").trim())))
        view = {
            ...view,
            dataset: {
                ...(view.dataset as any),
                source: raw.map((r) => [String(parseInt(String(r[0]), 10)), ...r.slice(1)]),
                // the year column is a label: no number format (or the axis prints 1950 as "2K")
                dimensions: ((view.dataset as any).dimensions ?? []).map((d: any, i: number) =>
                    i == 0 && d && typeof d == "object" ? { ...d, format: undefined, type: "ordinal" } : d,
                ),
            },
        } as any;
    const dataset = view.dataset as any,
        timeAxis = isTimeAxis(dataset),
        source = [...(dataset.source ?? [])] as Array<Array<any>>,
        firstValue = valueColumns(dataset)[0] ?? 1;
    // "Top 5" reads as the five largest: with no explicit order, a top N sorts largest first
    const sort = isAuto(display.sort) ? (display.top && display.top > 0 ? "desc" : "auto") : display.sort;
    if (!timeAxis && sort != "auto") {
        source.sort((a, b) =>
            sort == "label"
                ? String(a?.[0] ?? "").localeCompare(String(b?.[0] ?? ""), undefined, { numeric: true })
                : ((Number(a?.[firstValue]) || 0) - (Number(b?.[firstValue]) || 0)) * (sort == "asc" ? 1 : -1),
        );
    }
    const kept = !timeAxis && display.top && display.top > 0 ? source.slice(0, display.top) : source,
        dimensions = (dataset.dimensions ?? []).map((d: any, i: number) =>
            i == 0 || typeof d != "object"
                ? d
                : {
                      ...d,
                      format: effectiveFormat(
                          d.format,
                          display,
                          kept.map((row) => Number(row?.[i])).filter((n) => !isNaN(n)),
                      ),
                  },
        );
    return analyticsBefore(
        { ...view, dataset: { ...dataset, source: kept, dimensions } } as VPTypeData.ChartView,
        display,
    );
};

const nameOf = (d: any) => String(d?.displayName ?? d?.name ?? "");

/** Column of a measure by its shown or raw name (column 0 is the category, never a measure). */
const measureCol = (dataset: any, name?: string | null) =>
    name ? ((dataset?.dimensions ?? []) as Array<any>).findIndex((d, i) => i > 0 && (nameOf(d) == name || d?.name == name)) : -1;

/**
 * Which marks of a chart each colour rule matches, in the data's own units: the target is the widget's fixed goal or,
 * with `goalMeasure`, the same row's value of that measure; a rule can also compare with another measure.
 */
export const chartRules = (dataset: any, display?: Display) => {
    const rows = (dataset?.source ?? []) as Array<Array<any>>,
        goalCol = measureCol(dataset, display?.goalMeasure),
        out: Array<{ rule: Rule; col: number; rows: Array<number> }> = [];
    const refOf = (rule: Rule, row: Array<any>, col: number) => {
        if (!rule.of) return null;
        if (rule.of == "goal") {
            if (goalCol > 0) return Number(row?.[goalCol]);
            return display?.goal != null && !isNaN(Number(display.goal))
                ? goalInDataUnits(Number(display.goal), dataset?.dimensions?.[col]?.format)
                : null;
        }
        const c = measureCol(dataset, rule.of);
        return c > 0 ? Number(row?.[c]) : null;
    };
    // the same rule added twice is one rule (the legend would otherwise list it again with 0 marks)
    const seen = new Set<string>();
    for (const raw of display?.rules ?? []) {
        const col = measureCol(dataset, raw.measure);
        if (col < 1) continue;
        const same = JSON.stringify([raw.measure, raw.op, raw.value ?? null, raw.from ?? null, raw.to ?? null, raw.of ?? null, raw.tone, raw.icon ?? null, ruleText(raw)]);
        if (seen.has(same)) continue;
        seen.add(same);
        // a typed number reads the way the axis does ("85" on a percentage chart is 0.85)
        const fmt = dataset?.dimensions?.[col]?.format,
            unit = (v: any) => (v == null ? v : goalInDataUnits(Number(v), fmt)),
            rule: Rule = raw.of ? raw : { ...raw, value: unit(raw.value), from: unit(raw.from), to: unit(raw.to) };
        out.push({ rule, col, rows: rows.flatMap((r, i) => (ruleMatches(rule, r?.[col], refOf(rule, r, col)) ? [i] : [])) });
    }
    /** the first rule (in list order) that matches the mark */
    const find = (col: number, index: number) => out.find((o) => o.col == col && o.rows.includes(index))?.rule;
    return { out, find, refOf: (rule: Rule, index: number, col: number) => refOf(rule, rows[index] ?? [], col) };
};

/** One sentence per ruled mark, for a screen reader ("Revenue 12% below target, West: Below target"). */
export const chartRuleSentences = (dataset: any, display: Display | undefined, fmt: Fmt) => {
    const { out, find, refOf } = chartRules(dataset, display),
        rows = (dataset?.source ?? []) as Array<Array<any>>,
        words: Array<string> = [];
    for (const col of [...new Set(out.map((o) => o.col))])
        rows.forEach((row, i) => {
            const rule = find(col, i);
            if (!rule) return;
            const shown = (v: number) => String(fmt(v, dataset.dimensions[col]?.format));
            words.push(
                `${ruleSentence(rule, nameOf(dataset.dimensions[col]), Number(row[col]), refOf(rule, i, col), shown)}, ${String(row[0])}: ${ruleText(rule)}`,
            );
        });
    return words;
};

/** Labels, legend position and the goal line on the built option. */
export const displayAfter = (option: any, view: VPTypeData.ChartView, display: Display | undefined, fmt: Fmt) => {
    if (!display || !option || !view?.dataset) return option;
    const dataset = view.dataset as any,
        series = (Array.isArray(option.series) ? option.series : [option.series]).filter(Boolean),
        horizontal = (option.yAxis as any)?.type == "category",
        points = dataset.source?.length ?? 0;

    /** Values on the marks: every bar / slice; on long lines only the latest point (an end label). */
    if (display.labels !== undefined) {
        series.forEach((s: any, i: number) => {
            const format = dataset.dimensions?.[i + 1]?.format,
                valueOf = (p: any) => (Array.isArray(p.value) ? p.value[i + 1] : p.value);
            if (s.type == "pie") {
                s.label = display.labels
                    ? { show: true, formatter: (p: any) => `${p.name}\n${fmt(valueOf(p), format)} · ${p.percent}%` }
                    : { show: false };
                s.labelLine = { ...(s.labelLine ?? {}), show: !!display.labels };
                return;
            }
            if (s.type == "line" && points > 24) {
                s.endLabel = display.labels
                    ? { show: true, formatter: (p: any) => String(fmt(valueOf(p), format)), fontSize: 11 }
                    : { show: false };
                return;
            }
            s.label = display.labels
                ? {
                      show: true,
                      position: horizontal ? "right" : "top",
                      fontSize: 11,
                      color: document.documentElement?.dataset?.theme == "dark" ? "#d7dce4" : "#343c4b",
                      formatter: (p: any) => String(fmt(valueOf(p), format)),
                  }
                : { show: false };
            s.labelLayout = { hideOverlap: true };
        });
    }

    /** Legend: top right (default), bottom, or hidden. */
    if (!isAuto(display.legend) && option.legend) {
        if (display.legend == "none") option.legend = { ...option.legend, show: false };
        if (display.legend == "bottom") {
            option.legend = { ...option.legend, show: true, top: "auto", bottom: 0, right: "auto", left: "center" };
            option.grid && (option.grid = { ...option.grid, bottom: (Number(option.grid.bottom) || 0) + 24 });
        }
        if ((display.legend == "none" || display.legend == "bottom") && option.grid)
            option.grid = { ...option.grid, top: Math.min(Number(option.grid.top) || 12, 12) };
    }

    /** Marks: size, shape, opacity and line style, on every series of the chart (Tableau's Marks card). */
    const marks = display.marks;
    if (marks) {
        const size = Math.min(2, Math.max(0.5, Number(marks.size) || 1)),
            // a saved board stores unset fields as null: null is "not set", never 0
            opacity = marks.opacity == null ? undefined : Math.min(1, Math.max(0.2, Number(marks.opacity))),
            shape = marks.shape && marks.shape != "auto" ? marks.shape : undefined,
            symbol =
                shape == "square"
                    ? "rect"
                    : shape == "diamond"
                      ? "diamond"
                      : shape == "triangle"
                        ? "triangle"
                        : "circle";
        series.forEach((s: any) => {
            if (s.type == "bar") {
                size != 1 &&
                    (s.barMaxWidth = Math.round(28 * size)) &&
                    (s.barCategoryGap = `${Math.round(40 / size)}%`);
                opacity !== undefined && (s.itemStyle = { ...(s.itemStyle ?? {}), opacity });
                marks.corners == "square" && (s.itemStyle = { ...(s.itemStyle ?? {}), borderRadius: 0 });
            }
            if (s.type == "line") {
                s.lineStyle = { ...(s.lineStyle ?? {}), width: 2 * size };
                s.symbolSize = Math.round(6 * size);
                if (shape == "none") s.showSymbol = false;
                else if (shape) ((s.symbol = symbol), (s.showSymbol = true));
                marks.line == "smooth" && ((s.smooth = true), (s.step = false));
                marks.line == "straight" && ((s.smooth = false), (s.step = false));
                marks.line == "step" && ((s.smooth = false), (s.step = "middle"));
                opacity !== undefined && s.areaStyle && (s.areaStyle = { ...s.areaStyle, opacity: opacity * 0.6 });
            }
            if (s.type == "scatter" || s.type == "effectScatter") {
                shape && shape != "none" && (s.symbol = symbol);
                if (size != 1) {
                    const base = s.symbolSize;
                    s.symbolSize =
                        typeof base == "function"
                            ? (...a: any[]) => base(...a) * size
                            : Math.round((Number(base) || 10) * size);
                }
                opacity !== undefined && (s.itemStyle = { ...(s.itemStyle ?? {}), opacity });
            }
            if (s.type == "radar") {
                shape && shape != "none" && (s.symbol = symbol);
                s.lineStyle = { ...(s.lineStyle ?? {}), width: 2 * size };
                opacity !== undefined && (s.areaStyle = { ...(s.areaStyle ?? {}), opacity: opacity * 0.5 });
            }
            if (
                (s.type == "pie" || s.type == "heatmap" || s.type == "treemap" || s.type == "sunburst") &&
                opacity !== undefined
            )
                s.itemStyle = { ...(s.itemStyle ?? {}), opacity };
        });
    }

    /** Target from another measure: that measure's series becomes a marker on each category instead of a bar. */
    const goalCol = measureCol(dataset, display.goalMeasure),
        goalSeries = goalCol > 0 ? series[goalCol - 1] : undefined;
    if (goalSeries && (goalSeries.type == "bar" || goalSeries.type == "line")) {
        Object.assign(goalSeries, {
            type: "line",
            stack: undefined,
            areaStyle: undefined,
            showSymbol: true,
            symbol: "rect",
            symbolSize: horizontal ? [3, 22] : [22, 3],
            lineStyle: { width: 0, opacity: 0 },
            itemStyle: { color: toneColor("neutral") },
            z: 6,
            label: { show: false },
        });
    }

    /** Goal: a labelled green dashed line across the value axis, next to any analyst markers. */
    const target = series.find((s: any) => s.type == "bar" || s.type == "line");
    if (!goalSeries && display.goal !== null && display.goal !== undefined && !isNaN(Number(display.goal)) && target) {
        const index = series.indexOf(target),
            format = dataset.dimensions?.[index + 1]?.format,
            goal = goalInDataUnits(Number(display.goal), format),
            line = {
                [horizontal ? "xAxis" : "yAxis"]: goal,
                name: display.goalLabel || "Goal",
                lineStyle: { type: "dashed", color: "#16a34a", width: 1.5 },
                label: {
                    show: true,
                    position: "insideEndTop",
                    color: "#16a34a",
                    fontSize: 11,
                    fontWeight: 600,
                    formatter: `${display.goalLabel || "Goal"} ${fmt(goal, format)}`,
                },
            },
            current = target.markLine ?? { symbol: ["none", "none"], silent: true, data: [] };
        target.markLine = { ...current, data: [...(current.data ?? []), line] };
        // keep the goal in view when it sits above every value
        const axisKey = horizontal ? "xAxis" : "yAxis",
            axes = option[axisKey],
            axis = Array.isArray(axes) ? axes[target.yAxisIndex ?? 0] : axes;
        axis && typeof axis == "object" && (axis.max = (v: any) => Math.max(v.max, goal) * 1.04);
    }

    /** Colour rules: the mark takes the tone colour and shows the rule's icon and text (never colour alone). */
    if (display.rules?.length) {
        const { find, out } = chartRules(dataset, display),
            many = points > 12;
        series.forEach((s: any, i: number) => {
            const col = i + 1;
            if ((s.type != "bar" && s.type != "line") || !out.some((o) => o.col == col)) return;
            const format = dataset.dimensions?.[col]?.format,
                keep = s.itemStyle?.color,
                base = s.label;
            s.itemStyle = {
                ...(s.itemStyle ?? {}),
                color: (p: any) => {
                    const hit = find(col, p.dataIndex);
                    return hit ? toneColor(hit.tone) : typeof keep == "function" ? keep(p) : (keep ?? p.color);
                },
            };
            s.label = {
                ...(base ?? {}),
                show: true,
                position: horizontal ? "right" : "top",
                fontSize: 11,
                fontWeight: 600,
                color: (p: any) => {
                    const hit = find(col, p.dataIndex);
                    return hit ? toneColor(hit.tone) : base?.color;
                },
                formatter: (p: any) => {
                    const hit = find(col, p.dataIndex),
                        value = display.labels ? String(fmt(Array.isArray(p.value) ? p.value[col] : p.value, format)) : "";
                    if (!hit) return value;
                    // many marks: the icon on the mark, the text in the legend below the chart
                    return `${ruleIcon(hit)}${many ? "" : " " + ruleText(hit)}${value ? "\n" + value : ""}`;
                },
            };
            s.labelLayout = { hideOverlap: many };
        });
        const sentences = chartRuleSentences(dataset, display, fmt);
        if (sentences.length)
            option.aria = {
                ...(option.aria ?? {}),
                enabled: true,
                decal: { show: false },
                label: { description: sentences.slice(0, 20).join(". ") },
            };
    }

    /** Trend, forecast and what-if columns: dashed lines over any chart type (horizontal bars leave them out). */
    const roleOf = (i: number) => (dataset.dimensions?.[i + 1] as any)?.role as string | undefined;
    series.forEach((s: any, i: number) => {
        const role = roleOf(i);
        if (!role) return;
        if (horizontal) return ((s.show = false), (s.data = []));
        const color = role == "trend" ? "#64748b" : role == "forecast" ? "#7c3aed" : "#f59e0b";
        // trend, forecast and what-if follow the first measure: they belong on its axis, not a second one
        const first = series.find((_: any, j: number) => !roleOf(j));
        Object.assign(s, {
            yAxisIndex: first?.yAxisIndex ?? 0,
            type: "line",
            stack: undefined,
            areaStyle: undefined,
            smooth: role == "trend" && display.analytics?.trend == "exponential",
            showSymbol: role == "forecast",
            symbolSize: 4,
            connectNulls: false,
            itemStyle: { color },
            lineStyle: { type: role == "whatif" ? "dotted" : "dashed", width: 2, color },
            z: 5,
        });
    });

    /** Reference lines and bands (analytics pane) on the first measure. */
    const an = display.analytics,
        main = series.find((s: any, i: number) => !roleOf(i) && (s.type == "bar" || s.type == "line"));
    if (an && main) {
        const index = series.indexOf(main),
            format = dataset.dimensions?.[index + 1]?.format,
            vals = ((dataset.source ?? []) as Array<Array<any>>)
                .map((r) => Number(r?.[index + 1]))
                .filter((v) => !isNaN(v) && v !== null)
                .sort((a, b) => a - b),
            // linear interpolation between the two nearest values: the median of an even count is the mean of the middle two
            q = (t: number) => {
                if (!vals.length) return 0;
                const pos = Math.min(vals.length - 1, Math.max(0, t * (vals.length - 1))),
                    lo = Math.floor(pos),
                    hi = Math.ceil(pos);
                return vals[lo]! + (vals[hi]! - vals[lo]!) * (pos - lo);
            },
            axis = horizontal ? "xAxis" : "yAxis",
            ref = (value: number, name: string, color: string) => ({
                [axis]: value,
                name,
                lineStyle: { type: "dashed", color, width: 1.5 },
                label: {
                    show: true,
                    position: horizontal ? "end" : "insideEndTop", // horizontal bars: past the end, upright
                    color,
                    fontSize: 11,
                    fontWeight: 600,
                    formatter: `${name} ${fmt(value, format)}`,
                },
            }),
            lines: Array<any> = [];
        if (vals.length) {
            an.average && lines.push(ref(vals.reduce((a, b) => a + b, 0) / vals.length, "Average", "#2563eb"));
            an.median && lines.push(ref(q(0.5), "Median", "#0891b2"));
        }
        const param = an.constantParam ? boardParams[an.constantParam] : undefined;
        // typed the way it reads ("12" on a percentage chart): in the data's own units (0.12 when stored 0..1)
        if (param) lines.push(ref(goalInDataUnits(param.value, format), an.constantLabel || param.name, "#db2777"));
        else if (an.constant != null && !isNaN(Number(an.constant)))
            lines.push(ref(goalInDataUnits(Number(an.constant), format), an.constantLabel || "Reference", "#db2777"));
        // horizontal bars: neighbouring lines alternate their labels between the top and the bottom of the chart
        if (horizontal) lines.forEach((l, i) => i % 2 == 1 && (l.label = { ...l.label, position: "start" }));
        if (lines.length) {
            // keep every reference line in view, as the goal does (a target above the data would be cut off)
            const top = Math.max(...lines.map((l) => Number(l[axis]) || 0)),
                axes = option[axis],
                valueAxis = Array.isArray(axes) ? axes[main.yAxisIndex ?? 0] : axes;
            if (valueAxis && typeof valueAxis == "object") {
                const before = valueAxis.max;
                valueAxis.max = (v: any) =>
                    Math.max(typeof before == "function" ? before(v) : (before ?? v.max), top * 1.04);
            }
            const current = main.markLine ?? { symbol: ["none", "none"], silent: true, data: [] };
            main.markLine = {
                ...current,
                symbol: ["none", "none"],
                silent: true,
                data: [...(current.data ?? []), ...lines],
            };
        }
        const bands: Array<any> = [];
        if (vals.length && an.quartiles)
            bands.push([
                {
                    [axis]: q(0.25),
                    name: "Middle 50%",
                    itemStyle: { color: "rgba(37,99,235,0.08)" },
                    label: { show: true, position: "insideTopLeft", color: "#64748b", fontSize: 10 },
                },
                { [axis]: q(0.75) },
            ]);
        if (vals.length && an.minmax)
            bands.push([
                {
                    [axis]: vals[0],
                    name: "Min–max",
                    itemStyle: { color: "rgba(100,116,139,0.07)" },
                    label: { show: true, position: "insideTopLeft", color: "#64748b", fontSize: 10 },
                },
                { [axis]: vals[vals.length - 1] },
            ]);
        if (bands.length) main.markArea = { silent: true, data: bands };
    }
    return option;
};

/* ------------------------------------------------------------------------------------------------------------
 * Chart fit: what the data suits, for the picker ("Best fit" badges and a reason when a type would mislead)
 * ---------------------------------------------------------------------------------------------------------- */

export type ChartFit = { best: Array<string>; warn: Record<string, string> };

export const chartFit = (widget: VPTypeBI.WidgetCommon, t: Record<string, string>): ChartFit => {
    const fit: ChartFit = { best: [], warn: {} },
        dataset = (widget as any).view?.dataset,
        names = ((dataset?.dimensions ?? []) as Array<any>).map((d) => String(d?.name ?? d ?? "").toLowerCase()),
        hasCoords =
            names.some((n) => /\blat(itude)?\b/.test(n)) && names.some((n) => /\b(lon|lng|long|longitude)\b/.test(n)),
        // a geographic role (state, country, county, ZIP) maps without coordinates: bubbles at region centres or a choropleth
        hasPlace =
            hasCoords ||
            /\b(state|province|prefecture|country|county|zip|zipcode|zip_code|postal|postcode)(_code|_name)?\b/.test(
                names[0] ?? "",
            );
    if (!hasPlace && widget.type != "map") fit.warn.map = t.noCoords;
    if (!dataset?.source?.length) return fit;
    const time0 = isTimeAxis(dataset),
        top = (widget as any).display?.top,
        rows = !time0 && top > 0 ? Math.min(top, dataset.source.length) : dataset.source.length,
        values = Math.max(0, (dataset.dimensions?.length ?? 1) - 1),
        formats = new Set(
            ((dataset.dimensions ?? []) as Array<any>).slice(1).map((d) => String(d?.format ?? "number").split("|")[0]),
        ),
        rateLike =
            [...formats].some((f) => f.startsWith("percent")) ||
            names.slice(1).some((n) => /avg|average|rate|ratio|pct|percent/.test(n)),
        time = isTimeAxis(dataset);

    if (rows == 1 && values <= 2) fit.best.push("kpi", "gauge");
    else if (time) {
        fit.best.push(values >= 2 && formats.size == 2 ? "combo" : "line", "area");
        ["pie", "donut", "funnel"].forEach((k) => (fit.warn[k] = t.timeNoSlices));
    } else {
        fit.best.push("bar");
        if (rows <= 6 && values == 1 && !rateLike) fit.best.push("donut");
        if (values >= 2 && formats.size == 2) fit.best.push("combo");
        if (rows > 8) ["pie", "donut"].forEach((k) => (fit.warn[k] = t.tooMany.replace("%n%", String(rows))));
        else if (rateLike) ["pie", "donut"].forEach((k) => (fit.warn[k] = t.rates));
        fit.warn.line ??= t.lineNeedsOrder;
        fit.warn.area ??= t.lineNeedsOrder;
    }
    if (hasCoords) fit.best.unshift("map");
    if (rows > 1 && values > 1 && !time) fit.best.push("table");
    return fit;
};
