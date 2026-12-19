import m from "mithril";
import { api, avatar, kindMark, pointsChip, shortDay } from "./cards";
import { changed, remember } from "./global";
import { nextSprintName, POINTS, totalsLine, type Item, type Sprint, type SprintBoard, type Totals } from "./model";

/** Sprints and the ranked backlog of one project, and the sprint filter of the board. */

const value = (e: globalThis.Event) => (e.target as HTMLInputElement).value;
const today = () => new Date().toLocaleDateString("en-CA");
const plus = (day: string, days: number) => new Date(Date.parse(`${day}T00:00:00Z`) + days * 86400000).toISOString().slice(0, 10);
const empty: SprintBoard = { enabled: false, canPlan: false, canWrite: false, sprints: [], backlog: [], items: [] };
export const loadSprints = (projectId: string) => api<SprintBoard>(`/work-tracker/projects/${projectId}/sprints`);

/** Points per sprint and per person or agent. Agents carry the icon and the word "Agent", not colour alone. */
export const totalsTable = (t: Totals, name: string) => (
    <div data-sprint-totals>
        <p data-totals-line>
            <b>{totalsLine(t)}</b>
        </p>
        {t.notEstimated > 0 && (
            <p data-muted data-not-estimated>
                {t.notEstimated} {t.notEstimated === 1 ? "item" : "items"} not estimated
            </p>
        )}
        <table aria-label={`Points per person and agent in ${name}`}>
            <thead>
                <tr>
                    <th scope="col">Assignee</th>
                    <th scope="col">Items</th>
                    <th scope="col">Points</th>
                    <th scope="col">Done</th>
                </tr>
            </thead>
            <tbody>
                {t.perAssignee.map((r) => (
                    <tr data-assignee-row={r.assignee?.kind ?? "none"}>
                        <th scope="row">
                            {r.assignee ? r.assignee.name : "Unassigned"}
                            {r.assignee?.kind === "agent" && (
                                <span data-agent-badge data-agent-word>
                                    <i class="vp:i-[solar--cpu-bolt-linear]" aria-hidden="true" /> Agent
                                </span>
                            )}
                        </th>
                        <td>{r.items}</td>
                        <td>{r.points}</td>
                        <td>{r.donePoints}</td>
                    </tr>
                ))}
            </tbody>
            <tfoot>
                <tr>
                    <th scope="row">Total</th>
                    <td>{t.items}</td>
                    <td>{t.points}</td>
                    <td>{t.donePoints}</td>
                </tr>
            </tfoot>
        </table>
    </div>
);

type Dialog =
    | { kind: "create" }
    | { kind: "edit" | "start" | "complete"; sprint: Sprint }
    | { kind: "move"; ids: Array<string> };

export const BacklogView: m.ClosureComponent<{ projectId: string; onopen: (i: Item) => void; onstarted: (id: string) => void }> = (initial) => {
    let board: SprintBoard = empty,
        loaded = false,
        error = "",
        live = "",
        dialog: Dialog | null = null,
        dialogError = "",
        busy = false,
        dragged = "",
        menu = "",
        form = { name: "", goal: "", startDate: "", endDate: "" },
        choice = "backlog",
        nextId = "",
        newSprint = { name: "", goal: "", startDate: "", endDate: "" },
        moveTo = "",
        last = "",
        loadedFor = "";
    const selected = new Set<string>();
    const byId = () => new Map(board.items.map((i) => [i.id, i]));
    const project = () => initial.attrs.projectId;

    const reload = async () => {
        const id = project();
        const next = await loadSprints(id);
        if (id !== project()) return;
        board = next;
        loaded = true;
        loadedFor = id;
        for (const s of [...selected]) if (!board.items.some((i) => i.id === s)) selected.delete(s);
        m.redraw();
    };
    const fail = (e: any) => (error = e?.response?.message || "Something went wrong. Try again.");
    /** One request at a time; failures are shown, never swallowed. */
    let pending = 0,
        queue: Promise<unknown> = Promise.resolve();
    const act = (fn: () => Promise<void>, inDialog = false): Promise<boolean> => {
        pending++;
        busy = true;
        error = dialogError = "";
        const next = queue.then(async () => {
            try {
                await fn();
                return true;
            } catch (e: any) {
                if (inDialog) dialogError = e?.response?.message || "Something went wrong. Try again.";
                else fail(e);
                return false;
            } finally {
                busy = --pending > 0;
                m.redraw();
            }
        });
        queue = next;
        return next;
    };
    const onChanged = (e: globalThis.Event) => {
        if ((e as CustomEvent).detail !== "backlog") reload().catch(() => {});
    };
    const refresh = async () => {
        await reload();
        changed("backlog");
    };

    // ---------------------------------------------------------------- moving and ranking
    const sprintName = (id: string) => (id === "0" ? "the backlog" : (board.sprints.find((s) => s.id === id)?.name ?? "the sprint"));
    const moveItems = (ids: Array<string>, sprintId: string) =>
        act(async () => {
            const r = await api<{ moved: number; undoBatch?: string }>(`/work-tracker/projects/${project()}/items/move`, "POST", { itemIds: ids.map(Number), sprintId: Number(sprintId) });
            const things = ids.length === 1 ? (byId().get(ids[0])?.key ?? "1 item") : `${ids.length} items`;
            live = r.moved === 0 ? `${things} already there` : `Moved ${things} to ${sprintName(sprintId)}`;
            remember([r.undoBatch], live);
            for (const id of ids) selected.delete(id);
            await refresh();
        });
    const rank = (i: Item, position: number) =>
        act(async () => {
            const total = board.backlog.length;
            const r = await api<{ position: number; total: number; undoBatch?: string }>(`/work-tracker/projects/${project()}/backlog/rank`, "POST", { itemId: Number(i.id), position });
            live = `Moved ${i.key} to position ${r.position} of ${r.total || total}`;
            remember([r.undoBatch], live);
            await refresh();
            requestAnimationFrame(() => document.querySelector<HTMLElement>(`[data-backlog-row="${i.key}"]`)?.focus());
        });
    const setPoints = (i: Item, v: string) =>
        act(async () => {
            const saved = await api<{ undoBatch?: string }>(`/work-tracker/items/${i.id}`, "PATCH", v === "" ? { clearPoints: true } : { points: Number(v) });
            live = v === "" ? `${i.key} is not estimated` : `${i.key} set to ${v} ${v === "1" ? "point" : "points"}`;
            remember([saved?.undoBatch], live);
            await refresh();
        });
    const idsFor = (i: Item) => (selected.has(i.id) ? [...selected] : [i.id]);

    // ---------------------------------------------------------------- sprint actions
    const createSprint = () =>
        act(async () => {
            await api(`/work-tracker/projects/${project()}/sprints`, "POST", form);
            dialog = null;
            live = `Created the sprint ${form.name}`;
            await refresh();
        }, true);
    const editSprint = (s: Sprint) =>
        act(async () => {
            await api(`/work-tracker/sprints/${s.id}`, "PATCH", form);
            dialog = null;
            await refresh();
        }, true);
    const startSprint = (s: Sprint) =>
        act(async () => {
            const r = await api<{ undoBatch?: string }>(`/work-tracker/sprints/${s.id}/start`, "POST", form);
            dialog = null;
            live = `Started ${form.name}`;
            remember([r?.undoBatch], live);
            await refresh();
            initial.attrs.onstarted(s.id);
        }, true);
    const completeSprint = (s: Sprint) =>
        act(async () => {
            const body: Record<string, unknown> = { unfinished: choice === "backlog" ? "backlog" : "sprint" };
            if (choice === "sprint") {
                if (nextId === "new") body.newSprint = newSprint;
                else body.nextSprintId = Number(nextId);
            }
            const r = await api<{ moved: number; undoBatch?: string }>(`/work-tracker/sprints/${s.id}/complete`, "POST", body);
            dialog = null;
            live = `Completed ${s.name}. ${r.moved} ${r.moved === 1 ? "item" : "items"} moved`;
            remember([r?.undoBatch], live);
            await refresh();
        }, true);
    const deleteSprint = (s: Sprint) =>
        act(async () => {
            const r = await api<{ undoBatch?: string }>(`/work-tracker/sprints/${s.id}`, "DELETE");
            live = `Deleted ${s.name}`;
            remember([r?.undoBatch], live);
            await refresh();
        });
    const open = (d: Dialog) => {
        dialogError = "";
        const s = (d as any).sprint as Sprint | undefined;
        if (s) form = { name: s.name, goal: s.goal ?? "", startDate: s.startDate, endDate: s.endDate };
        else form = { name: `Sprint ${board.sprints.length + 1}`, goal: "", startDate: today(), endDate: plus(today(), 13) };
        if (d.kind === "complete" && s) {
            const planned = board.sprints.filter((x) => x.state === "Planned");
            choice = "backlog";
            nextId = planned[0]?.id ?? "new";
            const days = Math.max(1, Math.round((Date.parse(s.endDate) - Date.parse(s.startDate)) / 86400000));
            newSprint = { name: nextSprintName(s.name), goal: "", startDate: plus(s.endDate, 1), endDate: plus(s.endDate, 1 + days) };
        }
        if (d.kind === "move") moveTo = board.sprints.find((x) => x.state !== "Completed")?.id ?? "0";
        last = (document.activeElement as HTMLElement | null)?.getAttribute("data-backlog-row") ?? "";
        dialog = d;
    };
    const closeDialog = () => {
        dialog = null;
        requestAnimationFrame(() => document.querySelector<HTMLElement>(last ? `[data-backlog-row="${last}"]` : "[data-backlog-view] h2")?.focus());
    };

    // ---------------------------------------------------------------- rows
    const rowKeys = (e: KeyboardEvent, i: Item, index: number, inBacklog: boolean) => {
        if (e.target !== e.currentTarget || !board.canWrite) return;
        if (e.key === "Enter") return void (e.preventDefault(), initial.attrs.onopen(i));
        if (e.key === " ") return void (e.preventDefault(), selected.has(i.id) ? selected.delete(i.id) : selected.add(i.id));
        if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "a") {
            e.preventDefault();
            board.items.filter((x) => board.sprints.some((s) => s.itemIds.includes(x.id)) || board.backlog.includes(x.id)).forEach((x) => selected.add(x.id));
            live = `${selected.size} selected`;
            return;
        }
        if (e.key.toLowerCase() === "m" && !e.ctrlKey && !e.metaKey && !e.altKey) return void (e.preventDefault(), open({ kind: "move", ids: idsFor(i) }));
        if (inBacklog && e.altKey && (e.key === "ArrowUp" || e.key === "ArrowDown")) {
            e.preventDefault();
            const to = e.key === "ArrowUp" ? index : index + 2;
            if (to >= 1 && to <= board.backlog.length) rank(i, to);
        }
    };
    const menuItem = (text: string, fn: () => void) => (
        <li role="none">
            <button type="button" role="menuitem" onclick={() => ((menu = ""), fn())}>
                {text}
            </button>
        </li>
    );
    const rowMenu = (i: Item, index: number, inBacklog: boolean) =>
        board.canWrite && (
            <span data-row-menu>
                <button
                    type="button"
                    aria-haspopup="menu"
                    aria-expanded={menu === i.id ? "true" : "false"}
                    aria-label={`Actions for ${i.key}`}
                    onclick={() => (menu = menu === i.id ? "" : i.id)}
                    onkeydown={(e: KeyboardEvent) => {
                        if (e.key === "Escape") menu = "";
                    }}
                >
                    <i class="vp:i-[solar--menu-dots-bold]" aria-hidden="true" />
                </button>
                {menu === i.id && (
                    <ul role="menu" aria-label={`Actions for ${i.key}`} oncreate={(v: m.VnodeDOM) => (v.dom.querySelector("button") as HTMLElement | null)?.focus()}>
                        {inBacklog && index > 0 && menuItem("Move to top", () => rank(i, 1))}
                        {inBacklog && index > 0 && menuItem("Move up", () => rank(i, index))}
                        {inBacklog && index < board.backlog.length - 1 && menuItem("Move down", () => rank(i, index + 2))}
                        {inBacklog && index < board.backlog.length - 1 && menuItem("Move to bottom", () => rank(i, board.backlog.length))}
                        {menuItem("Move to sprint…", () => open({ kind: "move", ids: idsFor(i) }))}
                        {!inBacklog && menuItem("Move to backlog", () => moveItems(idsFor(i), "0"))}
                    </ul>
                )}
            </span>
        );
    const row = (i: Item, index: number, inBacklog: boolean, locked = false) => (
        <li
            key={i.id}
            data-backlog-row={i.key}
            tabindex="0"
            draggable={board.canWrite && !locked ? "true" : undefined}
            data-picked={selected.has(i.id) ? "true" : undefined}
            ondragstart={(e: DragEvent) => {
                dragged = i.id;
                e.dataTransfer?.setData("text/plain", i.key);
            }}
            ondragend={() => (dragged = "")}
            ondragover={(e: DragEvent) => {
                if (inBacklog && dragged && board.canWrite) e.preventDefault();
            }}
            ondrop={(e: DragEvent) => {
                if (!inBacklog || !dragged || !board.canWrite) return;
                e.preventDefault();
                e.stopPropagation();
                const from = byId().get(dragged);
                dragged = "";
                if (!from || from.id === i.id) return;
                if (board.backlog.includes(from.id)) rank(from, index + 1);
                else moveItems(idsFor(from), "0").then(() => rank(from, index + 1));
            }}
            onkeydown={(e: KeyboardEvent) => rowKeys(e, i, index, inBacklog)}
        >
            {board.canWrite && !locked && (
                <input
                    type="checkbox"
                    class="vp:checkbox vp:checkbox-xs"
                    aria-label={`Select ${i.key}`}
                    checked={selected.has(i.id)}
                    onclick={(e: MouseEvent) => {
                        // Shift+click picks the range from the last pick
                        const rows = [...document.querySelectorAll<HTMLElement>("[data-backlog-row]")].map((r) => byKey(r.getAttribute("data-backlog-row")!)).filter(Boolean) as Array<Item>;
                        if (e.shiftKey && lastPick) {
                            const a = rows.findIndex((x) => x.id === lastPick),
                                b = rows.findIndex((x) => x.id === i.id);
                            for (const x of rows.slice(Math.min(a, b), Math.max(a, b) + 1)) selected.add(x.id);
                        } else selected.has(i.id) ? selected.delete(i.id) : selected.add(i.id);
                        lastPick = i.id;
                        e.preventDefault();
                    }}
                />
            )}
            <span data-key>
                {kindMark(i)}
                {i.key}
            </span>
            <button type="button" data-link onclick={() => initial.attrs.onopen(i)}>
                {i.title}
            </button>
            {pointsChip(i)}
            {board.canWrite && !locked && (
                <select class="vp:select vp:select-xs" name={`points-${i.key}`} aria-label={`Story points for ${i.key}`} value={i.points == null ? "" : String(i.points)} onchange={(e: globalThis.Event) => setPoints(i, value(e))}>
                    <option value="">Not estimated</option>
                    {POINTS.map((p) => (
                        <option value={String(p)}>{p}</option>
                    ))}
                </select>
            )}
            {avatar(i.assignee)}
            {!locked && rowMenu(i, index, inBacklog)}
        </li>
    );
    let lastPick = "";
    const byKey = (key: string) => board.items.find((i) => i.key === key);

    const sprintPanel = (s: Sprint) => {
        const items = s.itemIds.map((id) => byId().get(id)).filter(Boolean) as Array<Item>;
        const done = items.filter((i) => i.status === "Done");
        return (
            <section
                key={s.id}
                data-sprint-panel={s.id}
                data-state={s.state}
                aria-label={`${s.name}, ${s.state}`}
                ondragover={(e: DragEvent) => {
                    if (dragged && board.canWrite && s.state !== "Completed") e.preventDefault();
                }}
                ondrop={(e: DragEvent) => {
                    if (!dragged || !board.canWrite || s.state === "Completed") return;
                    e.preventDefault();
                    const from = byId().get(dragged);
                    dragged = "";
                    if (from) moveItems(idsFor(from), s.id);
                }}
            >
                <header>
                    <h3>{s.name}</h3>
                    <span data-chip data-state-label={s.state}>
                        {s.state === "Active" && <i class="vp:i-[solar--play-circle-linear]" aria-hidden="true" />}
                        {s.state}
                    </span>
                    <small>
                        {shortDay(s.startDate)} to {shortDay(s.endDate)}
                    </small>
                    <span data-spacer />
                    {board.canPlan && s.state === "Planned" && (
                        <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" data-start-sprint onclick={() => open({ kind: "start", sprint: s })}>
                            Start sprint
                        </button>
                    )}
                    {board.canPlan && s.state === "Active" && (
                        <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" data-complete-sprint onclick={() => open({ kind: "complete", sprint: s })}>
                            Complete sprint
                        </button>
                    )}
                    {board.canPlan && s.state !== "Completed" && (
                        <button type="button" class="vp:btn vp:btn-sm" onclick={() => open({ kind: "edit", sprint: s })}>
                            Edit
                        </button>
                    )}
                    {board.canPlan && s.state === "Planned" && !s.itemIds.length && (
                        <button type="button" class="vp:btn vp:btn-sm" onclick={() => deleteSprint(s)}>
                            Delete
                        </button>
                    )}
                </header>
                {s.goal && <p data-goal>Goal: {s.goal}</p>}
                {s.state === "Completed" && s.record && (
                    <p data-record>
                        Completed: {s.record.items} {s.record.items === 1 ? "item" : "items"}, {s.record.points} points, {s.record.donePoints} done.
                    </p>
                )}
                {totalsTable(s.totals, s.name)}
                {s.state === "Completed" ? (
                    <details>
                        <summary>
                            Items ({items.length}, {done.length} done)
                        </summary>
                        <ul data-backlog-list aria-label={`Items of ${s.name}`}>
                            {items.map((i, n) => row(i, n, false, true))}
                        </ul>
                    </details>
                ) : (
                    <ul data-backlog-list aria-label={`Items of ${s.name}`}>
                        {items.length ? items.map((i, n) => row(i, n, false)) : <li data-empty>{board.canWrite ? "Drag items here, or press M on an item." : "No items."}</li>}
                    </ul>
                )}
            </section>
        );
    };

    // ---------------------------------------------------------------- dialogs
    const field = (name: string, control: m.Children) => (
        <label data-field>
            <span>{name}</span>
            {control}
        </label>
    );
    const sprintFields = (f: { name: string; goal: string; startDate: string; endDate: string }) => [
        field("Name", <input class="vp:input vp:input-sm" name="name" maxlength="80" value={f.name} oninput={(e: globalThis.Event) => (f.name = value(e))} />),
        field("Goal", <textarea class="vp:textarea vp:textarea-sm" name="goal" rows="2" maxlength="255" value={f.goal} oninput={(e: globalThis.Event) => (f.goal = value(e))} />),
        <div data-fields>
            {field("Start date", <input class="vp:input vp:input-sm" type="date" name="startDate" value={f.startDate} oninput={(e: globalThis.Event) => (f.startDate = value(e))} />)}
            {field("End date", <input class="vp:input vp:input-sm" type="date" name="endDate" value={f.endDate} oninput={(e: globalThis.Event) => (f.endDate = value(e))} />)}
        </div>,
    ];
    const shell = (title: string, body: m.Children) => (
        <div
            data-backdrop
            onclick={(e: MouseEvent) => {
                if (e.target === e.currentTarget) closeDialog();
            }}
        >
            <section
                data-panel
                data-sprint-dialog
                role="dialog"
                aria-modal="true"
                aria-label={title}
                tabindex={-1}
                oncreate={(v: m.VnodeDOM) => (v.dom.querySelector<HTMLElement>("input, select, textarea, button") ?? (v.dom as HTMLElement)).focus()}
                onkeydown={(e: KeyboardEvent) => {
                    if (e.key === "Escape") closeDialog();
                }}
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
    const sprintItems = (s: Sprint) => s.itemIds.map((id) => byId().get(id)).filter(Boolean) as Array<Item>;
    const dialogView = () => {
        if (!dialog) return null;
        if (dialog.kind === "create")
            return shell("Create sprint", <form onsubmit={submit(createSprint)}>{sprintFields(form)}{send("Create sprint")}</form>);
        if (dialog.kind === "edit") {
            const s = dialog.sprint;
            return shell(`Edit ${s.name}`, <form onsubmit={submit(() => editSprint(s))}>{sprintFields(form)}{send("Save sprint")}</form>);
        }
        if (dialog.kind === "start") {
            const s = dialog.sprint;
            return shell(
                `Start ${s.name}`,
                <form onsubmit={submit(() => startSprint(s))}>
                    {sprintFields(form)}
                    <p data-start-counts>
                        <b>
                            {s.totals.items} {s.totals.items === 1 ? "item" : "items"}, {s.totals.points} points
                        </b>
                    </p>
                    {send("Start sprint")}
                </form>,
            );
        }
        if (dialog.kind === "complete") {
            const s = dialog.sprint;
            const items = sprintItems(s),
                unfinished = items.filter((i) => i.status !== "Done"),
                done = items.length - unfinished.length,
                pts = (list: Array<Item>) => list.reduce((n, i) => n + (i.points ?? 0), 0);
            const planned = board.sprints.filter((x) => x.state === "Planned");
            return shell(
                `Complete ${s.name}`,
                <form onsubmit={submit(() => completeSprint(s))}>
                    <p data-complete-counts>
                        <b>
                            {done} done ({pts(items.filter((i) => i.status === "Done"))} points)
                        </b>
                        {" · "}
                        <b>
                            {unfinished.length} unfinished ({pts(unfinished)} points)
                        </b>
                    </p>
                    {unfinished.length > 0 && (
                        <fieldset>
                            <legend>Unfinished items</legend>
                            <label data-check>
                                <input type="radio" name="unfinished" checked={choice === "sprint"} onchange={() => (choice = "sprint")} /> <span>Move to next sprint</span>
                            </label>
                            {choice === "sprint" && (
                                <div data-next-sprint>
                                    <select class="vp:select vp:select-sm" name="next" aria-label="Next sprint" value={nextId} onchange={(e: globalThis.Event) => (nextId = value(e))}>
                                        {planned.map((x) => (
                                            <option value={x.id}>{x.name}</option>
                                        ))}
                                        <option value="new">Create a new sprint</option>
                                    </select>
                                    {nextId === "new" && sprintFields(newSprint)}
                                </div>
                            )}
                            <label data-check>
                                <input type="radio" name="unfinished" checked={choice === "backlog"} onchange={() => (choice = "backlog")} /> <span>Move to backlog</span>
                            </label>
                        </fieldset>
                    )}
                    {send("Complete sprint")}
                </form>,
            );
        }
        const ids = (dialog as Extract<Dialog, { kind: "move" }>).ids;
        const options = board.sprints.filter((x) => x.state !== "Completed");
        const go = () =>
            moveItems(ids, moveTo).then((ok) => {
                if (ok) closeDialog();
            });
        return shell(
            ids.length === 1 ? `Move ${byId().get(ids[0])?.key ?? "item"} to a sprint` : `Move ${ids.length} items to a sprint`,
            <form onsubmit={submit(go)}>
                <fieldset
                    data-move-choices
                    onkeydown={(e: KeyboardEvent) => {
                        if (e.key === "Enter") (e.preventDefault(), go());
                    }}
                >
                    <legend>Sprint</legend>
                    {[...options.map((x) => [x.id, `${x.name} (${x.state})`] as const), ["0", "Backlog"] as const].map(([id, text]) => (
                        <label data-check>
                            <input type="radio" name="sprint" value={id} checked={moveTo === id} onchange={() => (moveTo = id)} /> <span>{text}</span>
                        </label>
                    ))}
                </fieldset>
                {send("Move")}
            </form>,
        );
    };

    return {
        oninit: () => {
            window.addEventListener("work:changed", onChanged);
            reload().catch(fail);
        },
        onremove: () => window.removeEventListener("work:changed", onChanged),
        onupdate: () => {
            if (loadedFor && loadedFor !== project()) {
                loadedFor = "";
                loaded = false;
                reload().catch(fail);
            }
        },
        view: () => {
            if (!loaded) return <p class="vp:h-24 vp:skeleton" />;
            const items = byId();
            const backlog = board.backlog.map((id) => items.get(id)).filter(Boolean) as Array<Item>;
            const bar =
                board.canWrite && selected.size > 0 ? (
                    <div data-bulk role="group" aria-label="Move selected items">
                        <b>{selected.size} selected</b>
                        <button type="button" class="vp:btn vp:btn-sm" onclick={() => open({ kind: "move", ids: [...selected] })}>
                            Move to sprint…
                        </button>
                        <button type="button" class="vp:btn vp:btn-sm" onclick={() => moveItems([...selected], "0")}>
                            Move to backlog
                        </button>
                        <button type="button" class="vp:btn vp:btn-sm" onclick={() => selected.clear()}>
                            Clear selection
                        </button>
                    </div>
                ) : null;
            return (
                <div data-backlog-view>
                    <p role="status" aria-live="polite" data-live>
                        {live}
                    </p>
                    {error && (
                        <p data-error role="alert">
                            {error}
                        </p>
                    )}
                    <header data-backlog-head>
                        <h2 tabindex="-1">Backlog and sprints</h2>
                        <span data-spacer />
                        {board.canPlan && (
                            <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" data-create-sprint onclick={() => open({ kind: "create" })}>
                                Create sprint
                            </button>
                        )}
                    </header>
                    {bar}
                    <div data-sprint-panels>{board.sprints.map(sprintPanel)}</div>
                    <section
                        data-backlog
                        aria-label="Backlog"
                        ondragover={(e: DragEvent) => {
                            if (dragged && board.canWrite) e.preventDefault();
                        }}
                        ondrop={(e: DragEvent) => {
                            if (!dragged || !board.canWrite) return;
                            e.preventDefault();
                            const from = byId().get(dragged);
                            dragged = "";
                            if (from && !board.backlog.includes(from.id)) moveItems(idsFor(from), "0");
                        }}
                    >
                        <header>
                            <h3>Backlog</h3>
                            <small>{backlog.length} {backlog.length === 1 ? "item" : "items"} in no sprint, in ranked order. Alt+Up and Alt+Down change the rank, M moves to a sprint.</small>
                        </header>
                        <ol data-backlog-list aria-label="Backlog items">
                            {backlog.length ? backlog.map((i, n) => row(i, n, true)) : <li data-empty>The backlog is empty.</li>}
                        </ol>
                    </section>
                    {dialogView()}
                </div>
            );
        },
    };
};

/** The Sprint filter of the board, and the totals of the chosen sprint above the columns. */
export const SprintBar: m.ClosureComponent<{ projectId: string; value: string; onselect: (v: string) => void }> = (initial) => {
    let board: SprintBoard = empty,
        loadedFor = "";
    const reload = () => {
        const id = initial.attrs.projectId;
        return loadSprints(id)
            .then((b) => {
                if (id === initial.attrs.projectId) (board = b), (loadedFor = id), m.redraw();
            })
            .catch(() => {});
    };
    const onChanged = () => void reload();
    return {
        oninit: () => {
            window.addEventListener("work:changed", onChanged);
            reload();
        },
        onremove: () => window.removeEventListener("work:changed", onChanged),
        onupdate: () => {
            if (loadedFor !== initial.attrs.projectId) reload();
        },
        view: ({ attrs }) => {
            if (!board.enabled) return null;
            const chosen = board.sprints.find((s) => s.id === attrs.value);
            return (
                <div data-sprint-bar>
                    <label data-group-by>
                        <span>Sprint</span>
                        <select class="vp:select vp:select-sm" name="sprint" value={attrs.value} onchange={(e: globalThis.Event) => attrs.onselect(value(e))}>
                            <option value="">All</option>
                            {board.sprints.filter((s) => s.state === "Active").map((s) => (
                                <option value={s.id}>{s.name} (active)</option>
                            ))}
                            <option value="none">No sprint</option>
                            {board.sprints.filter((s) => s.state !== "Active").map((s) => (
                                <option value={s.id}>
                                    {s.name} ({s.state.toLowerCase()})
                                </option>
                            ))}
                        </select>
                    </label>
                    {chosen && (
                        <div data-sprint-summary>
                            <p>
                                <b>{chosen.name}</b> · {shortDay(chosen.startDate)} to {shortDay(chosen.endDate)}
                                {chosen.goal ? ` · ${chosen.goal}` : ""}
                            </p>
                            {totalsTable(chosen.totals, chosen.name)}
                        </div>
                    )}
                </div>
            );
        },
    };
};
