import { $L } from "@core/locales";
import { $U } from "@core/utilities";

type ChartStashEntry = { view?: VPTypeData.ChartView; option?: VPTypeBI.WidgetChart["option"] };
type ChartStash = Partial<Record<VPTypeData.ChartType, ChartStashEntry>>;
type ChartPick = ChartStashEntry & { chartType: VPTypeData.DashboardType };
type BridgeTable = { columns: string[]; rows: VPTypeData.TableView["rows"] };
type ChartShape = "tree" | "graph" | "series" | "scalar" | "chord" | "sankey" | "radar" | "grid" | "other";
type WidgetEmpties = {
    table: VPTypeData.TableView;
    kpi: VPTypeData.KPIView;
    html: { value: string };
    map: VPTypeData.MapView;
};

const num = (value: unknown) => {
        const n = Number(value);
        return Number.isFinite(n) ? n : 0;
    },
    RADAR = { series: $L.l436, value: $L.l352 },
    TREE_TYPES = new Set<VPTypeData.DashboardType>(["sunburst", "tree", "treemap"]),
    SERIES_TYPES = new Set<VPTypeData.DashboardType>(["boxplot", "candle"]),
    SCALAR_TYPES = new Set<VPTypeData.DashboardType>(["gauge"]),
    SPECIAL_TYPES = new Set<VPTypeData.DashboardType>(["graph", "boxplot", "candle", "gauge", "radar"]),
    SHAPE_BY_TYPE: Partial<Record<VPTypeData.DashboardType, ChartShape>> = {
        graph: "graph",
        boxplot: "series",
        candle: "series",
        gauge: "scalar",
        chord: "chord",
        sankey: "sankey",
        radar: "radar",
    },
    SERIES_TABLE_COLS: Partial<Record<VPTypeData.ChartType, string[]>> = {
        boxplot: [$L.l653, $L.l677, $L.l656, $L.l678, $L.l654],
        candle: [$L.l679, $L.l680, $L.l681, $L.l682],
    },
    EMPTY_GRAPH = { categories: [], links: [], nodes: [] } as VPTypeData.ChartView["graph"],
    EMPTY_DATASET = { dimensions: [], source: [] } as VPTypeData.ChartView["dataset"],
    radarEmpty = (): VPTypeData.ChartView["dataset"] => ({
        dimensions: [{ name: RADAR.series }, { name: RADAR.value }],
        source: [[RADAR.series, 0]],
    }),
    /** Category rows × metric columns (combo/bar) - not pivoted for radar yet. */
    isGridChart = (dataset?: VPTypeData.ChartView["dataset"]) => {
        const dimensions = dataset?.dimensions ?? [],
            source = (dataset?.source ?? []) as Array<Array<string | number>>,
            width = dimensions.length;
        return (
            !!width &&
            !!source.length &&
            width > 1 &&
            source.every((row) => row.length === width) &&
            source.length >= width - 1
        );
    },
    isRadarDataset = (dataset?: VPTypeData.ChartView["dataset"]) =>
        !!dataset?.dimensions?.length &&
        !!dataset.source?.length &&
        dataset.source.every((row) => row.length === dataset.dimensions.length) &&
        !isGridChart(dataset),
    chartShape = (chartType?: VPTypeData.DashboardType): ChartShape =>
        !chartType
            ? "other"
            : TREE_TYPES.has(chartType)
              ? "tree"
              : (SHAPE_BY_TYPE[chartType] ?? ($U.data.isChart(chartType) ? "grid" : "other")),
    datasetRows = (view?: VPTypeData.ChartView) => (view?.dataset?.source ?? []) as VPTypeData.TableView["rows"],
    hasStashPayload = (to: VPTypeData.DashboardType, view?: VPTypeData.ChartView) => {
        if (!view) return false;
        switch (chartShape(to)) {
            case "graph":
                return !!view.graph?.nodes?.length;
            case "tree":
                return !!view.tree?.length;
            default:
                return to == "radar"
                    ? isRadarDataset(view.dataset) || !!view.dataset?.source?.length
                    : !!view.dataset?.source?.length;
        }
    },
    pickChart = (charts: ChartStash, chartType: VPTypeData.DashboardType): ChartPick | undefined => {
        const saved = charts[chartType as VPTypeData.ChartType];
        return saved?.view ? { ...saved, chartType } : undefined;
    },
    cloneSourceRows = (source: VPTypeData.ChartView["dataset"]["source"]) =>
        source.map((row) =>
            Array.isArray(row) ? row.map((cell) => (Array.isArray(cell) ? [...cell] : cell)) : row,
        ) as VPTypeData.ChartView["dataset"]["source"],
    cloneGraph = (graph?: VPTypeData.ChartView["graph"]): VPTypeData.ChartView["graph"] =>
        graph
            ? {
                  categories: graph.categories?.map((category) => ({ ...category })) ?? [],
                  nodes: graph.nodes?.map((node) => ({ ...node })) ?? [],
                  links: graph.links?.map((link) => ({ ...link })) ?? [],
              }
            : EMPTY_GRAPH,
    cloneTree = (tree?: VPTypeData.ChartView["tree"]): VPTypeData.ChartView["tree"] =>
        tree?.map((item) => ({
            ...item,
            children: item.children ? cloneTree(item.children) : undefined,
        })) ?? [],
    chartShell = (type: VPTypeData.ChartType, partial: Partial<VPTypeData.ChartView>): VPTypeData.ChartView => ({
        type,
        dataset: EMPTY_DATASET,
        tree: [],
        graph: EMPTY_GRAPH,
        ...partial,
    });

export { chartShape, isGridChart };

export const cloneChartDataset = (dataset?: VPTypeData.ChartView["dataset"]): VPTypeData.ChartView["dataset"] => {
    if (!dataset) return { dimensions: [], source: [] };
    const clone = {
        dimensions: dataset.dimensions?.map((dimension) => ({ ...dimension })) ?? [],
        source: cloneSourceRows(dataset.source ?? []),
    } as VPTypeData.ChartView["dataset"];
    for (const key in dataset)
        if (key != "dimensions" && key != "source") (clone as Record<string, unknown>)[key] = (dataset as any)[key];
    return clone;
};

export const cloneChartView = (
    view: VPTypeData.ChartView,
    type: VPTypeData.ChartType = view.type,
): VPTypeData.ChartView => ({ ...view, type, dataset: cloneChartDataset(view.dataset) });

const cloneChartSnapshot = (view: VPTypeData.ChartView, type: VPTypeData.ChartType): VPTypeData.ChartView => ({
    ...cloneChartView(view, type),
    tree: cloneTree(view.tree),
    graph: cloneGraph(view.graph),
});

export const stashTable = (option?: VPTypeData.TableView) =>
    option && {
        columns: [...(option.columns ?? [])],
        rows: option.rows?.map((row) => [...row]) ?? [],
    };

export const chartTableFromView = (view: VPTypeData.ChartView, chartType: VPTypeData.DashboardType): BridgeTable => {
    const rows = datasetRows(view),
        extra = SERIES_TABLE_COLS[chartType as VPTypeData.ChartType];
    if (extra) return { columns: [view.dataset?.dimensions?.[0]?.name || $L.l064, ...extra], rows };
    if (chartType == "chord" || chartType == "sankey") return { columns: [$L.l268, $L.l418, $L.l352], rows };
    if (chartType == "graph" && view.graph?.nodes?.length)
        return {
            columns: [$L.l064, $L.l352],
            rows: view.graph.nodes.map(({ name, value }) => [name, String(value ?? "")]),
        };
    if (view.tree?.length)
        return {
            columns: [$L.l064, $L.l352],
            rows: view.tree.map(({ name, value }) => [name, String(value ?? "")]),
        };
    return {
        columns: view.dataset?.dimensions?.map(({ name }) => name) ?? [],
        rows,
    };
};

/** Pivot grid data so row keys become radar axes (many spokes) and metrics become legend series. */
export const radarFromDataset = (dataset: VPTypeData.ChartView["dataset"], chartType?: VPTypeData.DashboardType) => {
    if (isRadarDataset(dataset)) return dataset;
    const dimensions = dataset.dimensions ?? [],
        source = (dataset.source ?? []) as Array<Array<string | number>>,
        width = dimensions.length,
        rowWidth = source[0]?.length ?? 0;
    if (!source.length || !width) return radarEmpty();
    if (
        chartType == "chord" ||
        chartType == "sankey" ||
        (width == 3 && rowWidth == 3 && dimensions[0]?.name == $L.l268 && dimensions[1]?.name == $L.l418)
    ) {
        const totals = new Map<string, number>();
        for (const [from, to, value] of source) {
            const amount = num(value);
            totals.set(String(from), (totals.get(String(from)) ?? 0) + amount);
            totals.set(String(to), (totals.get(String(to)) ?? 0) + amount);
        }
        const nodes = [...totals.keys()];
        return {
            dimensions: [{ name: RADAR.series }, ...nodes.map((name) => ({ name }))],
            source: [[RADAR.value, ...nodes.map((name) => totals.get(name) ?? 0)]],
        };
    }
    if (rowWidth == width && width >= 2) {
        const metrics = dimensions.slice(1),
            label = dimensions[0]?.name || RADAR.series;
        if (source.length >= metrics.length) {
            const rowsAlong = source.map((row) => String(row[0] ?? ""));
            return {
                dimensions: [{ name: label }, ...rowsAlong.map((name) => ({ name }))],
                source: metrics.map((d, index) => [d.name, ...source.map((row) => num(row[index + 1]))]),
            };
        }
        const colsAlong = metrics.map((d) => d.name);
        return {
            dimensions: [{ name: label }, ...colsAlong.map((name) => ({ name }))],
            source: source.map((row) => [String(row[0] ?? ""), ...colsAlong.map((_, index) => num(row[index + 1]))]),
        };
    }
    return radarEmpty();
};

export const sankeySource = (rows: Array<Array<string | number>> = []) => {
    const graph = new Map<string, Set<string>>(),
        result = [] as Array<Array<string | number>>,
        pathTo = (from: string, to: string, seen = new Set<string>()) => {
            if (from === to) return true;
            if (seen.has(from)) return false;
            seen.add(from);
            for (const next of graph.get(from) ?? []) if (pathTo(next, to, seen)) return true;
            return false;
        };
    for (const row of rows) {
        const source = String(row[0]),
            target = String(row[1]);
        if (source === target || pathTo(target, source)) continue;
        graph.get(source) ?? graph.set(source, new Set()).get(source)!.add(target);
        result.push(row);
    }
    return result;
};

const canonicalGridSource = (charts: ChartStash, lastGrid?: VPTypeData.ChartType): ChartPick | undefined => {
    if (lastGrid) {
        const saved = charts[lastGrid];
        if (saved?.view?.dataset && isGridChart(saved.view.dataset)) return { ...saved, chartType: lastGrid };
    }
    for (const type in charts) {
        const chartType = type as VPTypeData.ChartType,
            saved = charts[chartType];
        if (chartShape(chartType) == "grid" && saved?.view?.dataset && isGridChart(saved.view.dataset))
            return { ...saved, chartType };
    }
};

const chartSource = (
    charts: ChartStash,
    from: VPTypeData.DashboardType,
    to: VPTypeData.DashboardType,
    lastGrid?: VPTypeData.ChartType,
    lastSeries?: VPTypeData.ChartType,
): ChartPick | undefined => {
    const toShape = chartShape(to),
        target = $U.data.isChart(to) ? pickChart(charts, to) : undefined;
    if (target?.view && hasStashPayload(to, target.view)) return target;
    if ((SERIES_TYPES.has(to) || SCALAR_TYPES.has(to)) && lastSeries) {
        const series = pickChart(charts, lastSeries);
        if (series?.view && hasStashPayload(lastSeries, series.view)) return series;
    }
    if (toShape == "grid" || to == "radar") {
        const grid = canonicalGridSource(charts, lastGrid);
        if (grid) return grid;
    }
    if ($U.data.isChart(from) && toShape != "grid" && to != "radar") {
        const fromPick = pickChart(charts, from);
        if (fromPick?.view && hasStashPayload(from, fromPick.view)) return fromPick;
    }
    for (const type in charts) {
        if (type == "radar" || (toShape == "grid" && SPECIAL_TYPES.has(type as VPTypeData.DashboardType))) continue;
        const chartType = type as VPTypeData.ChartType,
            saved = charts[chartType];
        if (!saved?.view || (toShape == "grid" && saved.view.dataset && !isGridChart(saved.view.dataset))) continue;
        return { ...saved, chartType };
    }
};

const resolveBridgeTable = (
    stash: VPTypeBI.WidgetCompound["_temp"]["stash"],
    charts: ChartStash,
    lastGrid?: VPTypeData.ChartType,
    source?: ChartPick,
): BridgeTable | undefined => {
    const saved = stashTable(stash?.table as VPTypeData.TableView);
    if (saved?.rows?.length || saved?.columns?.length) return saved;
    const grid = canonicalGridSource(charts, lastGrid);
    if (grid?.view) return chartTableFromView(grid.view, grid.chartType);
    return source?.view ? chartTableFromView(source.view, source.chartType) : undefined;
};

const tableDataset = (table: BridgeTable | undefined, metric: number, sankey = false) => ({
    dimensions: table?.columns?.map((name) => ({ name: String(name) })) ?? [{ name: $L.l064 }],
    source: table?.rows?.length
        ? sankey
            ? sankeySource(table.rows as Array<Array<string | number>>)
            : table.rows
        : [[metric]],
});

const materializeChartView = (
    to: VPTypeData.DashboardType,
    from: VPTypeData.DashboardType,
    source: ChartPick | undefined,
    table: BridgeTable | undefined,
    lastGrid?: VPTypeData.ChartType,
    metric = 0,
): VPTypeData.ChartView => {
    const type = to as VPTypeData.ChartType,
        shape = chartShape(to);
    if (to == "graph") return chartShell(type, { graph: cloneGraph(source?.view?.graph) });
    if (to == "radar")
        return chartShell(type, {
            dataset: cloneChartDataset(
                radarFromDataset(
                    source?.view?.dataset ?? {
                        dimensions: table?.columns?.map((name) => ({ name: String(name) })) ?? [],
                        source: table?.rows ?? [],
                    },
                    source?.chartType ?? lastGrid ?? from,
                ),
            ),
        });
    if (shape == "tree") {
        const tree =
            table?.rows?.map(([name, value]) => ({
                name: String(name ?? ""),
                value: value != null && value !== "" ? Number(value) : undefined,
            })) ?? [];
        return chartShell(type, { tree: tree.length ? tree : [{ name: "-", value: 0 }] });
    }
    if (shape == "series")
        return chartShell(type, {
            dataset:
                source?.chartType == to && source.view?.dataset?.source?.length
                    ? cloneChartDataset(source.view.dataset)
                    : {
                          dimensions: [{ name: String(table?.columns?.[0] ?? $L.l064) }],
                          source: table?.rows?.length ? table.rows : [[$L.l064, metric]],
                      },
        });
    if (shape == "scalar")
        return chartShell(type, {
            dataset: {
                dimensions: [{ name: String(table?.columns?.[0] ?? table?.columns?.[1] ?? $L.l352) }],
                source: [[metric]],
            },
        });
    return chartShell(type, { dataset: tableDataset(table, metric, to == "sankey") });
};

const chartsFor = (widget: VPTypeBI.WidgetCompound): ChartStash => {
    const stash = widget._temp.stash ?? (widget._temp.stash = {});
    return stash.charts ?? (stash.charts = {});
};

export const stashOutgoing = (widget: VPTypeBI.WidgetCompound, type: VPTypeData.DashboardType) => {
    const { _temp } = widget,
        stash = _temp.stash ?? (_temp.stash = {});
    if ($U.data.isChart(type)) {
        const key = type as VPTypeData.ChartType,
            charts = chartsFor(widget),
            snapshot = widget.view ? cloneChartSnapshot(widget.view, key) : undefined,
            existing = charts[key];
        if (!(snapshot && !hasStashPayload(type, snapshot) && existing?.view && hasStashPayload(type, existing.view)))
            charts[key] = { view: snapshot, option: widget.option as VPTypeBI.WidgetChart["option"] };
        _temp.lastChart = type;
        if (chartShape(type) == "grid") _temp.lastGrid = key;
        if (SERIES_TYPES.has(type) || SCALAR_TYPES.has(type)) _temp.lastSeries = key;
    } else if (type == "html") stash.html = { value: flushWidgetHtml(widget) };
    else if (type == "table") stash.table = stashTable(widget.option as VPTypeData.TableView);
    else if (type == "kpi" || type == "map") stash[type] = { ...widget.option };
};

export const restoreIncoming = (widget: VPTypeBI.WidgetCompound, to: VPTypeData.DashboardType) => {
    const { stash } = widget._temp;
    if ($U.data.isChart(to)) {
        const saved = chartsFor(widget)[to as VPTypeData.ChartType];
        if (saved?.view && hasStashPayload(to, saved.view)) {
            widget.view = cloneChartSnapshot(saved.view, to as VPTypeData.ChartType);
            widget.option = saved.option ?? {};
            return true;
        }
        return false;
    }
    if (to == "table" && stash?.table) {
        const table = stashTable(stash.table as VPTypeData.TableView);
        if (table?.rows?.length || table?.columns?.length) {
            (widget as VPTypeBI.WidgetTable).option = table;
            return true;
        }
    }
    if (to == "kpi" && stash?.kpi) {
        (widget as VPTypeBI.WidgetKPI).option = { ...stash.kpi };
        return true;
    }
    if (to == "html" && stash?.html) {
        (widget as VPTypeBI.WidgetHTML).option = { ...stash.html };
        return true;
    }
    if (to == "map" && stash?.map) {
        (widget as VPTypeBI.WidgetMap).option = { ...stash.map };
        return true;
    }
    return false;
};

export const materializeIncoming = (
    widget: VPTypeBI.WidgetCompound,
    to: VPTypeData.DashboardType,
    from: VPTypeData.DashboardType,
    empties: WidgetEmpties,
) => {
    const { stash, lastGrid, lastSeries } = widget._temp,
        charts = chartsFor(widget),
        source = chartSource(charts, from, to, lastGrid, lastSeries),
        table = resolveBridgeTable(stash, charts, lastGrid, source),
        metric = Number(table?.rows?.[0]?.[1] ?? table?.rows?.[0]?.[0]) || 0;
    if ($U.data.isChart(to)) {
        const toShape = chartShape(to),
            fromShape = source ? chartShape(source.chartType) : undefined;
        if (source?.view && (to == source.chartType || (toShape == fromShape && toShape != "other"))) {
            widget.view = cloneChartSnapshot(source.view, to as VPTypeData.ChartType);
            widget.option = source.option ?? widget.option ?? {};
            return;
        }
        widget.view = materializeChartView(to, from, source, table, lastGrid, metric);
        widget.option = source?.option ?? widget.option ?? {};
        return;
    }
    if (to == "table")
        (widget as VPTypeBI.WidgetTable).option = table ? { columns: table.columns, rows: table.rows } : empties.table;
    else if (to == "kpi") widget.option = stash?.kpi ?? { ...empties.kpi, value: metric };
    else if (to == "html") widget.option = stash?.html ?? empties.html;
    else if (to == "map") widget.option = stash?.map ?? empties.map;
    else if (to == "seatmap") widget.option = (stash as any)?.seatmap ?? { aircraft: [], measures: [] };
};

export const prepareChartView = (widget: VPTypeBI.WidgetCompound) => {
    const { view } = widget;
    if (!view || (widget.type != "sankey" && widget.type != "radar" && !view.dataset)) return;
    if (widget.type == "sankey" && view.dataset.source)
        view.dataset.source = sankeySource(view.dataset.source as Array<Array<string | number>>);
    if (widget.type == "radar" && !isRadarDataset(view.dataset)) {
        view.dataset = cloneChartDataset(
            radarFromDataset(view.dataset, widget._temp?.lastGrid ?? widget._temp?.lastChart ?? view.type),
        );
        view.type = "radar";
    }
};

const htmlValue = (widget: VPTypeBI.WidgetCompound, live: boolean) => {
    const option = (widget.option ?? { value: "" }) as VPTypeBI.WidgetHTML["option"],
        stored = typeof option.value == "string" ? option.value : "";
    if (!live) return stored;
    const editor = widget._temp?.editorHTML;
    if (!editor) return stored;
    try {
        return editor.getHTML() || stored;
    } catch {
        widget._temp.editorHTML = null;
        return stored;
    }
};

export const flushWidgetHtml = (widget: VPTypeBI.WidgetCompound) => {
    const hadEditor = !!widget._temp?.editorHTML,
        value = htmlValue(widget, hadEditor);
    if (hadEditor) widget._temp.editorHTML = null;
    widget.option = { value };
    return value;
};

export const widgetHtmlMarkup = (widget: VPTypeBI.WidgetCompound, live = false) => htmlValue(widget, live);

const RATE_COL = /rate|factor|ratio|pct|percent|share|margin|utili[sz]ation|occupancy/i,
    MONEY_COL = /revenue|sales|fare|price|cost|amount|spend|income|profit|value_usd|usd|\$/i,
    RAW_NUM = /^-?\d+(\.\d+)?$/;
/**
 * A table cell as people read it: 0.8129999999999914 in a "load_factor" column → 81.3%, 18755263.769999832 in
 * "revenue" → $18,755,264, 2621 → 2,621. Cells the query already formatted ("$899,983", "BOS-LGA") stay as they are.
 */
export const tableCellText = (cell: unknown, column: string, columnCells: Array<unknown>) => {
    const raw = String(cell ?? "").trim();
    if (!RAW_NUM.test(raw)) return raw;
    const n = Number(raw);
    const nums = columnCells.map((c) => Number(String(c ?? "").trim())).filter((x) => Number.isFinite(x));
    if (RATE_COL.test(column) && nums.every((x) => Math.abs(x) <= 1.5))
        return `${(n * 100).toLocaleString([], { maximumFractionDigits: 1 })}%`;
    if (MONEY_COL.test(column))
        return n.toLocaleString([], {
            style: "currency",
            currency: "USD",
            maximumFractionDigits: Math.abs(n) >= 100 ? 0 : 2,
        });
    if (/^(id|.*_id|year|code)$/i.test(column)) return raw;
    return n.toLocaleString([], { maximumFractionDigits: Math.abs(n) >= 100 ? 0 : 2 });
};
