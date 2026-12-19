import m from "mithril";
import { PageWrapper } from "@elements/PageWrapper";
import { collabLive } from "@modules/collab/collab";
import { FilterChips, NotificationRow, TypeSwitches } from "./NotificationBell";
import type { NotificationItem } from "./model";
import { loadList, readAll, state } from "./store";

const SIZE = 20;

/** The full list at /notifications: the same items and the same count as the bell, with paging and "Unread only". */
const NotificationsList: m.ClosureComponent = () => {
    let items: NotificationItem[] = [];
    let hasMore = false;
    let page = 1;
    let filter = "";
    let unreadOnly = false;
    let loaded = false;
    let failed = false;
    let choosing = false;
    let off: (() => void) | undefined;

    const load = () =>
        loadList(filter, page, SIZE, unreadOnly).then((r) => {
            failed = !r;
            if (r) { items = r.items; hasMore = r.hasMore; }
            loaded = true;
        });
    const go = (change: () => void) => { change(); void load(); };

    return {
        oninit: () => {
            void load();
            // a live item changes what the first page shows
            off = collabLive.listen("notification", () => { if (page === 1) void load(); });
        },
        onremove: () => off?.(),
        view: () =>
            m("div", { class: "vp:mx-auto vp:grid vp:w-full vp:max-w-3xl vp:content-start vp:gap-3 vp:p-3", "data-notifications-page": true },
                m("div", { class: "vp:flex vp:flex-wrap vp:items-center vp:gap-2" },
                    m("h1", { class: "vp:text-xl vp:font-semibold" }, "Notifications"),
                    m("span", { class: "vp:badge vp:badge-sm", "data-notifications-unread": true }, `${state.count} unread`),
                    m("div", { class: "vp:ml-auto vp:flex vp:flex-wrap vp:gap-1" },
                        m("button", { type: "button", class: "vp:btn vp:btn-sm vp:min-h-11 vp:min-w-11", disabled: state.count === 0, "data-notification-read-all": true,
                            onclick: () => void readAll().then(load) }, "Mark all read"),
                        m("button", { type: "button", class: "vp:btn vp:btn-sm vp:min-h-11 vp:min-w-11", "aria-pressed": choosing ? "true" : "false", "data-notification-choose": true,
                            onclick: () => (choosing = !choosing) }, "Choose types"))),
                choosing && m(TypeSwitches),
                m(FilterChips, { value: filter, onpick: (k) => go(() => { filter = k; page = 1; }) }),
                m("label", { class: "vp:flex vp:min-h-11 vp:cursor-pointer vp:items-center vp:gap-3" },
                    m("input", { type: "checkbox", class: "vp:toggle vp:toggle-sm", checked: unreadOnly, "data-unread-only": true,
                        onchange: (e: Event) => go(() => { unreadOnly = (e.target as HTMLInputElement).checked; page = 1; }) }),
                    m("span", "Unread only")),
                failed && m("p", { role: "alert", class: "vp:text-sm vp:text-error" }, "The notifications couldn't be loaded. They will be tried again."),
                !loaded
                    ? m("p", { class: "vp:text-sm" }, "Loading…")
                    : items.length === 0
                        ? m("p", { class: "vp:text-sm", "data-notification-empty": true }, unreadOnly ? "Nothing unread." : "Nothing needs you right now.")
                        : m("ul", { class: "NotificationList vp:rounded-box vp:border vp:border-base-content/10", "aria-label": "Notification list" },
                            items.map((i) => m(NotificationRow, {
                                key: i.id, item: i,
                                // the page keeps its own list, so a change made in a row is copied here
                                onchange: (id: number, read: boolean) => { items = items.map((x) => (x.id === id ? { ...x, read } : x)); },
                            }))),
                m("nav", { class: "vp:flex vp:items-center vp:gap-2", "aria-label": "Pages" },
                    m("button", { type: "button", class: "vp:btn vp:btn-sm vp:min-h-11 vp:min-w-11", disabled: page === 1, "data-page-previous": true, onclick: () => go(() => { page--; }) }, "Previous"),
                    m("span", { class: "vp:text-sm", "data-page-number": true }, `Page ${page}`),
                    m("button", { type: "button", class: "vp:btn vp:btn-sm vp:min-h-11 vp:min-w-11", disabled: !hasMore, "data-page-next": true, onclick: () => go(() => { page++; }) }, "Next"))),
    };
};

export const NotificationsPage: m.Component = {
    view: () => m(PageWrapper, { className: "NotificationsPage" }, m(NotificationsList)),
};
