import m from "mithril";
import { api, shortDay } from "./cards";
import type { Item } from "./model";

/** Releases of a project that plans sprints: progress, blocked items, Released, and release notes drafted from Done items. */

type Who = { id: string; name: string; kind: string } | null;
type Head = { id: string; projectId: string; name: string; description: string | null; targetDate: string | null; state: string; releasedOn: string | null; openAtRelease: string | null; overdue: boolean };
type Progress = { items: number; points: number; donePoints: number; done: number; donePercent: number; blocked: number; notEstimated: number; byStatus: Record<string, number> };
type RItem = { id: string; key: string; title: string; type: string; status: string; points: number | null; assignee: Who; reasons: string[] };
type Listing = { enabled: boolean; canWrite: boolean; releases: Array<{ release: Head; progress: Progress }>; memberships: Record<string, string> };
type Detail = {
    release: Head;
    progress: Progress;
    hidden: number;
    items: RItem[];
    blocked: RItem[];
    canWrite: boolean;
    notes: Array<{ pageId: string; itemsUsed: number; notIncluded: number; createdAt: string }>;
    history: Array<{ at: string; actor: Who; what: string }>;
};
type Dialog = { kind: "create" } | { kind: "edit" } | { kind: "released" } | { kind: "add" };

const value = (e: globalThis.Event) => (e.target as HTMLInputElement).value;
const today = () => new Date().toLocaleDateString("en-CA");
const plural = (n: number, one: string, many = `${one}s`) => `${n} ${n === 1 ? one : many}`;
const STATUS_NAME: Record<string, string> = { Backlog: "Backlog", InProgress: "In progress", InReview: "In review", Done: "Done" };

const agentMark = (who: Who) =>
    who?.kind === "agent" ? (
        <span data-agent-badge data-agent-word>
            <i class="vp:i-[solar--cpu-bolt-linear]" aria-hidden="true" /> Agent
        </span>
    ) : null;

const bar = (p: Progress) => (
    <div data-release-progress>
        <progress max={Math.max(1, p.items)} value={p.done} aria-label={`${p.done} of ${p.items} items done`} />
        <span>
            {p.done} of {plural(p.items, "item")} done ({p.donePercent}%)
        </span>
    </div>
);

export const ReleasesView: m.ClosureComponent<{ projectId: string; onopen: (i: Item) => void }> = (initial) => {
    let list: Listing | null = null,
        detail: Detail | null = null,
        openId = "",
        filter = "",
        dialog: Dialog | null = null,
        error = "",
        dialogError = "",
        live = "",
        busy = false,
        loadedFor = "",
        drafted: { pageId: string; title: string; itemsUsed: number; notIncluded: number } | null = null;
    let form = { name: "", description: "", targetDate: "" };
    let pick = { open: "", moveTo: "", newName: "", on: today() };
    let candidates: Array<{ id: string; key: string; title: string; status: string }> = [];
    let search = "";
    const chosen = new Set<string>();
    const project = () => initial.attrs.projectId;
    const open = (key: string) => initial.attrs.onopen({ key } as Item);
    const msg = (e: any) => e?.response?.message || "Something went wrong. Try again.";

    const loadList = async () => {
        const id = project();
        const next = await api<Listing>(`/work-tracker/projects/${id}/releases`);
        if (id !== project()) return;
        list = next;
        loadedFor = id;
        m.redraw();
    };
    const loadDetail = async (id: string) => {
        detail = await api<Detail>(`/work-tracker/releases/${id}`);
        openId = id;
        m.redraw();
    };
    const reloadAll = async () => {
        await loadList();
        if (openId) await loadDetail(openId);
    };
    const act = async (fn: () => Promise<void>, inDialog = false) => {
        busy = true;
        error = dialogError = "";
        try {
            await fn();
            return true;
        } catch (e) {
            if (inDialog) dialogError = msg(e);
            else error = msg(e);
            return false;
        } finally {
            busy = false;
            m.redraw();
        }
    };
    const closeDialog = () => {
        dialog = null;
        dialogError = "";
    };

    // ---------------------------------------------------------------- actions
    const create = () =>
        act(async () => {
            const r = await api<Head>(`/work-tracker/projects/${project()}/releases`, "POST", { name: form.name, description: form.description || undefined, targetDate: form.targetDate || undefined });
            live = `Created ${r.name}`;
            closeDialog();
            await loadList();
            await loadDetail(r.id);
        }, true);
    const save = () =>
        act(async () => {
            await api(`/work-tracker/releases/${openId}`, "PATCH", { name: form.name, description: form.description, targetDate: form.targetDate || undefined, clearTarget: form.targetDate ? undefined : true });
            live = "Release saved";
            closeDialog();
            await reloadAll();
        }, true);
    const remove = () =>
        act(async () => {
            await api(`/work-tracker/releases/${openId}`, "DELETE");
            live = "Release deleted";
            openId = "";
            detail = null;
            await loadList();
        });
    const addItems = () =>
        act(async () => {
            const r = await api<{ added: number }>(`/work-tracker/releases/${openId}/items`, "POST", { itemIds: [...chosen].map(Number) });
            live = `Added ${plural(r.added, "item")}`;
            chosen.clear();
            closeDialog();
            await reloadAll();
        }, true);
    const takeOut = (ids: string[]) =>
        act(async () => {
            await api(`/work-tracker/releases/${openId}/items/remove`, "POST", { itemIds: ids.map(Number) });
            live = `Took out ${plural(ids.length, "item")}`;
            await reloadAll();
        });
    const markReleased = () =>
        act(async () => {
            const d = detail!;
            const notDone = d.progress.items - d.progress.done;
            await api(`/work-tracker/releases/${openId}/released`, "POST", {
                releasedOn: pick.on,
                open: notDone > 0 ? pick.open : undefined,
                moveTo: pick.open === "move" && pick.moveTo && pick.moveTo !== "new" ? Number(pick.moveTo) : undefined,
                newName: pick.open === "move" && pick.moveTo === "new" ? pick.newName : undefined,
            });
            live = `${d.release.name} is Released`;
            closeDialog();
            await reloadAll();
        }, true);
    const reopen = () =>
        act(async () => {
            await api(`/work-tracker/releases/${openId}/reopen`, "POST");
            live = "Release reopened";
            await reloadAll();
        });
    const draftNotes = () =>
        act(async () => {
            drafted = null;
            drafted = await api(`/work-tracker/releases/${openId}/notes`, "POST");
            live = "Draft release notes created";
            await loadDetail(openId);
        });

    const openAdd = async () => {
        chosen.clear();
        search = "";
        dialog = { kind: "add" };
        const res = await api<{ items: Array<{ id: string; key: string; title: string; status: string }> }>(`/work-tracker/items?project=${project()}&pageSize=100`);
        candidates = res.items;
        m.redraw();
    };
    const openCreate = () => {
        form = { name: "", description: "", targetDate: "" };
        dialog = { kind: "create" };
    };
    const openEdit = () => {
        const r = detail!.release;
        form = { name: r.name, description: r.description ?? "", targetDate: r.targetDate ?? "" };
        dialog = { kind: "edit" };
    };
    const openReleased = () => {
        pick = { open: "", moveTo: "", newName: "", on: today() };
        dialog = { kind: "released" };
    };

    // ---------------------------------------------------------------- views
    const field = (label: string, control: m.Children) => (
        <label data-field>
            <span>{label}</span>
            {control}
        </label>
    );
    // handlers below return void: Mithril reads a returned `false` as preventDefault + stopPropagation, which would cancel
    // every click (the submit buttons) and every key (typing) inside the dialog
    const shell = (title: string, body: m.Children) => (
        <div data-backdrop onclick={(e: MouseEvent) => void (e.target === e.currentTarget && closeDialog())}>
            <section
                data-panel
                data-sprint-dialog
                data-release-dialog
                role="dialog"
                aria-modal="true"
                aria-label={title}
                tabindex={-1}
                oncreate={(v: m.VnodeDOM) => (v.dom.querySelector<HTMLElement>("input, select, textarea, button") ?? (v.dom as HTMLElement)).focus()}
                onkeydown={(e: KeyboardEvent) => void (e.key === "Escape" && closeDialog())}
            >
                <header>
                    <h2>{title}</h2>
                    <button type="button" class="vp:btn vp:btn-sm" onclick={closeDialog}>
                        Close
                    </button>
                </header>
                {dialogError && (
                    <p data-error role="alert">
                        {dialogError}
                    </p>
                )}
                {body}
            </section>
        </div>
    );
    const submit = (fn: () => unknown) => (e: globalThis.Event) => (e.preventDefault(), fn());
    const send = (text: string) => (
        <button type="submit" class="vp:btn vp:btn-sm vp:btn-primary" aria-disabled={busy ? "true" : "false"}>
            {text}
        </button>
    );
    const releaseFields = () => [
        field("Name", <input class="vp:input vp:input-sm" name="name" maxlength="80" value={form.name} oninput={(e: globalThis.Event) => (form.name = value(e))} />),
        field("Description", <textarea class="vp:textarea vp:textarea-sm" name="description" rows="2" maxlength="500" value={form.description} oninput={(e: globalThis.Event) => (form.description = value(e))} />),
        field("Target date", <input class="vp:input vp:input-sm" type="date" name="targetDate" value={form.targetDate} oninput={(e: globalThis.Event) => (form.targetDate = value(e))} />),
    ];

    const dialogView = () => {
        if (!dialog) return null;
        if (dialog.kind === "create") return shell("New release", <form onsubmit={submit(create)}>{releaseFields()}{send("Create release")}</form>);
        if (dialog.kind === "edit") return shell("Edit release", <form onsubmit={submit(save)}>{releaseFields()}{send("Save release")}</form>);
        if (dialog.kind === "add") {
            const memberOf = list?.memberships ?? {};
            const names = new Map((list?.releases ?? []).map((r) => [r.release.id, r.release.name]));
            const shown = candidates.filter((c) => !search || `${c.key} ${c.title}`.toLowerCase().includes(search.toLowerCase()));
            return shell(
                "Add items",
                <form onsubmit={submit(addItems)}>
                    {field("Search items", <input class="vp:input vp:input-sm" type="search" name="search" value={search} oninput={(e: globalThis.Event) => (search = value(e))} />)}
                    <ul data-pick-items style="max-height:18rem;overflow:auto">
                        {shown.map((c) => {
                            const there = memberOf[c.id];
                            return (
                                <li>
                                    <label data-check>
                                        <input
                                            type="checkbox"
                                            name="pick"
                                            checked={chosen.has(c.id)}
                                            disabled={!!there}
                                            onchange={(e: globalThis.Event) => void ((e.target as HTMLInputElement).checked ? chosen.add(c.id) : chosen.delete(c.id))}
                                        />{" "}
                                        <span>
                                            {c.key} {c.title} · {STATUS_NAME[c.status] ?? c.status}
                                            {there ? ` · already in ${names.get(there) ?? "a release"}` : ""}
                                        </span>
                                    </label>
                                </li>
                            );
                        })}
                    </ul>
                    {shown.length === 0 && <p data-muted>No items match.</p>}
                    {send("Add to release")}
                </form>,
            );
        }
        const d = detail!;
        const notDone = d.progress.items - d.progress.done;
        const others = (list?.releases ?? []).filter((r) => r.release.state === "Unreleased" && r.release.id !== openId);
        return shell(
            `Mark ${d.release.name} Released`,
            <form onsubmit={submit(markReleased)}>
                <p data-release-counts>
                    <b>
                        {plural(d.progress.items, "item")}, {d.progress.done} done, {d.progress.blocked} blocked, {notDone} not done
                    </b>
                </p>
                {notDone > 0 && (
                    <fieldset>
                        <legend>Items that are not done</legend>
                        <label data-check>
                            <input type="radio" name="open" checked={pick.open === "leave"} onchange={() => (pick.open = "leave")} /> <span>Leave in this release</span>
                        </label>
                        <label data-check>
                            <input type="radio" name="open" checked={pick.open === "move"} onchange={() => (pick.open = "move")} /> <span>Move to another release</span>
                        </label>
                        {pick.open === "move" && (
                            <div>
                                {field(
                                    "Move to",
                                    <select class="vp:select vp:select-sm" name="moveTo" value={pick.moveTo} onchange={(e: globalThis.Event) => (pick.moveTo = value(e))}>
                                        <option value="">Choose a release…</option>
                                        {others.map((r) => (
                                            <option value={r.release.id} selected={pick.moveTo === r.release.id}>
                                                {r.release.name}
                                            </option>
                                        ))}
                                        <option value="new" selected={pick.moveTo === "new"}>
                                            A new release…
                                        </option>
                                    </select>,
                                )}
                                {pick.moveTo === "new" && field("New release name", <input class="vp:input vp:input-sm" name="newName" maxlength="80" value={pick.newName} oninput={(e: globalThis.Event) => (pick.newName = value(e))} />)}
                            </div>
                        )}
                    </fieldset>
                )}
                {field("Released date", <input class="vp:input vp:input-sm" type="date" name="releasedOn" max={today()} value={pick.on} oninput={(e: globalThis.Event) => (pick.on = value(e))} />)}
                {send("Mark Released")}
            </form>,
        );
    };

    const itemRow = (i: RItem, write: boolean) => (
        <tr data-release-item={i.key}>
            <th scope="row">
                <button type="button" class="vp:link" data-link onclick={() => open(i.key)}>
                    {i.key}
                </button>
            </th>
            <td>{i.title}</td>
            <td>{STATUS_NAME[i.status] ?? i.status}</td>
            <td>{i.points == null ? "not estimated" : i.points}</td>
            <td>
                {i.assignee ? i.assignee.name : "Unassigned"} {agentMark(i.assignee)}
            </td>
            {write && (
                <td>
                    <button type="button" class="vp:btn vp:btn-sm" data-take-out={i.key} aria-label={`Take out ${i.key}`} onclick={() => takeOut([i.id])}>
                        Take out
                    </button>
                </td>
            )}
        </tr>
    );

    const detailView = () => {
        const d = detail!;
        const r = d.release;
        const p = d.progress;
        const write = d.canWrite;
        const released = r.state === "Released";
        const shown = d.items.filter((i) => (filter === "done" ? i.status === "Done" : filter === "blocked" ? i.reasons.length > 0 : filter === "open" ? i.status !== "Done" : filter === "unestimated" ? i.points == null : true));
        const count = (label: string, n: number, key: string) => (
            <button type="button" class="vp:link" data-release-number={key} aria-pressed={filter === key ? "true" : "false"} onclick={() => (filter = filter === key ? "" : key)}>
                {label} {n}
            </button>
        );
        return (
            <article data-release-page>
                <p>
                    <button type="button" class="vp:btn vp:btn-sm" data-back onclick={() => ((openId = ""), (detail = null), (drafted = null), (filter = ""))}>
                        All releases
                    </button>
                </p>
                <h3 data-release-name>
                    {r.name} <span data-chip data-release-state={r.state}>{released ? `Released ${shortDay(r.releasedOn!)}` : "Unreleased"}</span>
                    {r.overdue && (
                        <span data-chip data-overdue>
                            {" "}
                            Overdue
                        </span>
                    )}
                </h3>
                {r.description && <p>{r.description}</p>}
                <p data-muted>{r.targetDate ? `Target ${shortDay(r.targetDate)}` : "No target date"}</p>
                {write && (
                    <div data-release-actions role="group" aria-label="Release actions">
                        {!released && (
                            <button type="button" class="vp:btn vp:btn-sm" data-add-items onclick={openAdd}>
                                Add items
                            </button>
                        )}
                        <button type="button" class="vp:btn vp:btn-sm" data-edit-release onclick={openEdit}>
                            Edit
                        </button>
                        {!released && (
                            <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" data-mark-released onclick={openReleased}>
                                Mark Released
                            </button>
                        )}
                        {released && (
                            <button type="button" class="vp:btn vp:btn-sm" data-reopen onclick={reopen}>
                                Reopen
                            </button>
                        )}
                        <button type="button" class="vp:btn vp:btn-sm" data-draft-notes onclick={draftNotes}>
                            Draft release notes
                        </button>
                        {p.items === 0 && (
                            <button type="button" class="vp:btn vp:btn-sm" data-delete-release onclick={remove}>
                                Delete release
                            </button>
                        )}
                    </div>
                )}
                {drafted && (
                    <p data-notes-drafted role="status">
                        Draft created: {drafted.title}. Items used: {drafted.itemsUsed}. Not included: {drafted.notIncluded}.{" "}
                        {m(m.route.Link, { href: `/workiq/wiki/page/${drafted.pageId}`, "data-notes-link": true }, "Open the draft")}
                    </p>
                )}
                {d.hidden > 0 && (
                    <p data-muted data-hidden-note>
                        Figures count the items you can see; {plural(d.hidden, "item")} {d.hidden === 1 ? "is" : "are"} hidden from you.
                    </p>
                )}
                {p.items === 0 ? (
                    <p data-release-empty>
                        This release has no items yet.{write && !released && " Use Add items to put work in it."}
                    </p>
                ) : (
                    <div data-release-summary>
                        {bar(p)}
                        <p data-release-line>
                            {p.done} of {plural(p.items, "item")} done. {p.blocked} blocked.
                        </p>
                        <p data-release-numbers>
                            {count("Items", p.items, "")} · {count("Done", p.done, "done")} · {count("Not done", p.items - p.done, "open")} · {count("Blocked", p.blocked, "blocked")} · {count("Not estimated", p.notEstimated, "unestimated")}
                            {" · "}
                            <span data-points>
                                {p.points} points ({p.donePoints} done)
                            </span>
                        </p>
                    </div>
                )}
                {released && r.openAtRelease && <p data-muted data-open-at-release>Open when released: {r.openAtRelease}</p>}
                <section data-release-blocked aria-label="Blocked">
                    <h4>Blocked</h4>
                    {d.blocked.length === 0 ? (
                        <p data-muted>No blocked items.</p>
                    ) : (
                        <ul>
                            {d.blocked.map((i) => (
                                <li data-blocked-item={i.key}>
                                    <button type="button" class="vp:link" data-link onclick={() => open(i.key)}>
                                        {i.key}
                                    </button>{" "}
                                    {i.title}: {i.reasons.join("; ")}
                                </li>
                            ))}
                        </ul>
                    )}
                </section>
                {p.items > 0 && (
                    <table data-release-items aria-label={`Items in ${r.name}`}>
                        <thead>
                            <tr>
                                {["Item", "Title", "Status", "Points", "Assignee"].map((h) => (
                                    <th scope="col">{h}</th>
                                ))}
                                {write && !released && <th scope="col">Action</th>}
                            </tr>
                        </thead>
                        <tbody>{shown.map((i) => itemRow(i, write && !released))}</tbody>
                    </table>
                )}
                {d.notes.length > 0 && (
                    <section data-release-notes aria-label="Release notes drafts">
                        <h4>Release notes drafts</h4>
                        <ul>
                            {d.notes.map((n) => (
                                <li>
                                    {m(m.route.Link, { href: `/workiq/wiki/page/${n.pageId}` }, `Draft of ${new Date(n.createdAt).toLocaleDateString()}`)}{" "}
                                    · {plural(n.itemsUsed, "item")} used, {n.notIncluded} not included
                                </li>
                            ))}
                        </ul>
                    </section>
                )}
                <section data-release-history aria-label="History">
                    <h4>History</h4>
                    <ul>
                        {d.history.map((h) => (
                            <li>
                                {new Date(h.at).toLocaleString()} · {h.actor?.name ?? "Someone"} {agentMark(h.actor)}: {h.what}
                            </li>
                        ))}
                    </ul>
                </section>
            </article>
        );
    };

    const listView = () => {
        const l = list!;
        return (
            <div data-release-list>
                {l.canWrite && (
                    <p>
                        <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" data-new-release onclick={openCreate}>
                            New release
                        </button>
                    </p>
                )}
                {l.releases.length === 0 ? (
                    <p data-empty>No releases yet.{l.canWrite && " Choose New release to plan one."}</p>
                ) : (
                    <table data-releases aria-label="Releases">
                        <thead>
                            <tr>
                                {["Release", "Target date", "State", "Progress", "Items", "Blocked"].map((h) => (
                                    <th scope="col">{h}</th>
                                ))}
                            </tr>
                        </thead>
                        <tbody>
                            {l.releases.map(({ release: r, progress: p }) => (
                                <tr data-release-row={r.name}>
                                    <th scope="row">
                                        <button type="button" class="vp:link" data-open-release onclick={() => loadDetail(r.id).catch((e) => (error = msg(e)))}>
                                            {r.name}
                                        </button>
                                    </th>
                                    <td>{r.targetDate ? shortDay(r.targetDate) : "–"}</td>
                                    <td>
                                        {r.state === "Released" ? `Released ${r.releasedOn ? shortDay(r.releasedOn) : ""}` : "Unreleased"}
                                        {r.overdue && <b data-overdue> Overdue</b>}
                                    </td>
                                    <td>{bar(p)}</td>
                                    <td>
                                        {p.items} · {p.points} points
                                    </td>
                                    <td>{p.blocked}</td>
                                </tr>
                            ))}
                        </tbody>
                    </table>
                )}
            </div>
        );
    };

    return {
        oninit: () => {
            loadList().catch((e) => ((error = msg(e)), m.redraw()));
        },
        view: () => {
            if (loadedFor && loadedFor !== project()) {
                loadedFor = "";
                openId = "";
                detail = null;
                list = null;
                loadList().catch((e) => ((error = msg(e)), m.redraw()));
            }
            return (
                <section data-releases-view>
                    <p role="status" data-live>
                        {live}
                    </p>
                    {error && (
                        <p data-error role="alert">
                            {error}
                        </p>
                    )}
                    {!list ? <p class="vp:h-24 vp:skeleton" /> : detail ? detailView() : listView()}
                    {dialogView()}
                </section>
            );
        },
    };
};

/** "Add to release…" entries of an item's row menu: one button per unreleased release of the project. */
export const AddToReleaseMenu: m.ClosureComponent<{ projectId: string; itemId: string; ondone: (message: string) => void }> = (initial) => {
    let list: Listing | null = null,
        error = "";
    const load = async () => {
        try {
            list = await api<Listing>(`/work-tracker/projects/${initial.attrs.projectId}/releases`);
        } catch {
            list = null;
        }
        m.redraw();
    };
    const add = async (r: Head) => {
        error = "";
        try {
            await api(`/work-tracker/releases/${r.id}/items`, "POST", { itemIds: [Number(initial.attrs.itemId)], move: true });
            initial.attrs.ondone(`Added to ${r.name}`);
        } catch (e: any) {
            error = e?.response?.message || "Something went wrong. Try again.";
            m.redraw();
        }
    };
    return {
        oninit: load,
        view: () => {
            if (!list?.enabled || !list.canWrite) return null;
            const open = list.releases.filter((r) => r.release.state === "Unreleased");
            const now = list.memberships[initial.attrs.itemId] ?? "";
            return (
                <span data-add-to-release role="group" aria-label="Add to release">
                    <small>Add to release…</small>
                    {open.length === 0 && <small data-muted>No unreleased releases</small>}
                    {open.map((r) => (
                        <button type="button" data-add-to-release-option={r.release.name} disabled={r.release.id === now} onclick={() => add(r.release)}>
                            {r.release.name}
                            {r.release.id === now ? " (current)" : ""}
                        </button>
                    ))}
                    {error && (
                        <span data-error role="alert">
                            {error}
                        </span>
                    )}
                </span>
            );
        },
    };
};

/** The Release field of the item panel: the one release an item is in. */
export const ReleaseSelect: m.ClosureComponent<{ projectId: string; itemId: string; disabled: boolean }> = (initial) => {
    let list: Listing | null = null,
        error = "";
    const load = async () => {
        try {
            list = await api<Listing>(`/work-tracker/projects/${initial.attrs.projectId}/releases`);
        } catch {
            list = null;
        }
        m.redraw();
    };
    const change = async (to: string) => {
        error = "";
        const now = list?.memberships[initial.attrs.itemId] ?? "";
        try {
            if (to === "") await api(`/work-tracker/releases/${now}/items/remove`, "POST", { itemIds: [Number(initial.attrs.itemId)] });
            else await api(`/work-tracker/releases/${to}/items`, "POST", { itemIds: [Number(initial.attrs.itemId)], move: true });
        } catch (e: any) {
            error = e?.response?.message || "Something went wrong. Try again.";
        }
        await load();
    };
    return {
        oninit: load,
        view: () => {
            if (!list?.enabled) return null;
            const now = list.memberships[initial.attrs.itemId] ?? "";
            return (
                <span data-release-field>
                    <select class="vp:select vp:select-sm" name="release" aria-label="Release" disabled={initial.attrs.disabled || !list.canWrite} value={now} onchange={(e: globalThis.Event) => change(value(e))}>
                        <option value="">No release</option>
                        {list.releases
                            .filter((r) => r.release.state === "Unreleased" || r.release.id === now)
                            .map((r) => (
                                <option value={r.release.id} selected={r.release.id === now}>
                                    {r.release.name}
                                </option>
                            ))}
                    </select>
                    {error && (
                        <span data-error role="alert">
                            {error}
                        </span>
                    )}
                </span>
            );
        },
    };
};
