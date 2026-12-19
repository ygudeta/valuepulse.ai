import m from "mithril";
import { $U } from "@core/utilities";
import { collabLive } from "@modules/collab/collab";
import { announcement, withLive, type NotificationItem, type NotificationPage, type NotificationType } from "./model";

/** The notification centre's one shared state: the bell, the panel and the page all read the same count and list. */

const api = <T,>(url: string, method = "GET", body?: unknown): Promise<T> =>
    $U.http
        .query<any>({ url, method, ...(body !== undefined ? { body } : {}), background: true } as any)
        .then((r: any) => (r?.data !== undefined && !Array.isArray(r) ? r.data : r) as T);

export const PANEL_SIZE = 20;
export const POLL_MS = 60000;

export const state = {
    count: 0,
    items: [] as NotificationItem[],
    hasMore: false,
    filter: "",
    loaded: false,
    /** the sentence the screen reader says; set only by a live item, never by polling */
    say: "",
    /** which filter chip the panel shows */
    prefs: null as { type: NotificationType; enabled: boolean }[] | null,
    prefsError: "",
};

let started = false;

export const refreshCount = () =>
    api<{ count: number }>("/api/notifications/count")
        .then((r) => { state.count = r.count; })
        .catch(() => undefined)
        .finally(() => m.redraw());

export const loadList = (filter = state.filter, page = 1, size = PANEL_SIZE, unreadOnly = false): Promise<NotificationPage | null> => {
    const q = new URLSearchParams({ page: String(page), size: String(size), unreadOnly: String(unreadOnly) });
    if (filter) q.set("type", filter);
    return api<NotificationPage>(`/api/notifications?${q}`)
        .then((r) => { state.count = r.unread; return r; })
        .catch(() => null)
        .finally(() => m.redraw());
};

export const loadPanel = (filter = state.filter) =>
    loadList(filter).then((r) => {
        state.filter = filter;
        if (r) { state.items = r.items; state.hasMore = r.hasMore; }
        state.loaded = true;
    });

const apply = (items: NotificationItem[], id: number, read: boolean) => items.map((i) => (i.id === id ? { ...i, read } : i));

export const setRead = (id: number, read: boolean): Promise<void> => {
    state.items = apply(state.items, id, read);
    return api<{ count: number }>(`/api/notifications/${id}/${read ? "read" : "unread"}`, "POST")
        .then((r) => { state.count = r.count; })
        .catch(() => { state.items = apply(state.items, id, !read); void refreshCount(); })
        .finally(() => m.redraw());
};

export const readAll = (): Promise<void> =>
    api<{ count: number }>("/api/notifications/read-all", "POST")
        .then((r) => { state.count = r.count; state.items = state.items.map((i) => ({ ...i, read: true })); })
        .catch(() => undefined)
        .finally(() => m.redraw());

export const loadPrefs = () =>
    api<{ items: { type: NotificationType; enabled: boolean }[] }>("/api/notifications/preferences")
        .then((r) => { state.prefs = r.items; state.prefsError = ""; })
        .catch(() => { state.prefsError = "Your choices couldn't be loaded."; })
        .finally(() => m.redraw());

export const setPrefs = (types: NotificationType[], enabled: boolean) => {
    const was = state.prefs;
    state.prefs = (state.prefs ?? []).map((p) => (types.includes(p.type) ? { ...p, enabled } : p));
    return api<{ items: { type: NotificationType; enabled: boolean }[] }>("/api/notifications/preferences", "PUT", { items: types.map((type) => ({ type, enabled })) })
        .then((r) => { state.prefs = r.items; state.prefsError = ""; })
        .catch(() => { state.prefs = was; state.prefsError = "That choice couldn't be saved."; })
        .finally(() => m.redraw());
};

/**
 * Starts the live updates once: new items arrive over the collab hub; while the hub is not connected the count (and the
 * open list) is read again every minute. Polling is quiet: no error is shown and nothing is announced.
 */
export const start = (isOpen: () => boolean) => {
    if (started) return;
    started = true;
    void refreshCount();
    collabLive.listen("notification", (e: { count: number; item: NotificationItem }) => {
        if (!e?.item) return;
        state.count = e.count;
        state.items = withLive(state.items, e.item, state.filter, PANEL_SIZE);
        // cleared first, so two items in a row are each said
        state.say = "";
        m.redraw();
        setTimeout(() => { state.say = announcement(e.item); m.redraw(); }, 50);
    });
    setInterval(() => {
        if (collabLive.connected()) return;
        void (isOpen() ? loadPanel() : refreshCount());
    }, POLL_MS);
};
