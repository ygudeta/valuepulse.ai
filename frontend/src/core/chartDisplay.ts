/**
 * Widget display settings (labels, legend, sort, top N, number format, goal), applied when a chart is drawn so a
 * change never re-runs the query. `before` reshapes the dataset the chart builder reads; `after` adjusts the built
 * ECharts option. Also: which chart types fit a widget's data, for the editor's chart picker.
 */

type Display = VPTypeBI.WidgetDisplay;
type Fmt = (value: any, format?: string | null) => string | number;

const ISO_TIME = /^\d{4}-\d{2}/;

const isAuto = (v: any) => v === undefined || v === null || v === "" || v === "auto";

/** True when the chart's first column is time (months, days): sorting and "top N" don't apply there. */
export const isTimeAxis = (dataset?: VPTypeData.ChartView["dataset"]) => {
    const first = (dataset?.dimensions?.[0] ?? {}) as any,
        labels = (dataset?.source ?? []).slice(0, 5).map((row: any) => String(row?.[0] ?? ""));
    return first.type == "time" || (labels.length > 0 && labels.every((l: string) => ISO_TIME.test(l)));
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

/** Dataset as the user wants to see it: sorted, cut to the top N, values in the chosen format. */
export const displayBefore = (view: VPTypeData.ChartView, display?: Display): VPTypeData.ChartView => {
    if (!display || !view?.dataset) return view;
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
    return { ...view, dataset: { ...dataset, source: kept, dimensions } } as VPTypeData.ChartView;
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
            symbol = shape == "square" ? "rect" : shape == "diamond" ? "diamond" : shape == "triangle" ? "triangle" : "circle";
        series.forEach((s: any) => {
            if (s.type == "bar") {
                size != 1 && (s.barMaxWidth = Math.round(28 * size)) && (s.barCategoryGap = `${Math.round(40 / size)}%`);
                opacity !== undefined && (s.itemStyle = { ...(s.itemStyle ?? {}), opacity });
                marks.corners == "square" && (s.itemStyle = { ...(s.itemStyle ?? {}), borderRadius: 0 });
            }
            if (s.type == "line") {
                s.lineStyle = { ...(s.lineStyle ?? {}), width: 2 * size };
                s.symbolSize = Math.round(6 * size);
                if (shape == "none") s.showSymbol = false;
                else if (shape) (s.symbol = symbol), (s.showSymbol = true);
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
                        typeof base == "function" ? (...a: any[]) => base(...a) * size : Math.round((Number(base) || 10) * size);
                }
                opacity !== undefined && (s.itemStyle = { ...(s.itemStyle ?? {}), opacity });
            }
            if (s.type == "radar") {
                shape && shape != "none" && (s.symbol = symbol);
                s.lineStyle = { ...(s.lineStyle ?? {}), width: 2 * size };
                opacity !== undefined && (s.areaStyle = { ...(s.areaStyle ?? {}), opacity: opacity * 0.5 });
            }
            if ((s.type == "pie" || s.type == "heatmap" || s.type == "treemap" || s.type == "sunburst") && opacity !== undefined)
                s.itemStyle = { ...(s.itemStyle ?? {}), opacity };
        });
    }

    /** Goal: a labelled green dashed line across the value axis, next to any analyst markers. */
    const target = series.find((s: any) => s.type == "bar" || s.type == "line");
    if (display.goal !== null && display.goal !== undefined && !isNaN(Number(display.goal)) && target) {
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
        hasPlace = hasCoords || /\b(state|province|prefecture|country|county|zip|zipcode|zip_code|postal|postcode)(_code|_name)?\b/.test(names[0] ?? "");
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
