import m from "mithril";
import { api } from "./cards";
import type { Item, Project, Who } from "./model";

/**
 * What Work offers on every WorkIQ page: quick add (Tab+Q or Q), the shortcut list (?), list keys, and undo with its
 * toast. It draws itself beside the app, so no page has to include it.
 */

const SINGLE_KEYS = "vp_work_single_keys",
    LAST_PROJECT = "vp_work_quick_project";
const read = (key: string) => {
    try {
        return localStorage.getItem(key);
    } catch {
        return null;
    }
};
const write = (key: string, value: string) => {
    try {
        localStorage.setItem(key, value);
    } catch {}
};
export const localToday = () => new Date().toLocaleDateString("en-CA");

/** Tells the open Work views (and the inbox count) to load again; "page" when the board has already reloaded itself. */
export const changed = (from?: string) => window.dispatchEvent(new CustomEvent("work:changed", { detail: from }));

// ------------------------------------------------------------------ undo

/** Each entry is what one action changed: one batch from the server, or several for a bulk edit. */
const undoStack: Array<Array<string>> = [];
let toast: { text: string; undo: boolean; href?: string } | null = null,
    toastTimer: any;

const say = (text: string, undo = false, href = "") => {
    mount();
    toast = { text, undo, href };
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => ((toast = null), m.redraw()), 10000);
    m.redraw();
};
/** What the server said it changed can now be undone; nothing is offered when it named no batch. */
export const remember = (batches: Array<string | null | undefined>, text: string) => {
    const named = batches.filter((b): b is string => !!b);
    if (!named.length) return;
    undoStack.push(named);
    say(text, true);
};
/** One change to one item. */
export const changeItem = async (item: Pick<Item, "id" | "key">, change: Record<string, unknown>) => {
    const saved = await api<{ undoBatch?: string }>(`/work-tracker/items/${item.id}`, "PATCH", change);
    remember([saved?.undoBatch], `${item.key} changed`);
};
export const undoLast = async () => {
    const batches = undoStack.pop();
    if (!batches) return;
    try {
        await api("/work-tracker/undo", "POST", { batches });
        say("Change undone");
    } catch (e: any) {
        say(e?.response?.message || "That couldn't be undone.");
    }
    changed();
};

// ------------------------------------------------------------------ dialogs

type Dialog = { kind: "add" } | { kind: "help" } | { kind: "assign" | "due"; item: { id: string; key: string } };
let dialog: Dialog | null = null,
    opener: HTMLElement | null = null,
    projects: Array<Project> = [],
    people: Array<Who> = [],
    me = "",
    canWrite = true,
    saving = false,
    error = "",
    form = { title: "", projectId: "", assigneeId: "0", dueDate: "" },
    value = "";
export const singleKeys = () => read(SINGLE_KEYS) !== "off";

const close = () => {
    dialog = null;
    error = "";
    opener?.isConnected && opener.focus();
    m.redraw();
};
const open = async (next: Dialog) => {
    mount();
    opener = document.activeElement as HTMLElement | null;
    dialog = next;
    error = "";
    value = "";
    m.redraw();
    if (next.kind === "help") return;
    try {
        if (next.kind === "add") {
            form = { title: "", projectId: form.projectId, assigneeId: "", dueDate: "" };
            const r = await api<{ projects: Array<Project>; canWrite: boolean; me: string }>("/work-tracker/projects");
            projects = r.projects.filter((p) => !p.archived);
            canWrite = r.canWrite;
            me = r.me;
            const last = read(LAST_PROJECT);
            if (!projects.some((p) => p.id === form.projectId)) form.projectId = projects.find((p) => p.id === last)?.id ?? projects[0]?.id ?? "";
            form.assigneeId = me;
        }
        people = await api<Array<Who>>("/work-tracker/assignees?limit=500");
    } catch (e: any) {
        error = e?.response?.message || "Something went wrong. Try again.";
    }
    m.redraw();
};
export const openQuickAdd = () => open({ kind: "add" });
export const openShortcuts = () => open({ kind: "help" });

const submit = async (e: Event, fn: () => Promise<void>) => {
    e.preventDefault();
    if (saving) return;
    saving = true;
    error = "";
    try {
        await fn();
        close();
        changed();
    } catch (x: any) {
        error = x?.response?.message || "Something went wrong. Try again.";
    } finally {
        saving = false;
        m.redraw();
    }
};

const add = () =>
    api<Item>("/work-tracker/items", "POST", {
        title: form.title,
        projectId: Number(form.projectId),
        assigneeId: Number(form.assigneeId),
        dueDate: form.dueDate,
    }).then((item) => {
        write(LAST_PROJECT, form.projectId);
        say(`Created ${item.key}`, false, `/workiq/work?project=${item.projectId}&item=${item.key}`);
    });

const field = (name: string, control: m.Children) => (
    <label data-field>
        <span>{name}</span>
        {control}
    </label>
);
const select = (current: string, set: (v: string) => void, options: m.Children, attrs: Record<string, unknown> = {}) =>
    m("select.vp:select.vp:select-sm", { ...attrs, value: current, onchange: (e: Event) => set((e.target as HTMLSelectElement).value) }, options);
const input = (current: string, set: (v: string) => void, attrs: Record<string, unknown>) =>
    m("input.vp:input.vp:input-sm", { ...attrs, value: current, oninput: (e: Event) => set((e.target as HTMLInputElement).value) });
const assignees = () => [<option value="0">Unassigned</option>, people.map((p) => <option value={p.id}>{p.name}</option>)];
const send = (text: string) => (
    <button type="submit" class="vp:btn vp:btn-sm vp:btn-primary" aria-disabled={saving ? "true" : "false"}>
        {text}
    </button>
);

const SHORTCUTS: Array<[string, string]> = [
    ["Tab + Q, or Q", "Add a work item"],
    ["?", "Show this list"],
    ["J / K", "Next or previous row"],
    ["Enter", "Open the row's item"],
    ["X", "Select the row"],
    ["A", "Assign the row's item"],
    ["D", "Set its due date"],
    ["G then M", "Go to My work"],
    ["G then I", "Go to Inbox"],
    ["Ctrl or ⌘ + Z", "Undo your last change"],
    ["Esc", "Close"],
];

const body = (d: Dialog) => {
    if (d.kind === "help")
        return [
            <table data-shortcuts>
                <tbody>
                    {SHORTCUTS.map(([keys, what]) => (
                        <tr>
                            <th scope="row">
                                <kbd>{keys}</kbd>
                            </th>
                            <td>{what}</td>
                        </tr>
                    ))}
                </tbody>
            </table>,
            <label data-check>
                <input
                    type="checkbox"
                    class="vp:checkbox vp:checkbox-sm"
                    checked={singleKeys()}
                    onchange={(e: Event) => write(SINGLE_KEYS, (e.target as HTMLInputElement).checked ? "on" : "off")}
                />
                <span>Single-key shortcuts (? always opens this list)</span>
            </label>,
        ];
    if (d.kind === "add") {
        if (!canWrite) return <p>You can read work items but not add them.</p>;
        return (
            <form onsubmit={(e: Event) => submit(e, add)}>
                {field("Title", input(form.title, (v) => (form.title = v), { name: "title", required: true, maxlength: 200 }))}
                {field(
                    "Project",
                    select(form.projectId, (v) => (form.projectId = v), projects.map((p) => <option value={p.id}>{p.name}</option>), { name: "project", required: true }),
                )}
                {field("Assignee", select(form.assigneeId, (v) => (form.assigneeId = v), assignees(), { name: "assignee" }))}
                {field("Due date", input(form.dueDate, (v) => (form.dueDate = v), { name: "dueDate", type: "date" }))}
                {send("Add item")}
            </form>
        );
    }
    return (
        <form onsubmit={(e: Event) => submit(e, () => changeItem(d.item, d.kind === "assign" ? { assigneeId: Number(value || "0") } : { dueDate: value }))}>
            {d.kind === "assign"
                ? field("Assignee", select(value || "0", (v) => (value = v), assignees(), { name: "assignee" }))
                : field("Due date (empty clears it)", input(value, (v) => (value = v), { name: "dueDate", type: "date" }))}
            {send("Save")}
        </form>
    );
};

const Overlay: m.Component = {
    view: () => [
        dialog &&
            (() => {
                const d = dialog,
                    title =
                        d.kind === "add" ? "Quick add" : d.kind === "help" ? "Keyboard shortcuts" : d.kind === "assign" ? `Assign ${d.item.key}` : `Due date of ${d.item.key}`;
                return (
                    <div
                        data-backdrop
                        onclick={(e: MouseEvent) => {
                            if (e.target === e.currentTarget) close();
                        }}
                    >
                        <section
                            data-dialog
                            role="dialog"
                            aria-modal="true"
                            aria-label={title}
                            tabindex="-1"
                            oncreate={(v: m.VnodeDOM) => (v.dom as HTMLElement).focus()}
                            onkeydown={(e: KeyboardEvent) => {
                                // Tab stays inside the dialog
                                if (e.key !== "Tab") return;
                                const all = [...(e.currentTarget as HTMLElement).querySelectorAll<HTMLElement>("input, select, button")];
                                const at = all.indexOf(document.activeElement as HTMLElement);
                                if (e.shiftKey ? at <= 0 : at === all.length - 1) (e.preventDefault(), all[e.shiftKey ? all.length - 1 : 0]?.focus());
                            }}
                        >
                            <header>
                                <h2>{title}</h2>
                                <button type="button" class="vp:btn vp:btn-sm" onclick={close}>
                                    Close
                                </button>
                            </header>
                            {error && (
                                <p data-error role="alert">
                                    {error}
                                </p>
                            )}
                            {body(d)}
                        </section>
                    </div>
                );
            })(),
        <div data-toast-region role="status">
            {toast && (
                <p data-toast>
                    <span>{toast.text}</span>
                    {toast.undo && (
                        <button type="button" class="vp:btn vp:btn-sm" onclick={() => ((toast = null), undoLast())}>
                            Undo
                        </button>
                    )}
                    {toast.href && m(m.route.Link, { href: toast.href, onclick: () => (toast = null) }, "Open")}
                </p>
            )}
        </div>,
    ],
};

let host: HTMLElement | null = null;
function mount() {
    if (host?.isConnected) return;
    host = document.createElement("div");
    host.setAttribute("data-work-global", "");
    document.body.appendChild(host);
    m.mount(host, Overlay);
}

// ------------------------------------------------------------------ keys

const rows = () => [...document.querySelectorAll<HTMLElement>("[data-kb-row]")];
const typing = (el: EventTarget | null) => !!(el as HTMLElement | null)?.closest?.("input, textarea, select, [contenteditable]:not([contenteditable='false'])");
/** Where Ctrl/Cmd+Z belongs to the text being written. A select, date field or checkbox has no undo of its own. */
const writing = (el: EventTarget | null) =>
    !!(el as HTMLElement | null)?.closest?.(
        "input:not([type='date']):not([type='checkbox']):not([type='radio']):not([type='button']):not([type='submit']), textarea, [contenteditable]:not([contenteditable='false'])",
    );

export const installWorkShortcuts = () => {
    let tab = false,
        g = 0;
    window.addEventListener("blur", () => (tab = false));
    window.addEventListener("keyup", (e) => e.key === "Tab" && (tab = false), true);
    window.addEventListener(
        "keydown",
        (e: KeyboardEvent) => {
            const path = m.route.get() || "";
            if (!path.startsWith("/workiq") || path.startsWith("/workiq/public")) return;
            if (e.key === "Tab") return void (tab = true);
            const key = e.key.toLowerCase();
            // the held chord works from anywhere, a text field included, because Tab has already moved the focus
            if (tab && key === "q" && !dialog) return void (e.preventDefault(), e.stopPropagation(), openQuickAdd());
            if (dialog) {
                if (e.key === "Escape") (e.preventDefault(), e.stopPropagation(), close());
                return;
            }
            if (e.defaultPrevented) return;
            // file editors (documents, sheets, drawings) have their own undo and single keys
            const inFile = path.startsWith("/workiq/file");
            if ((e.metaKey || e.ctrlKey) && key === "z" && !e.shiftKey && !inFile && !writing(e.target) && undoStack.length)
                return void (e.preventDefault(), undoLast());
            if (inFile || typing(e.target) || e.metaKey || e.ctrlKey || e.altKey) return;
            if (e.key === "?") return void (e.preventDefault(), openShortcuts());
            // an open item panel or dialog keeps the keys to itself
            if (!singleKeys() || document.querySelector("[aria-modal='true']")) return;
            const row = (e.target as HTMLElement).closest?.<HTMLElement>("[data-kb-row]") ?? null;
            const goto = Date.now() - g < 1500;
            g = 0;
            if (goto && (key === "m" || key === "i")) return void (e.preventDefault(), m.route.set(key === "m" ? "/workiq/work/my" : "/workiq/work/inbox"));
            if (key === "g") return void (g = Date.now());
            if (key === "q") return void (e.preventDefault(), openQuickAdd());
            if (key === "j" || key === "k") {
                const all = rows(),
                    at = row ? all.indexOf(row) : -1,
                    next = all[at < 0 ? 0 : Math.max(0, Math.min(all.length - 1, at + (key === "j" ? 1 : -1)))];
                if (next) (e.preventDefault(), next.focus());
                return;
            }
            if (!row) return;
            if (e.key === "Enter" && e.target === row) return void (e.preventDefault(), row.querySelector<HTMLElement>("[data-kb-open], [data-link]")?.click());
            if (key === "x") return void (e.preventDefault(), row.querySelector<HTMLElement>("input[type='checkbox']")?.click());
            if ((key === "a" || key === "d") && row.dataset.kbItem && row.dataset.kbWrite !== "false") {
                e.preventDefault();
                open({ kind: key === "a" ? "assign" : "due", item: { id: row.dataset.kbItem, key: row.dataset.kbKey ?? "" } });
            }
        },
        true,
    );
};
