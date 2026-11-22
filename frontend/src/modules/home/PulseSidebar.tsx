import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { ShareThread } from "@modules/home/ShareThread";

interface PulseSidebar {
    /** the thread on screen */
    active?: string | null;
    open: boolean;
    onToggle: () => void;
    onNew: () => void;
    onOpen: (thread: VPTypeAIChats.ThreadLight) => void;
    /** a thread was deleted (the open chat is closed when it was this one) */
    onDeleted?: (id: string) => void;
    /** bumped by the page when a chat is saved, to re-read the list */
    version: number;
}

type Item = VPTypeAIChats.ThreadLight & {
    updated?: string;
    created?: string;
    shared?: boolean;
    pinned?: boolean;
    owner?: { name?: string };
    /** Work threads (PulseIQ made a file): its kind and the data product it was built from (the folder) */
    work?: { kind?: string | null; productId?: string | null; product?: string | null } | null;
};

const OPEN_KEY = "vp.pulseiq.workFolders";
/** the Work folders open in the sidebar (kept per browser) */
const openFolders = (): Set<string> => {
    try {
        return new Set(JSON.parse(localStorage.getItem(OPEN_KEY) ?? "[]"));
    } catch {
        return new Set();
    }
};
const kindIcon = (k?: string | null) =>
    k == "deck"
        ? "vp:i-[solar--presentation-graph-linear]"
        : k == "workbook"
          ? "vp:i-[solar--chart-square-linear]"
          : "vp:i-[solar--document-text-linear]";

/**
 * PulseIQ's left menu: a new chat, search, and the signed-in user's own chats (every PulseIQ chat is saved as a
 * thread: data product answers, enterprise and web searches, and Auto-mode answers). Rename and delete per chat;
 * people who may see every thread of the company get a link to the full list.
 */

export const PulseSidebar: m.ClosureComponent<PulseSidebar> = () => {
    let items: Array<Item> = [],
        total = 0,
        loading = false,
        search = "",
        timer = 0,
        seen = -1,
        menu: string | null = null,
        sharedWithMe: Array<Item> = [],
        pinnedItems: Array<Item> = [],
        /** Work threads, filed in folders by data product (web research → "Research") */
        workItems: Array<Item> = [],
        workTotal = 0,
        folders = openFolders(),
        renaming: string | null = null;
    const limit = 40,
        load = async (more = false) => {
            loading = true;
            try {
                const params = new URLSearchParams({
                    mine: "true",
                    work: "false",
                    sort: "updated",
                    order: "descending",
                    limit: String(limit),
                    skip: String(more ? items.length : 0),
                });
                search && params.set("search", search);
                const res: any = await $U.http.query({
                    url: `${$V.api.endpoints.threads.collection}?${params}`,
                    background: true,
                } as any);
                const list: Array<Item> = res?.data ?? [];
                items = more ? items.concat(list) : list;
                total = res?.meta?.total ?? items.length;
                // pinned chats stay at the top; chats other people shared with me
                if (!more) {
                    const pp = new URLSearchParams({
                        mine: "true",
                        pinned: "true",
                        sort: "updated",
                        order: "descending",
                        limit: "20",
                    });
                    search && pp.set("search", search);
                    const pr: any = await $U.http
                        .query({ url: `${$V.api.endpoints.threads.collection}?${pp}`, background: true } as any)
                        .catch(() => null);
                    pinnedItems = pr?.data ?? [];
                    const sp = new URLSearchParams({
                        shared: "true",
                        sort: "updated",
                        order: "descending",
                        limit: "20",
                    });
                    search && sp.set("search", search);
                    const sh: any = await $U.http
                        .query({ url: `${$V.api.endpoints.threads.collection}?${sp}`, background: true } as any)
                        .catch(() => null);
                    sharedWithMe = sh?.data ?? [];
                    const wp = new URLSearchParams({
                        mine: "true",
                        work: "true",
                        sort: "updated",
                        order: "descending",
                        limit: "100",
                    });
                    search && wp.set("search", search);
                    const wr: any = await $U.http
                        .query({ url: `${$V.api.endpoints.threads.collection}?${wp}`, background: true } as any)
                        .catch(() => null);
                    workItems = wr?.data ?? [];
                    workTotal = wr?.meta?.total ?? workItems.length;
                }
            } catch {
                /* the list stays as it was */
            } finally {
                loading = false;
                m.redraw();
            }
        },
        rename = async (item: Item, name: string) => {
            renaming = null;
            name = name.trim();
            if (!name || name == item.name) return;
            item.name = name;
            await $U.http
                .query({
                    url: `${$V.api.endpoints.threads.collection}/${item.id}`,
                    method: "PATCH",
                    body: { name },
                } as any)
                .catch(() => load());
        },
        pin = async (item: Item) => {
            menu = null;
            const on = !item.pinned;
            item.pinned = on;
            pinnedItems = on
                ? [item, ...pinnedItems.filter((i) => i.id != item.id)]
                : pinnedItems.filter((i) => i.id != item.id);
            await $U.http
                .query({
                    url: `${$V.api.endpoints.threads.collection}/${item.id}`,
                    method: "PATCH",
                    body: { pinned: on },
                } as any)
                .catch(() => load());
            m.redraw();
        },
        remove = async (item: Item) => {
            menu = null;
            items = items.filter((i) => i.id != item.id);
            workItems = workItems.filter((i) => i.id != item.id);
            pinnedItems = pinnedItems.filter((i) => i.id != item.id);
            total = Math.max(0, total - 1);
            await $U.http
                .query({ url: `${$V.api.endpoints.threads.collection}/${item.id}`, method: "DELETE" } as any)
                .then(() => $U.toast.open({ type: "success", message: $L.l2800 }))
                .catch(() => load());
        };
    const toggleFolder = (name: string) => {
        folders.has(name) ? folders.delete(name) : folders.add(name);
        try {
            localStorage.setItem(OPEN_KEY, JSON.stringify([...folders]));
        } catch {
            /* the folder still opens */
        }
    };
    const close = (e: MouseEvent) => {
        if (menu && !(e.target as Element)?.closest?.("[data-thread-menu]")) ((menu = null), m.redraw());
    };

    return {
        oncreate: () => document.addEventListener("click", close, true),
        onremove: () => document.removeEventListener("click", close, true),
        onbeforeupdate: ({ attrs }) => {
            if (attrs.version != seen) ((seen = attrs.version), load());
        },
        view: ({ attrs: { active, open, onToggle, onNew, onOpen, onDeleted } }) => {
            const groups = new Map<string, Array<Item>>();
            pinnedItems.length && groups.set($L.l2890, pinnedItems);
            const pinnedIds = new Set(pinnedItems.map((i) => i.id));
            // Work: one folder per data product (most recently used first), web research last
            const research = $L.l3105;
            const byFolder = new Map<string, Array<Item>>();
            for (const it of workItems.filter((i) => !pinnedIds.has(i.id))) {
                const f = it.work?.product || research;
                byFolder.has(f) || byFolder.set(f, []);
                byFolder.get(f)!.push(it);
            }
            const workFolders = [...byFolder.entries()].sort(([a], [b]) =>
                a == research ? 1 : b == research ? -1 : 0,
            );
            // Chats: a plain list (no date headings), like ChatGPT's Recents
            const chats = items.filter((i) => !pinnedIds.has(i.id));
            const row = (it: Item, inFolder = false) => (
                <div key={it.id} data-thread-item data-active={it.id == active} data-menu-open={menu == it.id}>
                    {renaming == it.id ? (
                        <input
                            data-thread-rename
                            value={it.name}
                            oncreate={({ dom }) => (
                                (dom as HTMLInputElement).focus(),
                                (dom as HTMLInputElement).select()
                            )}
                            onkeydown={(e: KeyboardEvent) => {
                                e.key == "Enter" && rename(it, (e.target as HTMLInputElement).value);
                                e.key == "Escape" && (renaming = null);
                            }}
                            onblur={(e: FocusEvent) => rename(it, (e.target as HTMLInputElement).value)}
                        />
                    ) : (
                        <button type="button" title={it.name} onclick={() => onOpen(it)}>
                            {inFolder && <i data-thread-kind class={kindIcon(it.work?.kind)} />}
                            <span data-thread-name>{it.name || $L.l2808}</span>
                            {it.shared && (
                                <i
                                    data-thread-shared
                                    class="vp:i-[solar--users-group-rounded-linear]"
                                    title={$L.l2085}
                                />
                            )}
                            {it.pinned && <i data-thread-shared class="vp:i-[solar--pin-bold]" title={$L.l2890} />}
                        </button>
                    )}
                    <span data-thread-menu>
                        <button
                            type="button"
                            data-icon-button
                            title={$L.l2809}
                            onclick={() => (menu = menu == it.id ? null : it.id)}
                        >
                            <i class="vp:i-[solar--menu-dots-bold]" />
                        </button>
                        {menu == it.id && (
                            <ul class="vp:sh-menu" data-thread-menu-list>
                                <li>
                                    <button
                                        type="button"
                                        onclick={() => {
                                            menu = null;
                                            $U.dialog.open(ShareThread, {
                                                id: String(it.id),
                                                name: it.name,
                                                onShared: (on: boolean) => ((it.shared = on), m.redraw()),
                                            });
                                        }}
                                    >
                                        <i class="vp:i-[solar--share-linear]" />
                                        {$L.l1976}
                                    </button>
                                </li>
                                <li>
                                    <button type="button" onclick={() => ((menu = null), (renaming = it.id))}>
                                        <i class="vp:i-[solar--pen-linear]" />
                                        {$L.l1969}
                                    </button>
                                </li>
                                <li>
                                    <button type="button" onclick={() => pin(it)}>
                                        <i class={it.pinned ? "vp:i-[solar--pin-bold]" : "vp:i-[solar--pin-linear]"} />
                                        {it.pinned ? $L.l2891 : $L.l2892}
                                    </button>
                                </li>
                                <li data-menu-divider />
                                <li>
                                    <button
                                        type="button"
                                        data-danger
                                        onclick={() => {
                                            remove(it);
                                            onDeleted?.(it.id!);
                                        }}
                                    >
                                        <i class="vp:i-[solar--trash-bin-minimalistic-linear]" />
                                        {$L.l2810}
                                    </button>
                                </li>
                            </ul>
                        )}
                    </span>
                </div>
            );
            return (
                <aside data-pulse-sidebar data-open={open}>
                    <header>
                        <button type="button" data-icon-button title={open ? $L.l2801 : $L.l2802} onclick={onToggle}>
                            <i class="vp:i-[solar--sidebar-minimalistic-linear]" />
                        </button>
                        {open && <b>{$L.l2803}</b>}
                        {!open && (
                            <button type="button" data-icon-button title={$L.l2804} onclick={onNew}>
                                <i class="vp:i-[solar--pen-new-square-linear]" />
                            </button>
                        )}
                    </header>
                    {open && (
                        <>
                            <button type="button" data-new-chat onclick={onNew}>
                                <i class="vp:i-[solar--pen-new-square-linear]" />
                                <span>{$L.l2804}</span>
                                <kbd>⇧⌘O</kbd>
                            </button>
                            <label data-thread-search>
                                <i class="vp:i-[solar--magnifer-linear]" />
                                <input
                                    type="search"
                                    placeholder={$L.l2805}
                                    value={search}
                                    oninput={(e: InputEvent) => {
                                        search = (e.target as HTMLInputElement).value;
                                        clearTimeout(timer);
                                        timer = window.setTimeout(() => load(), 250);
                                    }}
                                />
                            </label>
                            <nav data-thread-list>
                                {!items.length && !workItems.length && !pinnedItems.length && !loading && (
                                    <p data-thread-empty>{search ? $L.l2806 : $L.l2807}</p>
                                )}
                                {[...groups.entries()].map(([group, list]) => (
                                    <section key={group}>
                                        <h6>{group}</h6>
                                        {list.map((it) => row(it))}
                                    </section>
                                ))}
                                {/** Work: the threads where PulseIQ made a document, deck or workbook, in folders by data product */}
                                {!!workFolders.length && (
                                    <section data-work-folders>
                                        <h6>{$L.l2920}</h6>
                                        {workFolders.map(([name, list]) => (
                                            <div
                                                data-work-folder
                                                key={name}
                                                data-open={
                                                    folders.has(name) || !!search || list.some((i) => i.id == active)
                                                }
                                            >
                                                <button
                                                    type="button"
                                                    data-folder-head
                                                    onclick={() => toggleFolder(name)}
                                                    title={name}
                                                >
                                                    <i
                                                        class={
                                                            folders.has(name) ||
                                                            !!search ||
                                                            list.some((i) => i.id == active)
                                                                ? "vp:i-[solar--folder-open-linear]"
                                                                : "vp:i-[solar--folder-linear]"
                                                        }
                                                    />
                                                    <span>{name}</span>
                                                    <small>{list.length}</small>
                                                </button>
                                                {(folders.has(name) ||
                                                    !!search ||
                                                    list.some((i) => i.id == active)) && (
                                                    <div data-folder-items>{list.map((it) => row(it, true))}</div>
                                                )}
                                            </div>
                                        ))}
                                        {workItems.length < workTotal && (
                                            <p data-thread-empty>{`${workItems.length} / ${workTotal}`}</p>
                                        )}
                                    </section>
                                )}
                                {!!chats.length && (
                                    <section data-chat-list>
                                        <h6>{$L.l2803}</h6>
                                        {chats.map((it) => row(it))}
                                    </section>
                                )}
                                {!!sharedWithMe.length && (
                                    <section data-shared-with-me>
                                        <h6>{$L.l1959}</h6>
                                        {sharedWithMe.map((it) => (
                                            <div data-thread-item data-active={it.id == active}>
                                                <button
                                                    type="button"
                                                    title={`${it.name}${it.owner?.name ? ` · ${it.owner.name}` : ""}`}
                                                    onclick={() => onOpen(it)}
                                                >
                                                    {it.name || $L.l2808}
                                                    {it.owner?.name && (
                                                        <small data-thread-owner>{it.owner.name.split(" ")[0]}</small>
                                                    )}
                                                </button>
                                            </div>
                                        ))}
                                    </section>
                                )}
                                {items.length < total && (
                                    <button
                                        type="button"
                                        data-thread-more
                                        disabled={loading}
                                        onclick={() => load(true)}
                                    >
                                        {loading ? $L.l2811 : $L.l2812}
                                    </button>
                                )}
                            </nav>
                            {$U.auth.can($A.permissions.threadsList, $A.scopes.threads) && (
                                <footer>
                                    {m(m.route.Link, { href: $V.routes.list.threads }, [
                                        <i class={$A.icons.ui.chatDT} />,
                                        <span>{$L.l2813}</span>,
                                    ])}
                                </footer>
                            )}
                        </>
                    )}
                </aside>
            );
        },
    };
};
