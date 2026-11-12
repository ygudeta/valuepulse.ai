import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { PageWrapper } from "@elements/PageWrapper";
import { BIWidgetsGrid } from "@modules/bi/BIWidgetsGrid";
import { BIBoardOptions } from "@modules/bi/BIBoardOptions";
import { BIBoardProfile } from "@modules/bi/BIBoardProfile";
import { BIFilterBar, applyBoardFilters, filterKind } from "./BIWidgetsFilter";
import { BIBoardAnalysis } from "./BIBoardAnalysis";
import { BIPageTabs, filtersOnPage, resolvePage } from "./BIBoardPages";
import type { ChartPick } from "./BIWidgetsGrid";
import { BoardTrust } from "@modules/bi/BICertify";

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
        gridWrapper: HTMLElement,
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
        runFilters = () => {
            const board = biboardState.data;
            if (!board) return;
            const seq = ++run.seq;
            busy = true;
            applyBoardFilters(board, filterPayload)
                .then((filtered) => seq == run.seq && patchBoard(filtered))
                .catch(() => seq == run.seq && $U.toast.open({ type: "error", message: $L.l104 }))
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
                                {/** Widgets Counts */}
                                <small>
                                    <i class={$A.icons.ui.widget} />
                                    <b>{board.counts?.widgets || 0}</b> {$L.l279}
                                </small>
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
                                    refresh: {
                                        before: () => (busy = true),
                                        after: () => {
                                            busy = false;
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
                                /** Remounted per refresh (viewID) and per page */
                                <div key={viewID + (resolvePage(board, activePage) ?? "")}>
                                    {m(BIBoardAnalysis, { analysis: (board as any).analysis })}
                                    {m(BIWidgetsGrid, {
                                        board,
                                        busy,
                                        page: resolvePage(board, activePage),
                                        onPick: pick,
                                        oncreate: ({ dom }) => (gridWrapper = dom as HTMLElement),
                                    })}
                                </div>,
                            ]}
                </section>,
            );
        },
    };
};
