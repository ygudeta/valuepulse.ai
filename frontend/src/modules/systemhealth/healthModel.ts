/** System health: the shapes the API returns and the small pure helpers the page uses. */

/** not_checked: listed but not checked yet (only past the first 100 connections or engines). */
export type HealthState = "healthy" | "failing" | "not_set_up" | "not_checked";

export interface HealthRow {
    key: string;
    group: string;
    name: string;
    state: HealthState;
    checkedAt: string | null;
    cause: string;
    causeCode: string;
    fix: string;
    setUpLink: string | null;
}

export interface HealthEvent {
    kind: "job" | "agent";
    id: string;
    name: string;
    at: string;
    cause: string;
    causeCode: string;
    fix: string;
    relatedKey: string | null;
    relatedName: string | null;
}

export interface HealthReport {
    rows: HealthRow[];
    events: HealthEvent[];
    cacheSeconds: number;
}

/** The state as words: never colour alone. */
export const STATE_LABEL: Record<HealthState, string> = { healthy: "Healthy", failing: "Failing", not_set_up: "Not set up", not_checked: "Not checked yet" };

export const stateLabel = (s: string): string => STATE_LABEL[s as HealthState] ?? "Unknown";

/** Counts per state. Not set up is its own number and never adds to Failing. */
export const summarize = (rows: HealthRow[]) => ({
    healthy: rows.filter((r) => r.state == "healthy").length,
    failing: rows.filter((r) => r.state == "failing").length,
    notSetUp: rows.filter((r) => r.state == "not_set_up").length,
    notChecked: rows.filter((r) => r.state == "not_checked").length,
});

/** Rows that stand for a whole list (shown when it is empty or could not be read): checking one means reading the list again. */
export const isListRow = (key: string): boolean => key == "connections" || key == "engines";

/** Rows in groups, in the order the server sent them. */
export const groupRows = (rows: HealthRow[]): { group: string; rows: HealthRow[] }[] => {
    const groups: { group: string; rows: HealthRow[] }[] = [];
    for (const r of rows) {
        let g = groups.find((x) => x.group == r.group);
        if (!g) groups.push((g = { group: r.group, rows: [] }));
        g.rows.push(r);
    }
    return groups;
};

/** "just now", "3 minutes ago", or the date for older results. */
export const checkedText = (iso: string | null, now: number = Date.now()): string => {
    if (!iso) return "Not checked yet";
    const t = Date.parse(iso.endsWith("Z") || /[+-]\d\d:\d\d$/.test(iso) ? iso : iso + "Z");
    if (Number.isNaN(t)) return "Not checked yet";
    const s = Math.max(0, Math.round((now - t) / 1000));
    if (s < 10) return "just now";
    if (s < 60) return `${s} seconds ago`;
    const m = Math.round(s / 60);
    if (m < 60) return `${m} minute${m == 1 ? "" : "s"} ago`;
    const h = Math.round(m / 60);
    if (h < 48) return `${h} hour${h == 1 ? "" : "s"} ago`;
    return new Date(t).toISOString().slice(0, 10);
};

/** Where "Set it up" and "Open" go: in-app paths use the router, anything else is an outside page. */
export const isInApp = (link: string | null | undefined): boolean => !!link && link.startsWith("/") && !link.startsWith("//");

/** Opening a related connection or engine: the connection's own page, or the connections list for an engine. */
export const relatedLink = (key: string | null): string | null => {
    if (!key) return null;
    if (key.startsWith("connection:")) return `/connections/${key.slice("connection:".length)}`;
    if (key.startsWith("engine:")) return "/connections";
    return null;
};
