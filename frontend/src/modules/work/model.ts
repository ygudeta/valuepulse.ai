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
export const TYPES = ["Task", "Bug", "Feature", "Chore"];
export const LINK_KINDS = ["PullRequest", "Commit", "Evidence", "CollabThread", "WorkDocument"];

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
