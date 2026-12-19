import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { filterKind } from "./BIWidgetsFilter";

/**
 * Personal saved views of a board and shareable links (A41). A view is the page, the filter values and the drill
 * level, under a name; it belongs to its creator. A link carries the same state and nothing else, so it always opens
 * with the reader's own access.
 */

export type BoardState = {
    page?: string;
    /** filter id -> list of option ids, or { min, max } for a range */
    filters?: Record<string, any>;
    /** the drill address ("widget.encoded;widget.encoded"), as in the board's ?drill= */
    drill?: string;
};

export type SavedView = { id: string; name: string; isDefault: boolean; state: BoardState };

const base = (board: { id?: string }) => `/bi/${encodeURIComponent(String(board.id))}`;
const data = (r: any) => r?.data ?? r;

export const viewsApi = {
    list: (board: { id?: string }): Promise<Array<SavedView>> =>
        $U.http
            .query<any>({ url: `${base(board)}/views`, background: true } as any)
            .then((r) => (data(r)?.views ?? []) as Array<SavedView>),
    save: (board: { id?: string }, body: { name: string; isDefault?: boolean; state: BoardState }): Promise<SavedView> =>
        $U.http.query<any>({ url: `${base(board)}/views`, method: "POST", body, background: true } as any).then(data),
    update: (board: { id?: string }, id: string, body: { name?: string; isDefault?: boolean }): Promise<SavedView> =>
        $U.http.query<any>({ url: `${base(board)}/views/${id}`, method: "PUT", body, background: true } as any).then(data),
    usage: (board: { id?: string }, id: string): Promise<{ subscriptions: Array<{ name: string }>; alerts: Array<{ name: string }> }> =>
        $U.http.query<any>({ url: `${base(board)}/views/${id}/usage`, background: true } as any).then(data),
    remove: (board: { id?: string }, id: string) =>
        $U.http.query<any>({ url: `${base(board)}/views/${id}`, method: "DELETE", background: true } as any),
};

const messageOf = (e: any) => e?.response?.message || e?.message || $L.l104;

// ---- the state in the address ----

const encode = (v: unknown) => btoa(unescape(encodeURIComponent(JSON.stringify(v))));
const decode = (s: string) => JSON.parse(decodeURIComponent(escape(atob(s))));

const hasValue = (v: any) =>
    Array.isArray(v) ? v.length > 0 : v && typeof v == "object" ? v.min != null && v.min !== "" || v.max != null && v.max !== "" : false;

/** Only the filters with a value, copied (never the live payload). */
export const activeFilters = (payload: Record<string, any>) => {
    const out: Record<string, any> = {};
    Object.entries(payload).forEach(([id, v]) => hasValue(v) && (out[id] = JSON.parse(JSON.stringify(v))));
    return out;
};

/** The board's own address with this state and nothing else: no view id, no token, no user data. */
export const stateLink = (state: BoardState) => {
    const u = new URL(location.href);
    ["page", "f", "drill"].forEach((k) => u.searchParams.delete(k));
    state.page && u.searchParams.set("page", state.page);
    state.filters && Object.keys(state.filters).length && u.searchParams.set("f", encode(state.filters));
    state.drill && u.searchParams.set("drill", state.drill);
    return u.toString();
};

/** The state a link opened with (empty when it carries none). */
export const readLinkState = (): { state: BoardState; any: boolean } => {
    const state: BoardState = {};
    try {
        const p = new URL(location.href).searchParams;
        if (p.get("page")) state.page = p.get("page")!;
        if (p.get("drill")) state.drill = p.get("drill")!;
        if (p.get("f")) state.filters = decode(p.get("f")!);
    } catch {
        /* a damaged link opens the board as it is */
    }
    return { state, any: !!(state.page || state.drill || state.filters) };
};

/** Takes the filter bits out of the address once they are applied (the board keeps its own state from then on). */
export const dropLinkFilters = () => {
    try {
        const u = new URL(location.href);
        u.searchParams.delete("f");
        history.replaceState(history.state, "", u);
    } catch {}
};

/**
 * Checks a view or link against the board as it is now: a chart that was removed, a filter that is gone or a filter
 * value that no longer exists is dropped and named; the rest is kept.
 */
export const checkState = (board: VPTypeBI.BoardFull, state: BoardState): { state: BoardState; ignored: Array<string> } => {
    const ignored: Array<string> = [],
        out: BoardState = {};
    if (state.page) {
        if ((board.pages ?? []).some((p) => p.id == state.page)) out.page = state.page;
        else ignored.push($L.l14424);
    }
    const filters: Record<string, any> = {};
    Object.entries(state.filters ?? {}).forEach(([id, value]) => {
        const f = (board.filters ?? []).find((x) => x.id == id) as any;
        if (!f) return ignored.push($L.l14423.replace("%name%", id));
        if (filterKind(f) == "list" && Array.isArray(value) && f.options?.length) {
            const ids = new Set(f.options.map((o: any) => String(o.id))),
                kept = value.filter((v) => ids.has(String(v)));
            value
                .filter((v) => !ids.has(String(v)))
                .forEach((v) => ignored.push($L.l14425.replace("%name%", f.label ?? id).replace("%value%", String(v))));
            kept.length && (filters[id] = kept);
        } else filters[id] = value;
    });
    if (Object.keys(filters).length) out.filters = filters;
    if (state.drill) {
        const ids = new Set((board.widgets ?? []).map((w) => String(w.id))),
            parts = state.drill.split(";").filter(Boolean),
            kept = parts.filter((p) => ids.has(p.split(".")[0]!));
        parts.length > kept.length && ignored.push($L.l14422);
        if (kept.length) out.drill = kept.join(";");
    }
    return { state: out, ignored };
};

// ---- the Views menu ----

type Mode = { kind: "list" } | { kind: "save" } | { kind: "rename"; id: string } | { kind: "delete"; id: string; used: Array<string> };

/**
 * "Views" in the board header: the person's own views (apply, make default, rename, delete), Save view…, Copy link and
 * Reset to board default. A disclosure button with a plain list inside: Tab, Enter, Space and Escape do everything.
 */
export const BIViewsMenu: m.ClosureComponent<{
    board: VPTypeBI.BoardFull;
    views: Array<SavedView>;
    applied: SavedView | null;
    getState: () => BoardState;
    onApply: (v: SavedView) => void;
    onReset: () => void;
    /** the list changed: reload it (the saved view, when one was just made, is applied as the current one) */
    onChanged: (saved?: SavedView) => void;
}> = () => {
    let open = false,
        mode: Mode = { kind: "list" },
        name = "",
        asDefault = false,
        error = "",
        copied = false,
        busy = false,
        trigger: HTMLElement | null = null,
        panel: HTMLElement | null = null;
    const close = (refocus = true) => {
            open = false;
            mode = { kind: "list" };
            error = "";
            document.removeEventListener("click", outside, true);
            refocus && trigger?.focus();
            m.redraw();
        },
        outside = (e: Event) => {
            if (panel && !panel.contains(e.target as Node) && !trigger?.contains(e.target as Node)) close(false);
        },
        toggle = () => {
            if (open) return close();
            open = true;
            document.addEventListener("click", outside, true);
        },
        focusFirst = (dom: Element) => (dom.querySelector("input, button") as HTMLElement | null)?.focus(),
        run = async (job: () => Promise<unknown>) => {
            busy = true;
            error = "";
            m.redraw();
            try {
                await job();
            } catch (e) {
                error = messageOf(e);
            } finally {
                busy = false;
                m.redraw();
            }
        };
    return {
        onremove: () => document.removeEventListener("click", outside, true),
        view: ({ attrs }) => {
            const { board, views, applied } = attrs,
                menuId = `views-${board.id}`,
                saveForm = (title: string, onSubmit: () => void, withDefault: boolean) => (
                    <form
                        data-views-form
                        aria-label={title}
                        class="vp:flex vp:flex-col vp:gap-2 vp:p-2"
                        onsubmit={(e: Event) => (e.preventDefault(), onSubmit())}
                        oncreate={({ dom }) => (dom.querySelector("input") as HTMLElement | null)?.focus()}
                    >
                        <label class="vp:flex vp:flex-col vp:gap-1 vp:text-sm">
                            <span>{$L.l14408}</span>
                            <input
                                class="vp:input vp:input-sm"
                                data-view-name-input
                                maxlength={60}
                                required
                                value={name}
                                oninput={(e: InputEvent) => (name = (e.target as HTMLInputElement).value)}
                            />
                        </label>
                        {withDefault && (
                            <label class="vp:flex vp:items-center vp:gap-2 vp:text-sm">
                                <input
                                    type="checkbox"
                                    class="vp:checkbox vp:checkbox-sm"
                                    checked={asDefault}
                                    onchange={(e: Event) => (asDefault = (e.target as HTMLInputElement).checked)}
                                />
                                {$L.l14409}
                            </label>
                        )}
                        {error && (
                            <p role="alert" data-views-error class="vp:text-error vp:text-sm">
                                {error}
                            </p>
                        )}
                        <div class="vp:flex vp:justify-end vp:gap-2">
                            <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={() => ((mode = { kind: "list" }), (error = ""))}>
                                {$L.l080}
                            </button>
                            <button type="submit" class="vp:btn vp:btn-sm vp:btn-primary" disabled={busy || !name.trim()}>
                                {$L.l14410}
                            </button>
                        </div>
                    </form>
                );
            return (
                <div
                    class="vp:relative"
                    data-views
                    onkeydown={(e: KeyboardEvent) => {
                        if (e.key == "Escape" && open) {
                            e.preventDefault();
                            e.stopPropagation();
                            // Escape steps back (form -> list -> closed)
                            if (mode.kind != "list") ((mode = { kind: "list" }), (error = ""), m.redraw());
                            else close();
                        }
                    }}
                >
                    <button
                        type="button"
                        class="vp:btn vp:btn-ghost vp:btn-xs"
                        data-views-trigger
                        aria-haspopup="true"
                        aria-expanded={String(open)}
                        aria-controls={menuId}
                        oncreate={({ dom }) => (trigger = dom as HTMLElement)}
                        onclick={toggle}
                    >
                        <i class="vp:i-[solar--bookmark-linear]" aria-hidden="true" />
                        {$L.l14400}
                        {applied && <small data-view-applied>· {applied.name}</small>}
                    </button>
                    {open && (
                        <div
                            id={menuId}
                            data-views-panel
                            role="region"
                            aria-label={$L.l14400}
                            // small screens: the panel spans the viewport under the button instead of hanging off its edge
                            style={
                                window.innerWidth < 900 && trigger
                                    ? `position:fixed;left:1rem;right:1rem;top:${trigger.getBoundingClientRect().bottom + 4}px;width:auto;max-width:none`
                                    : undefined
                            }
                            class="vp:absolute vp:right-0 vp:top-full vp:z-50 vp:mt-1 vp:w-80 vp:max-w-[calc(100vw-2rem)] vp:rounded-lg vp:border vp:border-base-300 vp:bg-base-100 vp:p-1 vp:shadow-lg"
                            oncreate={({ dom }) => ((panel = dom as HTMLElement), focusFirst(dom))}
                            onremove={() => (panel = null)}
                        >
                            {mode.kind == "save" ? (
                                saveForm(
                                    $L.l14401,
                                    () =>
                                        run(async () => {
                                            const saved = await viewsApi.save(board, { name, isDefault: asDefault, state: attrs.getState() });
                                            $U.toast.open({ type: "success", message: $L.l14411 });
                                            close();
                                            attrs.onChanged(saved);
                                        }),
                                    true,
                                )
                            ) : mode.kind == "rename" ? (
                                saveForm(
                                    $L.l14404,
                                    () => {
                                        const id = (mode as { id: string }).id;
                                        run(async () => {
                                            await viewsApi.update(board, id, { name });
                                            $U.toast.open({ type: "success", message: $L.l14412 });
                                            mode = { kind: "list" };
                                            attrs.onChanged();
                                        });
                                    },
                                    false,
                                )
                            ) : mode.kind == "delete" ? (
                                <div data-views-confirm class="vp:flex vp:flex-col vp:gap-2 vp:p-2" role="alertdialog" aria-label={$L.l14416} oncreate={({ dom }) => focusFirst(dom)}>
                                    <p class="vp:text-sm">{$L.l14413.replace("%name%", views.find((v) => v.id == (mode as any).id)?.name ?? "")}</p>
                                    {mode.used.length > 0 && <p class="vp:text-sm">{$L.l14414.replace("%list%", mode.used.join(", "))}</p>}
                                    {error && (
                                        <p role="alert" class="vp:text-error vp:text-sm">
                                            {error}
                                        </p>
                                    )}
                                    <div class="vp:flex vp:justify-end vp:gap-2">
                                        <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={() => (mode = { kind: "list" })}>
                                            {$L.l080}
                                        </button>
                                        <button
                                            type="button"
                                            class="vp:btn vp:btn-sm vp:btn-error"
                                            data-views-confirm-delete
                                            disabled={busy}
                                            onclick={() => {
                                                const id = (mode as { id: string }).id;
                                                run(async () => {
                                                    await viewsApi.remove(board, id);
                                                    $U.toast.open({ type: "success", message: $L.l14415 });
                                                    mode = { kind: "list" };
                                                    attrs.onChanged();
                                                });
                                            }}
                                        >
                                            {$L.l14416}
                                        </button>
                                    </div>
                                </div>
                            ) : (
                                [
                                    views.length == 0 ? (
                                        <p class="vp:p-2 vp:text-sm vp:text-ash" data-views-empty>
                                            {$L.l14417}
                                        </p>
                                    ) : (
                                        <ul class="vp:flex vp:flex-col" data-views-list>
                                            {views.map((v) => (
                                                <li class="vp:flex vp:items-center vp:gap-1 vp:py-0.5" data-view={v.name} key={v.id}>
                                                    <button
                                                        type="button"
                                                        class="vp:btn vp:btn-ghost vp:btn-sm vp:flex-1 vp:justify-start vp:truncate"
                                                        aria-current={applied?.id == v.id ? "true" : undefined}
                                                        data-view-apply
                                                        onclick={() => (attrs.onApply(v), close())}
                                                    >
                                                        {v.name}
                                                        {v.isDefault && <small data-view-default>({$L.l14407})</small>}
                                                    </button>
                                                    {!v.isDefault && (
                                                        <button
                                                            type="button"
                                                            class="vp:btn vp:btn-ghost vp:btn-xs"
                                                            data-view-make-default
                                                            aria-label={`${$L.l14406}: ${v.name}`}
                                                            title={$L.l14406}
                                                            disabled={busy}
                                                            onclick={() =>
                                                                run(async () => {
                                                                    await viewsApi.update(board, v.id, { isDefault: true });
                                                                    attrs.onChanged();
                                                                })
                                                            }
                                                        >
                                                            <i class="vp:i-[solar--star-linear]" aria-hidden="true" />
                                                        </button>
                                                    )}
                                                    <button
                                                        type="button"
                                                        class="vp:btn vp:btn-ghost vp:btn-xs"
                                                        data-view-rename
                                                        aria-label={`${$L.l14404}: ${v.name}`}
                                                        title={$L.l14404}
                                                        onclick={() => ((name = v.name), (error = ""), (mode = { kind: "rename", id: v.id }))}
                                                    >
                                                        <i class="vp:i-[solar--pen-linear]" aria-hidden="true" />
                                                    </button>
                                                    <button
                                                        type="button"
                                                        class="vp:btn vp:btn-ghost vp:btn-xs vp:text-error"
                                                        data-view-delete
                                                        aria-label={`${$L.l14405}: ${v.name}`}
                                                        title={$L.l14405}
                                                        onclick={() =>
                                                            run(async () => {
                                                                const u = await viewsApi.usage(board, v.id);
                                                                mode = {
                                                                    kind: "delete",
                                                                    id: v.id,
                                                                    used: [...u.subscriptions.map((s) => s.name), ...u.alerts.map((a) => a.name)],
                                                                };
                                                            })
                                                        }
                                                    >
                                                        <i class="vp:i-[solar--trash-bin-minimalistic-linear]" aria-hidden="true" />
                                                    </button>
                                                </li>
                                            ))}
                                        </ul>
                                    ),
                                    error && (
                                        <p role="alert" class="vp:p-2 vp:text-error vp:text-sm">
                                            {error}
                                        </p>
                                    ),
                                    <div class="vp:flex vp:flex-col vp:gap-0.5 vp:border-t vp:border-base-300 vp:pt-1">
                                        <button
                                            type="button"
                                            class="vp:btn vp:btn-ghost vp:btn-sm vp:justify-start"
                                            data-views-save
                                            onclick={() => ((name = ""), (asDefault = false), (error = ""), (mode = { kind: "save" }))}
                                        >
                                            <i class="vp:i-[hugeicons--add-01]" aria-hidden="true" />
                                            {$L.l14401}
                                        </button>
                                        <button
                                            type="button"
                                            class="vp:btn vp:btn-ghost vp:btn-sm vp:justify-start"
                                            data-views-copy
                                            onclick={async () => {
                                                const link = stateLink(attrs.getState());
                                                try {
                                                    await navigator.clipboard.writeText(link);
                                                } catch {
                                                    /* no clipboard permission: the notice still says what the link is */
                                                }
                                                copied = true;
                                                m.redraw();
                                            }}
                                        >
                                            <i class="vp:i-[solar--link-linear]" aria-hidden="true" />
                                            {$L.l14402}
                                        </button>
                                        <small class="vp:px-2 vp:text-ash" data-views-link-note>
                                            {$L.l14418}
                                        </small>
                                        <span role="status" data-views-copied class={copied ? "vp:px-2 vp:text-sm" : "vp:sr-only"}>
                                            {copied ? $L.l14419 : ""}
                                        </span>
                                        <button
                                            type="button"
                                            class="vp:btn vp:btn-ghost vp:btn-sm vp:justify-start"
                                            data-views-reset
                                            onclick={() => (attrs.onReset(), close())}
                                        >
                                            <i class="vp:i-[solar--restart-linear]" aria-hidden="true" />
                                            {$L.l14403}
                                        </button>
                                    </div>,
                                ]
                            )}
                        </div>
                    )}
                </div>
            );
        },
    };
};

/** "Some of this was ignored": a status message with a Dismiss button, shown above the filters. */
export const ViewsNotice: m.Component<{ items: Array<string>; onDismiss: () => void }> = {
    view: ({ attrs: { items, onDismiss } }) => (
        <div role="status" data-views-notice-wrap>
            {items.length > 0 && (
                <div
                    data-views-notice
                    class="vp:mb-2 vp:flex vp:items-start vp:gap-2 vp:rounded-lg vp:border vp:border-warning vp:bg-warning/10 vp:p-2 vp:text-sm"
                >
                    <i class="vp:i-[solar--info-circle-linear] vp:mt-0.5" aria-hidden="true" />
                    <span class="vp:flex-1">{$L.l14420.replace("%list%", items.join("; "))}</span>
                    <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs" data-views-notice-dismiss onclick={onDismiss}>
                        {$L.l14421}
                    </button>
                </div>
            )}
        </div>
    ),
};
