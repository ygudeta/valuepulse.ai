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
import { analysisOnPage, BIPageTabs, filtersOnPage, resolvePage } from "./BIBoardPages";
import type { ChartPick } from "./BIWidgetsGrid";
import { BoardTrust } from "@modules/bi/BICertify";
import { isLive, loadBoard } from "@modules/bi/biLive";
import { BIStory } from "@modules/bi/BIStory";
import { paramValues, syncBoardParams } from "@core/chartDisplay";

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
        activePage = (m.route.param("page") as string | undefined) || undefined;
    const filterPayload = {} as Record<string, any>,
        // view mode: the saved board only (the editor's AI session is seconds of work the viewer never uses)
        biboardState = $U.http.document<VPTypeBI.BoardFull>({
            path: $V.api.endpoints.bi.document,
            params: { view: true },
        }),
        getFreshView = () => {
            biboardState.params.id = $V.routes.resolved.args.id;
            biboardState.touched = false;
            biboardState.get({ drop: true }).then(() => {
                bootFilterPayload();
                viewID = $U.random.id();
                // extract: the board opens with the data saved at its last refresh (no query until the reader asks)
                const ready = (biboardState.data as any)?.dataMode != "extract" ? loadLive() : Promise.resolve(true);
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
            update: getFreshView,
            delete: getFreshView,
        },
        /** Only the latest run may update the board (filters can change while one is in flight). */
        run = { seq: 0 },
        normalize = (v?: string) =>
            String(v ?? "")
                .toLowerCase()
                .replace(/[^a-z0-9]/g, ""),
        /**
         * Live data: every chart, KPI and table queried at once, each streamed as Arrow into DuckDB-WASM and redrawn as it
         * lands (the board's saved data shows until then). Resolves to whether every data widget came back live.
         */
        loadLive = (seq = run.seq) => {
            const board = biboardState.data as any;
            if (!board) return Promise.resolve(false);
            live = { widgets: 0, live: 0, ms: 0, rows: 0, bytes: 0, loading: true };
            m.redraw();
            return loadBoard(board, filterPayload)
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
            applyBoardFilters(board, filterPayload)
                .then((filtered) => seq == run.seq && patchBoard(filtered))
                .catch(() => seq == run.seq && ((failed = true), $U.toast.open({ type: "error", message: $L.l104 })))
                .finally(() => {
                    if (seq != run.seq) return;
                    busy = false;
                    m.redraw();
                });
        },
        /** Unfiltered board again: refetch the saved one rather than re-running every query. */
        resetFilters = () => {
            run.seq++;
            busy = false;
            failed = false;
            getFreshView();
        },
        /**
         * Click a bar, slice or cell -> filter the whole board by that value, through the board's own filter for that
         * column (same endpoint as the Filters menu). A board filter is matched by its column, else by its label.
         */
        pick = (_widget: VPTypeBI.WidgetCompound, p: ChartPick) => {
            const board = biboardState.data as any;
            if (!board || busy) return;
            const candidate = (board.globalFilterCandidates ?? []).find(
                    (c: any) => normalize(c?.semanticTarget?.columnName) == normalize(p.dimension),
                ),
                // only a filter that applies on this page (all-pages filters and this page's own)
                filter = (filtersOnPage(board, activePage) as Array<any>).find(
                    (f: any) =>
                        f.type == "select" &&
                        filterKind(f) == "list" &&
                        (f.id == candidate?.id ||
                            normalize(f.label) == normalize(p.displayName) ||
                            normalize(f.label) == normalize(p.dimension)),
                ),
                name = p.displayName || p.dimension;
            if (!filter) return $U.toast.open({ type: "info", message: $L.l1083.replace("%name%", name) });
            const option = (filter.options ?? []).find(
                (o: any) => String(o.id) == p.value || String(o.label) == p.value,
            );
            if (!option)
                return $U.toast.open({
                    type: "info",
                    message: $L.l1088.replace("%value%", p.value).replace("%name%", filter.label),
                });
            // clicking the value the board is already filtered to clears it; it shows as a chip in the filter bar
            const current: Array<string> = filterPayload[filter.id] ?? [];
            filterPayload[filter.id] =
                current.length == 1 && String(current[0]) == String(option.id) ? [] : [option.id];
            runFilters();
            return true;
        },
        bootFilterPayload = () =>
            biboardState.data?.filters?.forEach(
                (filter) => (filterPayload[filter.id] = filterKind(filter) == "list" ? [] : { min: null, max: null }),
            );
    getFreshView();
    return {
        onbeforeupdate: () => {
            biboardState.params.id != $V.routes.resolved.args.id && getFreshView();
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
                                {m(BoardTrust, { board, onChange: getFreshView })}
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
