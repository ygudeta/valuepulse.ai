import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { BOLinks } from "@elements/BOLinks";
import { PageWrapper } from "@elements/PageWrapper";
import { CompanyUpsert } from "@modules/bo/CompanyUpsert";

/**
 * Back office → Usage: every organisation (tenant) with what it has (people, integrations, connections by platform,
 * connected apps, data products, dashboards, saved queries, scenarios, files) and what it used in a period (active
 * people, queries, chat, MCP and API calls, AI tokens and estimated cost). The CSV is the chargeback basis.
 */

type Usage = {
    companyId: number;
    name: string;
    status: string;
    created: string;
    people: number;
    integrations: number;
    connections: number;
    connectionsByPlatform: Record<string, number>;
    connectedApps: number;
    dataProducts: number;
    products360: number;
    dashboards: number;
    savedQueries: number;
    scenarios: number;
    files: number;
    storageBytes: number;
    activePeople: number;
    queryRuns: number;
    rowsReturned: number;
    chatQuestions: number;
    mcpCalls: number;
    apiCalls: number;
    aiRequests: number;
    aiTokens: number;
    aiCost: number;
    lastActive?: string;
};

const iso = (d: Date) => d.toISOString().slice(0, 10);
const num = (n: number) => new Intl.NumberFormat().format(n ?? 0);
const compact = (n: number) => new Intl.NumberFormat(undefined, { notation: "compact", maximumFractionDigits: 1 }).format(n ?? 0);
const money = (n: number) => new Intl.NumberFormat(undefined, { style: "currency", currency: "USD" }).format(n ?? 0);
const bytes = (n: number) =>
    n >= 1 << 30 ? `${(n / (1 << 30)).toFixed(1)} GB` : n >= 1 << 20 ? `${(n / (1 << 20)).toFixed(1)} MB` : n >= 1 << 10 ? `${Math.round(n / 1024)} KB` : `${n} B`;
const when = (s?: string) => (s ? new Date(s).toLocaleString(undefined, { month: "short", day: "numeric", hour: "2-digit", minute: "2-digit" }) : "–");

const presets = (): Array<[string, string, string]> => {
    const now = new Date(),
        y = now.getUTCFullYear(),
        mo = now.getUTCMonth(),
        tomorrow = new Date(Date.UTC(y, mo, now.getUTCDate() + 1));
    return [
        ["month", $L.l5588, `${iso(new Date(Date.UTC(y, mo, 1)))}|${iso(tomorrow)}`],
        ["last", $L.l5589, `${iso(new Date(Date.UTC(y, mo - 1, 1)))}|${iso(new Date(Date.UTC(y, mo, 1)))}`],
        ["30", $L.l5590, `${iso(new Date(Date.UTC(y, mo, now.getUTCDate() - 29)))}|${iso(tomorrow)}`],
    ];
};

export const TenantUsage: m.ClosureComponent = () => {
    // only once the profile has loaded: on a direct link it arrives after this runs (the server checks access anyway)
    $V.user.me.id && !$V.user.me.isBO && m.route.set($V.routes.list.home);
    let preset = "month",
        [from, to] = presets()[0][2].split("|"),
        data: { tenants: Array<Usage>; total: Usage; charges?: Record<string, { plan?: string; currency: string; total?: number }> } | null = null,
        loading = false,
        failed = false,
        open = new Set<number>(),
        sort: keyof Usage = "aiCost";

    const load = async () => {
        loading = true;
        failed = false;
        m.redraw();
        try {
            const res = await fetch(`${$V.api.endpoints.root}/bo/usage?from=${from}&to=${to}`, { credentials: "include" });
            if (!res.ok) throw new Error(String(res.status));
            data = await res.json();
        } catch {
            failed = true;
        }
        loading = false;
        m.redraw();
    };
    const csv = async () => {
        const res = await fetch(`${$V.api.endpoints.root}/bo/usage/csv?from=${from}&to=${to}`, { credentials: "include" });
        if (!res.ok) return $U.toast.open({ type: "error", message: String(res.status) });
        const a = document.createElement("a");
        a.href = URL.createObjectURL(await res.blob());
        a.download = `tenant-usage-${from}-to-${to}.csv`;
        a.click();
        URL.revokeObjectURL(a.href);
    };
    load();

    const tile = (label: string, value: string, note?: string) => (
        <div data-usage-tile>
            <small>{label}</small>
            <b>{value}</b>
            {note && <span>{note}</span>}
        </div>
    );
    const detail = (label: string, value: string) => (
        <div>
            <dt>{label}</dt>
            <dd>{value}</dd>
        </div>
    );
    const head = (key: keyof Usage, label: string) => (
        <th data-num={key != "name"} data-sorted={sort == key} onclick={() => (sort = key)}>
            {label}
        </th>
    );

    return {
        view: () => {
            const t = data?.total,
                rows = [...(data?.tenants ?? [])].sort((a, b) =>
                    sort == "name" ? a.name.localeCompare(b.name) : (Number(b[sort]) || 0) - (Number(a[sort]) || 0),
                );
            return m(
                PageWrapper,
                { className: "TenantUsage" },
                <section class="vp:sh-container-lg" data-scroll-content data-tenant-usage>
                    <div class="vp:sh-page-header">
                        {m(BOLinks)}
                        <div data-pageheader-tools>
                            <button type="button" class="vp:btn" onclick={csv} data-usage-csv>
                                <i class="vp:i-[hugeicons--download-04]" />
                                {$L.l5603}
                            </button>
                            <button
                                type="button"
                                class="vp:btn vp:btn-primary"
                                onclick={() => $U.dialog.open(CompanyUpsert as any, { callback: load } as any)}
                            >
                                <i class="vp:i-[hugeicons--add-01]" />
                                {$L.l5602}
                            </button>
                        </div>
                    </div>
                    <header data-usage-head>
                        <div>
                            <h2>{$L.l5586}</h2>
                            <p>{$L.l5587}</p>
                        </div>
                        <div data-usage-period>
                            {presets().map(([key, label, range]) => (
                                <button
                                    type="button"
                                    data-active={preset == key}
                                    onclick={() => {
                                        preset = key;
                                        [from, to] = range.split("|");
                                        load();
                                    }}
                                >
                                    {label}
                                </button>
                            ))}
                            <label>
                                {$L.l5619}
                                <input
                                    type="date"
                                    value={from}
                                    onchange={(e: Event) => ((from = (e.target as HTMLInputElement).value), (preset = ""), load())}
                                />
                            </label>
                            <label>
                                {$L.l5620}
                                <input
                                    type="date"
                                    value={to}
                                    onchange={(e: Event) => ((to = (e.target as HTMLInputElement).value), (preset = ""), load())}
                                />
                            </label>
                        </div>
                    </header>
                    {failed && <p data-usage-note>Couldn’t load usage.</p>}
                    {t && (
                        <div data-usage-tiles data-loading={loading}>
                            {tile($L.l5591, num(data!.tenants.length))}
                            {tile($L.l5592, num(t.people), `${num(t.activePeople)} ${$L.l5593}`)}
                            {tile($L.l5594, num(t.connections), `${num(t.connectedApps)} ${$L.l5605.toLowerCase()}`)}
                            {tile($L.l5595, num(t.dataProducts), `${num(t.products360)} × 360`)}
                            {tile($L.l5599, num(t.queryRuns), `${compact(t.rowsReturned)} ${$L.l5611.toLowerCase()}`)}
                            {tile($L.l5596, money(t.aiCost), `${compact(t.aiTokens)} ${$L.l5600}`)}
                        </div>
                    )}
                    {data && (
                        <div class="vp:sh-list-table" data-loading={loading}>
                            <table class="vp:table" data-usage-table>
                                <thead>
                                    <tr>
                                        {head("name", $L.l5597)}
                                        {head("people", $L.l5592)}
                                        {head("connections", $L.l5594)}
                                        {head("dataProducts", $L.l5595)}
                                        {head("dashboards", $L.l5598)}
                                        {head("queryRuns", $L.l5599)}
                                        {head("aiTokens", $L.l5600)}
                                        {head("aiCost", $L.l5596)}
                                        <th data-num>{$L.l5656}</th>
                                        {head("lastActive", $L.l5601)}
                                    </tr>
                                </thead>
                                <tbody>
                                    {rows.map((u) => [
                                        <tr
                                            data-usage-row
                                            data-open={open.has(u.companyId)}
                                            onclick={() => (open.has(u.companyId) ? open.delete(u.companyId) : open.add(u.companyId))}
                                        >
                                            <td>
                                                <b>{u.name}</b>
                                                <small>
                                                    #{u.companyId} · {u.status}
                                                </small>
                                            </td>
                                            <td data-num>
                                                {num(u.people)}
                                                <small>
                                                    {num(u.activePeople)} {$L.l5593}
                                                </small>
                                            </td>
                                            <td data-num>{num(u.connections)}</td>
                                            <td data-num>
                                                {num(u.dataProducts)}
                                                {u.products360 > 0 && <small>{num(u.products360)} × 360</small>}
                                            </td>
                                            <td data-num>{num(u.dashboards)}</td>
                                            <td data-num>{num(u.queryRuns)}</td>
                                            <td data-num>{compact(u.aiTokens)}</td>
                                            <td data-num>
                                                <b>{money(u.aiCost)}</b>
                                            </td>
                                            <td data-num>
                                                {data!.charges?.[String(u.companyId)]?.plan ? (
                                                    <>
                                                        {money(data!.charges![String(u.companyId)].total ?? 0)}
                                                        <small>{data!.charges![String(u.companyId)].plan}</small>
                                                    </>
                                                ) : (
                                                    "–"
                                                )}
                                            </td>
                                            <td data-num>{when(u.lastActive)}</td>
                                        </tr>,
                                        open.has(u.companyId) && (
                                            <tr data-usage-detail>
                                                <td colspan={10}>
                                                    <dl>
                                                        {detail($L.l5616, num(u.integrations))}
                                                        {detail($L.l5605, num(u.connectedApps))}
                                                        {detail($L.l5607, num(u.savedQueries))}
                                                        {detail($L.l5608, num(u.scenarios))}
                                                        {detail($L.l5609, num(u.files))}
                                                        {detail($L.l5610, bytes(u.storageBytes))}
                                                        {detail($L.l5611, num(u.rowsReturned))}
                                                        {detail($L.l5612, num(u.chatQuestions))}
                                                        {detail($L.l5613, num(u.mcpCalls))}
                                                        {detail($L.l5614, num(u.apiCalls))}
                                                        {detail($L.l5615, num(u.aiRequests))}
                                                    </dl>
                                                    <div data-usage-platforms>
                                                        <small>{$L.l5604}</small>
                                                        {Object.entries(u.connectionsByPlatform)
                                                            .sort((a, b) => b[1] - a[1])
                                                            .map(([k, v]) => (
                                                                <span>
                                                                    {k} <b>{v}</b>
                                                                </span>
                                                            ))}
                                                        {!Object.keys(u.connectionsByPlatform).length && <span>–</span>}
                                                    </div>
                                                </td>
                                            </tr>
                                        ),
                                    ])}
                                </tbody>
                            </table>
                        </div>
                    )}
                    <p data-usage-note>{$L.l5617}</p>
                </section>,
            );
        },
    };
};
