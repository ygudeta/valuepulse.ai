import m from "mithril";
import { $V } from "@core/values";
import { PageWrapper } from "@elements/PageWrapper";
import { api } from "./cards";
import type { Project } from "./model";

/** Work sits inside WorkIQ: the same side menu, with Work open on the projects the person can see. */
const VIEWS: Array<[string, string, string]> = [
    ["", "vp:i-[solar--home-2-linear]", "Home"],
    ["files", "vp:i-[solar--folder-with-files-linear]", "My files"],
    ["recent", "vp:i-[solar--clock-circle-linear]", "Recent"],
    ["starred", "vp:i-[solar--star-linear]", "Starred"],
    ["shared", "vp:i-[solar--users-group-rounded-linear]", "Shared with me"],
];

/** My work and Inbox, under Work; the Inbox link carries the unread count. */
let unread = 0;
const count = () =>
    api<{ unread: number }>("/work-tracker/inbox/unread")
        .then((r) => ((unread = r.unread), m.redraw()))
        .catch(() => {});
const PAGES: Array<[string, string, string]> = [
    ["my", "vp:i-[solar--user-check-linear]", "My work"],
    ["inbox", "vp:i-[solar--inbox-linear]", "Inbox"],
];

export const WorkShell: m.Component<{ projects: Array<Project>; current: string }> = {
    oninit: () => {
        count();
        window.addEventListener("work:changed", count);
    },
    onremove: () => window.removeEventListener("work:changed", count),
    view: ({ attrs: { projects, current }, children }) =>
        m(
            PageWrapper,
            { className: "WorkIqPage WorkPage" },
            <section data-workiq data-work-shell>
                <aside data-workiq-rail>
                    <nav aria-label="WorkIQ">
                        {VIEWS.map(([view, icon, name]) => (
                            <a href={$V.routes.list.workiq} onclick={(e: Event) => (e.preventDefault(), m.route.set($V.routes.list.workiq, view ? { view } : {}))}>
                                <i class={icon} />
                                <span class="vp:grow">{name}</span>
                            </a>
                        ))}
                        <a href={$V.routes.list.wiki} onclick={(e: Event) => (e.preventDefault(), m.route.set($V.routes.list.wiki))}>
                            <i class="vp:i-[solar--book-bookmark-linear]" />
                            <span class="vp:grow">Wiki</span>
                        </a>
                        <a
                            href={$V.routes.list.work}
                            data-rail-work
                            data-active
                            aria-current="page"
                            onclick={(e: Event) => (e.preventDefault(), m.route.set($V.routes.list.work))}
                        >
                            <i class="vp:i-[solar--checklist-minimalistic-linear]" />
                            <span class="vp:grow">Work</span>
                        </a>
                        {PAGES.map(([page, icon, name]) => (
                            <a
                                href={`${$V.routes.list.work}/${page}`}
                                data-rail-page={page}
                                data-selected={current === page ? "true" : undefined}
                                aria-current={current === page ? "page" : undefined}
                                onclick={(e: Event) => (e.preventDefault(), m.route.set(`${$V.routes.list.work}/${page}`))}
                            >
                                <i class={icon} aria-hidden="true" />
                                <span class="vp:grow">{name}</span>
                                {page === "inbox" && unread > 0 && (
                                    <small data-unread-count>
                                        {unread}
                                        <span class="vp:sr-only"> unread</span>
                                    </small>
                                )}
                            </a>
                        ))}
                        {[{ id: "all", name: "All projects", key: "" }, ...projects].map((p) => (
                            <a
                                href={`${$V.routes.list.work}?project=${p.id}`}
                                data-rail-project={p.key || "all"}
                                title={p.name}
                                data-selected={current === p.id ? "true" : undefined}
                                onclick={(e: Event) => (e.preventDefault(), m.route.set($V.routes.list.work, { project: p.id }))}
                            >
                                <span class="vp:grow vp:truncate">{p.name}</span>
                                {p.key && <small>{p.key}</small>}
                            </a>
                        ))}
                    </nav>
                </aside>
                <div data-workiq-main>{children}</div>
            </section>,
        ),
};
