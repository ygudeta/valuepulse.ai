import m from "mithril";
import { $L } from "@core/locales";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";

/**
 * Pages (tabs) of a dashboard: each covers one business area ("Flight Operations", "Crew & Disruptions").
 * A board without pages is a single page. A widget without a page is on the first page (same rule as the backend).
 */

/**
 * Datasets for a picker: metric views (a table's measures with the fields of the tables it looks up) first, then
 * the tables. Grouped under headings by {@link semanticGroup}.
 */
export const semanticOptions = <T extends { type?: string }>(list?: Array<T>) =>
    [...(list ?? [])].sort((a, b) => Number(b.type == "metric_view") - Number(a.type == "metric_view"));

export const semanticGroup = (option: { type?: string }) => (option.type == "metric_view" ? $L.l1194 : $L.l1195);

/** The page a widget is on; undefined on a single-page board. */
export const pageOf = (board: VPTypeBI.BoardFull, widget: VPTypeBI.WidgetCommon) => {
    const pages = board.pages ?? [];
    if (!pages.length) return undefined;
    return pages.some((p) => p.id == widget.page) ? widget.page : pages[0].id;
};

/** The page being shown: the requested one if it exists, else the first (undefined on a single-page board). */
export const resolvePage = (board: VPTypeBI.BoardFull, requested?: string | null) => {
    const pages = board.pages ?? [];
    return pages.find((p) => p.id == requested)?.id ?? pages[0]?.id;
};

export const widgetsOnPage = (board: VPTypeBI.BoardFull, page?: string) => {
    const widgets = board.widgets ?? [];
    if (!board.pages?.length) return widgets;
    const current = resolvePage(board, page);
    return widgets.filter((w) => pageOf(board, w) == current);
};

/**
 * The board analysis to show on a page. It was written about the built board, whose charts sit on the first page:
 * that page shows all of it; another page shows only the warnings naming one of its widgets (so a page added
 * later doesn't repeat the Overview's insight and warnings). Null when nothing applies or the page is empty.
 */
export const analysisOnPage = <A extends { headline?: string; warnings?: Array<{ widgets?: Array<string> }>; findings?: Array<string> }>(
    board: VPTypeBI.BoardFull,
    analysis: A | null | undefined,
    page?: string,
): A | null => {
    const widgets = widgetsOnPage(board, page);
    if (!analysis || !widgets.length) return null;
    const pages = board.pages ?? [];
    if (!pages.length || resolvePage(board, page) == pages[0].id) return analysis;
    const names = new Set(widgets.map((w) => (w as any).name).filter(Boolean));
    const warnings = (analysis.warnings ?? []).filter((w) => w.widgets?.some((n) => names.has(n)));
    return warnings.length ? ({ warnings } as A) : null;
};

const uniqueId = (board: VPTypeBI.BoardFull, name: string) => {
    const base =
        name
            .toLowerCase()
            .replace(/[^a-z0-9]+/g, "-")
            .replace(/^-|-$/g, "")
            .slice(0, 40) || "page";
    let id = base;
    for (let n = 2; board.pages?.some((p) => p.id == id); n++) id = `${base}-${n}`;
    return id;
};

/** Adds a page; a single-page board first gets "Overview" for the widgets it already has. Returns the new id. */
export const addPage = (board: VPTypeBI.BoardFull, name?: string) => {
    board.pages ??= [];
    if (!board.pages.length) board.pages.push({ id: uniqueId(board, "overview"), name: $L.l1173 });
    const page = { id: "", name: name || $L.l1174.replace("%n%", String(board.pages.length + 1)) };
    page.id = uniqueId(board, page.name);
    board.pages.push(page);
    return page.id;
};

/** Removes a page and returns the ids of its widgets (removed from the board, with the page's filters). Back to one page = no tabs. */
export const removePage = (board: VPTypeBI.BoardFull, id: string) => {
    const gone = (board.widgets ?? []).filter((w) => pageOf(board, w) == id).map((w) => w.id);
    board.widgets = (board.widgets ?? []).filter((w) => !gone.includes(w.id));
    board.pages = (board.pages ?? []).filter((p) => p.id != id);
    board.filters = (board.filters ?? []).filter((f) => f.page != id);
    if (board.pages.length <= 1) {
        board.pages = [];
        board.widgets.forEach((w) => (w.page = undefined));
        // one page left: every filter is a board filter
        board.filters.forEach((f) => (f.page = undefined));
    }
    return gone;
};

type BoardFilter = NonNullable<VPTypeBI.BoardFull["filters"]>[number];

/** All-pages filter (no page, or its page no longer exists... then it is hidden: see filtersOnPage). */
export const isPageFilter = (board: VPTypeBI.BoardFull, filter: BoardFilter) => !!filter.page && !!board.pages?.length;

/** Filters that apply on a page: every all-pages filter, then that page's own (filters of a deleted page: none). */
export const filtersOnPage = (board: VPTypeBI.BoardFull, page?: string) => {
    const current = resolvePage(board, page),
        filters = board.filters ?? [];
    if (!board.pages?.length) return filters;
    return [...filters.filter((f) => !f.page), ...filters.filter((f) => f.page && f.page == current)];
};

/**
 * Builder: the filters on the page being edited and where each applies. All pages, or only this page (it then
 * filters only this page's widgets, and their queries don't join its table elsewhere). Also removes a filter.
 */
export const BIFilterScopes: m.Component<{ board: VPTypeBI.BoardFull; page?: string; onChange: () => void }> = {
    view: ({ attrs: { board, page, onChange } }) => {
        const filters = filtersOnPage(board, page),
            current = resolvePage(board, page),
            multiPage = !!board.pages?.length;
        if (!filters.length) return null;
        return (
            <div class="BIFilterScopes">
                <span data-title>
                    <i class={$A.icons.ui.filter} />
                    {$L.l1189}
                </span>
                {filters.map((filter) =>
                    m(FloatingPopper, {
                        options: { placement: "bottom-start" },
                        anchor: (
                            <button
                                type="button"
                                data-scope={multiPage && filter.page ? "page" : "board"}
                                title={multiPage ? (filter.page ? $L.l1191 : $L.l1190) : filter.label}
                            >
                                <span>{filter.label}</span>
                                {multiPage && <small>{filter.page ? $L.l1185 : $L.l1186}</small>}
                                <i class={$A.icons.ui.chevronDown} />
                            </button>
                        ),
                        content: (close: () => void) => (
                            <ul class="vp:sh-menu">
                                {multiPage && [
                                    <li>
                                        <button
                                            data-menu-active={!filter.page}
                                            onclick={() => ((filter.page = undefined), onChange(), close())}
                                        >
                                            <i class="vp:i-[hugeicons--layers-01]" />
                                            {$L.l1186}
                                        </button>
                                    </li>,
                                    <li>
                                        <button
                                            data-menu-active={!!filter.page}
                                            onclick={() => ((filter.page = current), onChange(), close())}
                                        >
                                            <i class="vp:i-[hugeicons--file-01]" />
                                            {$L.l1187}
                                        </button>
                                    </li>,
                                ]}
                                <li>
                                    <button
                                        class="vp:text-error"
                                        onclick={() => {
                                            board.filters = (board.filters ?? []).filter((f) => f !== filter);
                                            onChange();
                                            close();
                                        }}
                                    >
                                        <i class={$A.icons.ui.delete} />
                                        {$L.l1188}
                                    </button>
                                </li>
                            </ul>
                        ),
                    }),
                )}
            </div>
        );
    },
};

interface BIPageTabs {
    board: VPTypeBI.BoardFull;
    active?: string;
    onSelect: (id: string) => void;
    /** Builder: add, rename, reorder and delete pages. */
    editable?: boolean;
    /** Pages changed (added, renamed, moved). */
    onChange?: () => void;
    /** A page was deleted with these widgets. */
    onRemoveWidgets?: (ids: Array<string>) => void;
}

/** The tab row. Read-only on a published board (hidden for a single page); editable in the builder. */
export const BIPageTabs: m.ClosureComponent<BIPageTabs> = () => {
    /** Page being renamed and the name typed so far (bound to the box, so a redraw never resets it). */
    let renaming: string | null = null,
        draft = "";
    const startRename = (page: VPTypeBI.BoardPage) => {
        renaming = page.id;
        draft = page.name;
    };
    const rename = (attrs: BIPageTabs, page: VPTypeBI.BoardPage, value: string) => {
            const name = value.trim();
            renaming = null;
            if (name && name != page.name) {
                page.name = name;
                attrs.onChange?.();
            }
        },
        move = (attrs: BIPageTabs, index: number, by: number) => {
            const pages = attrs.board.pages!,
                to = index + by;
            if (to < 0 || to >= pages.length) return;
            // the first page also holds widgets without a page: pin them to it before it moves
            if (index == 0 || to == 0) (attrs.board.widgets ?? []).forEach((w) => (w.page = pageOf(attrs.board, w)));
            [pages[index], pages[to]] = [pages[to], pages[index]];
            attrs.onChange?.();
        };
    return {
        view: ({ attrs }) => {
            const { board, editable } = attrs,
                pages = board.pages ?? [],
                active = resolvePage(board, attrs.active);
            if (!editable && pages.length <= 1) return null;
            return (
                <nav class="BIPageTabs" role="tablist" data-editable={editable ? "true" : "false"}>
                    {(pages.length ? pages : [{ id: "", name: $L.l1173 }]).map((page, index) => {
                        const count = pages.length
                                ? widgetsOnPage(board, page.id).length
                                : (board.widgets ?? []).length,
                            isActive = !pages.length || page.id == active;
                        return (
                            <div data-tab data-active={isActive ? "true" : "false"} key={page.id || "single"}>
                                {renaming == page.id && pages.length ? (
                                    <input
                                        type="text"
                                        value={draft}
                                        oninput={(e: InputEvent) => (draft = (e.target as HTMLInputElement).value)}
                                        oncreate={({ dom }) => {
                                            const input = dom as HTMLInputElement;
                                            // focus first, then select: the typed name replaces the default one
                                            requestAnimationFrame(() => (input.focus(), input.select()));
                                        }}
                                        onblur={() => renaming == page.id && rename(attrs, page, draft)}
                                        onkeydown={(e: KeyboardEvent) => {
                                            if (e.key == "Enter") (e.target as HTMLInputElement).blur();
                                            if (e.key == "Escape") ((draft = page.name), (renaming = null));
                                        }}
                                    />
                                ) : (
                                    <button
                                        type="button"
                                        role="tab"
                                        aria-selected={isActive ? "true" : "false"}
                                        title={editable && pages.length ? $L.l1175 : page.name}
                                        onclick={() => page.id && attrs.onSelect(page.id)}
                                        ondblclick={() => editable && pages.length && startRename(page)}
                                    >
                                        <span>{page.name}</span>
                                        <small>{count}</small>
                                    </button>
                                )}
                                {editable &&
                                    pages.length > 0 &&
                                    isActive &&
                                    m(FloatingPopper, {
                                        options: { placement: "bottom-start" },
                                        anchor: (
                                            <button type="button" data-tab-menu aria-label={$L.l1176}>
                                                <i class="vp:i-[hugeicons--more-vertical]" />
                                            </button>
                                        ),
                                        content: (close: () => void) => (
                                            <ul class="vp:sh-menu">
                                                <li>
                                                    <button onclick={() => (startRename(page), close())}>
                                                        <i class="vp:i-[hugeicons--edit-02]" />
                                                        {$L.l1177}
                                                    </button>
                                                </li>
                                                <li class={index == 0 ? "vp:menu-disabled" : undefined}>
                                                    <button onclick={() => (move(attrs, index, -1), close())}>
                                                        <i class="vp:i-[hugeicons--arrow-left-01]" />
                                                        {$L.l1178}
                                                    </button>
                                                </li>
                                                <li class={index == pages.length - 1 ? "vp:menu-disabled" : undefined}>
                                                    <button onclick={() => (move(attrs, index, 1), close())}>
                                                        <i class="vp:i-[hugeicons--arrow-right-01]" />
                                                        {$L.l1179}
                                                    </button>
                                                </li>
                                                <li>
                                                    <button
                                                        class="vp:text-error"
                                                        onclick={() => {
                                                            close();
                                                            const n = widgetsOnPage(board, page.id).length;
                                                            if (
                                                                n &&
                                                                !window.confirm(
                                                                    (n == 1 ? $L.l1184 : $L.l1180)
                                                                        .replace("%name%", page.name)
                                                                        .replace("%n%", String(n)),
                                                                )
                                                            )
                                                                return;
                                                            const removed = removePage(board, page.id);
                                                            removed.length && attrs.onRemoveWidgets?.(removed);
                                                            attrs.onChange?.();
                                                            board.pages?.length && attrs.onSelect(board.pages[0].id);
                                                        }}
                                                    >
                                                        <i class={$A.icons.ui.delete} />
                                                        {$L.l1181}
                                                    </button>
                                                </li>
                                            </ul>
                                        ),
                                    })}
                            </div>
                        );
                    })}
                    {editable && (
                        <button
                            type="button"
                            data-add-page
                            title={$L.l1182}
                            onclick={() => {
                                const id = addPage(board);
                                attrs.onChange?.();
                                attrs.onSelect(id);
                                startRename(board.pages!.find((p) => p.id == id)!);
                            }}
                        >
                            <i class={$A.icons.ui.plus} />
                            {$L.l1182}
                        </button>
                    )}
                </nav>
            );
        },
    };
};
