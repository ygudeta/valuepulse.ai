import m from "mithril";
import { $U } from "@core/utilities";

type Badge = { stale: boolean; since?: string | null; sources: Array<{ tableId: string; table?: string; incidentId: number; since: string }> };

const cache = new Map<string, { at: number; value?: Badge; pending?: Promise<void> }>();
const TTL = 30_000;

/** The product ids behind a board's (or answer's) sources. */
export const productIdsOf = (sources?: Array<any>): number[] =>
    (sources ?? [])
        .filter((s) => (s?.from ?? s?.[0]) == "product" || s?.entity?.id != null)
        .map((s) => Number(s?.entity?.id ?? s?.id))
        .filter((n) => Number.isFinite(n) && n > 0);

/** Whether the data behind these products may be out of date (cached for 30 s; failure shows nothing). */
export const freshnessOf = (products: number[], tables: string[] = []): Badge | undefined => {
    const ids = [...new Set(products)].sort((a, b) => a - b);
    const keys = [...new Set(tables.filter(Boolean))].sort();
    if (!ids.length && !keys.length) return undefined;
    const key = `products=${ids.join(",")}&tables=${keys.map(encodeURIComponent).join(",")}`;
    const hit = cache.get(key);
    if (hit && Date.now() - hit.at < TTL) return hit.value;
    if (hit?.pending) return hit.value;
    const entry: { at: number; value?: Badge; pending?: Promise<void> } = { at: hit?.at ?? 0, value: hit?.value };
    entry.pending = $U.http
        .query<any>({ method: "GET", url: `/monitors/badge?${key}`, background: true } as any)
        .then((r: any) => {
            entry.value = (r?.data ?? r) as Badge;
        })
        .catch(() => {
            entry.value = undefined;
        })
        .finally(() => {
            entry.at = Date.now();
            entry.pending = undefined;
            m.redraw();
        });
    cache.set(key, entry);
    return entry.value;
};

const openIncident = (tableId: string, table?: string) =>
    import("@modules/repositories/RepositoryRecords").then(({ RepositoryRecords }) =>
        $U.dialog.open(RepositoryRecords, { entity: { id: tableId, name: table ?? "", type: "table" } as any, tab: "monitor" }),
    );

/**
 * "Data may be out of date": shown on a board, a KPI tile or an answer card whose tables have an open freshness incident.
 * The text and attributes never name a source. A person who can open the table also gets its name and a link to the incident.
 */
export const DataStaleBadge: m.Component<{ products?: number[]; tables?: string[]; compact?: boolean }> = {
    view: ({ attrs }) => {
        const b = freshnessOf(attrs.products ?? [], attrs.tables ?? []);
        if (!b?.stale) return null;
        const mine = b.sources ?? [];
        return (
            <span class="vp:inline-flex vp:items-center vp:gap-1" data-stale-badge role="status">
                <span class="vp:badge vp:badge-warning vp:badge-sm" title="Some of the data behind this may not have been updated when it should have been.">
                    <i class="vp:i-[tabler--clock-exclamation]" aria-hidden="true" />
                    {attrs.compact ? "May be out of date" : "Data may be out of date"}
                </span>
                {!attrs.compact &&
                    mine.map((s) => (
                        <button type="button" class="vp:btn vp:btn-xs vp:btn-ghost" data-stale-incident onclick={() => openIncident(s.tableId, s.table)}>
                            {s.table ? `${s.table}: ` : ""}view incident
                        </button>
                    ))}
            </span>
        );
    },
};
