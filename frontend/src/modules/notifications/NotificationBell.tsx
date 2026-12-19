import m from "mithril";
import { age, bellName, countText, FILTERS, safeLink, SWITCHES, TYPE_LABEL, type NotificationItem } from "./model";
import { loadPanel, loadPrefs, readAll, setPrefs, setRead, start, state } from "./store";

/**
 * The notification centre in the top bar: a bell with the unread number, and a panel with the newest items.
 * Approvals only link to their own page; nothing is decided here.
 */

const btn = (label: string, onclick: () => void, attrs: Record<string, unknown> = {}) =>
    m("button", { type: "button", class: "vp:btn vp:btn-sm vp:min-h-11 vp:min-w-11", onclick, ...attrs }, label);

/** The chips that pick one type. A real button each, with its state said in text for a screen reader. */
export const FilterChips: m.Component<{ value: string; onpick: (key: string) => void }> = {
    view: ({ attrs }) =>
        m("div", { role: "group", "aria-label": "Show", class: "vp:flex vp:flex-wrap vp:gap-1", "data-notification-filters": true },
            FILTERS.map((f) =>
                m("button", {
                    type: "button",
                    key: f.key || "all",
                    class: `vp:btn vp:btn-sm vp:min-h-11 vp:min-w-11 ${attrs.value === f.key ? "vp:btn-primary" : "vp:btn-ghost"}`,
                    "aria-pressed": attrs.value === f.key ? "true" : "false",
                    "data-filter": f.key || "all",
                    onclick: () => attrs.onpick(f.key),
                }, f.label))),
};

/** One item: its type, title, detail and age; Open goes to the source and reads it; read/unread is its own button. */
export const NotificationRow: m.Component<{ item: NotificationItem; onopen?: () => void; onchange?: (id: number, read: boolean) => void }> = {
    view: ({ attrs: { item, onopen, onchange } }) =>
        m("li", { class: "vp:grid vp:gap-1 vp:border-b vp:border-base-content/10 vp:px-3 vp:py-2", "data-notification": item.id, "data-type": item.type, "data-unread": item.read ? undefined : "true" },
            m("div", { class: "vp:flex vp:flex-wrap vp:items-center vp:gap-2 vp:text-xs" },
                m("span", { class: "vp:badge vp:badge-sm", "data-notification-type": true }, TYPE_LABEL[item.type] ?? item.type),
                !item.read && m("span", { class: "vp:badge vp:badge-sm vp:badge-primary", "data-notification-unread": true }, "Unread"),
                m("span", { class: "vp:ml-auto vp:text-base-content/70" }, m("time", { datetime: item.createdAt }, age(item.createdAt)))),
            m("p", { class: "vp:break-words vp:font-medium", "data-notification-title": true }, item.title),
            item.detail && m("p", { class: "vp:break-words vp:text-sm vp:text-base-content/78" }, item.detail),
            m("div", { class: "vp:flex vp:flex-wrap vp:gap-1" },
                m(m.route.Link, {
                    href: safeLink(item.link),
                    class: "vp:btn vp:btn-sm vp:btn-primary vp:min-h-11 vp:min-w-11",
                    "aria-label": `Open: ${item.title}`,
                    "data-notification-open": true,
                    onclick: () => { onchange?.(item.id, true); void setRead(item.id, true); onopen?.(); },
                }, "Open"),
                btn(item.read ? "Mark unread" : "Mark read", () => { onchange?.(item.id, !item.read); void setRead(item.id, !item.read); },
                    { "aria-label": `${item.read ? "Mark unread" : "Mark read"}: ${item.title}`, "data-notification-toggle": true }))),
};

/** The five switches: off means no new items of that type are created for the person. */
export const TypeSwitches: m.ClosureComponent = () => {
    void loadPrefs();
    return {
        view: () =>
            m("div", { class: "vp:grid vp:gap-1 vp:px-3 vp:py-2", "data-notification-prefs": true },
                m("p", { class: "vp:text-sm vp:text-base-content/78" }, "Choose which kinds of notification you receive. Items you already have stay."),
                state.prefsError && m("p", { role: "alert", class: "vp:text-sm vp:text-error" }, state.prefsError),
                !state.prefs
                    ? m("p", { class: "vp:text-sm" }, "Loading your choices…")
                    : SWITCHES.map((s) => {
                        const on = s.types.every((t) => state.prefs!.find((p) => p.type === t)?.enabled !== false);
                        return m("label", { key: s.key, class: "vp:flex vp:min-h-11 vp:cursor-pointer vp:items-center vp:gap-3" },
                            m("input", {
                                type: "checkbox", class: "vp:toggle vp:toggle-sm", checked: on, "data-pref": s.key,
                                onchange: (e: Event) => void setPrefs(s.types, (e.target as HTMLInputElement).checked),
                            }),
                            m("span", s.label));
                    })),
    };
};

const Panel: m.ClosureComponent<{ onclose: () => void; bell: () => HTMLElement | null }> = ({ attrs }) => {
    let choosing = false;
    const onkey = (e: KeyboardEvent) => {
        if (e.key !== "Escape") return;
        e.stopPropagation();
        attrs.onclose();
        m.redraw.sync();
        attrs.bell()?.focus();
    };
    return {
        oncreate: ({ dom }) => {
            document.addEventListener("keydown", onkey);
            (dom.querySelector("[data-notification-heading]") as HTMLElement | null)?.focus();
        },
        onremove: () => document.removeEventListener("keydown", onkey),
        view: () =>
            m("section", { id: "notification-panel", class: "NotificationPanel", role: "region", "aria-label": "Notifications", "data-notification-panel": true },
                m("header", { class: "vp:flex vp:items-center vp:gap-2 vp:px-3 vp:py-2" },
                    m("h2", { class: "vp:text-base vp:font-semibold", tabindex: "-1", "data-notification-heading": true }, choosing ? "Choose types" : "Notifications"),
                    m("div", { class: "vp:ml-auto vp:flex vp:gap-1" },
                        btn(choosing ? "Back" : "Choose types", () => (choosing = !choosing), { "data-notification-choose": true }),
                        btn("Close", () => { attrs.onclose(); attrs.bell()?.focus(); }, { "data-notification-close": true }))),
                choosing
                    ? m(TypeSwitches)
                    : [
                        m("div", { class: "vp:px-3" }, m(FilterChips, { value: state.filter, onpick: (k) => void loadPanel(k) })),
                        m("div", { class: "vp:flex vp:flex-wrap vp:gap-1 vp:px-3 vp:py-2" },
                            btn("Mark all read", () => void readAll(), { "data-notification-read-all": true, disabled: state.count === 0 }),
                            m(m.route.Link, { href: "/notifications", class: "vp:btn vp:btn-sm vp:btn-ghost vp:min-h-11 vp:min-w-11", onclick: attrs.onclose, "data-notification-all": true }, "See all")),
                        !state.loaded
                            ? m("p", { class: "vp:px-3 vp:py-4 vp:text-sm" }, "Loading…")
                            : state.items.length === 0
                                ? m("p", { class: "vp:px-3 vp:py-4 vp:text-sm", "data-notification-empty": true }, "Nothing needs you right now.")
                                : m("ul", { class: "NotificationList", "aria-label": "Notification list" }, state.items.map((i) => m(NotificationRow, { key: i.id, item: i, onopen: attrs.onclose })))]),
    };
};

export const NotificationBell: m.ClosureComponent = () => {
    let open = false;
    let bell: HTMLElement | null = null;
    const close = () => { open = false; };
    return {
        oninit: () => start(() => open),
        view: () => {
            // a live item is announced once: the sentence changes only when a new item arrives (polling never sets it)
            const say = state.say;
            return m("div", { class: "NotificationBell" },
                m("button", {
                    type: "button",
                    class: "vp:btn vp:btn-ghost vp:btn-sm vp:min-h-11 vp:min-w-11 vp:gap-1",
                    "aria-label": bellName(state.count),
                    "aria-expanded": open ? "true" : "false",
                    "aria-controls": "notification-panel",
                    "data-notification-bell": true,
                    oncreate: ({ dom }) => { bell = dom as HTMLElement; },
                    onclick: () => { open = !open; if (open) void loadPanel(); },
                },
                    m("i", { class: "vp:i-[solar--bell-linear]", "aria-hidden": "true" }),
                    state.count > 0 && m("span", { class: "vp:badge vp:badge-sm vp:badge-primary", "data-notification-count": true, "aria-hidden": "true" }, countText(state.count))),
                m("div", { class: "vp:sr-only", role: "status", "aria-live": "polite", "data-notification-live": true }, say),
                open && m(Panel, { onclose: close, bell: () => bell }));
        },
    };
};
