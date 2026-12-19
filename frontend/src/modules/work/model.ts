/** Work tracker: the shapes the API returns and the small rules the page shares with its tests. */

export type Who = { id: string; name: string; kind: "person" | "agent" | "integration" };
export type Project = { id: string; name: string; key: string; description?: string; archived: boolean; /** The project chose to plan sprints. */ sprints?: boolean };

/** The story point scale, the same on the card, the panel and the list. */
export const POINTS = [0, 1, 2, 3, 5, 8, 13, 21];
export type SprintState = "Planned" | "Active" | "Completed";
export type Totals = {
    items: number;
    points: number;
    donePoints: number;
    notEstimated: number;
    perAssignee: Array<{ assignee: Who | null; items: number; points: number; donePoints: number }>;
};
export type Sprint = {
    id: string;
    name: string;
    goal?: string | null;
    startDate: string;
    endDate: string;
    state: SprintState;
    itemIds: Array<string>;
    totals: Totals;
    record?: { items: number; points: number; donePoints: number; at?: string } | null;
};
export type SprintBoard = { enabled: boolean; canPlan: boolean; canWrite: boolean; sprints: Array<Sprint>; backlog: Array<string>; items: Array<Item> };

/** "Sprint 3" is followed by "Sprint 4"; any other name gets " (next)". */
export const nextSprintName = (name: string) => (/\d+\s*$/.test(name) ? name.replace(/(\d+)(\s*)$/, (_, n, s) => `${Number(n) + 1}${s}`) : `${name} (next)`);

/** The text of a points total in one line. */
export const totalsLine = (t: Totals) =>
    `${t.items} ${t.items === 1 ? "item" : "items"}, ${t.points} ${t.points === 1 ? "point" : "points"}, ${t.donePoints} done${t.notEstimated ? `, ${t.notEstimated} not estimated` : ""}`;
export type Item = {
    id: string;
    key: string;
    projectId: string;
    title: string;
    description?: string;
    type: string;
    status: string;
    priority: string;
    assignee?: Who | null;
    labels: Array<string>;
    dueDate?: string | null;
    linkCount: number;
    evidenceCount: number;
    commentCount: number;
    projectName?: string;
    rank?: number;
    createdBy?: Who | null;
    updatedAt?: string;
    blocked?: { reason: string; unblocker?: Who | null; by?: Who | null; at: string } | null;
    epic?: { id: string; key: string; title: string } | null;
    progress?: { done: number; total: number } | null;
    members?: Array<Who> | null;
    coverFileId?: string | null;
    decision?: string | null;
    startDate?: string | null;
    effortHours?: number | null;
    repeat?: string | null;
    parent?: { id: string; key: string; title: string } | null;
    /** Direct subtasks, done over total. */
    subtasks?: { done: number; total: number } | null;
    /** Set while something it waits on is open (or was rejected). */
    waiting?: { on: Array<string>; rejected: Array<string> } | null;
    /** Other projects that show this item, besides its home project. */
    otherProjects?: Array<{ id: string; name: string; key: string }>;
    /** Story points; absent when not estimated (which is not the same as 0). */
    points?: number | null;
    sprint?: { id: string; name: string; state: string } | null;
};
export type Clash = { blockerId: string; blockerKey: string; blockerDue: string; dependentKey: string; dependentStart: string };
export type ShiftLine = {
    id: string;
    key: string;
    title: string;
    owner?: Who | null;
    oldStart?: string | null;
    oldDue?: string | null;
    newStart?: string | null;
    newDue?: string | null;
    canChange: boolean;
};
export type Reaction = { emoji: string; count: number; mine: boolean; names: Array<string> };
export type InboxEntry = { id: string; kind: string; text: string; at: string; read: boolean; archived: boolean; actor?: Who | null; item?: Item | null };
export const REACTIONS = ["👍", "❤️", "🎉", "👀", "✅"];

/** A calendar day some days after another, both as YYYY-MM-DD. */
export const addDays = (day: string, days: number) => new Date(Date.parse(`${day}T00:00:00Z`) + days * 86400000).toISOString().slice(0, 10);

/** The quick reschedule choices: Next week is next Monday. */
export const rescheduleTo = (choice: string, today: string): string => {
    if (choice === "today") return today;
    if (choice === "tomorrow") return addDays(today, 1);
    if (choice === "nextWeek") return addDays(today, 7 - ((new Date(`${today}T00:00:00Z`).getUTCDay() + 6) % 7));
    return "";
};

/** My work, in the order shown. */
export const GROUPS: Array<[string, string]> = [
    ["recent", "Recently assigned"],
    ["today", "Today"],
    ["upcoming", "Upcoming"],
    ["later", "Later"],
];
/** Where an item goes once its due date changes (the server decides on load; an undated one keeps "recent"). */
export const groupFor = (dueDate: string | null | undefined, group: string, today: string) =>
    dueDate && dueDate <= today ? "today" : dueDate && dueDate <= addDays(today, 7) ? "upcoming" : group === "recent" ? "recent" : "later";

/** The @word being typed just before the caret, or null. */
export const mentionAt = (text: string, caret: number) => /(?:^|\s)@([\p{L}\p{N} ]{0,30})$/u.exec(text.slice(0, caret))?.[1] ?? null;
export type Answer = {
    summary: string;
    groups: Array<{ title: string; who?: Who | null; items: Array<Item>; note?: string | null }>;
    total: number;
    more: number;
    boardLink?: string | null;
    /** the filter used, in plain words */
    filter?: string | null;
    notes?: Array<string> | null;
    /** more than one person matched: each choice is a full question to ask */
    choices?: Array<{ label: string; question: string }> | null;
    /** follow-ups that keep the filters ("only mine", "by person") */
    chips?: Array<string> | null;
};
export type Link = { id: string; kind: string; title: string; url?: string | null; targetId?: string | null };
export type Comment = { id: string; author?: Who | null; text: string; createdAt: string; reactions?: Array<Reaction> };
export type Detail = {
    item: Item;
    links: Array<Link>;
    comments: Array<Comment>;
    canEdit: boolean;
    canComment: boolean;
    /** where the item came from; absent unless this viewer may open that source */
    source?: { kind: "recording" | "message"; label: string; recordingId?: string; second?: number | null; channelId?: string; messageId?: string };
    following?: boolean;
    canDecide?: boolean;
    subtasks?: Array<Item>;
    blockedBy?: Array<Item>;
    blocking?: Array<Item>;
    clashes?: Array<Clash>;
    decided?: { by?: Who | null; at: string } | null;
};
export type Event = {
    id: string;
    at: string;
    itemId?: string | null;
    itemKey?: string | null;
    actor: Who;
    credential: string;
    type: string;
    field?: string | null;
    oldValue?: string | null;
    newValue?: string | null;
    /** Set when this viewer may undo the change (an agent's or a rule's). */
    undoChangeId?: string | null;
};

export const STATUSES = ["Backlog", "InProgress", "InReview", "Done"];
export const PRIORITIES = ["Low", "Medium", "High", "Urgent"];
export const TYPES = ["Task", "Bug", "Feature", "Chore", "Epic", "Approval", "Milestone"];
export const REPEATS = ["None", "Daily", "Weekly", "Monthly"];
/** Attachments have their own "Attach file" section, so they are not offered here. */
export const LINK_KINDS = ["PullRequest", "Commit", "Evidence", "CollabThread", "WorkDocument", "Cover"];

/** Quick filters: the URL parameter, which is also the server's, and its name on the chip. */
export const CHIPS: Array<[string, string]> = [
    ["mine", "Mine"],
    ["needsMe", "Needs me"],
    ["agents", "Agents only"],
    ["blocked", "Blocked"],
    ["recent", "Recently updated"],
];

/** A question about work, by its opening words (the server decides; this only saves a call for anything else). */
export const looksLikeWorkQuestion = (q: string) =>
    /^(please )?(who(['’]s| is| are)( currently)? working on|what(['’]s| is| am| are) .*(blocked|doing|working on)|what (did|has|have) .+ (finish|complete|ship|done|get done)|(which|what)( work)?( items?| tasks?| tickets?)?.* (blocked|needs? me|waiting (on|for) (me|my))|(show|list).* blocked)/i.test(q.trim());

/** The place between two neighbours in a column (either may be missing). */
export const rankBetween = (before?: number, after?: number, current = 0) =>
    before === undefined && after === undefined ? current : before === undefined ? after! - 1 : after === undefined ? before + 1 : (before + after) / 2;

/** The weeks of a month (Monday first) as YYYY-MM-DD strings; null outside the month. */
export const monthGrid = (year: number, month: number): Array<Array<string | null>> => {
    const lead = (new Date(Date.UTC(year, month, 1)).getUTCDay() + 6) % 7,
        days = new Date(Date.UTC(year, month + 1, 0)).getUTCDate();
    const cells: Array<string | null> = Array.from({ length: lead }, () => null);
    for (let d = 1; d <= days; d++) cells.push(`${year}-${String(month + 1).padStart(2, "0")}-${String(d).padStart(2, "0")}`);
    while (cells.length % 7) cells.push(null);
    return Array.from({ length: cells.length / 7 }, (_, w) => cells.slice(w * 7, w * 7 + 7));
};

export const overdue = (i: { dueDate?: string | null; status: string }, today = new Date().toLocaleDateString("en-CA")) =>
    !!i.dueDate && i.status !== "Done" && i.dueDate < today;

const LABELS: Record<string, string> = {
    InProgress: "In progress",
    InReview: "In review",
    PullRequest: "Pull request",
    Evidence: "Evidence video",
    CollabThread: "CollabIQ thread",
    WorkDocument: "WorkIQ document",
    Attachment: "WorkIQ file",
    session: "signed in",
    token: "access token",
    "agent-credential": "agent credential",
};
export const label = (v?: string | null) => (v ? (LABELS[v] ?? v) : "");

/** Where a link leads inside the app, or its https address. */
export const linkHref = (l: Link) =>
    l.kind === "CollabThread" ? (l.targetId ? `/collab/chat?c=${l.targetId}` : "") : l.kind === "WorkDocument" || l.kind === "Attachment" ? (l.targetId ? `/workiq/file/${l.targetId}` : "") : (l.url ?? "");

const article = (noun: string) => `${/^[aeiou]/i.test(noun) ? "an" : "a"} ${noun}`;

/** One history line in plain words. */
export const describeEvent = (e: Event): string => {
    switch (e.type) {
        case "created":
            return e.itemId ? `created the item “${e.newValue ?? ""}”` : `created the project ${e.newValue ?? ""}`;
        case "status":
            return `moved it from ${label(e.oldValue)} to ${label(e.newValue)}`;
        case "assignee":
            return e.newValue ? `assigned it to ${e.newValue}` : `unassigned ${e.oldValue ?? ""}`;
        case "link.added":
            return `added ${article(label(e.field))} link: ${e.newValue ?? ""}`;
        case "link.removed":
            return `removed ${article(label(e.field))} link`;
        case "link.merged":
            return e.newValue ? `recorded a pull request as merged on ${e.newValue}` : "cleared a pull request's merge date";
        case "comment":
            return `commented: ${e.newValue ?? ""}`;
        case "blocked":
            return `marked it blocked: ${e.newValue ?? ""}`;
        case "unblocked":
            return "unblocked it";
        case "decision":
            return e.newValue === "Approved" ? "approved it" : e.newValue === "Rejected" ? "rejected it" : "requested changes";
        case "denied":
            return `was refused (${e.field ?? "access"})`;
        case "dependency.added":
            return e.field === "blocking" ? `made ${e.newValue ?? ""} wait on it` : `made it wait on ${e.newValue ?? ""}`;
        case "dependency.removed":
            return e.field === "blocking" ? `stopped ${e.oldValue ?? ""} waiting on it` : `stopped it waiting on ${e.oldValue ?? ""}`;
        case "project.added":
            return `added it to the project ${e.newValue ?? ""}`;
        case "project.removed":
            return `removed it from the project ${e.oldValue ?? ""}`;
        case "repeat":
            return e.field === "previous" ? `made it as the next repeat of ${e.newValue ?? ""}` : `made the next repeat, ${e.newValue ?? ""}`;
        default:
            if (e.field === "subtask") return `added the subtask “${e.newValue ?? ""}”`;
            if (e.field === "deleted") return "deleted the item";
            if (e.field === "none") return "saved it with no changes";
            if (e.field === "description") return "edited the description";
            if (e.field === "rank") return "changed its place in the list";
            if (e.field === "backlog rank") return "changed its place in the backlog";
            if (e.field === "sprint") return `moved it from ${e.oldValue ?? "the backlog"} to ${e.newValue ?? "the backlog"}`;
            if (e.field === "story points") return e.newValue == null ? "cleared the story points" : `set the story points to ${e.newValue}`;
            if (e.field === "sprints") return "turned on sprints for the project";
            if (e.field === "sprint created") return `created the sprint “${e.newValue ?? ""}”`;
            if (e.field === "sprint started") return "started the sprint";
            if (e.field === "sprint completed") return "completed the sprint";
            if (e.field === "sprint deleted") return "deleted the sprint";
            if (e.field === "sprint restored") return `put the sprint back to ${e.newValue ?? ""}`;
            if (e.field === "sprint name") return `renamed the sprint from “${e.oldValue ?? ""}” to “${e.newValue ?? ""}”`;
            if (e.field === "sprint goal") return "changed the sprint goal";
            if (e.field === "sprint dates") return `changed the sprint dates from ${e.oldValue ?? ""} to ${e.newValue ?? ""}`;
            if (e.oldValue == null && e.newValue != null) return `set ${e.field ?? "a field"} to “${label(e.newValue)}”`;
            if (e.newValue == null && e.oldValue != null) return `cleared ${e.field ?? "a field"} (was “${label(e.oldValue)}”)`;
            return `changed ${e.field ?? "a field"} from “${label(e.oldValue)}” to “${label(e.newValue)}”`;
    }
};

// ---------------------------------------------------------------- phase 2: dates, effort, shifting

/** What an effort box sends: empty clears it, anything else is hours. */
export const effortChange = (typed: string): Record<string, unknown> => (typed.trim() === "" ? { clearEffort: true } : { effortHours: Number(typed) });

/** The warning when what an item waits on ends after it starts. */
export const clashText = (c: Clash, day: (d: string) => string = (d) => d) =>
    `${c.dependentKey} starts ${day(c.dependentStart)}, but ${c.blockerKey} is due ${day(c.blockerDue)}.`;

/** One line of the shift list: the old and new dates of one item. */
export const shiftDates = (l: ShiftLine, day: (d: string) => string = (d) => d) =>
    `${l.newStart ? `start ${l.oldStart ? day(l.oldStart) : "none"} to ${day(l.newStart)}, ` : ""}due ${l.oldDue ? day(l.oldDue) : "none"} to ${l.newDue ? day(l.newDue) : "none"}`;

/** Confirm is offered only when every listed item may be changed: all or none. */
export const canConfirmShift = (lines: Array<ShiftLine> | null) => !!lines && lines.length > 0 && lines.every((l) => l.canChange);

/** What Confirm sends back: exactly the dates that were shown. */
export const shiftPayload = (lines: Array<ShiftLine>) => ({
    items: lines.map(({ id, oldStart, oldDue, newStart, newDue }) => ({ id, oldStart: oldStart ?? null, oldDue: oldDue ?? null, newStart: newStart ?? null, newDue: newDue ?? null })),
});

/** Items that may be a parent: same project, not itself and not one of its own subtasks (the server checks again). */
export const parentChoices = <T extends Pick<Item, "id" | "projectId" | "parent">>(all: Array<T>, item: T): Array<T> => {
    const byId = new Map(all.map((x) => [x.id, x]));
    const below = (x: T) => {
        for (let at: T | undefined = x, n = 0; at && n < 10; n++) {
            if (at.id === item.id) return true;
            at = at.parent ? byId.get(at.parent.id) : undefined;
        }
        return false;
    };
    return all.filter((x) => x.projectId === item.projectId && !below(x));
};
