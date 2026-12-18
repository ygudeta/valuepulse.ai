import m from "mithril";
import { api, avatar, moment, priorityChip } from "./cards";
import { changed } from "./global";
import { label, type InboxEntry, type Item } from "./model";

const TABS: Array<[string, string]> = [
    ["needsMe", "Needs me"],
    ["all", "All"],
    ["archived", "Archived"],
];

/** Inbox: what happened on the items I follow, and what is waiting for me. In the app only. */
export const Inbox: m.ClosureComponent<{ onopen: (i: Item) => void }> = () => {
    let tab = "all",
        entries: Array<InboxEntry> = [],
        needs: Array<Item> = [],
        me = "",
        loaded = false,
        error = "",
        status = "",
        onopen: (i: Item) => void,
        queue: Promise<unknown> = Promise.resolve();
    const selected = new Set<string>();

    const fail = (e: any) => (error = e?.response?.message || "Something went wrong. Try again.");
    const load = async () => {
        const wanted = tab;
        if (wanted === "needsMe") {
            const r = await api<{ items: Array<Item>; me: string }>("/work-tracker/items?needsMe=true");
            if (wanted !== tab) return;
            needs = r.items;
            me = r.me;
        } else {
            const r = await api<{ entries: Array<InboxEntry> }>(`/work-tracker/inbox?box=${wanted}`);
            if (!me) me = (await api<{ me: string }>("/work-tracker/projects")).me;
            if (wanted !== tab) return;
            entries = r.entries;
        }
    };
    const run = (fn: () => Promise<unknown> = async () => {}) => {
        queue = queue
            .then(fn)
            .then(load)
            .catch(fail)
            .finally(() => ((loaded = true), m.redraw()));
    };
    const reload = () => run();
    const show = (next: string) => {
        tab = next;
        loaded = false;
        error = status = "";
        selected.clear();
        run();
    };

    const mark = (e: InboxEntry, change: { read?: boolean; archived?: boolean }) => api(`/work-tracker/inbox/${e.id}`, "PATCH", change);
    /** Marks entries and says so; the side menu's count follows. */
    const act = (list: Array<InboxEntry>, change: { read?: boolean; archived?: boolean }, said: string) => {
        error = "";
        run(async () => {
            for (const e of list) await mark(e, change);
            selected.clear();
            status = said;
            changed();
        });
    };
    const openEntry = (e: InboxEntry) => {
        if (!e.item) return;
        if (!e.read) act([e], { read: true }, "Marked as read");
        onopen(e.item);
    };

    const decidable = (i?: Item | null) => !!i && i.type === "Approval" && i.status !== "Done" && i.assignee?.id === me;
    const decide = (i: Item, decision: string, said: string) => {
        error = "";
        run(async () => {
            await api(`/work-tracker/items/${i.id}/decision`, "POST", { decision });
            status = `${i.key} ${said}`;
            changed();
        });
    };
    const decisions = (i: Item) => (
        <span data-decisions role="group" aria-label={`Decide ${i.key}`}>
            <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" onclick={() => decide(i, "approve", "approved")}>
                Approve
            </button>
            <button type="button" class="vp:btn vp:btn-sm" onclick={() => decide(i, "changes", "sent back for changes")}>
                Request changes
            </button>
            <button type="button" class="vp:btn vp:btn-sm" onclick={() => decide(i, "reject", "rejected")}>
                Reject
            </button>
        </span>
    );
    const itemButton = (i: Item, onclick: () => void) => (
        <button type="button" data-kb-open data-link onclick={onclick}>
            {i.key} {i.title}
        </button>
    );

    const entry = (e: InboxEntry) => (
        <li key={e.id} data-kb-row data-kb-item={e.item?.id} data-kb-key={e.item?.key} data-entry={e.kind} data-unread={e.read ? undefined : "true"} tabindex="0">
            <input
                type="checkbox"
                class="vp:checkbox vp:checkbox-xs"
                aria-label={`Select entry about ${e.item?.key}`}
                checked={selected.has(e.id)}
                onchange={() => (selected.has(e.id) ? selected.delete(e.id) : selected.add(e.id))}
            />
            <span data-dot>{!e.read && <span data-sr>Unread</span>}</span>
            {e.actor ? avatar(e.actor) : <i class="vp:i-[solar--bell-linear]" aria-hidden="true" />}
            <div data-entry-body>
                <p>
                    <b>{e.actor?.name ?? "Reminder"}</b> {e.text}
                </p>
                {e.item && itemButton(e.item, () => openEntry(e))}
                <small data-muted>
                    {e.item?.projectName} · {moment(e.at)}
                </small>
                {e.item && ["assigned", "mention"].includes(e.kind) && decidable(e.item) && !e.archived && decisions(e.item)}
                {e.item?.decision && e.kind === "assigned" && <small data-chip>{e.item.decision}</small>}
            </div>
            <span data-entry-actions>
                <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={() => act([e], { read: !e.read }, e.read ? "Marked as unread" : "Marked as read")}>
                    {e.read ? "Mark unread" : "Mark read"}
                </button>
                <button
                    type="button"
                    class="vp:btn vp:btn-sm vp:btn-ghost"
                    onclick={() => act([e], { archived: !e.archived }, e.archived ? "Moved back to All" : "Archived")}
                >
                    {e.archived ? "Unarchive" : "Archive"}
                </button>
            </span>
        </li>
    );

    const need = (i: Item) => (
        <li key={i.id} data-kb-row data-kb-item={i.id} data-kb-key={i.key} data-entry="needs" tabindex="0">
            <div data-entry-body>
                {itemButton(i, () => onopen(i))}
                <p data-chips>
                    <span data-chip data-status={i.status}>
                        {label(i.status)}
                    </span>
                    {priorityChip(i.priority)}
                    {i.type === "Approval" && <span data-chip>Approval</span>}
                    <small data-muted>{i.projectName}</small>
                </p>
                {i.blocked && <small>Blocked: {i.blocked.reason}</small>}
                {decidable(i) && decisions(i)}
            </div>
        </li>
    );

    return {
        oninit: () => {
            reload();
            window.addEventListener("work:changed", reload);
        },
        onremove: () => window.removeEventListener("work:changed", reload),
        view: ({ attrs }) => {
            onopen = attrs.onopen;
            const chosen = entries.filter((e) => selected.has(e.id));
            return (
                <section data-inbox aria-busy={loaded ? "false" : "true"}>
                    <div role="group" aria-label="Inbox view" data-views>
                        {TABS.map(([key, name]) => (
                            <button type="button" aria-pressed={tab === key ? "true" : "false"} onclick={() => show(key)}>
                                {name}
                            </button>
                        ))}
                    </div>
                    <p role="status" data-live>
                        {status}
                    </p>
                    {error && (
                        <p data-error role="alert">
                            {error}
                        </p>
                    )}
                    {tab !== "needsMe" && chosen.length > 0 && (
                        <div data-bulk role="group" aria-label="Change selected entries">
                            <b>{chosen.length} selected</b>
                            <button type="button" class="vp:btn vp:btn-sm" onclick={() => act(chosen, { read: true }, "Marked as read")}>
                                Mark read
                            </button>
                            <button type="button" class="vp:btn vp:btn-sm" onclick={() => act(chosen, { archived: tab !== "archived" }, "Done")}>
                                {tab === "archived" ? "Unarchive" : "Archive"}
                            </button>
                        </div>
                    )}
                    {!loaded ? (
                        <p class="vp:h-24 vp:skeleton" />
                    ) : tab === "needsMe" ? (
                        needs.length ? (
                            <ul>{needs.map(need)}</ul>
                        ) : (
                            <p data-muted>Nothing needs you right now.</p>
                        )
                    ) : entries.length ? (
                        <ul>{entries.map(entry)}</ul>
                    ) : (
                        !error && <p data-muted>{tab === "archived" ? "Nothing archived." : "No notifications yet."}</p>
                    )}
                </section>
            );
        },
    };
};
