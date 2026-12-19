/** Notification centre: the words and small rules, kept apart from the screens so they can be tested. */

export type NotificationType = "approval" | "mention" | "assigned" | "agent_finished" | "agent_failed" | "job_failed" | "agent_budget" | "data_monitor";

export type NotificationItem = {
    id: number;
    type: NotificationType;
    sourceKind: string;
    sourceId: string;
    title: string;
    detail?: string | null;
    actorId?: number | null;
    actor?: string | null;
    actorIsAgent: boolean;
    createdAt: string;
    read: boolean;
    link: string;
};

export type NotificationPage = { items: NotificationItem[]; unread: number; hasMore: boolean };

/** What a person sees as the type of an item. */
export const TYPE_LABEL: Record<NotificationType, string> = {
    approval: "Approval",
    mention: "Mention",
    assigned: "Assigned",
    agent_finished: "Agent finished",
    agent_failed: "Agent failed",
    job_failed: "Failed job or check",
    agent_budget: "Agent budget",
    data_monitor: "Data monitor",
};

/** Filter chips: the two agent types are one chip. */
export const FILTERS: { key: string; label: string }[] = [
    { key: "", label: "All" },
    { key: "approval", label: "Approvals" },
    { key: "mention", label: "Mentions" },
    { key: "assigned", label: "Assigned" },
    { key: "agents", label: "Agents" },
    { key: "job_failed", label: "Failed jobs" },
];

/** The five switches of "Choose types": the two agent types go together. */
export const SWITCHES: { key: string; label: string; types: NotificationType[] }[] = [
    { key: "approval", label: "Approval requests", types: ["approval"] },
    { key: "mention", label: "Mentions", types: ["mention"] },
    { key: "assigned", label: "Assigned work", types: ["assigned"] },
    { key: "agents", label: "Agent finished or failed", types: ["agent_finished", "agent_failed"] },
    { key: "job_failed", label: "Failed jobs or quality checks", types: ["job_failed"] },
];

/** The number on the bell: nothing at zero, "99+" from 100. */
export const countText = (n: number): string => (n <= 0 ? "" : n > 99 ? "99+" : String(n));

/** The bell's name for a screen reader. */
export const bellName = (n: number): string => `Notifications, ${Math.max(0, n)} unread`;

/** Said once when a live item arrives. */
export const announcement = (item: Pick<NotificationItem, "type">): string => `1 new notification: ${TYPE_LABEL[item.type] ?? "Notification"}`;

/** "now", "5 min ago", "3 h ago", "2 d ago" */
export const age = (iso: string, now = Date.now()): string => {
    const min = Math.floor(Math.max(0, now - +new Date(iso)) / 60000);
    if (min < 1) return "now";
    if (min < 60) return `${min} min ago`;
    if (min < 1440) return `${Math.floor(min / 60)} h ago`;
    return `${Math.floor(min / 1440)} d ago`;
};

/** A live item goes to the top of the list once (the same item arriving again replaces itself); the list is cut to the page size. */
export const withLive = (items: NotificationItem[], item: NotificationItem, filter: string, size = 20): NotificationItem[] => {
    const wanted = filter === "" || (filter === "agents" ? item.type.startsWith("agent_") : item.type === filter);
    if (!wanted) return items;
    return [item, ...items.filter((i) => i.id !== item.id)].slice(0, size);
};

/** Only a path inside the app is ever followed. */
export const safeLink = (link: string): string => (/^\/(?!\/)/.test(link) ? link : "/notifications");
