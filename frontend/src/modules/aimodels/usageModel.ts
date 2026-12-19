/** AI usage page: the words and small rules, kept apart from the screen. Unknown cost is never shown as 0. */

export type UsageLine = { key: string; label: string; requests: number; tokens: number; cost: number | null; unknownCost: number };
export type UsageReport = { from: string; to: string; total: UsageLine; breakdowns: Record<GroupKey, UsageLine[]> };
export type GroupKey = "model" | "feature" | "person" | "agent";
export type PeriodKey = "7d" | "30d" | "month" | "lastMonth" | "custom";

export const GROUPS: { key: GroupKey; title: string }[] = [
    { key: "model", title: "By model" },
    { key: "feature", title: "By feature" },
    { key: "person", title: "By person" },
    { key: "agent", title: "By agent" },
];

export const PERIODS: { key: PeriodKey; label: string }[] = [
    { key: "7d", label: "Last 7 days" },
    { key: "30d", label: "Last 30 days" },
    { key: "month", label: "This month" },
    { key: "lastMonth", label: "Last month" },
    { key: "custom", label: "Custom range" },
];

const iso = (d: Date) => d.toISOString().slice(0, 10);
const utcDay = (y: number, m: number, d: number) => new Date(Date.UTC(y, m, d));

/** First and last day (UTC, as yyyy-mm-dd) of a preset period. */
export const periodDays = (key: Exclude<PeriodKey, "custom">, now = new Date()): { from: string; to: string } => {
    const y = now.getUTCFullYear(),
        m = now.getUTCMonth(),
        d = now.getUTCDate(),
        today = utcDay(y, m, d);
    switch (key) {
        case "7d":
            return { from: iso(utcDay(y, m, d - 6)), to: iso(today) };
        case "month":
            return { from: iso(utcDay(y, m, 1)), to: iso(today) };
        case "lastMonth":
            return { from: iso(utcDay(y, m - 1, 1)), to: iso(utcDay(y, m, 0)) };
        default:
            return { from: iso(utcDay(y, m, d - 29)), to: iso(today) };
    }
};

/** "$1.25"; amounts under a dollar keep four decimals so small spend is visible. */
export const usd = (n: number): string => `$${Math.abs(n) >= 1 || n === 0 ? n.toFixed(2) : n.toFixed(4)}`;

/** A cost cell: "Unknown" when no request in the line has a known cost; "$x + N unknown" when some do not. */
export const costText = (l: Pick<UsageLine, "cost" | "unknownCost">): string =>
    l.cost == null ? "Unknown" : l.unknownCost > 0 ? `${usd(l.cost)} + ${l.unknownCost} unknown` : usd(l.cost);

/** The total's note, shown next to the spend. */
export const unknownNote = (n: number): string => (n > 0 ? `plus ${n} request${n == 1 ? "" : "s"} with unknown cost` : "");

/** Bar length 0 to 100 for a line: by known cost, so an unknown line has no bar (its row says Unknown). */
export const barPercent = (l: UsageLine, lines: UsageLine[]): number => {
    const max = Math.max(0, ...lines.map((x) => x.cost ?? 0));
    return max > 0 && l.cost != null ? Math.max(1, Math.round((l.cost / max) * 100)) : 0;
};

const cell = (s: string) => {
    // a cell that starts with = + - @ would run as a formula in a spreadsheet
    if (s.length > 0 && "=+-@\t\r".includes(s[0])) s = "'" + s;
    return /[",\n]/.test(s) ? `"${s.replace(/"/g, '""')}"` : s;
};

/** The rows of one breakdown for the period on screen: the same lines, "unknown" where the cost is unknown. */
export const toCsv = (r: UsageReport, group: GroupKey): string => {
    const row = (l: UsageLine) =>
        [cell(l.label), l.requests, l.tokens, l.cost == null ? "unknown" : l.cost.toFixed(4), l.unknownCost].join(",");
    const title = GROUPS.find((g) => g.key == group)!.title.replace("By ", "");
    return [
        `Period,${r.from.slice(0, 10)} to ${r.to.slice(0, 10)}`,
        `${title.charAt(0).toUpperCase()}${title.slice(1)},Requests,Tokens,Cost USD,Requests with unknown cost`,
        ...r.breakdowns[group].map(row),
        row(r.total),
    ].join("\n") + "\n";
};

/** Budget panel words. */
export const stateText = (s?: string): string => (s == "reached" ? "Budget reached" : s == "warning" ? "Warning: 80% used" : s == "ok" ? "OK" : "No limit");

/** What a person typed in a limit field: "" = no limit, a number from 0 to 100,000, else a message. */
export const parseLimit = (text: string): { value: number | null } | { error: string } => {
    const t = text.trim();
    if (t === "") return { value: null };
    const n = Number(t);
    if (!/^\d+(\.\d{1,4})?$/.test(t) || !Number.isFinite(n) || n > 100000) return { error: "Enter an amount from 0 to 100,000 USD, or leave it empty for no limit." };
    return { value: n };
};
