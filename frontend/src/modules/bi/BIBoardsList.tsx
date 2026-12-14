import m from "mithril";
import { ThumbnailsRefresh } from "@modules/bi/biThumbnail";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { NoData } from "@elements/NoData";
import { ListSort } from "@elements/ListSort";
import { ListSearch } from "@elements/ListSearch";
import { ListDelete } from "@elements/ListDelete";
import { ListSelect } from "@elements/ListSelect";
import { ListFilter } from "@elements/ListFilter";
import { PageWrapper } from "@elements/PageWrapper";
import { ListPaginate } from "@elements/ListPaginate";
import { FloatingPopper } from "@elements/FloatingPopper";
import { BIBoardUpsert } from "@modules/bi/BIBoardUpsert";
import { BIBoardOptions } from "@modules/bi/BIBoardOptions";

type OutlineItem = { t: string; x: number; y: number; w: number; h: number };

/** Which drawing a widget type gets in the miniature. */
const kindOf = (t: string) =>
    t == "kpi"
        ? "kpi"
        : /^(line|area|combo|candle)$/.test(t)
          ? "line"
          : /^(bar|boxplot|funnel)$/.test(t)
            ? "bar"
            : /^(scatter|bubble)$/.test(t)
              ? "dots"
              : /^(pie|donut|gauge|radar|sunburst)$/.test(t)
                ? "ring"
                : /^(heatmap|treemap)$/.test(t)
                  ? "cells"
                  : /^(sankey|chord|graph|tree)$/.test(t)
                    ? "flow"
                    : t.startsWith("map")
                      ? t == "map-flows"
                          ? "path"
                          : "map"
                      : t == "seatmap"
                        ? "seats"
                        : t == "table"
                          ? "table"
                          : "text";

/** A tiny drawing of each widget kind, in the board's palette. */
const glyph = (kind: string, color: string, i: number) => {
    const c = color,
        soft = `color-mix(in oklab, ${color} 28%, transparent)`;
    switch (kind) {
        case "kpi":
            return (
                <svg viewBox="0 0 60 30" preserveAspectRatio="xMinYMid meet">
                    <rect x="2" y="4" width="22" height="4" rx="2" fill="currentColor" opacity=".3" />
                    <rect x="2" y="12" width={26 + (i % 3) * 6} height="12" rx="3" fill={c} />
                    <rect x="44" y="4" width="10" height="10" rx="3" fill={c} opacity=".18" />
                </svg>
            );
        case "line":
            return (
                <svg viewBox="0 0 100 40" preserveAspectRatio="none">
                    <path d="M0,32 C15,28 22,12 36,16 S58,30 70,18 S88,6 100,9 L100,40 L0,40 Z" fill={soft} />
                    <path
                        d="M0,32 C15,28 22,12 36,16 S58,30 70,18 S88,6 100,9"
                        fill="none"
                        stroke={c}
                        stroke-width="2.4"
                        vector-effect="non-scaling-stroke"
                    />
                </svg>
            );
        case "bar":
            return (
                <svg viewBox="0 0 100 40" preserveAspectRatio="none">
                    {[24, 34, 18, 30, 12, 26, 20].map((h, k) => (
                        <rect x={4 + k * 13.5} y={40 - h} width="9" height={h} rx="1.5" fill={k == 1 ? c : soft} />
                    ))}
                </svg>
            );
        case "dots":
            return (
                <svg viewBox="0 0 100 40" preserveAspectRatio="none">
                    {[
                        [10, 30, 3],
                        [22, 22, 5],
                        [35, 26, 3],
                        [48, 14, 6],
                        [60, 20, 4],
                        [72, 10, 3],
                        [84, 16, 5],
                        [92, 8, 3],
                    ].map(([x, y, r]) => (
                        <circle cx={x} cy={y} r={r} fill={c} opacity=".75" />
                    ))}
                </svg>
            );
        case "ring":
            return (
                <svg viewBox="0 0 40 40">
                    <circle cx="20" cy="20" r="13" fill="none" stroke={soft} stroke-width="7" />
                    <circle
                        cx="20"
                        cy="20"
                        r="13"
                        fill="none"
                        stroke={c}
                        stroke-width="7"
                        stroke-dasharray={`${30 + (i % 3) * 12} 100`}
                        transform="rotate(-90 20 20)"
                    />
                </svg>
            );
        case "cells":
            return (
                <svg viewBox="0 0 70 40" preserveAspectRatio="none">
                    {Array.from({ length: 21 }, (_, k) => (
                        <rect
                            x={(k % 7) * 10 + 1}
                            y={Math.floor(k / 7) * 13 + 1}
                            width="8"
                            height="11"
                            rx="1.5"
                            fill={c}
                            opacity={0.15 + (((k * 37) % 9) / 9) * 0.8}
                        />
                    ))}
                </svg>
            );
        case "flow":
            return (
                <svg viewBox="0 0 100 40" preserveAspectRatio="none">
                    <path d="M8,8 C50,8 50,30 92,30" fill="none" stroke={soft} stroke-width="7" />
                    <path d="M8,30 C50,30 50,10 92,10" fill="none" stroke={c} stroke-width="4" opacity=".8" />
                    <path d="M8,19 C50,19 50,20 92,20" fill="none" stroke={soft} stroke-width="3" />
                </svg>
            );
        case "map":
        case "path":
            return (
                <svg viewBox="0 0 100 50" preserveAspectRatio="xMidYMid slice">
                    <path
                        d="M8,18 C18,8 32,10 40,16 S58,12 66,18 S86,14 94,24 C86,36 70,40 56,36 S30,42 20,36 S4,28 8,18 Z"
                        fill="currentColor"
                        opacity=".08"
                    />
                    {kind == "path" ? (
                        <>
                            <path d="M22,30 Q45,6 78,22" fill="none" stroke={c} stroke-width="2" />
                            <path d="M30,24 Q55,40 84,30" fill="none" stroke={soft} stroke-width="3" />
                            <path d="M22,30 Q40,18 60,20" fill="none" stroke={c} stroke-width="1.2" opacity=".6" />
                        </>
                    ) : (
                        [
                            [24, 26, 4],
                            [38, 20, 6],
                            [52, 28, 3],
                            [64, 22, 5],
                            [78, 26, 3.5],
                            [44, 32, 2.5],
                        ].map(([x, y, r]) => <circle cx={x} cy={y} r={r} fill={c} opacity=".7" />)
                    )}
                </svg>
            );
        case "seats":
            return (
                <svg viewBox="0 0 100 34" preserveAspectRatio="xMidYMid meet">
                    <path
                        d="M2,17 C2,9 8,5 16,5 L84,5 L98,15 L98,19 L84,29 L16,29 C8,29 2,25 2,17 Z"
                        fill="currentColor"
                        opacity=".06"
                    />
                    {Array.from({ length: 48 }, (_, k) => {
                        const col = Math.floor(k / 4),
                            row = k % 4;
                        return (
                            <rect
                                x={20 + col * 5.2}
                                y={8 + row * 5 + (row > 1 ? 2 : 0)}
                                width="3.8"
                                height="3.6"
                                rx=".8"
                                fill={col < 3 ? c : soft}
                            />
                        );
                    })}
                </svg>
            );
        case "table":
            return (
                <svg viewBox="0 0 100 40" preserveAspectRatio="none">
                    <rect x="0" y="2" width="100" height="6" rx="1.5" fill={soft} />
                    {[13, 21, 29, 37].map((y) => (
                        <rect x="0" y={y} width="100" height="1.2" fill="currentColor" opacity=".15" />
                    ))}
                </svg>
            );
        default:
            return (
                <svg viewBox="0 0 100 24" preserveAspectRatio="xMinYMid meet">
                    <rect x="2" y="4" width="46" height="5" rx="2" fill="currentColor" opacity=".35" />
                    <rect x="2" y="13" width="80" height="3" rx="1.5" fill="currentColor" opacity=".15" />
                    <rect x="2" y="19" width="62" height="3" rx="1.5" fill="currentColor" opacity=".15" />
                </svg>
            );
    }
};

/** The first tab of a board in miniature: every widget in its grid cell, drawn as its kind, in the board's palette. */
const BIBoardMiniature: m.Component<{ outline?: Array<OutlineItem>; palette?: string }> = {
    view: ({ attrs: { outline = [], palette } }) => {
        // rows weighted by what fills them: text panels shrink, headline numbers stay readable
        const end = Math.max(8, ...outline.map((o) => o.y + o.h)),
            weight = Array.from({ length: end }, (_, r) => {
                const on = outline.filter((o) => o.y <= r && r < o.y + o.h).map((o) => kindOf(o.t));
                return !on.length ? 0.3 : on.every((k) => k == "text") ? 0.35 : on.every((k) => k == "kpi") ? 2.6 : 1;
            }),
            at = (row: number) => weight.slice(0, row).reduce((a, b) => a + b, 0),
            total = at(end),
            cut = Math.min(total, 26),
            colors = $U.color.palette(palette);
        let n = 0;
        return (
            <div data-board-mini>
                {outline
                    .filter((o) => at(o.y) < cut)
                    .map((o) => {
                        const kind = kindOf(o.t),
                            color = colors[(kind == "text" || kind == "table" ? 0 : n++) % colors.length],
                            top = at(o.y),
                            height = Math.min(at(o.y + o.h), cut) - top;
                        return (
                            <span
                                data-kind={kind}
                                style={`left:${(o.x / 12) * 100}%;top:${(top / cut) * 100}%;width:${(o.w / 12) * 100}%;height:${(height / cut) * 100}%`}
                            >
                                <i>{glyph(kind, color, n)}</i>
                            </span>
                        );
                    })}
            </div>
        );
    },
};

const SkeletonBIBoards: m.Component<{ repeat?: number }> = {
    view: ({ attrs: { repeat = 8 } }) => (
        <div data-biboards-cards>
            {Array(repeat)
                .fill(0)
                .map(() => (
                    <a data-skeleton>
                        <div data-board-preview>
                            <div class="vp:size-full vp:skeleton vp:rounded-none" />
                        </div>
                        <div data-board-body>
                            <p class="vp:h-4 vp:skeleton" style={`width:${$U.random.between(40, 75)}%`}></p>
                            <p class="vp:h-3 vp:skeleton" style={`width:${$U.random.between(70, 95)}%`}></p>
                            <p class="vp:h-3 vp:skeleton" style={`width:${$U.random.between(50, 80)}%`}></p>
                        </div>
                        <div data-board-footer>
                            <p class="vp:h-3 vp:w-24 vp:skeleton"></p>
                        </div>
                    </a>
                ))}
        </div>
    ),
};

type Scope = "recent" | "mine" | "shared" | "favorites" | "certified" | "review";

const remember = {
    get: (k: string) => {
        try {
            return localStorage.getItem("vp.biboards." + k);
        } catch {
            return null;
        }
    },
    set: (k: string, v: string) => {
        try {
            localStorage.setItem("vp.biboards." + k, v);
        } catch {}
    },
};

/** "$260.9M", "77.9%", "50.7M": a headline number the way a card should show it. */
const headlineValue = (v?: number | null, format?: string) => {
    if (v == null || Number.isNaN(v)) return "–";
    const compact = (n: number) =>
        new Intl.NumberFormat("en-US", {
            notation: Math.abs(n) >= 10000 ? "compact" : "standard",
            maximumFractionDigits: 1,
        }).format(n);
    if (format == "percent") return `${(v * 100).toFixed(1)}%`;
    if (format == "percent100") return `${v.toFixed(1)}%`;
    if (format == "currency") return `$${compact(v)}`;
    return compact(v);
};

/** The board's top number with its change, coloured by whether the change is good. */
const Headline: m.Component<{ headline?: any }> = {
    view: ({ attrs: { headline: h } }) =>
        !h ? null : (
            <div data-board-headline title={h.name}>
                <span>{h.name}</span>
                <strong>{headlineValue(h.value, h.format)}</strong>
                {h.change != null && Math.abs(h.change) >= 0.0005 && (
                    <em
                        data-good={h.change > 0 == ((h.better ?? "higher") == "higher") ? "true" : "false"}
                        title={`${$L.l1286} ${h.days ?? 30} ${$L.l1287}`}
                    >
                        {h.change > 0 ? "▲" : "▼"} {Math.abs(h.change * 100).toFixed(1)}%
                    </em>
                )}
            </div>
        ),
};

/** Certified / draft and the analyst's data warnings. */
const Trust: m.Component<{ board: any }> = {
    view: ({ attrs: { board } }) => (
        <div data-board-trust>
            {board.certified ? (
                <span
                    data-certified
                    data-stale={board.certified.stale ? "true" : undefined}
                    title={[
                        board.certified.stale ? $L.l1345 : $L.l1280,
                        board.certified.by,
                        board.certified.note && `“${board.certified.note}”`,
                    ]
                        .filter(Boolean)
                        .join(" · ")}
                >
                    <i
                        class={
                            board.certified.stale
                                ? "vp:i-[tabler--rosette-discount]"
                                : "vp:i-[tabler--rosette-discount-check-filled]"
                        }
                    />
                    {board.certified.stale ? $L.l1345 : $L.l1280}
                </span>
            ) : board.certRequest ? (
                <span
                    data-requested
                    title={[board.certRequest.by, board.certRequest.note && `“${board.certRequest.note}”`]
                        .filter(Boolean)
                        .join(" · ")}
                >
                    <i class="vp:i-[tabler--send]" />
                    {$L.l1346}
                </span>
            ) : (
                <span data-draft>{$L.l1281}</span>
            )}
            {!!board.warnings?.length && (
                <span data-warn title={board.warnings.join("\n")}>
                    <i class="vp:i-[tabler--alert-triangle]" />
                    {board.warnings.length} {$L.l1282}
                </span>
            )}
            {board.products?.map((p: string) => (
                <span data-product title={p}>
                    {p}
                </span>
            ))}
        </div>
    ),
};

/** Hover preview: every tab with its headline numbers, so a reader knows what is inside before opening it. */
const BoardPeek: m.Component<{ board: any }> = {
    view: ({ attrs: { board } }) => {
        const tabs = (board.preview ?? []) as Array<{ tab: string; widgets: number; numbers: Array<any> }>;
        if (!tabs.some((t) => t.numbers?.length) && tabs.length < 2) return null;
        return (
            <div data-board-peek aria-hidden="true">
                {board.audiences?.length > 0 && (
                    <p data-peek-for>
                        {$L.l1347} {board.audiences.join(" · ")}
                    </p>
                )}
                {tabs.map((t) => (
                    <section>
                        <header>
                            <b>{t.tab || board.name}</b>
                            <small>
                                {t.widgets} {$L.l279}
                            </small>
                        </header>
                        {t.numbers.map((n: any) => (
                            <div>
                                <span>{n.name}</span>
                                <strong>{headlineValue(n.value, n.format)}</strong>
                                {n.change != null && Math.abs(n.change) >= 0.0005 && (
                                    <em
                                        data-good={
                                            n.change > 0 == ((n.better ?? "higher") == "higher") ? "true" : "false"
                                        }
                                    >
                                        {n.change > 0 ? "▲" : "▼"} {Math.abs(n.change * 100).toFixed(1)}%
                                    </em>
                                )}
                            </div>
                        ))}
                    </section>
                ))}
            </div>
        );
    },
};

const Owner: m.Component<{ owner?: any }> = {
    view: ({ attrs: { owner } }) => {
        const name: string = owner?.name || owner?.Name || "";
        return (
            <span data-board-owner title={name}>
                <i>
                    {name
                        ? name
                              .split(/\s+/)
                              .map((w) => w[0])
                              .slice(0, 2)
                              .join("")
                        : "?"}
                </i>
                <span>{name.split(/\s+/)[0]}</span>
            </span>
        );
    },
};

const Star: m.Component<{ board: any }> = {
    view: ({ attrs: { board } }) => (
        <button
            type="button"
            data-board-star={board.favorite ? "on" : "off"}
            aria-label={$L.l1288}
            title={$L.l1288}
            onclick={(e: Event) => {
                e.preventDefault();
                e.stopPropagation();
                board.favorite = !board.favorite;
                $U.http
                    .query({ method: "POST", url: $V.api.endpoints.bi.favorite, params: { id: board.id } })
                    .then((r: any) => (board.favorite = (r?.data ?? r)?.favorite ?? board.favorite))
                    .catch(() => (board.favorite = !board.favorite))
                    .finally(() => m.redraw());
            }}
        >
            <i class={board.favorite ? "vp:i-[tabler--star-filled]" : "vp:i-[tabler--star]"} />
        </button>
    ),
};

export const BIBoardsList: m.ClosureComponent = () => {
    const biboardsState = $U.http.collection<VPTypeBI.BoardLight>({
            path: $V.api.endpoints.bi.collection,
            route: $V.routes.list.bi,
            params: $V.routes.resolved.args,
        }),
        getFreshList = () => biboardsState.get({ drop: true }),
        ui = {
            scope: "recent" as Scope,
            warningsOnly: false,
            /** audience / data product chips (empty = all) */
            audience: "",
            product: "",
            view: (remember.get("view") == "list" ? "list" : "grid") as "grid" | "list",
        },
        meId = () => String(($V.user.me as any)?.id ?? ""),
        inScope = (b: any, scope: Scope) =>
            scope == "mine"
                ? String(b.owner?.id ?? "") == meId()
                : scope == "shared"
                  ? String(b.owner?.id ?? "") != meId()
                  : scope == "favorites"
                    ? !!b.favorite
                    : scope == "certified"
                      ? !!b.certified
                      : scope == "review"
                        ? !!b.certRequest || !!b.certified?.stale
                        : true,
        callbacks = {
            update: getFreshList,
            delete: getFreshList,
        },
        filterOptions = [
            {
                field: "owner",
                title: $L.l501,
                pick: {
                    store: {},
                    from: "user",
                    path: $V.api.endpoints.users.collection,
                },
                allowed: () => $U.auth.can($A.permissions.usersList, $A.scopes.users),
            },
            {
                field: "repository",
                title: $L.l042,
                from: "repository",
                pick: { store: {} },
                allowed: () => $U.auth.can($A.permissions.connectionsList, $A.scopes.connections),
            },
            {
                field: "product",
                title: $L.l006,
                pick: {
                    store: {},
                    from: "product",
                    path: $V.api.endpoints.products.collection,
                },
                allowed: () => $U.auth.can($A.permissions.productsList, $A.scopes.products),
            },
            {
                field: "query",
                title: $L.l149,
                pick: {
                    store: {},
                    from: "query",
                    path: $V.api.endpoints.explorer.collection,
                },
                allowed: () => $U.auth.can($A.permissions.queriesList, $A.scopes.explorer),
            },
        ];
    getFreshList();
    let thumbnails = false,
        // the boards as last listed without a search: a search narrows the list on the server, and "Update all
        // thumbnails" is about every board (it vanished when a search matched nothing)
        unsearched: Array<any> = [];
    const editable = () =>
        (biboardsState.params?.search ? unsearched : (unsearched = biboardsState.data ?? []))
            .filter((b: any) => $U.auth.can($A.permissions.biBoardUpdate, $A.scopes.bi, b))
            .map((b: any) => ({
                id: String(b.id),
                name: String(b.name ?? b.id),
                // a picture that would never be shown isn't worth capturing (the window says why)
                skip: b.pictureSafe === false ? (b.pictureWhy == "unknown" ? $L.l6301 : $L.l6300) : undefined,
            }));
    return {
        view: () => {
            const selections = biboardsState.selection?.get(),
                canBulkDelete = !$U.auth.can($A.permissions.biBoardBulkDelete, $A.scopes.bi);
            return m(
                PageWrapper,
                { className: "BIBoardsList" },
                <section class="vp:sh-container-lg" data-scroll-content>
                    {/** Page Header */}
                    <div class="vp:sh-page-header" oncreate={$U.dom.centerPageHeader}>
                        {/** Title */}
                        <b data-pageheader-title>
                            <i class={$A.icons.ui.chartDT} />
                            {$L.l008}
                            {biboardsState.touched && <small data-count>{biboardsState.data?.length ?? 0}</small>}
                        </b>
                        {/** Tools (finding a board lives with the list below; the AI bar is for building one) */}
                        <div data-pageheader-tools>
                            {/** Select All */}
                            {canBulkDelete && m(ListSelect, { state: biboardsState })}
                            {/** Delete, Filter & Sort */}
                            <div class="vp:join vp:opacity-80">
                                {/** Delete */}
                                {canBulkDelete &&
                                    m(FloatingPopper, {
                                        options: { mode: "tooltip" },
                                        anchor: (
                                            <button
                                                class="vp:join-item vp:btn vp:btn-square vp:btn-error"
                                                disabled={!selections?.any}
                                                onclick={() =>
                                                    $U.dialog.open(ListDelete, {
                                                        title: $L.l277,
                                                        field: "boards",
                                                        from: "biboard",
                                                        callback: callbacks.delete,
                                                        path: $V.api.endpoints.bi.collection,
                                                        entities: selections?.list,
                                                    })
                                                }
                                            >
                                                <i class={$A.icons.ui.delete} />
                                            </button>
                                        ),
                                        content: $L.l117,
                                    })}
                                {/** Filter */}
                                {m(ListFilter, { state: biboardsState, options: filterOptions })}
                                {/** Sort */}
                                {m(ListSort, {
                                    state: biboardsState,
                                    options: [
                                        { value: "name", title: $L.l064 }, //Name
                                        { value: "refreshed", title: $L.l554 }, //refresh
                                        { value: "widgets", title: $L.l279 }, //Widgets
                                        { value: "created", title: $L.l089 }, //Created
                                        { value: "status", title: $L.l040 }, //Status
                                    ],
                                })}
                            </div>
                            {/** Update all thumbnails (the boards this person may edit) */}
                            {editable().length > 0 &&
                                m(FloatingPopper, {
                                    options: { mode: "tooltip" },
                                    anchor: (
                                        <button
                                            class="vp:btn vp:btn-square vp:opacity-80"
                                            data-update-thumbnails
                                            aria-label={$L.l5992}
                                            onclick={() => (thumbnails = true)}
                                        >
                                            <i class="vp:i-[hugeicons--image-02]" />
                                        </button>
                                    ),
                                    content: $L.l5992,
                                })}
                            {/** Add */}
                            {$U.auth.can($A.permissions.biBoardCreate, $A.scopes.bi) && (
                                <button
                                    class="vp:btn vp:btn-primary"
                                    onclick={() => $U.dialog.open(BIBoardUpsert, { callback: callbacks.update })}
                                >
                                    <i class={$A.icons.ui.plus} />
                                    {$L.l1377}
                                </button>
                            )}
                        </div>
                    </div>
                    {/** Built-in dashboards, pinned above the boards */}
                    {$U.auth.can("read", "work") && (
                        <nav data-builtin aria-label="Pinned dashboards" class="vp:mb-3 vp:flex vp:flex-wrap vp:gap-2">
                            {m(
                                m.route.Link,
                                { href: $V.routes.list.agentwork, class: "vp:btn vp:btn-sm", "data-builtin-board": "agent-work" },
                                <>
                                    <i class="vp:i-[solar--pin-bold]" aria-hidden="true" />
                                    Agent work
                                    <small class="vp:opacity-70">Built-in dashboard</small>
                                </>,
                            )}
                        </nav>
                    )}
                    {/** Recently viewed */}
                    {(() => {
                        const recent = (biboardsState.data ?? [])
                            .filter((b: any) => b.viewed)
                            .sort((a: any, b: any) => String(b.viewed).localeCompare(String(a.viewed)))
                            .slice(0, 4);
                        return (
                            !!recent.length && (
                                <section data-recent>
                                    <b>{$L.l1300}</b>
                                    <div>
                                        {recent.map((board: any) =>
                                            m(
                                                m.route.Link,
                                                {
                                                    href: $V.routes.list.biboard,
                                                    params: { id: board.id },
                                                    title: board.name,
                                                },
                                                <>
                                                    <span data-board-thumb>
                                                        {board.outline?.length ? (
                                                            m(BIBoardMiniature, {
                                                                outline: board.outline,
                                                                palette: board.palette,
                                                            })
                                                        ) : (
                                                            <i data-board-empty class={$A.icons.ui.chartDT} />
                                                        )}
                                                    </span>
                                                    <span>
                                                        <strong>{board.name}</strong>
                                                        <small>{$U.date.humanized(board.viewed)}</small>
                                                    </span>
                                                </>,
                                            ),
                                        )}
                                    </div>
                                </section>
                            )
                        );
                    })()}
                    {/** Scopes, chips and view toggle */}
                    {/* kept while searching, so a search with no match can be cleared */}
                    {biboardsState.touched && (!!biboardsState.data?.length || !!biboardsState.params?.search) && (
                        <div data-board-scopes>
                            <div role="tablist">
                                {(["recent", "mine", "shared", "favorites", "certified", "review"] as Array<Scope>)
                                    // "Needs review" only when something does (or it is the open tab)
                                    .filter(
                                        (sc) =>
                                            sc != "review" ||
                                            ui.scope == sc ||
                                            biboardsState.data!.some((b) => inScope(b, sc)),
                                    )
                                    .map((sc) => (
                                        <button
                                            type="button"
                                            role="tab"
                                            aria-selected={ui.scope == sc ? "true" : "false"}
                                            onclick={() => (ui.scope = sc)}
                                        >
                                            {
                                                {
                                                    recent: $L.l1272,
                                                    mine: $L.l1273,
                                                    shared: $L.l1274,
                                                    favorites: $L.l1275,
                                                    certified: $L.l1280,
                                                    review: $L.l1344,
                                                }[sc]
                                            }
                                            <small>{biboardsState.data!.filter((b) => inScope(b, sc)).length}</small>
                                        </button>
                                    ))}
                            </div>
                            {/** Find a board: filters the list, next to the list's other filters */}
                            {m(ListSearch, {
                                state: biboardsState,
                                placeholder: $L.l1376,
                                className: "vp:input-sm",
                            })}
                            <button
                                type="button"
                                data-chip
                                aria-pressed={ui.warningsOnly ? "true" : "false"}
                                onclick={() => (ui.warningsOnly = !ui.warningsOnly)}
                            >
                                <i class="vp:i-[tabler--alert-triangle]" />
                                {$L.l1283}
                            </button>
                            <div data-view-toggle class="vp:join">
                                {(["grid", "list"] as const).map((v) => (
                                    <button
                                        type="button"
                                        class="vp:join-item vp:btn vp:btn-sm"
                                        aria-pressed={ui.view == v ? "true" : "false"}
                                        title={v == "grid" ? $L.l1284 : $L.l1285}
                                        onclick={() => {
                                            ui.view = v;
                                            remember.set("view", v);
                                        }}
                                    >
                                        <i class={v == "grid" ? "vp:i-[tabler--layout-grid]" : "vp:i-[tabler--list]"} />
                                        <span data-view-label>{v == "grid" ? $L.l4029 : $L.l4030}</span>
                                    </button>
                                ))}
                            </div>
                        </div>
                    )}
                    {/** Audience and data product chips: who a board is for, what it is built on */}
                    {biboardsState.touched &&
                        (() => {
                            const all = biboardsState.data ?? [],
                                count = (pick: (b: any) => Array<string> | undefined) => {
                                    const n = new Map<string, number>();
                                    all.forEach((b: any) =>
                                        (pick(b) ?? []).forEach((v) => n.set(v, (n.get(v) ?? 0) + 1)),
                                    );
                                    return [...n.entries()].sort((a, b) => b[1] - a[1]);
                                },
                                audiences = count((b) => b.audiences),
                                products = count((b) => b.products);
                            if (audiences.length + products.length < 2) return null;
                            const chip = (key: "audience" | "product", [v, n]: [string, number], icon: string) => (
                                <button
                                    type="button"
                                    data-chip
                                    aria-pressed={ui[key] == v ? "true" : "false"}
                                    onclick={() => (ui[key] = ui[key] == v ? "" : v)}
                                >
                                    <i class={icon} />
                                    {v}
                                    <small>{n}</small>
                                </button>
                            );
                            return (
                                <div data-board-facets>
                                    {!!audiences.length && <span data-facet-label>{$L.l1347}</span>}
                                    {audiences.map((a) => chip("audience", a, "vp:i-[tabler--users]"))}
                                    {products.length > 1 &&
                                        products.map((p) => chip("product", p, "vp:i-[tabler--database]"))}
                                </div>
                            );
                        })()}
                    {!biboardsState.touched
                        ? /** Skeleton List */
                          m(SkeletonBIBoards)
                        : !biboardsState.data?.length
                          ? /** No Data (a search with no match says so; the generic "Nothing to see here" read as broken) */
                            biboardsState.params?.search
                            ? <p data-board-none>{$L.l6430.replace("%s%", String(biboardsState.params.search))}</p>
                            : m(NoData, { state: biboardsState })
                          : (() => {
                                const boards = biboardsState
                                    .data!.filter((b) => inScope(b, ui.scope))
                                    .filter((b) => !ui.warningsOnly || !!(b as any).warnings?.length)
                                    .filter((b: any) => !ui.audience || !!b.audiences?.includes(ui.audience))
                                    .filter((b: any) => !ui.product || !!b.products?.includes(ui.product))
                                    // "Find a dashboard": the server filters too; this keeps the cards honest while a
                                    // search is in flight (and against a server that ignores the term)
                                    .filter((b: any) => {
                                        const words = String(biboardsState.params?.search ?? "")
                                            .toLowerCase()
                                            .split(/\s+/)
                                            .filter(Boolean);
                                        if (!words.length) return true;
                                        const text = [b.name, b.description, ...(b.tabs ?? [])]
                                            .filter(Boolean)
                                            .join(" ")
                                            .toLowerCase();
                                        return words.every((w) => text.includes(w));
                                    })
                                    .sort((a: any, b: any) =>
                                        String(b.updated ?? b.created).localeCompare(String(a.updated ?? a.created)),
                                    );
                                const link = (board: any, content: any, extra: Record<string, any> = {}) => {
                                    const canDetailsRead = $U.auth.can(
                                        $A.permissions.biBoardDetailsRead,
                                        $A.scopes.bi,
                                        board,
                                    );
                                    return m(
                                        m.route.Link,
                                        {
                                            className: biboardsState.selection?.set.has(board.id)
                                                ? "vp:sh-selected-item"
                                                : undefined,
                                            href: canDetailsRead ? $V.routes.list.biboard : "",
                                            params: canDetailsRead ? { id: board.id } : {},
                                            "data-no-details": !canDetailsRead,
                                            title: board.note || board.name,
                                            ...extra,
                                        },
                                        content,
                                    );
                                };
                                // the layout sketch by default; the stored picture only when the server says this viewer
                                // may see it (picture-safe data, fresh picture); one theme's picture serves both
                                const preview = (board: any) => {
                                    const shot =
                                        board.thumbnail == "picture" &&
                                        ($V.storage.theme_dark
                                            ? board.images?.dark || board.images?.light
                                            : board.images?.light || board.images?.dark);
                                    return shot ? (
                                        <div data-board-shot style={`background-image:url(${shot})`} />
                                    ) : board.outline?.length ? (
                                        m(BIBoardMiniature, { outline: board.outline, palette: board.palette })
                                    ) : (
                                        <i data-board-empty class={$A.icons.ui.chartDT} />
                                    );
                                };
                                const menu = (board: any) => (
                                    <div data-board-actions onclick={(e: Event) => e.preventDefault()}>
                                        {m(BIBoardOptions, {
                                            entity: board,
                                            omit: ["view", "refresh", "image", "print"],
                                            propagate: false,
                                            callbacks,
                                        })}
                                    </div>
                                );
                                if (!boards.length) return <p data-board-none>{$L.l1294}</p>;
                                return ui.view == "list" ? (
                                    /** List: what Databricks shows, with a miniature and the live headline */
                                    <div data-biboards-list>
                                        <div data-row-head>
                                            <span>{$L.l064}</span>
                                            <span>{$L.l1289}</span>
                                            <span>{$L.l1292}</span>
                                            <span>{$L.l1290}</span>
                                            <span>{$L.l1291}</span>
                                            <span />
                                        </div>
                                        {boards.map((board: any) =>
                                            link(
                                                board,
                                                <>
                                                    <span data-cell-name>
                                                        <i data-board-icon class={$A.icons.ui.chartDT} />
                                                        <b>{board.name}</b>
                                                        <small>
                                                            {(board.tabs?.length || 1) > 1 &&
                                                                `${board.tabs.length} ${$L.l1271} · `}
                                                            {board.counts?.widgets || 0} {$L.l279}
                                                        </small>
                                                    </span>
                                                    <span>{m(Headline, { headline: board.headline })}</span>
                                                    <span>{m(Trust, { board })}</span>
                                                    <span>{m(Owner, { owner: board.owner })}</span>
                                                    <span data-when>
                                                        {$U.date.humanized(board.updated || board.created)}
                                                    </span>
                                                    <span data-cell-tools>
                                                        {m(Star, { board })}
                                                        {menu(board)}
                                                        {canBulkDelete &&
                                                            m(ListSelect, { state: biboardsState, item: board })}
                                                    </span>
                                                </>,
                                                { "data-row": "" },
                                            ),
                                        )}
                                    </div>
                                ) : (
                                    /** Grid: what Figma shows, plus the live headline and whether to trust it */
                                    <div data-biboards-cards>
                                        {boards.map((board: any) =>
                                            link(
                                                board,
                                                <>
                                                    <div data-board-preview>
                                                        {preview(board)}
                                                        {m(BoardPeek, { board })}
                                                        {menu(board)}
                                                    </div>
                                                    <div data-board-body>
                                                        <b>{board.name}</b>
                                                        {m(Headline, { headline: board.headline })}
                                                        {m(Trust, { board })}
                                                    </div>
                                                    <div data-board-footer>
                                                        {m(Owner, { owner: board.owner })}
                                                        <span data-when>
                                                            {(board.tabs?.length || 1) > 1 &&
                                                                `${board.tabs.length} ${$L.l1271} · `}
                                                            {$U.date.humanized(board.updated || board.created)}
                                                        </span>
                                                        {m(Star, { board })}
                                                        {canBulkDelete &&
                                                            m(ListSelect, { state: biboardsState, item: board })}
                                                    </div>
                                                </>,
                                            ),
                                        )}
                                    </div>
                                );
                            })()}
                    {/** Page Footer */}
                    {m(ListPaginate, { state: biboardsState })}
                    {thumbnails &&
                        m(ThumbnailsRefresh, {
                            boards: editable(),
                            onclose: (changed: number) => ((thumbnails = false), changed && getFreshList()),
                        })}
                </section>,
            );
        },
    };
};
