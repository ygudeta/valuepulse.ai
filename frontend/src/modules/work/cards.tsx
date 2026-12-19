import m from "mithril";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { label, looksLikeWorkQuestion, overdue, type Item, type Who } from "./model";

/** The pieces of a work card, shared by the board and the answer cards so both look and read the same. */

export const api = <T,>(url: string, method = "GET", body?: unknown): Promise<T> =>
    $U.http.query<any>({ url, method, ...(body !== undefined ? { body } : {}), background: true } as any) as Promise<T>;

/** Whether the work tracker answers this (the server decides; the wording check only saves a call). */
export const workQuestion = async (q: string) =>
    looksLikeWorkQuestion(q) &&
    !!(await api<{ answer: unknown }>(`/work-tracker/ask?q=${encodeURIComponent(q)}&timeZone=${encodeURIComponent(timeZone())}`).catch(() => null))?.answer;

export const profileHref =(who: Who) => `/workiq/work/people/${who.id}`;
export const itemHref = (i: { projectId: string; key: string }) => `/workiq/work?project=${i.projectId}&item=${i.key}`;
export const timeZone = () => Intl.DateTimeFormat().resolvedOptions().timeZone;
export const shortDay = (day: string) => new Date(`${day}T00:00:00`).toLocaleDateString(undefined, { day: "numeric", month: "short" });
export const moment = (at: string) => new Date(at).toLocaleString(undefined, { dateStyle: "medium", timeStyle: "short" });

const shortName = (name: string) => name.replace(/\s*\(ai agent\)$/i, "");
const initials = (name: string) =>
    shortName(name)
        .split(/\s+/)
        .map((w) => w[0])
        .slice(0, 2)
        .join("")
        .toUpperCase();

export const avatar = (who?: Who | null) =>
    who ? (
        <span data-avatar-chip data-kind-of={who.kind} title={who.name}>
            <span data-face role="img" aria-label={who.name}>
                {initials(who.name)}
            </span>
            {who.kind === "agent" && (
                <b data-ai data-agent-badge title="AI agent">
                    AI<span data-sr> agent</span>
                </b>
            )}
        </span>
    ) : (
        <span data-avatar-chip title="Unassigned">
            <span data-face data-empty role="img" aria-label="Unassigned">
                ?
            </span>
        </span>
    );

export const TYPE_ICON: Record<string, string> = {
    Task: "vp:i-[solar--check-square-linear]",
    Bug: "vp:i-[solar--bug-linear]",
    Feature: "vp:i-[solar--star-linear]",
    Chore: "vp:i-[solar--settings-linear]",
    Epic: "vp:i-[solar--layers-linear]",
    Approval: "vp:i-[solar--verified-check-linear]",
    Milestone: "vp:i-[solar--flag-linear]",
};
const PRIORITY_ICON: Record<string, string> = {
    Urgent: "vp:i-[solar--double-alt-arrow-up-linear]",
    High: "vp:i-[solar--alt-arrow-up-linear]",
    Medium: "vp:i-[solar--minus-circle-linear]",
    Low: "vp:i-[solar--alt-arrow-down-linear]",
};
export const STATUS_ICON: Record<string, string> = {
    Backlog: "vp:i-[solar--inbox-linear]",
    InProgress: "vp:i-[solar--play-circle-linear]",
    InReview: "vp:i-[solar--eye-linear]",
    Done: "vp:i-[solar--check-circle-linear]",
};

export const priorityChip = (priority: string) => (
    <span data-chip data-priority={priority}>
        <i class={PRIORITY_ICON[priority]} aria-hidden="true" />
        {priority}
    </span>
);

export const progressBar = (p: NonNullable<Item["progress"]>) => {
    const percent = Math.round((100 * p.done) / p.total);
    return (
        <div data-progress>
            <progress max="100" value={percent} aria-label={`${p.done} of ${p.total} done`} />
            <span>{percent}%</span>
        </div>
    );
};

export const blockedNote = (i: Item) =>
    i.blocked && (
        <p data-blocked>
            <i class="vp:i-[solar--forbidden-circle-linear]" aria-hidden="true" />
            <span>
                <b>Blocked</b> {i.blocked.reason}
                {i.blocked.unblocker && <small> · {shortName(i.blocked.unblocker.name)} can unblock</small>}
                <small> · since {moment(i.blocked.at)}</small>
            </span>
        </p>
    );

/** What an item waits on: an icon and the word, never colour alone. */
export const waitingNote = (i: Item) =>
    i.waiting && (
        <p data-waiting>
            <i class="vp:i-[solar--hourglass-linear]" aria-hidden="true" />
            <span>
                <b>Waiting</b>
                {i.waiting.on.length > 0 && ` on ${i.waiting.on.join(", ")}`}
                {i.waiting.rejected.length > 0 && ` · ${i.waiting.rejected.join(", ")} was rejected`}
            </span>
        </p>
    );

/** The kind of an item in front of its key: a diamond for a milestone, else its icon. */
export const kindMark = (i: Item) =>
    i.type === "Milestone" ? (
        <span data-diamond role="img" aria-label="Milestone">
            ◆
        </span>
    ) : (
        <i class={TYPE_ICON[i.type]} aria-label={i.type} role="img" />
    );

// covers are read with the person's own session; a file they may not open simply shows no picture
const covers = new Map<string, string>();
export const cover = (fileId: string) => {
    if (!covers.has(fileId)) {
        covers.set(fileId, "");
        fetch(`${$V.api.endpoints.root}/workiq/files/${fileId}/content`, { credentials: "include" })
            .then(async (res) => {
                if (!res.ok) return;
                covers.set(fileId, URL.createObjectURL(await res.blob()));
                m.redraw();
            })
            .catch(() => {});
    }
    const url = covers.get(fileId);
    return url ? <img data-cover src={url} alt="" /> : null;
};

const count = (icon: string, n: number, what: string) =>
    n > 0 && (
        <span data-count-of={what} title={`${n} ${what}`}>
            <i class={icon} aria-hidden="true" />
            {n}
            <span data-sr> {what}</span>
        </span>
    );

/** Story points as a small badge; its words are "5 points" for a screen reader. Nothing when not estimated. */
export const pointsChip = (i: Pick<Item, "points">) =>
    i.points == null ? null : (
        <span data-chip data-points={i.points} title={`${i.points} ${i.points === 1 ? "point" : "points"}`}>
            <span aria-hidden="true">{i.points}</span>
            <span data-sr>
                {i.points} {i.points === 1 ? "point" : "points"}
            </span>
        </span>
    );

/** The sprint an item is in (a name, never colour alone). Nothing for an item in no sprint. */
export const sprintChip = (i: Pick<Item, "sprint">) =>
    i.sprint ? (
        <span data-chip data-sprint-chip title={`Sprint: ${i.sprint.name}`}>
            <i class="vp:i-[solar--calendar-mark-linear]" aria-hidden="true" />
            <span data-sr>Sprint </span>
            {i.sprint.name}
        </span>
    ) : null;

/** The body of a board card. */
export const cardBody = (i: Item) => [
    i.coverFileId && cover(i.coverFileId),
    <span data-chip data-epic title={i.epic ? "Epic" : "Project"}>
        {i.epic?.title ?? i.projectName}
    </span>,
    <span data-key>
        {kindMark(i)}
        {i.key}
    </span>,
    // the card handles the click and the keys; this names the way in for pointers and assistive technology
    <button type="button" data-card-open tabindex="-1">
        <b data-title>{i.title}</b>
    </button>,
    <span data-chips>
        {priorityChip(i.priority)}
        {pointsChip(i)}
        {i.dueDate && (
            <span data-chip data-due data-overdue={overdue(i) ? "true" : undefined}>
                <i class="vp:i-[solar--calendar-linear]" aria-hidden="true" />
                {shortDay(i.dueDate)}
                {overdue(i) && <span data-sr> overdue</span>}
            </span>
        )}
        {i.labels.map((l) => (
            <span data-chip data-label>
                {l}
            </span>
        ))}
        {i.subtasks && (
            <span data-chip data-subtasks title="Subtasks done">
                {i.subtasks.done}/{i.subtasks.total}
                <span data-sr> subtasks done</span>
            </span>
        )}
    </span>,
    blockedNote(i),
    waitingNote(i),
    i.progress && progressBar(i.progress),
    <span data-foot>
        <span data-faces>
            {(i.members?.length ? i.members.slice(0, 3) : [i.assignee]).map(avatar)}
            {(i.members?.length ?? 0) > 3 && <small>+{i.members!.length - 3}</small>}
        </span>
        <span data-counts>
            {count("vp:i-[solar--chat-round-line-linear]", i.commentCount, "comments")}
            {count("vp:i-[solar--paperclip-linear]", i.linkCount, "links")}
        </span>
    </span>,
];

/** An answer card: title, status, priority, who (with the AI badge), last update and progress when known. */
export const answerCard = (i: Item, onOpen?: (i: Item) => void) => (
    <li data-answer-card={i.key} key={i.id}>
        <button type="button" onclick={() => (onOpen ? onOpen(i) : m.route.set(itemHref(i)))}>
            <span data-key>
                <i class={TYPE_ICON[i.type]} aria-hidden="true" />
                {i.key}
            </span>
            <b data-title>{i.title}</b>
            <span data-chips>
                <span data-chip data-status={i.status}>
                    {label(i.status)}
                </span>
                {priorityChip(i.priority)}
                {pointsChip(i)}
                {sprintChip(i)}
            </span>
            {blockedNote(i)}
            {waitingNote(i)}
            {i.progress && progressBar(i.progress)}
            <span data-foot>
                <span data-faces>
                    {avatar(i.assignee)}
                    <small>{i.assignee ? shortName(i.assignee.name) : "Unassigned"}</small>
                </span>
                {i.updatedAt && <small>Updated {moment(i.updatedAt)}</small>}
            </span>
        </button>
    </li>
);
