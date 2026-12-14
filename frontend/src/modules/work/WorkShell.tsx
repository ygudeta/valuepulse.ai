import m from "mithril";
import { $V } from "@core/values";
import { PageWrapper } from "@elements/PageWrapper";
import type { Project } from "./model";

/** Work sits inside WorkIQ: the same side menu, with Work open on the projects the person can see. */
const VIEWS: Array<[string, string, string]> = [
    ["", "vp:i-[solar--home-2-linear]", "Home"],
    ["files", "vp:i-[solar--folder-with-files-linear]", "My files"],
    ["recent", "vp:i-[solar--clock-circle-linear]", "Recent"],
    ["starred", "vp:i-[solar--star-linear]", "Starred"],
    ["shared", "vp:i-[solar--users-group-rounded-linear]", "Shared with me"],
];

export const WorkShell: m.Component<{ projects: Array<Project>; current: string }> = {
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
                        {[{ id: "all", name: "All projects", key: "" }, ...projects].map((p) => (
                            <a
                                href={`${$V.routes.list.work}?project=${p.id}`}
                                data-rail-project={p.key || "all"}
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
