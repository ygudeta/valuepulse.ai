import m from "mithril";
import { $U } from "@core/utilities";

/**
 * Work items made from a recording's action items or a chat message, and the cards and previews of items in chat.
 * Every rule (who may create, who sees the source, no duplicates, who sees a typed key) is decided by the server;
 * this file only shows what the server returned.
 */

const tx = (s: string) => s;
const q = <T,>(method: string, url: string, body?: object) => $U.http.query<T>({ method, url, ...(body ? { body } : {}), background: true } as any);
const fail = (e: any) => $U.toast.open({ type: "error", message: e?.message || tx("Something went wrong.") });
const ok = (message: string) => $U.toast.open({ type: "success", message });
const STATUS: Record<string, string> = { Backlog: "Backlog", InProgress: "In progress", InReview: "In review", Done: "Done" };
const mmss = (s: number) => `${Math.floor(s / 60)}:${String(Math.floor(s % 60)).padStart(2, "0")}`;
const LAST_PROJECT = "work.lastProject";

type Project = { id: string; name: string; key: string };
type Choice = { id: string; name: string; kind: "person" | "agent" };
export type Card = { id: string; key: string; title: string; status: string; projectName?: string | null; assignee?: { id: string; name: string; kind: string } | null };
type Existing = { key?: string | null; status?: string | null; itemId?: string | null; title?: string | null };
type Row = {
    hash: string;
    task: string;
    owner?: string | null;
    dueText?: string | null;
    dueDate?: string | null;
    at?: number | null;
    assigneeId?: string | null;
    assigneeName?: string | null;
    assigneeKind?: string | null;
    ownerNotMatched: boolean;
    dueUnclear: boolean;
    created?: Existing | null;
};
type RecordingData = { recording: { id: string; title: string }; canCreate: boolean; rows: Array<Row>; projects: Array<Project>; assignees: Array<Choice> };

const itemHref = (key: string) => `/workiq/work?item=${encodeURIComponent(key)}`;
const chipClass = "vp:inline-flex vp:items-center vp:gap-1 vp:rounded-full vp:border vp:border-base-300 vp:bg-base-200 vp:px-2 vp:py-0.5 vp:text-xs vp:no-underline";
const overlay = "vp:fixed vp:inset-0 vp:z-50 vp:flex vp:items-center vp:justify-center vp:bg-black/50 vp:p-2";
const panel = "vp:bg-base-100 vp:text-base-content vp:rounded-box vp:shadow-xl vp:p-4 vp:w-full vp:max-h-[92vh] vp:overflow-auto";
const field = "vp:input vp:input-sm vp:input-bordered vp:w-full";

const assigneeOptions = (list: Array<Choice>, picked?: string | null) => [
    <option value="" selected={!picked}>
        {tx("Unassigned")}
    </option>,
    <optgroup label={tx("People")}>
        {list.filter((x) => x.kind == "person").map((x) => (
            <option value={x.id} selected={picked == x.id}>
                {x.name}
            </option>
        ))}
    </optgroup>,
    <optgroup label={tx("AI agents")}>
        {list.filter((x) => x.kind == "agent").map((x) => (
            <option value={x.id} selected={picked == x.id}>
                {x.name}
            </option>
        ))}
    </optgroup>,
];

const projectOptions = (list: Array<Project>, picked: string) => [
    <option value="" selected={!picked}>
        {tx("Choose a project")}
    </option>,
    ...list.map((p) => (
        <option value={p.id} selected={picked == p.id}>
            {p.key} · {p.name}
        </option>
    )),
];

/** a dialog that keeps the focus inside, closes on Escape and gives the focus back */
const Dialog: m.ClosureComponent<{ label: string; wide?: boolean; onClose: () => void }> = () => {
    let back: HTMLElement | null = null;
    return {
        oncreate: ({ dom }) => {
            back = document.activeElement as HTMLElement | null;
            (dom.querySelector("input:not([disabled]),select,textarea,button") as HTMLElement | null)?.focus();
        },
        onremove: () => back?.focus?.(),
        view: ({ attrs, children }) => (
            <div
                class={overlay}
                onkeydown={(e: KeyboardEvent) => {
                    if (e.key == "Escape") return void (e.stopPropagation(), attrs.onClose());
                    if (e.key != "Tab") return;
                    const box = (e.currentTarget as HTMLElement).querySelectorAll<HTMLElement>("input:not([disabled]),select:not([disabled]),textarea,button:not([disabled]),a[href]");
                    if (!box.length) return;
                    const first = box[0],
                        last = box[box.length - 1];
                    if (e.shiftKey && document.activeElement == first) (e.preventDefault(), last.focus());
                    else if (!e.shiftKey && document.activeElement == last) (e.preventDefault(), first.focus());
                }}
            >
                <div class={`${panel} ${attrs.wide ? "vp:max-w-5xl" : "vp:max-w-lg"}`} role="dialog" aria-modal="true" aria-label={attrs.label} data-work-source-dialog>
                    {children}
                </div>
            </div>
        ),
    };
};

// ---------------------------------------------------------------- journey A: a recording's action items

export const recItems = {
    id: "",
    data: null as RecordingData | null,
    async load(id: string) {
        recItems.id = id;
        try {
            const d = await q<RecordingData>("GET", `/work-tracker/sources/recordings/${id}/items`);
            if (recItems.id == id) recItems.data = d;
        } catch {
            if (recItems.id == id) recItems.data = null; // no Work access, or no recording access: nothing is offered
        }
        m.redraw();
    },
    /** the item already made from this action item, matched by its text */
    chip: (task: string) => recItems.data?.rows.find((r) => r.task == task.trim())?.created ?? null,
    open: () => (recItems.data?.rows ?? []).filter((r) => !r.created).length,
};

/** The key and status of the item made from an action item. */
export const ActionItemChip: m.Component<{ task: string }> = {
    view: ({ attrs }) => {
        const c = recItems.chip(attrs.task);
        return c?.key ? (
            <a class={chipClass} data-work-chip href={itemHref(c.key)} title={c.title ?? ""}>
                <b>{c.key}</b> {STATUS[c.status ?? ""] ?? c.status}
            </a>
        ) : null;
    },
};

type Draft = { row: Row; checked: boolean; title: string; projectId: string; assigneeId: string; due: string; error?: string };

const ReviewTable: m.ClosureComponent<{ data: RecordingData; onClose: () => void; onDone: () => void }> = ({ attrs }) => {
    const last = localStorage.getItem(LAST_PROJECT) ?? "";
    const preset = attrs.data.projects.some((p) => p.id == last) ? last : "";
    const drafts: Array<Draft> = attrs.data.rows
        .filter((r) => !r.created)
        .map((row) => ({
            row,
            title: row.task,
            projectId: preset,
            assigneeId: row.assigneeId ?? "",
            due: row.dueDate ?? "",
            // unsure rows arrive unchecked: an owner nobody matches, no project, or a due text that is not a clear date
            checked: !!preset && !row.ownerNotMatched && !row.dueUnclear,
        }));
    let busy = false,
        summary = "";
    const picked = () => drafts.filter((d) => d.checked);
    const blocked = () => picked().some((d) => !d.projectId || !d.title.trim());
    const confirm = async () => {
        busy = true;
        summary = "";
        try {
            const res = await q<{ results: Array<{ hash: string; ok: boolean; error?: string; existing?: Existing }> }>("POST", `/work-tracker/sources/recordings/${attrs.data.recording.id}/items`, {
                rows: picked().map((d) => ({ hash: d.row.hash, title: d.title.trim(), projectId: Number(d.projectId), assigneeId: d.assigneeId ? Number(d.assigneeId) : null, dueDate: d.due || null })),
            });
            let made = 0;
            for (const r of res.results) {
                const d = drafts.find((x) => x.row.hash == r.hash);
                if (!d) continue;
                if (r.ok) (made++, (d.checked = false), (d.row.created = { key: "…" }));
                else d.error = r.error;
            }
            const last = picked()[0]?.projectId ?? drafts.find((d) => d.projectId)?.projectId;
            if (last) localStorage.setItem(LAST_PROJECT, last);
            if (made) ok(`${made} ${made == 1 ? tx("work item created.") : tx("work items created.")}`);
            await recItems.load(attrs.data.recording.id);
            if (!drafts.some((d) => d.error)) return void (attrs.onDone(), attrs.onClose());
            summary = tx("Some items could not be created. The reason is shown on the row.");
        } catch (e: any) {
            summary = e?.message || tx("Something went wrong.");
        }
        busy = false;
        m.redraw();
    };
    return {
        view: () => (
            m(Dialog, { label: tx("Create work items from action items"), wide: true, onClose: attrs.onClose }, <>
                <h3 class="vp:text-lg vp:font-semibold">{tx("Create work items")}</h3>
                <p class="vp:text-sm vp:opacity-80">{tx("Review each row. Nothing is created until you confirm. Rows we are unsure about are unchecked.")}</p>
                <div class="vp:overflow-x-auto vp:my-2">
                    <table class="vp:table vp:table-sm" data-work-review>
                        <caption class="vp:sr-only">{tx("Action items to create as work items")}</caption>
                        <thead>
                            <tr>
                                <th scope="col">{tx("Create")}</th>
                                <th scope="col">{tx("Title")}</th>
                                <th scope="col">{tx("Project")}</th>
                                <th scope="col">{tx("Assignee")}</th>
                                <th scope="col">{tx("Due date")}</th>
                                <th scope="col">{tx("At")}</th>
                            </tr>
                        </thead>
                        <tbody>
                            {drafts.map((d, i) => (
                                <tr key={d.row.hash} data-row-checked={d.checked}>
                                    <td>
                                        <input type="checkbox" class="vp:checkbox vp:checkbox-sm" aria-label={`${tx("Create")}: ${d.row.task}`} checked={d.checked} onchange={(e: Event) => (d.checked = (e.target as HTMLInputElement).checked)} />
                                    </td>
                                    <td class="vp:min-w-56">
                                        <input type="text" class={field} maxlength={120} aria-label={`${tx("Title")} ${i + 1}`} value={d.title} oninput={(e: Event) => (d.title = (e.target as HTMLInputElement).value)} />
                                        {d.row.ownerNotMatched && <small class="vp:block vp:text-warning">{tx("Owner not matched")}: {d.row.owner}</small>}
                                        {d.row.dueUnclear && <small class="vp:block vp:opacity-70">{tx("Due in the notes")}: {d.row.dueText}</small>}
                                        {d.error && (
                                            <small class="vp:block vp:text-error" role="alert">
                                                {d.error}
                                            </small>
                                        )}
                                    </td>
                                    <td>
                                        <select
                                            class={`${field} vp:select vp:select-sm`}
                                            aria-label={`${tx("Project")} ${i + 1}`}
                                            onchange={(e: Event) => {
                                                d.projectId = (e.target as HTMLSelectElement).value;
                                                if (d.projectId && !d.checked && !d.row.ownerNotMatched && !d.row.dueUnclear) d.checked = true;
                                                if (!d.projectId) d.checked = false;
                                            }}
                                        >
                                            {projectOptions(attrs.data.projects, d.projectId)}
                                        </select>
                                    </td>
                                    <td>
                                        <select class={`${field} vp:select vp:select-sm`} aria-label={`${tx("Assignee")} ${i + 1}`} onchange={(e: Event) => (d.assigneeId = (e.target as HTMLSelectElement).value)}>
                                            {assigneeOptions(attrs.data.assignees, d.assigneeId)}
                                        </select>
                                        {d.assigneeId && attrs.data.assignees.find((x) => x.id == d.assigneeId)?.kind == "agent" && <small class="vp:block">🤖 {tx("AI agent")}</small>}
                                    </td>
                                    <td>
                                        <input type="date" class={field} aria-label={`${tx("Due date")} ${i + 1}`} value={d.due} oninput={(e: Event) => (d.due = (e.target as HTMLInputElement).value)} />
                                    </td>
                                    <td>{d.row.at != null ? mmss(d.row.at) : ""}</td>
                                </tr>
                            ))}
                        </tbody>
                    </table>
                </div>
                {summary && (
                    <p class="vp:text-error vp:text-sm" role="alert">
                        {summary}
                    </p>
                )}
                <div class="vp:flex vp:justify-end vp:gap-2">
                    <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={attrs.onClose}>
                        {tx("Cancel")}
                    </button>
                    <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" disabled={busy || picked().length == 0 || blocked()} onclick={confirm} data-work-confirm>
                        {tx("Confirm")} ({picked().length})
                    </button>
                </div>
                {blocked() && <p class="vp:text-xs vp:opacity-70 vp:text-right">{tx("Pick a project for every checked row.")}</p>}
            </>)
        ),
    };
};

/** "Create items" on a recording's Action items section. Shown only when the server says this person may create. */
export const CreateItemsButton: m.ClosureComponent = () => {
    let open = false;
    return {
        view: () => {
            const d = recItems.data;
            if (!d || !d.canCreate || recItems.open() == 0) return null;
            return (
                <>
                    <button type="button" class="vp:btn vp:btn-xs vp:btn-outline" data-create-items onclick={() => (open = true)}>
                        {tx("Create items")} ({recItems.open()})
                    </button>
                    {open && m(ReviewTable, { data: d, onClose: () => (open = false), onDone: () => (open = false) })}
                </>
            );
        },
    };
};

// ---------------------------------------------------------------- journey B: a chat message

type FormData = { canCreate: boolean; title: string; description: string; created?: Existing | null; projects: Array<Project>; assignees: Array<Choice> };
/** An action item of a PulseIQ answer: what its "Add as work card" button carries (the server checks the source again). */
export type AnswerItem = { kind: string; sourceId: string; second?: number | null; text: string; owner?: string; due?: string; cite?: string };
const form = { open: 0, data: null as FormData | null, answer: null as AnswerItem | null, title: "", description: "", projectId: "", assigneeId: "", due: "", error: "", busy: false, onMade: (() => {}) as () => void };

/** "Add as work card" in an answer: opens the prefilled review form; nothing is created until Confirm. */
export const openCreateFromAnswer = async (item: AnswerItem) => {
    // outside the chat page nothing mounts the form, so it gets its own mount point (once)
    if (!document.getElementById("answer-work-host")) {
        const host = document.createElement("div");
        host.id = "answer-work-host";
        document.body.appendChild(host);
        m.mount(host, WorkItemHost);
    }
    try {
        const qs = new URLSearchParams({ kind: item.kind, sourceId: item.sourceId, text: item.text, owner: item.owner ?? "", due: item.due ?? "" });
        const d = await q<FormData & { assigneeId?: string | null; dueDate?: string | null }>("GET", `/work-tracker/sources/answers/form?${qs}`);
        if (d.created?.key) return void ok(`${tx("Already created as")} ${d.created.key}.`);
        const last = localStorage.getItem(LAST_PROJECT) ?? "";
        Object.assign(form, { open: -1, data: d, answer: item, title: d.title, description: `${d.description}${item.cite ? `\n${item.cite}` : ""}`, projectId: d.projects.some((p) => p.id == last) ? last : "", assigneeId: d.assigneeId ?? "", due: d.dueDate ?? "", error: "", busy: false, onMade: () => {} });
    } catch (e) {
        fail(e);
    }
    m.redraw();
};

export const openCreateFromMessage = async (messageId: number, onMade: () => void) => {
    try {
        const d = await q<FormData>("GET", `/work-tracker/sources/messages/${messageId}`);
        if (d.created?.key) return void ok(`${tx("Already created as")} ${d.created.key}.`);
        const last = localStorage.getItem(LAST_PROJECT) ?? "";
        Object.assign(form, { open: messageId, data: d, answer: null, title: d.title, description: d.description, projectId: d.projects.some((p) => p.id == last) ? last : "", assigneeId: "", due: "", error: "", busy: false, onMade });
    } catch (e) {
        fail(e);
    }
    m.redraw();
};

const submitMessage = async () => {
    form.busy = true;
    form.error = "";
    try {
        const common = {
            title: form.title.trim(),
            description: form.description,
            projectId: Number(form.projectId),
            assigneeId: form.assigneeId ? Number(form.assigneeId) : null,
            dueDate: form.due || null,
        };
        const a = form.answer;
        const r = a
            ? await q<{ created: Card }>("POST", `/work-tracker/sources/answers/item`, { ...common, kind: a.kind, sourceId: a.sourceId, second: a.second ?? null, text: a.text, cite: a.cite, owner: a.owner, dueText: a.due })
            : await q<{ created: Card }>("POST", `/work-tracker/sources/messages/${form.open}/item`, common);
        localStorage.setItem(LAST_PROJECT, form.projectId);
        ok(`${tx("Created")} ${r.created.key}.`);
        const done = form.onMade;
        form.open = 0;
        done();
    } catch (e: any) {
        form.error = e?.message || tx("Something went wrong.");
    }
    form.busy = false;
    m.redraw();
};

/** Mounted once on the chat page: the "Create item" form. */
export const WorkItemHost: m.Component = {
    view: () =>
        form.open && form.data ? (
            m(Dialog, { label: form.answer ? tx("Create work item from answer") : tx("Create work item from message"), onClose: () => ((form.open = 0), m.redraw()) }, <>
                <h3 class="vp:text-lg vp:font-semibold">{tx("Create item")}</h3>
                <p class="vp:text-sm vp:opacity-80">{tx("Nothing is created until you confirm.")}</p>
                <div class="vp:grid vp:gap-2 vp:my-2">
                    <label>
                        <span class="vp:text-sm">{tx("Title")}</span>
                        <input type="text" class={field} maxlength={120} value={form.title} oninput={(e: Event) => (form.title = (e.target as HTMLInputElement).value)} />
                    </label>
                    <label>
                        <span class="vp:text-sm">{tx("Description")}</span>
                        <textarea class="vp:textarea vp:textarea-bordered vp:w-full" rows={4} value={form.description} oninput={(e: Event) => (form.description = (e.target as HTMLTextAreaElement).value)} />
                    </label>
                    <label>
                        <span class="vp:text-sm">{tx("Project")}</span>
                        <select class={`${field} vp:select vp:select-sm`} onchange={(e: Event) => (form.projectId = (e.target as HTMLSelectElement).value)}>
                            {projectOptions(form.data.projects, form.projectId)}
                        </select>
                    </label>
                    <label>
                        <span class="vp:text-sm">{tx("Assignee")}</span>
                        <select class={`${field} vp:select vp:select-sm`} onchange={(e: Event) => (form.assigneeId = (e.target as HTMLSelectElement).value)}>
                            {assigneeOptions(form.data.assignees, form.assigneeId)}
                        </select>
                    </label>
                    <label>
                        <span class="vp:text-sm">{tx("Due date")}</span>
                        <input type="date" class={field} value={form.due} oninput={(e: Event) => (form.due = (e.target as HTMLInputElement).value)} />
                    </label>
                </div>
                {form.error && (
                    <p class="vp:text-error vp:text-sm" role="alert">
                        {form.error}
                    </p>
                )}
                <div class="vp:flex vp:justify-end vp:gap-2">
                    <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={() => (form.open = 0)}>
                        {tx("Cancel")}
                    </button>
                    <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" data-work-confirm disabled={form.busy || !form.projectId || !form.title.trim()} onclick={submitMessage}>
                        {tx("Confirm")}
                    </button>
                </div>
            </>)
        ) : null,
};

// ---------------------------------------------------------------- cards under messages and previews of typed keys

type Context = { card?: Card | null; previews: Array<Card> };
export const chatWork = {
    ctx: new Map<number, Context>(),
    asked: new Map<number, string>(),
    canCreate: false,
    queue: new Map<string, Set<number>>(),
    timer: 0,
    /** called while a message is drawn: asks the server, once per message text, what to show under it */
    want(channelId: string, msg: { id: number; body: string }) {
        const sig = `${channelId}|${msg.body}`;
        if (chatWork.asked.get(msg.id) == sig) return;
        chatWork.asked.set(msg.id, sig);
        if (!chatWork.queue.has(channelId)) chatWork.queue.set(channelId, new Set());
        chatWork.queue.get(channelId)!.add(msg.id);
        clearTimeout(chatWork.timer);
        chatWork.timer = window.setTimeout(chatWork.flush, 60);
    },
    async flush() {
        const jobs = [...chatWork.queue.entries()];
        chatWork.queue.clear();
        for (const [channelId, ids] of jobs) {
            try {
                const r = await q<{ canCreate: boolean; messages: Record<string, Context> }>("POST", `/work-tracker/sources/chat/${channelId}/context`, { messageIds: [...ids] });
                chatWork.canCreate = r.canCreate;
                for (const id of ids) {
                    const c = r.messages[String(id)];
                    if (c) chatWork.ctx.set(id, c);
                    else chatWork.ctx.delete(id);
                }
            } catch {
                for (const id of ids) chatWork.ctx.delete(id);
            }
        }
        m.redraw();
    },
    again(channelId: string, id: number) {
        chatWork.asked.delete(id);
        chatWork.want(channelId, { id, body: "" });
    },
    has: (id: number) => !!chatWork.ctx.get(id)?.card,
};

const WorkCard: m.Component<{ card: Card; label?: string }> = {
    view: ({ attrs: { card, label } }) => (
        <a class={`${chipClass} vp:flex-wrap`} data-work-card href={itemHref(card.key)}>
            <i class="vp:i-[solar--checklist-minimalistic-linear]" aria-hidden="true" />
            <span class="vp:sr-only">{label ?? tx("Work item")}: </span>
            <b>{card.key}</b>
            <span>{card.title}</span>
            <span class="vp:opacity-70">{STATUS[card.status] ?? card.status}</span>
            {card.assignee && <span class="vp:opacity-70">· {card.assignee.kind == "agent" ? "🤖 " : ""}{card.assignee.name}</span>}
        </a>
    ),
};

/** Under a message: the card of the item made from it, and a preview for each typed key the reader may see. */
export const MessageWork: m.Component<{ channelId: string; msg: { id: number; body: string } }> = {
    view: ({ attrs }) => {
        chatWork.want(attrs.channelId, attrs.msg);
        const c = chatWork.ctx.get(attrs.msg.id);
        if (!c || (!c.card && c.previews.length == 0)) return null;
        return (
            <div class="vp:flex vp:flex-col vp:gap-1 vp:my-1" data-work-context>
                {c.card && m(WorkCard, { card: c.card, label: tx("Created work item") })}
                {c.previews.map((p) => m(WorkCard, { card: p, label: tx("Preview of work item") }))}
            </div>
        );
    },
};
