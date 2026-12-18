import { filtersOnPage } from "@modules/bi/BIBoardPages";
import { filterKind } from "@modules/bi/BIWidgetsFilter";

/**
 * Click-to-filter selection logic (pure, no DOM): what a click on a mark does to the board's filter values.
 * The selection IS the board filter payload (the same values the filter bar chips show and the filter endpoint
 * takes); this module only maps a clicked mark onto it and remembers which widget the click came from.
 */

/** A clicked mark's column and value: a bar's category, a table cell, one axis of a heatmap cell. */
export type MarkPick = {
    dimension: string;
    displayName?: string;
    value: string;
    /** a number could be a measure: only a filter named exactly like the column may take it (a year column, yes) */
    exact?: boolean;
};

/** The board filter a pick maps to, and the filter option holding its value. */
export type ResolvedPick = { filter: any; option: { id: string; label: string }; pick: MarkPick };

/** Where a board filter's value came from: the widget clicked, and the column it filtered by. */
export type MarkSource = { widgetId: string; dimension: string };

export const norm = (v?: string) =>
    String(v ?? "")
        .toLowerCase()
        .replace(/[^a-z0-9]/g, "");

/**
 * A pick's board filter: matched by the column of a global filter candidate, else by the filter's label. Only list
 * filters that apply on this page (all-pages ones and the page's own) can be picked.
 */
export const resolvePick = (
    board: any,
    page: string | undefined,
    pick: MarkPick,
    widget?: any,
): ResolvedPick | { missing: "filter" | "value"; name: string; filter?: any } => {
    const name = pick.displayName || pick.dimension,
        dim = norm(pick.dimension),
        column = (f: any) =>
            norm(
                (board?.globalFilterCandidates ?? []).find((c: any) => c?.id == f.id)?.semanticTarget?.columnName,
            ),
        // a widget's SQL names a column after its table ("races_race_year" for races.year): the filter's column or
        // label is then the end of that name
        endsWith = (v: string) => v.length >= 3 && dim.length > v.length && dim.endsWith(v),
        // exact beats "ends with"; among the latter, the longest name is the closest
        rank = (f: any) =>
            column(f) == dim || norm(f.label) == dim || norm(f.label) == norm(pick.displayName)
                ? 1000
                : Math.max(endsWith(column(f)) ? column(f).length : 0, endsWith(norm(f.label)) ? norm(f.label).length : 0),
        filter = (filtersOnPage(board, page) as Array<any>)
            .filter(
                (f: any) =>
                    f.type == "select" &&
                    filterKind(f) == "list" &&
                    // only a filter this widget's query takes (its template has the filter's placeholder)
                    (!widget?.queryTemplate || widgetTakesFilter(widget, f.id)),
            )
            .map((f: any) => ({ f, r: rank(f) }))
            .filter(({ r }) => (pick.exact ? r >= 1000 : r > 0))
            .sort((a, b) => b.r - a.r)[0]?.f;
    if (!filter) return { missing: "filter", name };
    const option = (filter.options ?? []).find(
        (o: any) => String(o.id) == pick.value || String(o.label) == pick.value,
    );
    return option ? { filter, option, pick } : { missing: "value", name: filter.label, filter };
};

export const isResolved = (r: ReturnType<typeof resolvePick>): r is ResolvedPick => "option" in r;

/**
 * The value list after a click. Plain click: replace the selection with this value, or clear it when this value is
 * the only one selected. Ctrl/Cmd-click: add the value, or remove it when it is already selected.
 */
export const nextValues = (current: Array<string>, id: string, additive: boolean): Array<string> => {
    const has = current.some((v) => String(v) == String(id));
    if (additive) return has ? current.filter((v) => String(v) != String(id)) : [...current, id];
    return has && current.length == 1 ? [] : [id];
};

/**
 * Applies a click to the payload. A mark with two columns (a heatmap cell) sets both: it clears them only when
 * both are already exactly that cell (plain) or already selected (Ctrl/Cmd). Returns the filter ids changed.
 */
export const applyPicks = (payload: Record<string, any>, picks: Array<ResolvedPick>, additive: boolean): string[] => {
    if (!picks.length) return [];
    const cur = (r: ResolvedPick): Array<string> => (Array.isArray(payload[r.filter.id]) ? payload[r.filter.id] : []),
        has = (r: ResolvedPick) => cur(r).some((v) => String(v) == String(r.option.id)),
        clearing = additive ? picks.every(has) : picks.every((r) => has(r) && cur(r).length == 1);
    for (const r of picks)
        payload[r.filter.id] = clearing
            ? additive
                ? cur(r).filter((v) => String(v) != String(r.option.id))
                : []
            : additive
              ? has(r)
                  ? cur(r)
                  : [...cur(r), r.option.id]
              : [r.option.id];
    return picks.map((r) => r.filter.id);
};

/** The widget's own filters are left out of its query, so it keeps all its marks and dims the unselected ones. */
export const skippedFor = (marks: Record<string, MarkSource>, widgetId: string): Array<string> =>
    Object.entries(marks)
        .filter(([, s]) => s.widgetId == widgetId)
        .map(([id]) => id);

/** The payload without these filters. */
export const withoutFilters = (payload: Record<string, any>, ids: Array<string>) => {
    if (!ids.length) return payload;
    const copy = { ...payload };
    ids.forEach((id) => delete copy[id]);
    return copy;
};

/** Whether a filter value list is on. */
export const hasValues = (value: any) => Array.isArray(value) && value.length > 0;

/** Marks whose filter was cleared are forgotten. */
export const liveMarks = (marks: Record<string, MarkSource>, payload: Record<string, any>) => {
    Object.keys(marks).forEach((id) => !hasValues(payload[id]) && delete marks[id]);
    return marks;
};

/** What a widget has selected (the ids and labels of the picked values, by column), for dimming its marks. */
export type WidgetSelection = Array<{ dimension: string; label: string; values: Set<string> }>;

export const selectionOf = (
    board: any,
    marks: Record<string, MarkSource>,
    payload: Record<string, any>,
    widgetId: string,
): WidgetSelection =>
    skippedFor(marks, widgetId)
        .filter((id) => hasValues(payload[id]))
        .map((id) => {
            const filter = ((board?.filters ?? []) as Array<any>).find((f) => f.id == id),
                ids: Array<string> = payload[id].map(String),
                labels = ids.map((v) => String((filter?.options ?? []).find((o: any) => String(o.id) == v)?.label ?? v));
            return {
                dimension: marks[id]!.dimension,
                label: filter?.label ?? marks[id]!.dimension,
                values: new Set([...ids, ...labels]),
            };
        });

/** Row (chart or table) is selected when every selected column it has holds a selected value. */
export const rowSelected = (selection: WidgetSelection, columns: Array<string>, row: Array<unknown>): boolean => {
    let matched = 0;
    for (const s of selection) {
        const c = columns.findIndex((name) => norm(name) == norm(s.dimension));
        if (c < 0) continue;
        matched++;
        if (!s.values.has(String(row[c] ?? ""))) return false;
    }
    return matched > 0;
};

/** Whether a widget's saved query template takes this board filter (it holds the filter's placeholders). */
export const widgetTakesFilter = (widget: any, filterId: string): boolean =>
    String(widget?.queryTemplate ?? "").includes(`{{${filterId}_ACTIVE}}`);

/** Whether a widget draws or queries a column (so the board's filter on that column can reach it). */
export const widgetUsesColumn = (widget: any, dimension: string): boolean => {
    const n = norm(dimension);
    if (!n) return false;
    const names: Array<string> = [
        ...((widget?.view?.dataset?.dimensions ?? []) as Array<any>).map((d) => d?.name),
        ...((widget?.option?.columns ?? []) as Array<string>),
    ];
    if (names.some((c) => norm(c) == n)) return true;
    const text = `${widget?.query ?? ""} ${widget?.queryTemplate ?? ""}`.toLowerCase(),
        escaped = String(dimension).toLowerCase().replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
    return !!text.trim() && new RegExp(`(^|[^a-z0-9])${escaped}([^a-z0-9]|$)`).test(text);
};

const DATA_TYPES = /^(html|text|seatmap)$/;

/**
 * "Column: value" notes for the widgets a selection cannot reach: not the widget it came from, and only widgets
 * that show data. Empty when nothing is selected.
 */
export const notFilteredBy = (
    board: any,
    marks: Record<string, MarkSource>,
    payload: Record<string, any>,
    widget: any,
): Array<string> => {
    if (!widget || DATA_TYPES.test(String(widget.type))) return [];
    if (!(widget.query || widget.queryTemplate || widget.view?.dataset || widget.option?.rows)) return [];
    return Object.entries(marks)
        .filter(
            ([id, s]) =>
                hasValues(payload[id]) &&
                s.widgetId != widget.id &&
                // the saved query template says exactly which board filters the widget takes
                !(widget.queryTemplate ? widgetTakesFilter(widget, id) : widgetUsesColumn(widget, s.dimension)),
        )
        .map(([id]) => {
            const filter = ((board?.filters ?? []) as Array<any>).find((f) => f.id == id),
                labels = (payload[id] as Array<string>).map((v) =>
                    String((filter?.options ?? []).find((o: any) => String(o.id) == String(v))?.label ?? v),
                );
            return `${filter?.label ?? marks[id]!.dimension}: ${labels.join(", ")}`;
        });
};

/** Which widgets a click does something on: Filter board is the default for widgets saved without a setting. */
export const clickFilters = (widget: any): boolean => {
    const type = widget?.display?.action?.type;
    return !type || type == "filter";
};

/** What a click on a mark does: Filter board (the default, also for unknown or missing settings), Go to page, Open link, Off. */
export type MarkAction = "filter" | "page" | "url" | "none";

export const markAction = (widget: any): MarkAction => {
    const type = widget?.display?.action?.type;
    if (!type || type == "filter") return "filter";
    return type == "page" || type == "url" ? type : "none";
};

/**
 * Whether a chart lists its marks as keyboard buttons: every chart whose click does something (filter, page or link),
 * so a keyboard user can do whatever a mouse click does. Off: a click does nothing, so there is nothing to reach.
 */
export const marksReachable = (widget: any): boolean => markAction(widget) != "none";

/** The link an Open link click goes to: {value} is the clicked value; only http(s) links, never script URLs. */
export const linkFor = (widget: any, value: unknown): string | null => {
    const url = String(widget?.display?.action?.url ?? "");
    if (!url || value === undefined || value === null || value === "") return null;
    const link = url.replace(/\{value\}/g, encodeURIComponent(String(value)));
    return /^https?:\/\//i.test(link) ? link : null;
};

/**
 * The note a click leaves on its own widget when the board has no filter for what was clicked: "Column: value" (shown
 * as "Not filtered by Column: value"). Null when at least one clicked column has a board filter.
 */
export const unmappedNote = (picks: Array<MarkPick>, results: Array<ReturnType<typeof resolvePick>>): string | null => {
    if (!picks.length || results.some(isResolved)) return null;
    const miss = results.find((r) => !isResolved(r)) as { name: string } | undefined;
    return `${miss?.name ?? picks[0]!.displayName ?? picks[0]!.dimension}: ${picks[0]!.value}`;
};

const datasetOf = (option: any) => (Array.isArray(option?.dataset) ? option.dataset[0] : option?.dataset),
    columnNames = (ds: any): Array<string> => (ds?.dimensions ?? []).map((d: any) => String(d?.name ?? d));

/** The chart rows (data indexes) the widget has selected. */
export const selectedRows = (option: any, selection: WidgetSelection): Array<number> => {
    const ds = datasetOf(option),
        cols = columnNames(ds),
        rows: Array<unknown> = Array.isArray(ds?.source) ? ds.source : [];
    return rows.flatMap((r, i) => (Array.isArray(r) && rowSelected(selection, cols, r) ? [i] : []));
};

/** How faint an unselected mark is drawn (the selected ones stay at full strength). */
export const DIM_OPACITY = 0.3;

/**
 * The chart dims what is not selected, with a non-colour cue on the selected marks (a dark outline): every series
 * fades (bars, slices, cells, points, and a line's stroke and area) and the selected marks are drawn at full strength
 * with the outline (ECharts' select state, set once the chart has drawn). A line's picked points are also ringed, since
 * its symbols may be hidden.
 */
export const withMarkSelection = (option: any, selection: WidgetSelection) => {
    const picked = option && selection.length ? selectedRows(option, selection) : [];
    if (!picked.length) return option;
    const rows = datasetOf(option).source as Array<Array<any>>;
    option.series = (option.series ?? []).map((s: any, i: number) => {
        const line = /^(line|area)$/.test(s.type);
        return {
            ...s,
            selectedMode: "multiple",
            itemStyle: { ...(s.itemStyle ?? {}), opacity: DIM_OPACITY },
            ...(line
                ? {
                      lineStyle: { ...(s.lineStyle ?? {}), opacity: DIM_OPACITY },
                      ...(s.areaStyle ? { areaStyle: { ...s.areaStyle, opacity: DIM_OPACITY / 2 } } : {}),
                  }
                : {}),
            select: { itemStyle: { opacity: 1, borderColor: "#111827", borderWidth: 2 } },
            // the picked points of a line are ringed at full strength (the line itself is faded)
            ...(line && i == 0
                ? {
                      markPoint: {
                          ...(s.markPoint ?? {}),
                          symbol: "circle",
                          symbolSize: 13,
                          label: { show: false },
                          itemStyle: { color: "#ffffff", borderColor: "#111827", borderWidth: 3, opacity: 1 },
                          data: [
                              ...(s.markPoint?.data ?? []),
                              ...picked.map((n) => ({ coord: [rows[n]![0], rows[n]![1]] })),
                          ],
                      },
                  }
                : {}),
        };
    });
    return option;
};
