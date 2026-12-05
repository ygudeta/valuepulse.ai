import m from "mithril";
import { utc } from "@modules/jobs/serverTime";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { CopyText } from "@elements/CopyText";

/**
 * Business-friendly view of a run's table-level work:
 * catalog/schema groups → one row per table → one cell per pipeline step.
 * Problems surface first; any table expands into its steps, plain-language reasons and technical details.
 */

type Task = VPTypeJobs.RunFull["tasks"][number];
type Status = "done" | "running" | "waiting" | "blocked" | "failed" | "stopped";
type Filter = "all" | "attention" | "progress" | "done";

type StepCol = { key: string; label: string; short?: string; order: number };
type TableRow = {
    id: string;
    label: string;
    table: string;
    cells: Map<string, { task: Task; status: Status; warn?: boolean }>;
    status: Status; // overall
    warning?: string; // a finished step that recorded a problem, e.g. search indexing skipped
    current?: string; // step label currently running
    reason?: string;
    started?: number;
    finished?: number;
    work: number; // sum of step run times (ms), excluding time spent queued
};
type Group = {
    id: string;
    label: string;
    path: string;
    rows: TableRow[];
    counts: Record<Status, number>; // table-level
    stepTotal: number;
    stepFinished: number;
    started?: number;
    finished?: number;
};

const PAGE = 50;

const STATUS: Record<Status, { icon: string; color: string; label: () => string; rank: number }> = {
    failed: { icon: "vp:i-[hugeicons--cancel-circle]", color: "--color-error", label: () => $L.l752, rank: 0 },
    stopped: { icon: "vp:i-[hugeicons--minus-sign-circle]", color: "--color-warning", label: () => $L.l763, rank: 1 },
    running: { icon: "vp:i-[svg-spinners--90-ring-with-bg]", color: "--color-primary", label: () => $L.l753, rank: 2 },
    waiting: { icon: "vp:i-[hugeicons--clock-01]", color: "--color-base-content", label: () => $L.l760, rank: 3 },
    blocked: { icon: "vp:i-[hugeicons--minus-sign-circle]", color: "--color-base-content", label: () => $L.l761, rank: 4 },
    done: { icon: "vp:i-[hugeicons--checkmark-circle-02]", color: "--color-success", label: () => $L.l754, rank: 5 },
};

const normalize = (s: Task["status"]): Status =>
    s == "completed" || s == "succeeded"
        ? "done"
        : s == "started" || s == "running"
          ? "running"
          : s == "failed"
            ? "failed"
            : s == "stopped"
              ? "stopped"
              : "waiting";

const humanize = (id?: string | null) =>
    (id ?? "")
        .replace(/([a-z0-9])([A-Z])/g, "$1 $2")
        .split(/[_\-\s]+/)
        .filter(Boolean)
        .map((w) => (w.length <= 3 && w == w.toUpperCase() ? w : w[0].toUpperCase() + w.slice(1).toLowerCase()))
        .join(" ");

/** Compact duration: "45s", "3m 12s", "1h 04m". */
const shortDuration = (ms?: number) => {
    if (ms == null || ms < 0) return "";
    const s = Math.round(ms / 1000);
    if (s < 60) return `${s}s`;
    const mnt = Math.floor(s / 60),
        sec = s % 60;
    if (mnt < 60) return sec ? `${mnt}m ${sec}s` : `${mnt}m`;
    const h = Math.floor(mnt / 60);
    return `${h}h ${String(mnt % 60).padStart(2, "0")}m`;
};

/** "Nov 9, 12:36 AM" */
const readyAt = (ms: number) =>
    new Date(ms).toLocaleString(undefined, { month: "short", day: "numeric", hour: "numeric", minute: "2-digit" });

const time = (d?: VPTypeApp.DateTime | null) => (d ? new Date(utc(d) as any).getTime() : undefined);

const formatLogs = (task: Task) =>
    (task.logs ?? [])
        .map((log) => `[${$U.date.local(utc(log.time))}]${log.event ? " " + log.event : ""}\n${log.message}`)
        .join("\n\n");

/** Build columns, table rows and catalog/schema groups from the run's tasks. */
const build = (tasks: Task[]) => {
    const cols = new Map<string, StepCol>();
    const rows = new Map<string, TableRow & { catalog?: string | null; schema?: string | null }>();

    for (const task of tasks) {
        if (!task.target || !task.step) continue;
        cols.set(task.step.key, task.step);
        const { catalog, schema, table, label } = task.target;
        const id = [catalog, schema, table].filter(Boolean).join(".");
        let row = rows.get(id);
        if (!row) {
            row = { id, label: label || humanize(table), table, cells: new Map(), status: "waiting", catalog, schema, work: 0 };
            rows.set(id, row);
        }
        const status = normalize(task.status);
        // Finished-with-warning: the step succeeded but the server recorded a problem (e.g. search index skipped).
        const warn = status == "done" && (task.logs ?? []).some((l) => l.event == "WARNING");
        row.cells.set(task.step.key, { task, status, warn });
    }

    const columns = [...cols.values()].sort((a, b) => a.order - b.order);

    // Per-row rollup: a queued step after a failed/stopped one will not run on its own.
    for (const row of rows.values()) {
        let broken = false;
        for (const col of columns) {
            const cell = row.cells.get(col.key);
            if (!cell) continue;
            if (broken && cell.status == "waiting") cell.status = "blocked";
            if (cell.status == "failed" || cell.status == "stopped") {
                broken = true;
                row.reason ??= cell.task.reason ?? undefined;
            }
            if (cell.warn) row.warning ??= cell.task.reason ?? undefined;
            if (cell.status == "running") row.current ??= col.label;
            const s = time(cell.task.started),
                f = time(cell.task.finished);
            if (s != null) row.started = Math.min(row.started ?? s, s);
            if (f != null) row.finished = Math.max(row.finished ?? f, f);
            row.work += cell.task.duration ?? 0;
        }
        const st = [...row.cells.values()].map((c) => c.status);
        row.status = st.includes("failed")
            ? "failed"
            : st.includes("stopped")
              ? "stopped"
              : st.includes("running")
                ? "running"
                : st.every((x) => x == "done")
                  ? "done"
                  : st.some((x) => x == "done")
                    ? "running" // part-way through: some done, rest queued
                    : "waiting";
        if (row.status == "running" && !row.current) {
            const next = columns.find((c) => row.cells.get(c.key)?.status == "waiting");
            row.current = next?.label;
        }
    }

    const catalogs = new Set([...rows.values()].map((r) => r.catalog ?? ""));
    const groups = new Map<string, Group>();
    for (const row of rows.values()) {
        const gid = `${row.catalog ?? ""}.${row.schema ?? ""}`;
        let g = groups.get(gid);
        if (!g) {
            const schemaLabel = humanize(row.schema) || "Tables";
            g = {
                id: gid,
                label: catalogs.size > 1 && row.catalog ? `${humanize(row.catalog)} › ${schemaLabel}` : schemaLabel,
                path: [row.catalog, row.schema].filter(Boolean).join(" › "),
                rows: [],
                counts: { done: 0, running: 0, waiting: 0, blocked: 0, failed: 0, stopped: 0 },
                stepTotal: 0,
                stepFinished: 0,
            };
            groups.set(gid, g);
        }
        g.rows.push(row);
        g.counts[row.status]++;
        for (const c of row.cells.values()) {
            g.stepTotal++;
            if (c.status == "done" || c.status == "failed" || c.status == "stopped") g.stepFinished++;
        }
        if (row.started != null) g.started = Math.min(g.started ?? row.started, row.started);
        if (row.finished != null) g.finished = Math.max(g.finished ?? row.finished, row.finished);
    }

    const byAttention = (a: { status: Status; label: string }, b: { status: Status; label: string }) =>
        STATUS[a.status].rank - STATUS[b.status].rank || a.label.localeCompare(b.label);
    const list = [...groups.values()];
    list.forEach((g) => g.rows.sort(byAttention));
    const groupRank = (g: Group) => (g.counts.failed || g.counts.stopped ? 0 : g.counts.running ? 1 : g.counts.waiting ? 2 : 3);
    list.sort((a, b) => groupRank(a) - groupRank(b) || a.label.localeCompare(b.label));

    return { columns, groups: list, rows: [...rows.values()] };
};

const matches = (row: TableRow, filter: Filter, query: string) =>
    (filter == "all" ||
        (filter == "attention" && (row.status == "failed" || row.status == "stopped")) ||
        (filter == "progress" && (row.status == "running" || row.status == "waiting")) ||
        (filter == "done" && row.status == "done")) &&
    (!query || row.label.toLowerCase().includes(query) || row.table.toLowerCase().includes(query));

const WarnIcon = (title: string) => (
    <i role="img" aria-label={title} title={title} class="vp:i-[hugeicons--alert-02]" style="color: var(--color-warning);" />
);

const StepIcon = (status: Status, title: string) => (
    <i
        role="img"
        aria-label={title}
        title={title}
        class={`${STATUS[status].icon} ${status == "blocked" ? "vp:opacity-35" : status == "waiting" ? "vp:opacity-45" : ""}`}
        style={`color: var(${STATUS[status].color});`}
    />
);

interface RunTablesView {
    run: VPTypeJobs.RunFull;
}

export const RunTablesView: m.ClosureComponent<RunTablesView> = () => {
    let filter: Filter = "all",
        query = "";
    /** User's explicit open/closed choices survive background reloads. */
    const groupChoice = new Map<string, boolean>(),
        openRows = new Set<string>(),
        openDetails = new Set<string>(),
        shown = new Map<string, number>();

    return {
        view: ({ attrs: { run } }) => {
            const { columns, groups, rows } = build(run.tasks ?? []);
            if (!rows.length) return null;

            const runLevel = (run.tasks ?? []).filter((t) => !t.target);
            const totals = {
                all: rows.length,
                attention: rows.filter((r) => r.status == "failed" || r.status == "stopped").length,
                progress: rows.filter((r) => r.status == "running" || r.status == "waiting").length,
                done: rows.filter((r) => r.status == "done").length,
            };
            const q = query.trim().toLowerCase();
            const filtering = filter != "all" || !!q;
            const isOpen = (g: Group) =>
                filtering ||
                (groupChoice.get(g.id) ??
                    (groups.length == 1 || g.counts.failed > 0 || g.counts.stopped > 0 || g.counts.running > 0));
            const tabs: Array<[Filter, string, number]> = [
                ["all", $L.l751, totals.all],
                ["attention", $L.l752, totals.attention],
                ["progress", $L.l753, totals.progress],
                ["done", $L.l754, totals.done],
            ];
            const visibleGroups = groups
                .map((g) => ({ g, list: g.rows.filter((r) => matches(r, filter, q)) }))
                .filter(({ list }) => list.length);

            return (
                <section class="RunTablesView">
                    {/* Run-level steps, e.g. "Read catalog · Databricks" */}
                    {runLevel.length > 0 && (
                        <div data-run-level>
                            {runLevel.map((t) => {
                                const st = normalize(t.status);
                                return (
                                    <span>
                                        {StepIcon(st, STATUS[st].label())}
                                        <b>{t.name}</b>
                                        <small>{shortDuration(t.duration)}</small>
                                    </span>
                                );
                            })}
                        </div>
                    )}

                    {/* Toolbar: status filter + search + expand/collapse */}
                    <div data-toolbar>
                        <div role="tablist" data-filters>
                            {tabs.map(([key, label, count]) => (
                                <button
                                    type="button"
                                    role="tab"
                                    aria-selected={filter == key}
                                    data-active={String(filter == key)}
                                    data-tone={key}
                                    disabled={key != "all" && !count}
                                    onclick={() => (filter = key)}
                                >
                                    {label} <b>{count.toLocaleString()}</b>
                                </button>
                            ))}
                        </div>
                        <label data-search>
                            <i class="vp:i-[hugeicons--search-01]" />
                            <input
                                type="search"
                                placeholder={$L.l755}
                                aria-label={$L.l755}
                                value={query}
                                oninput={(e: InputEvent) => (query = (e.target as HTMLInputElement).value)}
                            />
                        </label>
                        {groups.length > 1 && !filtering && (
                            <button
                                type="button"
                                class="vp:btn vp:btn-ghost vp:btn-xs"
                                onclick={() => {
                                    const anyClosed = groups.some((g) => !isOpen(g));
                                    groups.forEach((g) => groupChoice.set(g.id, anyClosed));
                                }}
                            >
                                {groups.some((g) => !isOpen(g)) ? $L.l756 : $L.l757}
                            </button>
                        )}
                    </div>

                    {!visibleGroups.length && <p data-empty>{$L.l765}</p>}

                    {visibleGroups.map(({ g, list }) => {
                        const open = isOpen(g),
                            pct = g.stepTotal ? Math.floor((g.stepFinished / g.stepTotal) * 100) : 0,
                            attention = g.counts.failed + g.counts.stopped,
                            limit = shown.get(g.id) ?? PAGE;
                        return (
                            <div data-group data-open={String(open)}>
                                <button
                                    type="button"
                                    data-group-header
                                    aria-expanded={open}
                                    onclick={() => groupChoice.set(g.id, !open)}
                                >
                                    <i class={open ? $A.icons.ui.chevronDown : $A.icons.ui.chevronRight} />
                                    <i class="vp:i-[hugeicons--folder-01] vp:opacity-60" />
                                    <span data-group-title>
                                        <b>{g.label}</b>
                                        <small>
                                            {g.path ? g.path + " · " : ""}
                                            {g.rows.length.toLocaleString()} {g.rows.length == 1 ? $L.l759 : $L.l758}
                                        </small>
                                    </span>
                                    {attention > 0 && (
                                        <span data-badge data-tone="attention">
                                            {$L.l768.replace("%count%", attention.toLocaleString())}
                                        </span>
                                    )}
                                    {g.counts.running + g.counts.waiting > 0 && (
                                        <span data-badge data-tone="progress">
                                            {$L.l769.replace("%count%", (g.counts.running + g.counts.waiting).toLocaleString())}
                                        </span>
                                    )}
                                    <span data-mini-progress title={`${pct}%`}>
                                        <span
                                            style={`width: ${pct}%; background-color: var(${attention ? "--color-error" : pct == 100 ? "--color-success" : "--color-primary"});`}
                                        />
                                    </span>
                                    <span data-group-pct>{pct}%</span>
                                    <span data-group-time>
                                        {pct == 100 && !attention && g.finished != null
                                            ? $L.l774.replace("%time%", readyAt(g.finished))
                                            : ""}
                                    </span>
                                </button>

                                {open && (
                                    <div data-grid-wrap>
                                        <table data-grid>
                                            <thead>
                                                <tr>
                                                    <th scope="col">{$L.l771}</th>
                                                    {columns.map((c) => (
                                                        <th scope="col" data-step-col title={c.label}>
                                                            {c.short || c.label}
                                                        </th>
                                                    ))}
                                                    <th scope="col">{$L.l040}</th>
                                                    <th scope="col" data-num title={$L.l773}>
                                                        {$L.l772}
                                                    </th>
                                                </tr>
                                            </thead>
                                            <tbody>
                                                {list.slice(0, limit).map((row) => {
                                                    const expanded = openRows.has(row.id),
                                                        took = row.work > 0 ? shortDuration(row.work) : "",
                                                        // Only show the technical name when it says more than the friendly one.
                                                        showRaw =
                                                            row.table.replace(/[_\-]+/g, " ").toLowerCase() != row.label.toLowerCase();
                                                    return [
                                                        <tr
                                                            data-row
                                                            data-status={row.status}
                                                            data-expanded={String(expanded)}
                                                            tabindex="0"
                                                            aria-expanded={expanded}
                                                            onclick={() =>
                                                                expanded ? openRows.delete(row.id) : openRows.add(row.id)
                                                            }
                                                            onkeydown={(e: KeyboardEvent) => {
                                                                if (e.key == "Enter" || e.key == " ") {
                                                                    e.preventDefault();
                                                                    expanded ? openRows.delete(row.id) : openRows.add(row.id);
                                                                }
                                                            }}
                                                        >
                                                            <th scope="row" title={row.id}>
                                                                <i class={expanded ? $A.icons.ui.chevronDown : $A.icons.ui.chevronRight} />
                                                                <span>
                                                                    <b>{row.label}</b>
                                                                    {showRaw && <small>{row.table}</small>}
                                                                </span>
                                                            </th>
                                                            {columns.map((c) => {
                                                                const cell = row.cells.get(c.key);
                                                                if (!cell) return <td data-step-col />;
                                                                const d = cell.task.duration
                                                                    ? ` (${shortDuration(cell.task.duration)})`
                                                                    : "";
                                                                return (
                                                                    <td data-step-col>
                                                                        {cell.warn
                                                                            ? WarnIcon(`${c.label}: ${cell.task.reason ?? ""}${d}`)
                                                                            : StepIcon(cell.status, `${c.label}: ${STATUS[cell.status].label()}${d}`)}
                                                                    </td>
                                                                );
                                                            })}
                                                            <td data-row-status>
                                                                {row.status == "failed" || row.status == "stopped" ? (
                                                                    <span data-tone="attention">{row.reason || STATUS[row.status].label()}</span>
                                                                ) : row.status == "running" ? (
                                                                    <span data-tone="progress">
                                                                        {row.current ? $L.l762.replace("%step%", row.current) : $L.l753}
                                                                    </span>
                                                                ) : row.status == "done" && row.warning ? (
                                                                    <span style="color: var(--color-warning);">{row.warning}</span>
                                                                ) : (
                                                                    <span data-tone={row.status}>{STATUS[row.status].label()}</span>
                                                                )}
                                                            </td>
                                                            <td data-num title={$L.l773}>
                                                                {took}
                                                            </td>
                                                        </tr>,
                                                        expanded && (
                                                            <tr data-row-detail>
                                                                <td colspan={columns.length + 3}>
                                                                    <h4>{$L.l767.replace("%table%", row.label)}</h4>
                                                                    <ol data-timeline>
                                                                        {columns.map((c) => {
                                                                            const cell = row.cells.get(c.key);
                                                                            if (!cell) return null;
                                                                            const t = cell.task,
                                                                                failed =
                                                                                    cell.status == "failed" || cell.status == "stopped" || !!cell.warn;
                                                                            return (
                                                                                <li data-status={cell.status}>
                                                                                    {cell.warn
                                                                                        ? WarnIcon(t.reason ?? "")
                                                                                        : StepIcon(cell.status, STATUS[cell.status].label())}
                                                                                    <div>
                                                                                        <b>{c.label}</b>
                                                                                        <small>{failed ? t.reason || t.note : t.note}</small>
                                                                                        {failed && (
                                                                                            <div>
                                                                                                <button
                                                                                                    type="button"
                                                                                                    class="vp:btn vp:btn-ghost vp:btn-xs vp:px-1 vp:text-error"
                                                                                                    aria-expanded={openDetails.has(t.id)}
                                                                                                    onclick={(e: MouseEvent) => {
                                                                                                        e.stopPropagation();
                                                                                                        openDetails.has(t.id)
                                                                                                            ? openDetails.delete(t.id)
                                                                                                            : openDetails.add(t.id);
                                                                                                    }}
                                                                                                >
                                                                                                    <i
                                                                                                        class={
                                                                                                            openDetails.has(t.id)
                                                                                                                ? $A.icons.ui.chevronUp
                                                                                                                : $A.icons.ui.chevronDown
                                                                                                        }
                                                                                                    />
                                                                                                    {openDetails.has(t.id) ? $L.l749 : $L.l748}
                                                                                                </button>
                                                                                                {openDetails.has(t.id) && (
                                                                                                    <div data-task-details>
                                                                                                        <pre>{formatLogs(t) || $L.l750}</pre>
                                                                                                        {!!t.logs?.length && m(CopyText, { value: formatLogs(t) })}
                                                                                                    </div>
                                                                                                )}
                                                                                            </div>
                                                                                        )}
                                                                                    </div>
                                                                                    <span data-when>
                                                                                        {t.started ? $U.date.local(utc(t.started)) : STATUS[cell.status].label()}
                                                                                        {t.duration ? <b>{shortDuration(t.duration)}</b> : null}
                                                                                    </span>
                                                                                </li>
                                                                            );
                                                                        })}
                                                                    </ol>
                                                                </td>
                                                            </tr>
                                                        ),
                                                    ];
                                                })}
                                            </tbody>
                                        </table>
                                        {list.length > limit && (
                                            <button
                                                type="button"
                                                class="vp:btn vp:btn-ghost vp:btn-sm vp:w-full"
                                                onclick={() => shown.set(g.id, limit + PAGE)}
                                            >
                                                {$L.l764.replace("%count%", Math.min(PAGE, list.length - limit).toString())}
                                            </button>
                                        )}
                                    </div>
                                )}
                            </div>
                        );
                    })}
                </section>
            );
        },
    };
};
