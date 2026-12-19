import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { FloatingPopper } from "@elements/FloatingPopper";

interface ListPaginate {
    state: VPTypeApp.ArchetypeState<any, true>;
    mode?: "physical" | "virtual";
    compact?: boolean;
    className?: string;
}

type PaginateContext = {
    state: VPTypeApp.ArchetypeState<any, true>;
    params: Record<string, any>;
    limit: number;
    isVirtual: boolean;
    isLoading: boolean;
};

const navigate = (context: PaginateContext, nextSkip: number) =>
        context.isVirtual
            ? $U.routes.virtual(context.state, { skip: nextSkip, limit: context.limit })
            : m.route.set($U.routes.patch({ ...context.params, skip: nextSkip, limit: context.limit })),
    setLimit = (context: PaginateContext, nextLimit: number) =>
        context.isVirtual
            ? $U.routes.virtual(context.state, { skip: 0, limit: nextLimit })
            : m.route.set($U.routes.patch({ ...context.params, limit: nextLimit, skip: 0 })),
    pageLink = (context: PaginateContext, page: number, label: m.Children, active?: boolean, name?: string) => {
        const ariaLabel = name ?? $L.l4543.replace("%n%", String(page));
        // the current page (and every page while loading) can't be followed: a disabled button, which may carry a name
        // and aria-current, where a link without an address may not
        if (context.isLoading || active)
            return m(
                "button",
                {
                    type: "button",
                    disabled: true,
                    "aria-label": ariaLabel,
                    // only the numbered page is the current one; Start/End on the first/last page are just unavailable
                    "aria-current": active && name === undefined ? "page" : undefined,
                    class: "vp:join-item vp:btn",
                },
                label,
            );
        return m(
            m.route.Link,
            {
                "aria-label": ariaLabel,
                href: context.isVirtual ? "" : $U.routes.patch({ ...context.params, skip: (page - 1) * context.limit }),
                class: "vp:join-item vp:btn",
                onclick:
                    context.isVirtual &&
                    ((event: Event) => {
                        event.preventDefault();
                        navigate(context, (page - 1) * context.limit);
                    }),
            },
            label,
        );
    },
    navButton = (context: PaginateContext, page: number, icon: string, tooltip: string, active?: boolean) =>
        m(FloatingPopper, {
            options: { mode: "tooltip" },
            anchor: pageLink(context, page, <i class={icon} aria-hidden="true" />, active, tooltip),
            content: tooltip,
        });

export const ListPaginate: m.Component<ListPaginate> = {
    view: ({ attrs: { state, mode = "physical", className = "", compact } }) => {
        const { params, meta, data } = state,
            count = Number(meta?.count) || data?.length || 0,
            total = Number(meta?.total) || count,
            skip = Number(params?.skip) || $V.sizes.collection.skip,
            limit = Number(params?.limit) || $V.sizes.collection.limit,
            { currentPage, totalPages, pages } = $U.paginate(total, skip, limit),
            context: PaginateContext = {
                state,
                params,
                limit,
                isVirtual: mode == "virtual",
                isLoading: !!state.loading,
            };
        return (
            <fieldset
                disabled={context.isLoading}
                class={`ListPaginate ${className} ${context.isLoading ? "vp:animate-pulse" : ""}`.trim()}
            >
                <div data-listpaginate-limits>
                    <select
                        class="vp:select vp:select-sm"
                        onchange={(event: Event) =>
                            setLimit(context, Number((event.target as HTMLSelectElement).value))
                        }
                    >
                        {$V.sizes.request.limits.map((size) => (
                            <option value={size} selected={size == limit}>
                                {size}
                            </option>
                        ))}
                    </select>
                    {compact || <small>{$L.l478}</small>}
                </div>
                <p data-listpaginate-status>
                    {compact || <span>{$L.l479}</span>}
                    <b>{count ? skip + 1 : 0}</b>
                    <span>{$L.l480}</span>
                    <b>{skip + count}</b>
                    <span>{$L.l481}</span>
                    <b>{total}</b>
                    {compact || <span>{$L.l482}</span>}
                </p>
                <div data-listpaginate-navigate class="vp:join" role="navigation" aria-label={$L.l1183}>
                    {navButton(context, 1, $A.icons.ui.chevronLeftDouble, $L.l483, currentPage === 1)}
                    {pages.map((page) => pageLink(context, page, page, page === currentPage))}
                    {navButton(
                        context,
                        totalPages,
                        $A.icons.ui.chevronRightDouble,
                        $L.l484,
                        currentPage === totalPages,
                    )}
                </div>
            </fieldset>
        );
    },
};
