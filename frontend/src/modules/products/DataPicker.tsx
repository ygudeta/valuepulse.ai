import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { ConnectionProfile } from "@modules/connections/ConnectionProfile";
import { RepositoriesTree } from "@modules/repositories/RepositoriesTree";
import { ProductProfile } from "@modules/products/ProductProfile";

/**
 * Inline data picker for "Publish product": search every table (asset) or published asset (360), tick several,
 * see the selection beside the list. No floating menus, so nothing closes while you move or scroll.
 *
 * Tables come from each connection's catalog tree (all connections in parallel, ~0.5 s for 400+ tables) and are
 * cached for a minute; published assets come from the products list. Column classifications on each table feed
 * the sensitivity suggestion (see {@link suggestFrom}).
 */

export type PickTable = {
    id: string;
    name: string;
    friendlyName?: string;
    path?: string;
    icon?: string;
    color?: string;
    rows?: number;
    /** Columns the catalog classified as confidential or restricted (personal, financial…) */
    sensitiveColumns: number;
    restrictedColumns: number;
    connection: { id: number; name: string };
    platform?: any;
    /** The catalog node itself (what the form stores and RepositoryProfile shows) */
    node: any;
};

export type PickAsset = {
    id: string;
    name: string;
    note?: string;
    icon?: string;
    color?: string;
    department?: { id: string; name: string; symbol?: string; color?: string };
    sensitivity?: "internal" | "confidential" | "restricted";
    connection?: { id: number; name: string };
    repositoryId?: string;
    node: any;
};

const api = <T,>(url: string): Promise<T> =>
    $U.http
        .query<any>({ url, method: "GET", background: true } as any)
        .then((r: any) => (r?.data !== undefined && !Array.isArray(r) ? r.data : r) as T);

/** Connections with at least one table (raw, for ConnectionProfile), filled by loadTables */
let connectionList: Array<any> = [];
let tablesCache: { at: number; p: Promise<Array<PickTable>> } | null = null,
    assetsCache: { at: number; p: Promise<Array<PickAsset>> } | null = null;
const fresh = (c: { at: number } | null) => !!c && Date.now() - c.at < 60_000;

/** Every table of every connection, flattened, with its connection. */
export const loadTables = (): Promise<Array<PickTable>> => {
    if (fresh(tablesCache)) return tablesCache!.p;
    const p = api<any>("/connections?limit=200").then(async (res) => {
        const conns: Array<any> = Array.isArray(res) ? res : (res?.data ?? []);
        const trees = await Promise.all(
            conns.map((c) =>
                api<Array<any>>(`/repository?from=connection&entity=${c.id}`)
                    .then((t) => ({ c, t: Array.isArray(t) ? t : [] }))
                    .catch(() => ({ c, t: [] as Array<any> })),
            ),
        );
        const out: Array<PickTable> = [];
        connectionList = trees.filter(({ t }) => t.length).map(({ c }) => c);
        for (const { c, t } of trees) {
            const walk = (nodes: Array<any>, platform: any) => {
                for (const n of nodes ?? []) {
                    const pf = n.platform ?? platform;
                    if (n.type == "table" || n.type == "view") {
                        const defs: Array<any> = n.definitions ?? [];
                        const sens = (d: any) => String(d?.classification?.sensitivity ?? "").toLowerCase();
                        n.platform ||= pf;
                        out.push({
                            id: String(n.id),
                            name: n.name ?? n.path ?? "",
                            friendlyName: n.friendlyName,
                            path: n.path,
                            icon: n.icon,
                            color: n.color,
                            rows: n.figure?.label == "rows" ? n.figure?.value : undefined,
                            sensitiveColumns: defs.filter((d) => ["confidential", "restricted"].includes(sens(d)))
                                .length,
                            restrictedColumns: defs.filter((d) => sens(d) == "restricted").length,
                            connection: { id: Number(c.id), name: c.name },
                            platform: pf,
                            node: n,
                        });
                    }
                    walk(n.items ?? n.children ?? [], pf);
                }
            };
            walk(t, undefined);
        }
        return out;
    });
    tablesCache = { at: Date.now(), p };
    p.catch(() => (tablesCache = null));
    return p;
};

/** Every published asset (all pages). */
export const loadAssets = (): Promise<Array<PickAsset>> => {
    if (fresh(assetsCache)) return assetsCache!.p;
    const page = async (skip: number, acc: Array<any>): Promise<Array<any>> => {
        const r = await $U.http.query<any>({
            url: `/products?limit=100&skip=${skip}&kit%5B0%5D=asset`,
            method: "GET",
            background: true,
        } as any);
        const rows = r?.data ?? [],
            total = r?.meta?.total ?? rows.length;
        acc.push(...rows);
        return skip + 100 < total && rows.length ? page(skip + 100, acc) : acc;
    };
    const p = page(0, []).then((rows) =>
        rows.map((a: any): PickAsset => ({
            id: String(a.id),
            name: a.name,
            note: a.note,
            icon: a.symbol ?? a.department?.symbol,
            color: a.color ?? a.department?.color,
            department: a.department,
            sensitivity: a.sensitivity ?? "internal",
            connection: a.connection ? { id: Number(a.connection.id), name: a.connection.name } : undefined,
            repositoryId: a.repository?.id ? String(a.repository.id) : undefined,
            node: a,
        })),
    );
    assetsCache = { at: Date.now(), p };
    p.catch(() => (assetsCache = null));
    return p;
};

/** Forget cached lists (after publishing, so the next picker shows new assets). */
export const invalidatePickCache = () => ((tablesCache = null), (assetsCache = null));

const rank = { internal: 0, confidential: 1, restricted: 2 } as const;

export type PickDomain = { id: string; name: string };
let domainsCache: { at: number; p: Promise<Array<PickDomain>> } | null = null;
/** The company's domains (Access › Domains). */
export const loadDomains = (companyId?: string | number): Promise<Array<PickDomain>> => {
    if (fresh(domainsCache)) return domainsCache!.p;
    const p = api<any>(`/companies/${companyId}`).then((c) =>
        ((c?.departments ?? []) as Array<any>).map((d) => ({ id: String(d.id), name: String(d.name ?? "") })),
    );
    domainsCache = { at: Date.now(), p };
    p.catch(() => (domainsCache = null));
    return p;
};

/** Words in table names that point at a domain whose name doesn't contain them. */
const synonyms: Array<[RegExp, RegExp]> = [
    [/\b(employee|staff|payroll|shift|hire|labor|labour|roster|time.?off|workforce)/, /human|people|hr\b/],
    [/\b(patient|clinical|diagnos|lab(oratory)?|medical|thrombosis|toxic)/, /health|medical|clinical|life science/],
    [/\b(school|student|club|enrol|education|exam)/, /education|school/],
    [/\b(passenger|customer|complaint|survey|nps)/, /customer/],
    [/\b(booking|fare|ticket|revenue|pricing|yield)/, /revenue/],
    [/\b(aircraft|fleet|tail)/, /fleet/],
    [/\b(airport|gate|ground|turnaround|baggage)/, /ground|airport/],
    [/\b(maintenance|repair|mro|defect|inspection)/, /maintenance|engineering/],
    [/\b(loan|account|transaction|card|payment|bank|district)/, /financ/],
    [/\b(plant|distribution|warehouse|lane|shipment|supplier|inventory)/, /supply|procure|logistic/],
    [/\b(race|driver|football|match|player|hero|game)/, /sport|entertain/],
];
const stop = new Set([
    "and",
    "management",
    "operations",
    "services",
    "analysis",
    "analytics",
    "program",
    "planning",
    "data",
]);

/** The domain the selected tables' names point at (crew tables → Crew Management), or nothing. */
const domainByName = (texts: Array<string>, domains: Array<PickDomain>): string | undefined => {
    const text = texts.join(" ").toLowerCase().replace(/[_.]/g, " ");
    let best: { id: string; score: number } | undefined;
    for (const d of domains) {
        const name = d.name.toLowerCase();
        const words = name.split(/[^a-z]+/).filter((w) => w.length >= 4 && !stop.has(w));
        let score = words.reduce((n, w) => n + (text.match(new RegExp(`\\b${w}`, "g"))?.length ?? 0) * 2, 0);
        for (const [hint, dom] of synonyms) if (dom.test(name)) score += text.match(new RegExp(hint, "g"))?.length ?? 0;
        if (score > (best?.score ?? 0)) best = { id: d.id, score };
    }
    return best?.id;
};
type Level = keyof typeof rank;

/**
 * What the selection suggests for the details step.
 * Sensitivity: the strictest of the selected assets (360), or of the tables' column classifications (asset).
 * Domain: the most common domain of the selected assets, or of assets already published from the same connections.
 */
export const suggestFrom = (
    kit: "asset" | "360",
    selectedIds: Array<string>,
    tables: Array<PickTable>,
    assets: Array<PickAsset>,
    domains: Array<PickDomain> = [],
): { sensitivity: Level; reason: string; domainId?: string } => {
    const count = (ids: Array<string | undefined>) => {
        const c = new Map<string, number>();
        ids.forEach((id) => id && c.set(id, (c.get(id) ?? 0) + 1));
        return [...c.entries()].sort((a, b) => b[1] - a[1])[0]?.[0];
    };
    if (kit == "360") {
        const picked = assets.filter((a) => selectedIds.includes(a.id));
        const top = picked.reduce<Level>(
            (m, a) => (rank[a.sensitivity ?? "internal"] > rank[m] ? a.sensitivity! : m),
            "internal",
        );
        const strict = picked.filter((a) => a.sensitivity == top && top != "internal").map((a) => a.name);
        return {
            sensitivity: top,
            reason: strict.length ? $L.l5160.replace("%names%", strict.slice(0, 3).join(", ")) : "",
            domainId: count(picked.map((a) => a.department?.id)),
        };
    }
    const picked = tables.filter((t) => selectedIds.includes(t.id));
    const restricted = picked.reduce((n, t) => n + t.restrictedColumns, 0),
        sensitive = picked.reduce((n, t) => n + t.sensitiveColumns, 0);
    const conns = new Set(picked.map((t) => t.connection.id));
    return {
        sensitivity: restricted > 0 ? "restricted" : sensitive > 0 ? "confidential" : "internal",
        reason: sensitive ? (sensitive == 1 ? $L.l5183 : $L.l5161.replace("%count%", String(sensitive))) : "",
        domainId:
            domainByName(
                picked.map((t) => `${t.friendlyName ?? ""} ${t.name} ${t.path ?? ""}`),
                domains,
            ) ?? count(assets.filter((a) => a.connection && conns.has(a.connection.id)).map((a) => a.department?.id)),
    };
};

/**
 * "+ Add" pickers for Publish product, shown inside the form under the button (not as floating menus, which
 * closed when the pointer left them or the form scrolled). Tables: connections, then the chosen connection's
 * database › schema › table tree; picked tables turn grey. Assets (360): a searchable list; picked ones grey.
 */
interface InlinePick {
    /** Ids already in the form (greyed out) */
    selected: Array<string>;
    onpick: (row: PickTable | PickAsset) => void;
    close: () => void;
}

export const InlineRepositoryPick: m.ClosureComponent<InlinePick> = () => {
    let latest: InlinePick | undefined,
        conn: any = null,
        loading = true;
    const trees = new Map<string, any>(),
        tables: Array<PickTable> = [];
    loadTables()
        .then((t) => tables.push(...t))
        .catch(() => undefined)
        .finally(() => ((loading = false), m.redraw()));
    const treeState = (c: any) => {
        const k = String(c.id);
        trees.has(k) ||
            trees.set(
                k,
                $U.http.collection({
                    path: $V.api.endpoints.repository.collection,
                    params: { from: "connection", entity: c.id },
                }),
            );
        return trees.get(k);
    };
    return {
        view: ({ attrs }) => {
            latest = attrs;
            const sel = new Set(attrs.selected);
            return (
                <div class="InlinePick">
                    <header>
                        {conn ? (
                            <button type="button" data-ip-back onclick={() => (conn = null)}>
                                <i class="vp:i-[hugeicons--arrow-left-01]" />
                                {$L.l5167}
                            </button>
                        ) : (
                            <b>{$L.l5165}</b>
                        )}
                    </header>
                    {loading ? (
                        <p data-ip-empty>
                            <i class="vp:i-[svg-spinners--ring-resize]" /> {$L.l5168}
                        </p>
                    ) : conn ? (
                        <div data-ip-tree>
                            {m(ConnectionProfile, { entity: conn, profile: { tooltip: false, link: false } })}
                            <div>
                                {[
                                    m(RepositoriesTree, {
                                        key: String(conn.id),
                                        state: treeState(conn),
                                        options: false,
                                        tooltip: false,
                                        // open databases and schemas when the connection is small enough to show all
                                        onRawData: (data: Array<any>) => {
                                            let n = 0;
                                            const count = (xs: Array<any>) =>
                                                xs?.forEach((x) =>
                                                    x.type == "table" || x.type == "view" ? n++ : count(x.items ?? []),
                                                );
                                            count(data);
                                            if (n > 60) return;
                                            const open = (xs: Array<any>) =>
                                                xs?.forEach((x) => {
                                                    if (x.type == "table" || x.type == "view") return;
                                                    x._expanded ??= true;
                                                    open(x.items ?? []);
                                                });
                                            open(data);
                                        },
                                        // the tree keeps its first attrs: read the latest selection
                                        disable: (item: any) => (latest?.selected ?? []).includes(String(item.id)),
                                        onclick: (item: any, { isFoundation }: any) => {
                                            if (!isFoundation || (latest?.selected ?? []).includes(String(item.id)))
                                                return false;
                                            const row = tables.find((t) => t.id == String(item.id));
                                            row && latest?.onpick(row);
                                            return false;
                                        },
                                    } as any),
                                ]}
                            </div>
                        </div>
                    ) : (
                        <ul data-ip-conns>
                            {connectionList.map((c) => {
                                const items = tables.filter((t) => t.connection.id == Number(c.id)),
                                    nSel = items.filter((t) => sel.has(t.id)).length;
                                return (
                                    <li key={String(c.id)}>
                                        <button type="button" onclick={() => (conn = c)}>
                                            {m(ConnectionProfile, {
                                                entity: c,
                                                profile: { tooltip: false, link: false, arrow: true },
                                            })}
                                            <small>
                                                {nSel ? <b>{nSel} ✓</b> : null}
                                                {items.length}
                                            </small>
                                        </button>
                                    </li>
                                );
                            })}
                        </ul>
                    )}
                    <footer>
                        <button type="button" class="vp:btn vp:btn-primary vp:btn-sm" onclick={attrs.close}>
                            <i class="vp:i-[hugeicons--tick-02]" />
                            {$L.l5184}
                        </button>
                    </footer>
                </div>
            );
        },
    };
};

export const InlineAssetPick: m.ClosureComponent<InlinePick> = () => {
    let q = "",
        loading = true;
    const assets: Array<PickAsset> = [];
    loadAssets()
        .then((a) => assets.push(...a))
        .catch(() => undefined)
        .finally(() => ((loading = false), m.redraw()));
    return {
        view: ({ attrs }) => {
            const sel = new Set(attrs.selected),
                words = q.trim().toLowerCase().split(/\s+/).filter(Boolean),
                list = assets
                    .filter((a) => {
                        const t = `${a.name} ${a.note ?? ""} ${a.department?.name ?? ""}`.toLowerCase();
                        return words.every((w) => t.includes(w));
                    })
                    .sort((x, y) => x.name.localeCompare(y.name));
            return (
                <div class="InlinePick">
                    <header>
                        <label data-ip-search>
                            <i class="vp:i-[hugeicons--search-01]" />
                            <input
                                type="search"
                                placeholder={$L.l5163}
                                value={q}
                                oninput={(e: Event) => (q = (e.target as HTMLInputElement).value)}
                            />
                        </label>
                    </header>
                    {loading ? (
                        <p data-ip-empty>
                            <i class="vp:i-[svg-spinners--ring-resize]" /> {$L.l5168}
                        </p>
                    ) : (
                        <ul data-ip-assets>
                            {list.map((a) => (
                                <li key={a.id}>
                                    <button
                                        type="button"
                                        disabled={sel.has(a.id)}
                                        data-ip-picked={sel.has(a.id) ? "true" : undefined}
                                        onclick={() => attrs.onpick(a)}
                                    >
                                        {m(ProductProfile, {
                                            entity: a.node,
                                            profile: { tooltip: false, link: false },
                                        })}
                                    </button>
                                </li>
                            ))}
                        </ul>
                    )}
                    <footer>
                        <button type="button" class="vp:btn vp:btn-primary vp:btn-sm" onclick={attrs.close}>
                            <i class="vp:i-[hugeicons--tick-02]" />
                            {$L.l5184}
                        </button>
                    </footer>
                </div>
            );
        },
    };
};
