import m from "mithril";
import { $U } from "@core/utilities";
import type { Who } from "./model";

/** Shared by the agent profile and the "Agent work" dashboard: the API shapes, plain wording and the completed-items table. */

export type Metrics = {
    completed: number;
    medianCycleHours: number | null;
    cycleCount: number;
    firstPassCount: number;
    reviewedCount: number;
    firstPassRate: number | null;
    medianWaitHours: number | null;
    costPerItem: number | null;
    costCount: number;
};
export type Row = {
    id: string;
    projectId: string;
    key: string;
    title: string;
    completedAt: string;
    week: string;
    team: string;
    askedBy?: Who | null;
    doneBy?: Who | null;
    reviewedBy?: Who | null;
    cycleHours: number | null;
    costUsd: number | null;
    reviewed: boolean;
    waited: boolean;
};

export const get = <T,>(url: string): Promise<T> => $U.http.query<any>({ url, method: "GET", background: true } as any) as Promise<T>;
export const problem = (e: any): string => e?.response?.message || "Something went wrong. Try again.";

/** A moment, on the viewer's own calendar. */
export const localDay = (at: string) => new Date(at).toLocaleDateString(undefined, { dateStyle: "medium" });
/** A week or a recorded date: a UTC day, shown as written. */
export const day =(at: string) => new Date(at).toLocaleDateString(undefined, { dateStyle: "medium", timeZone: "UTC" });
export const duration = (hours: number | null) =>
    hours == null ? "No data" : hours < 1 ? `${Math.round(hours * 60)} min` : hours < 48 ? `${+hours.toFixed(1)} h` : `${+(hours / 24).toFixed(1)} days`;
export const money = (usd: number | null) => (usd == null ? "Not recorded" : `$${usd.toLocaleString("en-US", { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`);
export const passRate = (m: Metrics) => (m.firstPassRate == null ? "No data" : `${Math.round(m.firstPassRate * 100)}% (${m.firstPassCount} of ${m.reviewedCount})`);
export const costNote = (m: Metrics) => `recorded for ${m.costCount} of ${m.completed}`;

export const itemLink = (item: { id: string; projectId: string }, text: string) =>
    m(m.route.Link, { href: `/workiq/work?project=${item.projectId}&item=${item.id}` }, text);

const person = (who?: Who | null) => (who ? [<span>{who.name}</span>, who.kind === "agent" && <span data-agent-badge>AI agent</span>] : <span data-muted>No one</span>);

export const completedTable = (rows: Array<Row>, caption: string) =>
    rows.length ? (
        <div data-scroll>
            <table data-work-table data-completed>
                <caption>{caption}</caption>
                <thead>
                    <tr>
                        {["Key", "Title", "Asked by", "Done by", "Reviewed by", "Completed", "Cycle time", "Cost"].map((h) => (
                            <th scope="col">{h}</th>
                        ))}
                    </tr>
                </thead>
                <tbody>
                    {rows.map((r) => (
                        <tr key={r.id} data-row={r.key}>
                            <td>{r.key}</td>
                            <td>{itemLink(r, r.title)}</td>
                            <td>{person(r.askedBy)}</td>
                            <td>{person(r.doneBy)}</td>
                            <td>{r.reviewedBy ? person(r.reviewedBy) : <span data-muted>Not reviewed</span>}</td>
                            <td>{localDay(r.completedAt)}</td>
                            <td>{duration(r.cycleHours)}</td>
                            <td>{money(r.costUsd)}</td>
                        </tr>
                    ))}
                </tbody>
            </table>
        </div>
    ) : (
        <p data-muted>No completed items in this period.</p>
    );
