import m from "mithril";
import { $U } from "@core/utilities";

/** CollabIQ ceremonies: agents' stand-ups, design sessions and retros with the people of one channel. */

type Named = { id: number; name: string };
type Item = { id: number; restricted: boolean; title: string; key?: string; status?: string; owner?: string; ownerId?: number };
type Row = { id: number; meetingId: string; type: string; title: string; startsAt: string; status: string };
type Options = { channels: Array<Named & { private: boolean }>; agents: Array<Named>; people: Array<Named>; pages: Array<{ id: number; title: string }> };
type Proposal = { id: number; kind: string; text: string; status: string; by: string; agent?: string };
type Ceremony = {
    id: number;
    type: string;
    title: string;
    status: string;
    startsAt: string;
    weekdays: boolean;
    release?: string;
    channel: string;
    isOrganizer: boolean;
    joined: boolean;
    me: number;
    notesPageId?: number;
    cancelled: boolean;
    agents: Array<Named & { status: string }>;
    people: Array<{ name: string; status: string }>;
    owners: Array<Named>;
    messages: Array<{ id: number; author: string; agent: boolean; text: string; sections: Array<{ heading: string; items: Array<Item> }> }>;
    items: Array<Item>;
    proposals: Array<Proposal>;
    drawings: Array<{ title: string; fileId?: string; outline: Array<string>; svg: string }>;
    turn: number;
    turns: number;
    memory: Array<{ id: number; text: string; verdict?: string; agent: string; source: string; fromThis: boolean }>;
};

const TYPES: Record<string, string> = { standup: "Stand-up", design: "Design session", retro: "Retro" };
const STATUSES = ["To do", "Doing", "Done", "Blocked"];

const call = <T,>(method: string, url: string, body?: object, background = false) =>
    $U.http.query<T>({ method, url: "/collab/ceremonies" + url, body, background } as any);

const link = (href: string, label: m.Children) => m(m.route.Link, { href }, label);
const shortName = (n: string) => n.split(" · ")[0]!.replace(" (AI agent)", "");
const value = (e: Event) => (e.target as HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement).value;

const CSS = `
.Ceremonies{padding:16px;overflow:auto;height:100%;box-sizing:border-box;max-width:920px;margin:0 auto;width:100%;overflow-wrap:anywhere}
.Ceremonies section{border:1px solid rgba(128,128,128,.3);border-radius:10px;padding:12px;margin:12px 0}
.Ceremonies h2,.Ceremonies h3,.Ceremonies h4{margin:4px 0 8px}
.Ceremonies ul{padding-left:20px;margin:4px 0}
.Ceremonies img{display:block;max-width:100%;height:auto;border:1px solid rgba(128,128,128,.3);border-radius:8px}
.Ceremonies label{display:block;margin:8px 0}
.Ceremonies input:not([type=checkbox]),.Ceremonies select,.Ceremonies textarea{display:block;width:100%;max-width:100%;box-sizing:border-box;padding:6px 8px;border:1px solid rgba(128,128,128,.5);border-radius:6px;background:transparent;color:inherit}
.Ceremonies button{padding:6px 12px;border:1px solid rgba(128,128,128,.5);border-radius:6px;background:transparent;color:inherit;cursor:pointer;margin:2px 4px 2px 0}
.Ceremonies button:focus-visible,.Ceremonies a:focus-visible{outline:2px solid #2563eb;outline-offset:2px}
.Ceremonies fieldset{border:0;padding:0;margin:8px 0;min-width:0}
.Ceremonies [data-caption]{position:sticky;bottom:0;background:#111;color:#fff;padding:8px 12px;border-radius:8px}
`;

const itemLine = (i: Item) =>
    i.restricted
        ? m("li", i.title)
        : m("li", link(`/work?item=${i.id}`, `${i.key} ${i.title}`), ` · ${i.status}${i.owner ? ` · ${shortName(i.owner)}` : ""}`);

/** The list, and the form that schedules a new ceremony. */
const CeremonyList: m.ClosureComponent = () => {
    let rows: Array<Row> | null = null,
        options: Options | null = null,
        saving = false;
    const form = {
        type: "standup",
        title: "",
        channelId: "",
        startsAt: "",
        weekdays: false,
        agentIds: new Set<number>(),
        peopleIds: new Set<number>(),
        prdPageId: "",
        release: "",
    };
    const openForm = () =>
        call<Options>("GET", "/options", undefined, true).then((o) => {
            options = o;
            form.channelId ||= o.channels[0]?.id as unknown as string;
            m.redraw();
        });
    const save = (e: Event) => {
        e.preventDefault();
        if (saving) return;
        saving = true;
        call<{ id: number }>("POST", "", {
            type: form.type,
            title: form.title,
            channelId: form.channelId,
            startsAt: form.startsAt ? new Date(form.startsAt).toISOString() : null,
            weekdays: form.weekdays,
            agentIds: [...form.agentIds],
            peopleIds: [...form.peopleIds],
            prdPageId: form.prdPageId ? Number(form.prdPageId) : null,
            release: form.release,
        })
            .then((r) => m.route.set(`/collab/ceremonies/${r.id}`))
            .finally(() => (saving = false));
    };
    const picks = (legend: string, list: Array<Named>, chosen: Set<number>) =>
        m(
            "fieldset",
            m("legend", legend),
            list.map((p) =>
                m(
                    "label",
                    m("input", {
                        type: "checkbox",
                        checked: chosen.has(p.id),
                        onchange: () => (chosen.has(p.id) ? chosen.delete(p.id) : chosen.add(p.id)),
                    }),
                    ` ${p.name}`,
                ),
            ),
        );
    return {
        oninit: () => {
            call<Array<Row>>("GET", "", undefined, true).then((r) => ((rows = r), m.redraw()));
            if (m.route.param("new")) openForm();
        },
        view: () =>
            m(
                ".Ceremonies",
                m("style", CSS),
                m("h2", "Ceremonies"),
                !options && m("button", { type: "button", onclick: openForm }, "New ceremony"),
                options &&
                    m(
                        "section",
                        { "aria-label": "New ceremony" },
                        m("h3", "New ceremony"),
                        m(
                            "form",
                            { onsubmit: save },
                            m(
                                "label",
                                "Type",
                                m(
                                    "select",
                                    { name: "type", value: form.type, onchange: (e: Event) => (form.type = value(e)) },
                                    Object.entries(TYPES).map(([k, v]) => m("option", { value: k }, v)),
                                ),
                            ),
                            m("label", "Title", m("input", { name: "title", required: true, value: form.title, oninput: (e: Event) => (form.title = value(e)) })),
                            m(
                                "label",
                                "Channel (its members can open and join)",
                                m(
                                    "select",
                                    { name: "channel", value: form.channelId, onchange: (e: Event) => (form.channelId = value(e)) },
                                    options.channels.map((c) => m("option", { value: c.id }, `#${c.name}${c.private ? " (private)" : ""}`)),
                                ),
                            ),
                            m("label", "Start (empty means in one hour)", m("input", { name: "start", type: "datetime-local", value: form.startsAt, oninput: (e: Event) => (form.startsAt = value(e)) })),
                            m("label", m("input", { type: "checkbox", checked: form.weekdays, onchange: () => (form.weekdays = !form.weekdays) }), " Repeat every weekday"),
                            picks("Agents", options.agents, form.agentIds),
                            picks("People", options.people, form.peopleIds),
                            form.type == "design" &&
                                m(
                                    "label",
                                    "PRD page",
                                    m(
                                        "select",
                                        { name: "prd", value: form.prdPageId, onchange: (e: Event) => (form.prdPageId = value(e)) },
                                        m("option", { value: "" }, "Choose a page"),
                                        options.pages.map((p) => m("option", { value: p.id }, p.title)),
                                    ),
                                ),
                            form.type == "retro" && m("label", "Release (the label on its work items)", m("input", { name: "release", value: form.release, oninput: (e: Event) => (form.release = value(e)) })),
                            m("button", { type: "submit", disabled: saving }, "Schedule"),
                        ),
                    ),
                rows == null
                    ? m("p", "Loading…")
                    : rows.length == 0
                      ? m("p", "No ceremonies yet.")
                      : m(
                            "ul",
                            rows.map((r) =>
                                m("li", link(`/collab/ceremonies/${r.id}`, r.title), ` · ${TYPES[r.type]} · ${new Date(r.startsAt).toLocaleString()} · ${r.status}`),
                            ),
                        ),
            ),
    };
};

/** One ceremony: who is there, the thread, drawings, decisions, lessons and action items. */
const CeremonyPage: m.ClosureComponent<{ id: string }> = (vnode) => {
    const id = vnode.attrs.id;
    let c: Ceremony | null = null,
        problem = "",
        timer: number | undefined,
        busy = false,
        listening = false,
        spoken = 0,
        caption = "";
    const draft = { post: "", agent: 0, question: "", item: "", owner: 0, lessonAgent: 0, lesson: "" };
    const edits: Record<number, string> = {};

    const listen = () => {
        if (!listening || !c) return;
        for (const msg of c.messages.filter((x) => x.agent && x.id > spoken)) {
            caption = `${shortName(msg.author)}: ${msg.text}`;
            if (window.speechSynthesis) speechSynthesis.speak(new SpeechSynthesisUtterance(caption));
        }
        spoken = c.messages.at(-1)?.id ?? 0;
    };
    const load = () =>
        call<Ceremony>("GET", `/${id}`, undefined, true)
            .then((r) => {
                c = r;
                problem = "";
                listen();
                m.redraw();
            })
            .catch((e: any) => {
                c = null;
                problem = e?.code == 403 ? (e?.response?.message ?? "You don't have access to this ceremony") : "This ceremony couldn't be loaded.";
                if (e?.code == 403) clearInterval(timer);
                m.redraw();
            });
    const act = (method: string, path: string, body?: object, done?: () => void) => {
        busy = true;
        return call(method, `/${id}${path}`, body)
            .then(() => done?.())
            .finally(() => {
                busy = false;
                load();
            });
    };
    const stopListening = () => {
        listening = false;
        caption = "";
        window.speechSynthesis?.cancel();
    };
    const button = (label: string, onclick: () => void, extra: object = {}) => m("button", { type: "button", onclick, disabled: busy, ...extra }, label);
    const chooser = (label: string, list: Array<Named>, chosen: number, pick: (n: number) => void) =>
        m(
            "label",
            label,
            m(
                "select",
                { "aria-label": label, value: chosen, onchange: (e: Event) => pick(Number(value(e))) },
                list.map((a) => m("option", { value: a.id }, shortName(a.name))),
            ),
        );
    const field = (label: string, text: string, set: (s: string) => void) =>
        m("label", label, m("input", { "aria-label": label, value: text, oninput: (e: Event) => set(value(e)) }));
    const form = (submit: () => void, ...children: Array<m.Children>) =>
        m("form", { onsubmit: (e: Event) => (e.preventDefault(), submit()) }, ...children);

    const proposal = (p: Proposal) =>
        m(
            "li",
            { key: p.id },
            p.agent ? `${shortName(p.agent)}: ` : "",
            p.text,
            ` (proposed by ${shortName(p.by)}) `,
            m("strong", p.status == "proposed" ? "Proposed" : p.status == "accepted" ? "Accepted" : "Rejected"),
            c!.isOrganizer &&
                p.status == "proposed" &&
                m(
                    "div",
                    p.kind == "lesson" &&
                        field(`Edit lesson ${p.id}`, edits[p.id] ?? p.text, (s) => (edits[p.id] = s)),
                    button("Accept", () => act("POST", `/proposals/${p.id}`, { accept: true, text: edits[p.id] }), { "aria-label": `Accept: ${p.text}` }),
                    button("Reject", () => act("POST", `/proposals/${p.id}`, { accept: false }), { "aria-label": `Reject: ${p.text}` }),
                ),
        );

    return {
        oninit: () => {
            load();
            timer = window.setInterval(() => !document.hidden && load(), 3000);
        },
        onremove: () => (clearInterval(timer), stopListening()),
        view: () => {
            if (!c) return m(".Ceremonies", m("style", CSS), m("p", { role: "status" }, problem || "Loading…"), problem && link("/collab/ceremonies", "All ceremonies"));
            const accepted = c.agents.filter((a) => a.status == "Accepted");
            draft.agent ||= accepted[0]?.id ?? 0;
            draft.lessonAgent ||= accepted[0]?.id ?? 0;
            draft.owner ||= c.owners[0]?.id ?? 0;
            const open = c.status != "ended";
            const lessons = c.proposals.filter((p) => p.kind == "lesson");
            return m(
                ".Ceremonies",
                m("style", CSS),
                link("/collab/ceremonies", "← All ceremonies"),
                m("h2", c.title),
                m(
                    "p",
                    `${TYPES[c.type]} · #${c.channel} · ${new Date(c.startsAt).toLocaleString()}${c.weekdays ? " · every weekday" : ""}${c.release ? ` · release ${c.release}` : ""} · `,
                    m("strong", c.cancelled ? "Cancelled" : c.status == "scheduled" ? "Scheduled" : c.status == "running" ? "Running" : c.status == "missed" ? "Missed" : "Ended"),
                ),
                !c.joined && button("Join", () => act("POST", "/join")),
                c.isOrganizer && c.status == "scheduled" && !c.cancelled && button(busy ? "Starting…" : "Start now", () => act("POST", "/start")),
                c.isOrganizer && c.status == "running" && button("End", () => act("POST", "/end")),
                c.isOrganizer && c.status == "scheduled" && c.weekdays && button("Stop repeating", () => act("POST", "/stop-repeating")),
                button(listening ? "Stop listening" : "Listen", () => {
                    if (listening) return stopListening();
                    listening = true;
                    spoken = c!.messages.at(-1)?.id ?? 0;
                }),
                c.notesPageId && m("p", link(`/workiq/wiki/page/${c.notesPageId}`, "Open the notes in the wiki")),
                m(
                    "section",
                    m("h3", "Attendees"),
                    m("ul", c.agents.map((a) => m("li", `${a.name}: ${a.status}`)), c.people.map((p) => m("li", `${p.name}: ${p.status}`))),
                ),
                c.turns > 0 && m("p", { role: "status" }, `Turn ${c.turn} of ${c.turns}`),
                m(
                    "section",
                    m("h3", "Thread"),
                    m(
                        "div",
                        { "aria-live": "polite", role: "log" },
                        c.messages.length == 0 && m("p", "Nothing yet."),
                        c.messages.map((msg) =>
                            m(
                                "article",
                                { key: msg.id },
                                m("h4", msg.author),
                                m("p", { style: "white-space:pre-wrap" }, msg.text),
                                msg.sections.map((s) => [
                                    m("strong", s.heading),
                                    s.items.length ? m("ul", s.items.map(itemLine)) : m("p", "Nothing to report"),
                                ]),
                            ),
                        ),
                    ),
                    open &&
                        c.joined && [
                            form(
                                () => draft.question.trim() && act("POST", "/ask", { agentId: draft.agent, text: draft.question }, () => (draft.question = "")),
                                chooser("Ask which agent", accepted, draft.agent, (n) => (draft.agent = n)),
                                field("Question", draft.question, (s) => (draft.question = s)),
                                m("button", { type: "submit", disabled: busy }, "Ask"),
                            ),
                            form(
                                () => draft.post.trim() && act("POST", "/messages", { text: draft.post }, () => (draft.post = "")),
                                field(c.type == "design" ? "Message (start with Decision: or Question: to add one)" : "Message", draft.post, (s) => (draft.post = s)),
                                m("button", { type: "submit", disabled: busy }, "Send"),
                            ),
                        ],
                ),
                c.drawings.length > 0 &&
                    m(
                        "section",
                        m("h3", "Drawings"),
                        c.drawings.map((d) => [
                            m("h4", d.title),
                            // an image, so nothing inside the drawing can run
                            m("img", { src: `data:image/svg+xml;charset=utf-8,${encodeURIComponent(d.svg)}`, alt: `${d.title} diagram: ${d.outline.join("; ")}` }),
                            m("ol", { "aria-label": `${d.title} outline` }, d.outline.map((o) => m("li", o))),
                            d.fileId ? link(`/workiq/file/${d.fileId}`, `Open in WorkIQ: ${d.title}`) : m("p", "Not saved as a file."),
                        ]),
                    ),
                c.type == "design" &&
                    m(
                        "section",
                        m("h3", "Outcomes"),
                        m("h4", "Decisions"),
                        m("ul", c.proposals.filter((p) => p.kind == "decision").map(proposal)),
                        m("h4", "Open questions"),
                        m("ul", c.proposals.filter((p) => p.kind == "question").map((p) => m("li", p.text))),
                    ),
                c.type == "retro" &&
                    m(
                        "section",
                        m("h3", "Lessons"),
                        m("ul", lessons.map(proposal)),
                        open &&
                            c.joined &&
                            form(
                                () => draft.lesson.trim() && act("POST", "/lessons", { agentId: draft.lessonAgent, text: draft.lesson }, () => (draft.lesson = "")),
                                chooser("Lesson for", accepted, draft.lessonAgent, (n) => (draft.lessonAgent = n)),
                                field("New lesson", draft.lesson, (s) => (draft.lesson = s)),
                                m("button", { type: "submit", disabled: busy }, "Propose lesson"),
                            ),
                        m("h4", "Agent memory"),
                        c.memory.length == 0 && m("p", "No lessons yet."),
                        m(
                            "ul",
                            c.memory.map((l) =>
                                m(
                                    "li",
                                    { key: l.id },
                                    `${shortName(l.agent)}: ${l.text} (from ${l.source})`,
                                    l.verdict && m("strong", l.verdict == "helped" ? " · Helped" : " · Did not help"),
                                    c!.isOrganizer && [
                                        " ",
                                        !l.fromThis && button("Helped", () => act("PUT", `/lessons/${l.id}`, { verdict: "helped" })),
                                        !l.fromThis && button("Did not help", () => act("PUT", `/lessons/${l.id}`, { verdict: "not-helped" })),
                                        button("Remove", () => act("DELETE", `/lessons/${l.id}`), { "aria-label": `Remove lesson: ${l.text}` }),
                                    ],
                                ),
                            ),
                        ),
                    ),
                m(
                    "section",
                    m("h3", "Action items"),
                    m("p", "Saved in the work tracker."),
                    m(
                        "ul",
                        c.items.map((i) =>
                            m(
                                "li",
                                { key: i.id },
                                i.restricted ? i.title : [link(`/work?item=${i.id}`, `${i.key} ${i.title}`), ` · ${shortName(i.owner ?? "")} · ${i.status}`],
                                !i.restricted &&
                                    (c!.isOrganizer || i.ownerId == c!.me) &&
                                    m(
                                        "select",
                                        { "aria-label": `Status of ${i.title}`, value: i.status, onchange: (e: Event) => act("PUT", `/items/${i.id}`, { status: value(e) }) },
                                        STATUSES.map((s) => m("option", { value: s }, s)),
                                    ),
                            ),
                        ),
                    ),
                    c.joined &&
                        form(
                            () => draft.item.trim() && act("POST", "/items", { title: draft.item, ownerId: draft.owner }, () => (draft.item = "")),
                            field("Action item", draft.item, (s) => (draft.item = s)),
                            chooser("Owner", c.owners, draft.owner, (n) => (draft.owner = n)),
                            m("button", { type: "submit", disabled: busy }, "Add action item"),
                        ),
                ),
                listening && m("p", { "data-caption": true }, caption || "Listening. The next agent message will show here."),
            );
        },
    };
};

export const CollabCeremonies: m.ClosureComponent = () => ({
    view: () => {
        const id = m.route.param("id");
        return id ? m(CeremonyPage, { key: `ceremony-${id}`, id }) : m("div", { style: "height:100%" }, [m(CeremonyList, { key: "list" })]);
    },
});
