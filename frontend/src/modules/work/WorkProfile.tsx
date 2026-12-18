import m from "mithril";
import { answerCard, api, avatar, timeZone } from "./cards";
import { WorkShell } from "./WorkShell";
import type { Item, Project, Who } from "./model";

/** /workiq/work/people/{id}: what one person or AI agent is doing and finished this week, as far as the viewer may see. */
type Profile = { who: Who; inProgress: Array<Item>; inReview: Array<Item>; blocked: Array<Item>; finished: Array<Item> };

const SECTIONS: Array<[keyof Omit<Profile, "who">, string]> = [
    ["inProgress", "In progress"],
    ["inReview", "In review"],
    ["blocked", "Blocked"],
    ["finished", "Finished this week"],
];

export const WorkProfile: m.ClosureComponent = () => {
    let profile: Profile | null = null,
        projects: Array<Project> = [],
        shown = "",
        error = "";

    const load = () => {
        const id = (shown = m.route.param("id") || "");
        profile = null;
        error = "";
        Promise.all([api<Profile>(`/work-tracker/profiles/${encodeURIComponent(id)}?timeZone=${encodeURIComponent(timeZone())}`), api<{ projects: Array<Project> }>("/work-tracker/projects")])
            .then(([p, r]) => ((profile = p), (projects = r.projects)))
            .catch((e: any) => (error = e?.response?.message || "Something went wrong. Try again."))
            .finally(() => m.redraw());
    };

    return {
        oninit: () => {
            document.title = "Work profile";
            load();
        },
        onupdate: () => {
            if (m.route.param("id") !== shown) load();
        },
        view: () =>
            m(
                WorkShell,
                { projects, current: "" },
                <section data-work data-profile>
                    {error ? (
                        <p data-error role="alert">
                            {error}
                        </p>
                    ) : !profile ? (
                        <p class="vp:h-24 vp:skeleton" />
                    ) : (
                        [
                            <header data-head>
                                {avatar(profile.who)}
                                <h1>{profile.who.name}</h1>
                                <span data-chip>{profile.who.kind === "agent" ? "AI agent" : "Person"}</span>
                            </header>,
                            <div data-profile-sections>
                                {SECTIONS.map(([key, title]) => (
                                    <section data-profile-section={key} aria-label={title}>
                                        <h2>
                                            {title} <small>{profile![key].length}</small>
                                        </h2>
                                        {profile![key].length ? <ul>{profile![key].map((i) => answerCard(i))}</ul> : <p data-muted>Nothing here.</p>}
                                    </section>
                                ))}
                            </div>,
                        ]
                    )}
                </section>,
            ),
    };
};
