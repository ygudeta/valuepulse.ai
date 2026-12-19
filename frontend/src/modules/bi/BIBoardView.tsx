import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { PageWrapper } from "@elements/PageWrapper";
import { BIWidgetsGrid } from "@modules/bi/BIWidgetsGrid";
import { BIBoardOptions } from "@modules/bi/BIBoardOptions";
import { autoCaptureThumbnail, backgroundThumbnail, capturingThumbnail } from "@modules/bi/biThumbnail";
import { exportBoard, filterNote, type ExportKind } from "@modules/bi/biExport";
import { BIBoardDeliveries } from "@modules/bi/BIBoardDeliveries";
import { BIBoardProfile } from "@modules/bi/BIBoardProfile";
import { BIFilterBar, applyBoardFilters, filterKind } from "./BIWidgetsFilter";
import { BIBoardAnalysis } from "./BIBoardAnalysis";
import { analysisOnPage, BIPageTabs, resolvePage } from "./BIBoardPages";
import type { ChartPick } from "./BIWidgetsGrid";
import {
    applyPicks,
    hasValues,
    isResolved,
    liveMarks,
    notFilteredBy,
    unmappedNote,
    resolvePick,
    selectionOf,
    skippedFor,
    type MarkSource,
} from "./biSelection";
import { BoardTrust } from "@modules/bi/BICertify";
import { DataStaleBadge, productIdsOf } from "@elements/DataFreshness";
import { isLive, loadBoard } from "@modules/bi/biLive";
import { BIStory } from "@modules/bi/BIStory";
import { paramValues, syncBoardParams } from "@core/chartDisplay";
import { stopDrill } from "@modules/bi/BIDrill";
import {
    activeFilters,
    BIViewsMenu,
    checkState,
    dropLinkFilters,
    readLinkState,
    viewsApi,
    ViewsNotice,
    type BoardState,
    type SavedView,
} from "@modules/bi/BIBoardViews";

/**
 * The board while it loads: the shape of a real dashboard (title, tabs, page header, KPI row, charts) in the
 * theme's shimmer, filling the canvas, so the page never shows an empty band or a row of spinners.
 */
export const SkeletonBIBoard: m.Component<{ header?: boolean }> = {
    view: ({ attrs: { header = true } }) => {
        const bars = [42, 68, 55, 80, 62, 90, 48, 72, 58, 84, 66, 76];
        const Line = (w: string, h = "vp:h-3") => (
            <span class={`vp:block vp:skeleton vp:rounded-md ${h}`} style={`width:${w}`} />
        );
        return (
            <div class="BIBoardSkeleton" aria-busy="true" aria-label={$L.l1202}>
                {header && (
                    <div data-skel-head>
                        {Line("34%", "vp:h-6")}
                        <span data-skel-status>
                            <i class={`${$A.icons.ui.spinnerRing}`} />
                            {$L.l1202}
                        </span>
                    </div>
                )}
                <div data-skel-tabs>{[88, 112, 96, 104].map((w) => Line(`${w}px`, "vp:h-4"))}</div>
                <section data-skel-card data-skel-intro>
                    {Line("22%", "vp:h-5")}
                    {Line("58%")}
                    {Line("41%")}
                </section>
                <div data-skel-kpis>
                    {[0, 1, 2, 3].map(() => (
                        <section data-skel-card>
                            {Line("46%", "vp:h-3")}
                            {Line("38%", "vp:h-8")}
                            {Line("62%", "vp:h-3")}
                        </section>
                    ))}
                </div>
                <div data-skel-charts>
                    <section data-skel-card>
                        {Line("40%", "vp:h-4")}
                        <div data-skel-bars>
                            {bars.map((h) => (
                                <span class="vp:skeleton" style={`height:${h}%`} />
                            ))}
                        </div>
                    </section>
                    <section data-skel-card>
                        {Line("55%", "vp:h-4")}
                        <svg data-skel-line viewBox="0 0 100 40" preserveAspectRatio="none">
                            <path d="M0,30 C12,26 18,12 30,16 S48,34 60,22 S80,6 100,12" />
                        </svg>
                    </section>
                </div>
                <section data-skel-card data-skel-wide>
                    {Line("30%", "vp:h-4")}
                    {[92, 86, 90, 78, 88].map((w) => Line(`${w}%`))}
                </section>
            </div>
        );
    },
};

export const BIBoardView: m.ClosureComponent = () => {
    let viewID = "",
        busy = false,
        /** the last filter run failed: KPI cards offer a retry rather than show values for other filters */
        failed = false,
        /** Present (story) mode: the board as slides, full screen */
        presenting = false,
        /** the live path's last load: Arrow from the database into DuckDB-WASM, drawn on the canvas */
        live: { widgets: number; live: number; ms: number; rows: number; bytes: number; loading: boolean } | null =
            null,
        gridWrapper: HTMLElement,
        /** PDF / PowerPoint export in progress: the page being captured */
        exporting: "data" | "file" | null = null,
        /** Page (tab) shown; kept in the address (?page=) so a shared link opens the same tab. */
        activePage = (m.route.param("page") as string | undefined) || undefined,
        /** the signed-in person's own saved views of this board, and the one applied now */
        views: Array<SavedView> = [],
        applied: SavedView | null = null,
        /** what a view or link asked for that the board no longer has (shown once, dismissable) */
        notice: Array<string> = [];
    const filterPayload = {} as Record<string, any>,
        /** filter id -> the widget (and column) a mark was clicked in; that widget is not filtered by it */
        marks = {} as Record<string, MarkSource>,
        /** widget id -> "Column: value" of a click the board has no filter for (shown as a note on that widget) */
        unmapped = {} as Record<string, string>,
        // view mode: the saved board only (the editor's AI session is seconds of work the viewer never uses)
        biboardState = $U.http.document<VPTypeBI.BoardFull>({
            path: $V.api.endpoints.bi.document,
            params: { view: true },
        }),
        getFreshView = (initial = false) => {
            biboardState.params.id = $V.routes.resolved.args.id;
            biboardState.touched = false;
            // opening the board: the person's own views are fetched alongside it
            const viewsReq = initial
                ? viewsApi.list({ id: biboardState.params.id as string }).catch(() => [] as Array<SavedView>)
                : null;
            if (initial) {
                applied = null;
                notice = [];
            }
            biboardState.get({ drop: true }).then(async () => {
                bootFilterPayload();
                viewID = $U.random.id();
                const opened = viewsReq ? await openWith(await viewsReq) : false;
                // extract: the board opens with the data saved at its last refresh (no query until the reader asks)
                const ready = opened
                    ? Promise.resolve(true)
                    : (biboardState.data as any)?.dataMode != "extract"
                      ? loadLive()
                      : Promise.resolve(true);
                // opened by "Update all thumbnails": capture the board once it has drawn
                if (capturingThumbnail())
                    ready.finally(() => autoCaptureThumbnail(String(biboardState.params.id), () => gridWrapper));
                // no picture yet (or it was lost): the editor's own browser makes one in the background
                else ready.finally(() => backgroundThumbnail(biboardState.data, () => gridWrapper));
            });
        },
        patchBoard = (board?: VPTypeBI.BoardFull) => {
            biboardState.data = board || biboardState.data;
            viewID = $U.random.id();
        },
        showPage = (id: string) => {
            activePage = id;
            try {
                const url = new URL(location.href);
                url.searchParams.set("page", id);
                history.replaceState(history.state, "", url);
            } catch {}
        },
        /** Every page in turn on screen, captured once its charts have drawn, then back to the page the reader was on */
        /** The board as a WorkIQ deck (PowerPoint, PDF or PNG slides), with the filters on screen */
        exportAs = async (kind: ExportKind) => {
            const board = biboardState.data;
            if (!board || exporting) return;
            exporting = "data";
            m.redraw();
            try {
                const n = await exportBoard({
                    kind,
                    board,
                    filters: filterPayload,
                    onStage: (stage) => ((exporting = stage), m.redraw()),
                });
                $U.toast.open({ type: "success", message: $L.l5358.replace("%n%", String(n)) });
            } catch (e: any) {
                console.error(e);
                $U.toast.open({ type: "error", message: e?.response?.message || $L.l104 });
            } finally {
                exporting = null;
                m.redraw();
            }
        },
        callbacks = {
            update: () => getFreshView(),
            delete: () => getFreshView(),
        },
        /** Only the latest run may update the board (filters can change while one is in flight). */
        run = { seq: 0 },
        /**
         * Live data: every chart, KPI and table queried at once, each streamed as Arrow into DuckDB-WASM and redrawn as it
         * lands (the board's saved data shows until then). Resolves to whether every data widget came back live.
         */
        loadLive = (seq = run.seq) => {
            const board = biboardState.data as any;
            if (!board) return Promise.resolve(false);
            live = { widgets: 0, live: 0, ms: 0, rows: 0, bytes: 0, loading: true };
            m.redraw();
            return loadBoard(board, filterPayload, undefined, (w) => skippedFor(marks, String(w.id)))
                .then((s) => {
                    if (seq != run.seq) return false;
                    live = { ...s, loading: false };
                    viewID = $U.random.id(); // the charts redraw from their new datasets
                    return s.live == s.widgets;
                })
                .catch(() => ((live = null), false))
                .finally(() => m.redraw());
        },
        /** a filter can run in the browser's path when every data widget can (maps are still built on the server) */
        allLive = (board: any) => (board?.widgets ?? []).filter((w: any) => w.query || w.queryTemplate).every(isLive),
        runFilters = () => {
            const board = biboardState.data;
            if (!board) return;
            liveMarks(marks, filterPayload); // a chip removed or cleared: its widget is no longer the source of a selection
            const seq = ++run.seq;
            busy = true;
            failed = false;
            if (allLive(board)) {
                // the database filters (pushdown), each widget streams its rows: no whole-board round trip
                loadLive(seq).then((ok) => {
                    if (seq != run.seq) return;
                    busy = false;
                    if (!ok) runServerFilters(seq);
                    m.redraw();
                });
                return;
            }
            runServerFilters(seq);
        },
        runServerFilters = (seq: number) => {
            const board = biboardState.data;
            if (!board) return;
            busy = true;
            // the widget a mark was clicked in keeps the data it had (unfiltered by its own selection)
            const sources = (board.widgets ?? []).filter((w: any) => skippedFor(marks, String(w.id)).length);
            applyBoardFilters(board, filterPayload)
                .then(async (filtered) => {
                    if (seq != run.seq) return;
                    // each source widget is refiltered without its own selection but with every other active filter
                    for (const src of sources) {
                        const own = skippedFor(marks, String(src.id)),
                            payload = { ...filterPayload };
                        own.forEach((id) => (payload[id] = Array.isArray(payload[id]) ? [] : { min: null, max: null }));
                        const again = await applyBoardFilters(board, payload),
                            fresh = (again.widgets ?? []).find((w: any) => String(w.id) == String(src.id)),
                            target = (filtered.widgets ?? []).find((w: any) => String(w.id) == String(src.id));
                        if (fresh && target) ((target.option = fresh.option), (target.view = fresh.view));
                    }
                    if (seq != run.seq) return;
                    patchBoard(filtered);
                })
                .catch(() => seq == run.seq && ((failed = true), $U.toast.open({ type: "error", message: $L.l104 })))
                .finally(() => {
                    if (seq != run.seq) return;
                    busy = false;
                    m.redraw();
                });
        },
        /** Unfiltered board again: refetch the saved one rather than re-running every query. */
        resetFilters = () => {
            Object.keys(marks).forEach((id) => delete marks[id]);
            Object.keys(unmapped).forEach((id) => delete unmapped[id]);
            run.seq++;
            busy = false;
            failed = false;
            getFreshView();
        },
        /**
         * Click a bar, slice or cell -> filter the whole board by that value, through the board's own filter for that
         * column (same endpoint as the Filters menu). A board filter is matched by its column, else by its label.
         */
        pick = (widget: VPTypeBI.WidgetCompound, clicked: ChartPick | Array<ChartPick>, additive = false) => {
            const board = biboardState.data as any;
            if (!board) return;
            if (busy) {
                // never silently ignored: say so (the toast is announced to screen readers)
                $U.toast.open({ type: "info", message: $L.l6926 });
                return;
            }
            const list = Array.isArray(clicked) ? clicked : [clicked],
                results = list.map((p) => resolvePick(board, activePage, p, widget)),
                found = results.filter(isResolved);
            // a table row has many columns: the ones with no board filter are simply not part of the selection
            if (!found.length) {
                const miss = results.find((r) => !isResolved(r)) as { missing: string; name: string };
                // the widget clicked says so ("Not filtered by Column: value") until the next pick or Clear all
                unmapped[String(widget.id)] = unmappedNote(list, results)!;
                m.redraw();
                return $U.toast.open({
                    type: "info",
                    message:
                        miss?.missing == "value"
                            ? $L.l1088.replace("%value%", list[0]!.value).replace("%name%", miss.name)
                            : $L.l1083.replace("%name%", miss?.name ?? list[0]!.dimension),
                });
            }
            delete unmapped[String(widget.id)];
            // plain click on the value already selected clears it; Ctrl/Cmd adds or removes; chips show in the filter bar
            applyPicks(filterPayload, found, additive).forEach((id) => {
                if (widget.type == "map") return; // a region pick filters the whole board, the map included
                const r = found.find((f) => f.filter.id == id)!;
                marks[id] = { widgetId: String(widget.id), dimension: r.pick.dimension };
            });
            runFilters();
            return true;
        },
        clearWidgetSelection = (widget: VPTypeBI.WidgetCompound) => {
            const ids = skippedFor(marks, String(widget.id)).filter((id) => hasValues(filterPayload[id]));
            if (!ids.length) return;
            if (busy) return void $U.toast.open({ type: "info", message: $L.l6926 });
            ids.forEach((id) => (filterPayload[id] = []));
            runFilters();
        },
        bootFilterPayload = () =>
            biboardState.data?.filters?.forEach(
                (filter) => (filterPayload[filter.id] = filterKind(filter) == "list" ? [] : { min: null, max: null }),
            ),
        // ---- saved views and links (A41) ----
        setDrillParam = (drill?: string) => {
            try {
                const url = new URL(location.href);
                drill ? url.searchParams.set("drill", drill) : url.searchParams.delete("drill");
                history.replaceState(history.state, "", url);
            } catch {}
        },
        /** the board's state as it is on screen: page, filters with a value, and the drill address */
        captureState = (): BoardState => {
            const board = biboardState.data!;
            let drill: string | undefined;
            try {
                drill = new URL(location.href).searchParams.get("drill") || undefined;
            } catch {}
            return {
                page: board?.pages?.length ? resolvePage(board, activePage) : undefined,
                filters: activeFilters(filterPayload),
                drill,
            };
        },
        /**
         * Puts a view's or a link's state on the board under the reader's own access. What the board no longer has is left
         * out and named in the notice; the rest applies. Resolves to whether a filter is on (the board must run again).
         */
        applyState = (state: BoardState, view: SavedView | null = null) => {
            const board = biboardState.data;
            if (!board) return false;
            const { state: clean, ignored } = checkState(board, state);
            Object.keys(marks).forEach((id) => delete marks[id]);
            Object.keys(unmapped).forEach((id) => delete unmapped[id]);
            bootFilterPayload();
            Object.entries(clean.filters ?? {}).forEach(([id, v]) => (filterPayload[id] = v));
            (board.widgets ?? []).forEach((w) => stopDrill(w));
            setDrillParam(clean.drill);
            if (clean.page) showPage(clean.page);
            else {
                activePage = undefined;
                try {
                    const url = new URL(location.href);
                    url.searchParams.delete("page");
                    history.replaceState(history.state, "", url);
                } catch {}
            }
            applied = view;
            notice = ignored;
            viewID = $U.random.id();
            return Object.keys(clean.filters ?? {}).length > 0;
        },
        /** A view picked from the menu: apply it and run the board again with its filters. */
        useView = (view: SavedView) => {
            applyState(view.state, view);
            runFilters();
            m.redraw();
        },
        /** At opening: a link's state wins; otherwise the person's default view. Resolves to whether filters were applied. */
        openWith = async (list: Array<SavedView>) => {
            views = list;
            const link = readLinkState();
            let filtered = false;
            if (link.any) {
                filtered = applyState(link.state);
                dropLinkFilters();
            } else {
                const def = list.find((v) => v.isDefault);
                if (def) filtered = applyState(def.state, def);
            }
            filtered && runFilters();
            return filtered;
        },
        viewsChanged = async (saved?: SavedView) => {
            views = await viewsApi.list(biboardState.data!).catch(() => views);
            const id = saved?.id ?? applied?.id;
            applied = (id && views.find((v) => v.id == id)) || null;
            m.redraw();
        },
        /** Back to the board's own default state: nothing applied, no filters, first page, no drill. */
        resetToDefault = () => {
            const board = biboardState.data;
            if (!board) return;
            applied = null;
            notice = [];
            (board.widgets ?? []).forEach((w) => stopDrill(w));
            setDrillParam(undefined);
            activePage = undefined;
            try {
                const url = new URL(location.href);
                ["page", "f"].forEach((k) => url.searchParams.delete(k));
                history.replaceState(history.state, "", url);
            } catch {}
            resetFilters();
        };
    getFreshView(true);
    return {
        onbeforeupdate: () => {
            biboardState.params.id != $V.routes.resolved.args.id && getFreshView(true);
        },
        view: () => {
            const board = biboardState.data;
            return m(
                PageWrapper,
                { className: "BIBoardView" },
                <section class="vp:w-full vp:px-6 vp:pb-6" data-scroll-content data-board-full>
                    {/** Page Header */}
                    {board && (
                        <div class="vp:sh-page-header">
                            {/** Title */}
                            <h3 class="vp:flex vp:items-center vp:gap-2 vp:text-lg vp:font-medium vp:font-stretch-ultra-condensed vp:[&_i]:text-ash">
                                <i class={$A.icons.ui.chartDT} />
                                {m(
                                    m.route.Link,
                                    { className: "vp:text-primary vp:hover:opacity-70", href: $V.routes.list.bi },
                                    $L.l008,
                                )}
                                <i class={$A.icons.ui.chevronRight} />
                                {m(BIBoardProfile, {
                                    entity: board,
                                    profile: { avatar: false, mini: true, link: false },
                                })}
                            </h3>
                            {/** Stats & Options */}
                            <fieldset disabled={busy} data-pageheader-tools>
                                {/** Trust: certified or not, and the checks behind it */}
                                {m(BoardTrust, { board, onChange: () => getFreshView() })}
                                {/** Saved views, Copy link and Reset to board default */}
                                {m(BIViewsMenu, {
                                    board,
                                    views,
                                    applied,
                                    getState: captureState,
                                    onApply: useView,
                                    onReset: resetToDefault,
                                    onChanged: viewsChanged,
                                })}
                                {/** Data freshness: an open monitor incident on a table behind the board */}
                                {m(DataStaleBadge, { products: productIdsOf((board as any).sources) })}
                                {/** Present: the board as a story, one chart per slide */}
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-ghost vp:btn-xs"
                                    data-present
                                    title={$L.l3091}
                                    onclick={() => ((presenting = true), m.redraw())}
                                >
                                    <i class="vp:i-[solar--play-circle-linear]" />
                                    {$L.l2913}
                                </button>
                                {/** Widgets Counts */}
                                <small>
                                    <i class={$A.icons.ui.widget} />
                                    <b>{board.counts?.widgets || 0}</b> {$L.l279}
                                </small>
                                {/** Live data: how the widgets got their rows */}
                                {!live && (board as any).dataMode == "extract" && (
                                    <button
                                        type="button"
                                        data-live-data
                                        data-extract
                                        title={$L.l3087}
                                        onclick={() => loadLive()}
                                    >
                                        <i class="vp:i-[solar--database-bold-duotone]" />
                                        {$L.l3088} · {$U.date.humanized(board.refreshed || board.created)}
                                    </button>
                                )}
                                {live && (
                                    <small
                                        data-live-data
                                        data-loading={live.loading}
                                        title={
                                            live.loading
                                                ? $L.l3049
                                                : `${live.live}/${live.widgets} · ${live.rows.toLocaleString()} rows · ${(live.bytes / 1024).toFixed(1)} KB. ` +
                                                  $L.l3050
                                        }
                                    >
                                        <i
                                            class={
                                                live.loading
                                                    ? "vp:i-[svg-spinners--ring-resize]"
                                                    : "vp:i-[solar--bolt-circle-bold-duotone]"
                                            }
                                        />
                                        {live.loading
                                            ? $L.l3051
                                            : `${$L.l3052} · ${live.live}/${live.widgets} · ${(live.ms / 1000).toFixed(1)}s`}
                                    </small>
                                )}
                                {exporting && (
                                    <small data-exporting>
                                        <i class="vp:i-[svg-spinners--ring-resize]" />
                                        {exporting == "data" ? $L.l5357 : $L.l5432}
                                    </small>
                                )}
                                {/** Refreshed */}
                                <small>
                                    <i class={$A.icons.ui.clockCircle} />
                                    {$U.date.humanized(board.refreshed || board.created)}
                                </small>
                                {/** Options Menu */}
                                {m(BIBoardOptions, {
                                    entity: board,
                                    omit: ["view"],
                                    propagate: false,
                                    callbacks,
                                    wrapper: () => gridWrapper,
                                    onExport: exportAs,
                                    onDeliveries: () => $U.dialog.open(BIBoardDeliveries, { board }),
                                    refresh: {
                                        before: () => (busy = true),
                                        after: () => {
                                            busy = false;
                                            failed = false;
                                            viewID = $U.random.id();
                                        },
                                    },
                                })}
                            </fieldset>
                        </div>
                    )}
                    {!biboardState.touched
                        ? m(SkeletonBIBoard)
                        : !board
                          ? /** No Data */
                            m(NoData, { state: biboardState })
                          : /** Widgets */
                            [
                                /** Pages (tabs): one business area each */
                                m(BIPageTabs, {
                                    key: "pages",
                                    board,
                                    active: activePage,
                                    onSelect: showPage,
                                }),
                                /** What a view or link asked for that is gone: the rest applied */
                                m(ViewsNotice, { key: "views-notice", items: notice, onDismiss: () => (notice = []) }),
                                /** Filters: kept outside the keyed block so an open filter stays open while it applies */
                                m(BIFilterBar, {
                                    key: "filters",
                                    board,
                                    busy,
                                    payload: filterPayload,
                                    onChange: runFilters,
                                    onReset: resetFilters,
                                    page: resolvePage(board, activePage),
                                }),
                                /** Parameters: what-if sliders; charts redraw in the browser (no query). Keyed siblings: an
                                 * absent block is a keyed empty fragment, never a hole (Mithril rejects a mix). */
                                !((board as any).parameters?.length > 0) ? (
                                    m.fragment({ key: "params" }, [])
                                ) : (
                                    <div key="params" data-board-params>
                                        {((board as any).parameters as Array<VPTypeBI.BoardParameter>).map((p) => {
                                            const value = paramValues[p.id] ?? Number(p.value),
                                                shown =
                                                    p.format == "percent"
                                                        ? `${value > 0 ? "+" : ""}${value}%`
                                                        : p.format == "currency"
                                                          ? `$${value.toLocaleString()}`
                                                          : value.toLocaleString();
                                            return (
                                                <label>
                                                    <span>{p.name}</span>
                                                    <input
                                                        type="range"
                                                        class="vp:range vp:range-primary vp:range-xs"
                                                        min={p.min}
                                                        max={p.max}
                                                        step={p.step || 1}
                                                        value={value}
                                                        oninput={(e: Event) =>
                                                            (paramValues[p.id] = Number(
                                                                (e.target as HTMLInputElement).value,
                                                            ))
                                                        }
                                                        onchange={() => {
                                                            syncBoardParams(board as any);
                                                            viewID = $U.random.id();
                                                        }}
                                                    />
                                                    <b>{shown}</b>
                                                </label>
                                            );
                                        })}
                                    </div>
                                ),
                                presenting
                                    ? m(BIStory, {
                                          key: "story",
                                          board,
                                          page: resolvePage(board, activePage),
                                          onClose: () => ((presenting = false), m.redraw()),
                                      })
                                    : m.fragment({ key: "story" }, []),
                                /** Remounted per refresh (viewID) and per page */
                                <div key={viewID + (resolvePage(board, activePage) ?? "")}>
                                    {/* not on an empty page; with filters on, say the AI text describes the unfiltered board */}
                                    {/* only the page the analysis was written about (see analysisOnPage) */}
                                    {m(BIBoardAnalysis, {
                                            analysis: analysisOnPage(board, (board as any).analysis, resolvePage(board, activePage)),
                                            filtered: !!filterNote(board, filterPayload),
                                        })}
                                    {m(BIWidgetsGrid, {
                                        board,
                                        busy,
                                        loading: !!live?.loading,
                                        failed,
                                        onRetry: runFilters,
                                        // a widget's "go to page" click action
                                        onPage: (id: string) => (showPage(id), (viewID = $U.random.id()), m.redraw()),
                                        page: resolvePage(board, activePage),
                                        onPick: pick,
                                        onClear: clearWidgetSelection,
                                        selection: (w) => selectionOf(board, marks, filterPayload, String(w.id)),
                                        notes: (w) => [
                                            ...(unmapped[String(w.id)] ? [unmapped[String(w.id)]!] : []),
                                            ...notFilteredBy(board, marks, filterPayload, w),
                                        ],
                                        filters: filterPayload,
                                        oncreate: ({ dom }) => (gridWrapper = dom as HTMLElement),
                                    })}
                                </div>,
                            ]}
                </section>,
            );
        },
    };
};
