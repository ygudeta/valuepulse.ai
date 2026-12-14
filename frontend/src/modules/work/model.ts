/** Work tracker: the shapes the API returns and the small rules the page shares with its tests. */

export type Who = { id: string; name: string; kind: "person" | "agent" | "integration" };
export type Project = { id: string; name: string; key: string; description?: string; archived: boolean };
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
};
export type Answer = {
    summary: string;
    groups: Array<{ title: string; who?: Who | null; items: Array<Item> }>;
    total: number;
    more: number;
    boardLink?: string | null;
};
export type Link = { id: string; kind: string; title: string; url?: string | null; targetId?: string | null };
export type Comment = { id: string; author?: Who | null; text: string; createdAt: string };
export type Detail = { item: Item; links: Array<Link>; comments: Array<Comment>; canEdit: boolean; canComment: boolean };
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
};

export const STATUSES = ["Backlog", "InProgress", "InReview", "Done"];
export const PRIORITIES = ["Low", "Medium", "High", "Urgent"];
export const TYPES = ["Task", "Bug", "Feature", "Chore", "Epic"];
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
    session: "signed in",
    token: "access token",
    "agent-credential": "agent credential",
};
export const label = (v?: string | null) => (v ? (LABELS[v] ?? v) : "");

/** Where a link leads inside the app, or its https address. */
export const linkHref = (l: Link) =>
    l.kind === "CollabThread" ? (l.targetId ? `/collab/chat?c=${l.targetId}` : "") : l.kind === "WorkDocument" ? (l.targetId ? `/workiq/file/${l.targetId}` : "") : (l.url ?? "");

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
        case "denied":
            return `was refused (${e.field ?? "access"})`;
        default:
            if (e.field === "deleted") return "deleted the item";
            if (e.field === "none") return "saved it with no changes";
            if (e.field === "description") return "edited the description";
            if (e.field === "rank") return "changed its place in the list";
            return `changed ${e.field ?? "a field"} from “${label(e.oldValue)}” to “${label(e.newValue)}”`;
    }
};
