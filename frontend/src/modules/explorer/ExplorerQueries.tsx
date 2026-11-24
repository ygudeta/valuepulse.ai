import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";

interface ExplorerQueries {
    /** queries open as tabs, and the one on screen */
    open: Set<string>;
    active?: string;
    onOpen: (query: VPTypeExplorer.Query) => void;
    /** bumped when a query is saved, renamed or deleted: the list is read again */
    version?: number;
}

const COLLAPSED_KEY = "vp.explorer.queryGroups";

/**
 * Saved queries, as Snowflake's Workspaces and Databricks' Queries list them: search, Pinned first, then one group per
 * source (Snowflake, Databricks, …). Opening a query opens its tab, or switches to it when it is open already.
 */
export const ExplorerQueries: m.ClosureComponent<ExplorerQueries> = () => {
    let list: Array<VPTypeExplorer.Query> = [],
        loading = true,
        search = "",
        timer = 0,
        seen = -1,
        collapsed = new Set<string>();
    try {
        collapsed = new Set(JSON.parse(localStorage.getItem(COLLAPSED_KEY) ?? "[]"));
    } catch {
        /* every group open */
    }
    const load = async () => {
        loading = true;
        m.redraw();
        try {
            const params = new URLSearchParams({ limit: "200", sort: "created", order: "descending" });
            search.trim() && params.set("search", search.trim());
            const res: any = await $U.http.query({
                url: `${$V.api.endpoints.explorer.collection}?${params}`,
                background: true,
            } as any);
            list = res?.data ?? res ?? [];
        } catch {
            /* the list stays as it was */
        } finally {
            loading = false;
            m.redraw();
        }
    };
    const toggle = (group: string) => {
        collapsed.has(group) ? collapsed.delete(group) : collapsed.add(group);
        try {
            localStorage.setItem(COLLAPSED_KEY, JSON.stringify([...collapsed]));
        } catch {
            /* still toggles */
        }
    };
    /** a query's source in a word: the platform (Snowflake), or "Data products" */
    const sourceOf = (q: VPTypeExplorer.Query) => {
        const e: any = q.source?.entity;
        if (q.source?.from == "product") return { key: "product", label: $L.l1781, image: "" };
        const p = e?.platform ?? e?.repository?.platform;
        return { key: p?.key || "other", label: p?.label || $L.l3161, image: p?.image || "" };
    };
    return {
        onbeforeupdate: ({ attrs }) => {
            if ((attrs.version ?? 0) != seen) ((seen = attrs.version ?? 0), load());
        },
        oninit: ({ attrs }) => {
            seen = attrs.version ?? 0;
            load();
        },
        view: ({ attrs: { open, active, onOpen } }) => {
            const q = search.trim().toLowerCase();
            const shown = list.filter(
                (x) => !q || x.name?.toLowerCase().includes(q) || x.input?.toLowerCase().includes(q),
            );
            const groups = new Map<string, { label: string; image: string; items: Array<VPTypeExplorer.Query> }>();
            // one group per source (Snowflake, Databricks, …); pinned queries first in theirs, marked with a pin
            for (const x of [...shown].sort((a, b) => Number(!!b.pinned) - Number(!!a.pinned))) {
                const s = sourceOf(x);
                groups.has(s.key) || groups.set(s.key, { label: s.label, image: s.image, items: [] });
                groups.get(s.key)!.items.push(x);
            }
            return (
                <div data-explorer-queries>
                    <label data-queries-search>
                        <i class={$A.icons.ui.searchLens} />
                        <input
                            type="search"
                            placeholder={$L.l3162}
                            value={search}
                            oninput={(e: Event) => {
                                search = (e.target as HTMLInputElement).value;
                                clearTimeout(timer);
                                timer = window.setTimeout(load, 300);
                            }}
                        />
                    </label>
                    {loading && !list.length ? (
                        <p data-queries-empty>{$L.l135}</p>
                    ) : !shown.length ? (
                        <p data-queries-empty>{search ? $L.l3163 : $L.l3164}</p>
                    ) : (
                        [...groups.entries()].map(([key, g]) => {
                            const isOpen = !collapsed.has(key) || !!q;
                            return (
                                <section key={key} data-queries-group>
                                    <button type="button" data-group-head onclick={() => toggle(key)}>
                                        <i class={isOpen ? $A.icons.ui.chevronDown : $A.icons.ui.chevronRight} />
                                        {key == "pinned" ? (
                                            <i class={$A.icons.ui.pin} />
                                        ) : g.image ? (
                                            <img src={g.image} alt="" />
                                        ) : (
                                            <i class={key == "product" ? $A.icons.ui.block : $A.icons.ui.databaseDT} />
                                        )}
                                        <span>{g.label}</span>
                                        <small>{g.items.length}</small>
                                    </button>
                                    {isOpen && (
                                        <ul>
                                            {g.items.map((x) => (
                                                <li key={x.id}>
                                                    <button
                                                        type="button"
                                                        data-query-item
                                                        data-active={x.id == active}
                                                        data-open={open.has(String(x.id))}
                                                        title={x.note || x.name}
                                                        onclick={() => onOpen(x)}
                                                    >
                                                        <i class="vp:i-[solar--code-file-linear]" />
                                                        <span>{x.name}</span>
                                                        {x.pinned && <i data-pinned class={$A.icons.ui.pin} />}
                                                        {open.has(String(x.id)) && <em title={$L.l3165} />}
                                                    </button>
                                                </li>
                                            ))}
                                        </ul>
                                    )}
                                </section>
                            );
                        })
                    )}
                </div>
            );
        },
    };
};
