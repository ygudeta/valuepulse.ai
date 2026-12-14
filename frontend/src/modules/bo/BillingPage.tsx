import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { BOLinks } from "@elements/BOLinks";
import { PageWrapper } from "@elements/PageWrapper";
import { DialogControls } from "@elements/DialogControls";

/**
 * Back office → Billing: price plans (base fee + unit rates with included allowances), which plan each organisation
 * is on (with a discount) and this month's charges so far, and monthly statements — frozen on the 1st by a job, or
 * by hand for an ended month — with a CSV of every charge line.
 */

type Rate = { metric: string; price: number; per: number; included: number };
type Plan = {
    id: string;
    name: string;
    description?: string;
    currency: string;
    baseFee: number;
    rates: Array<Rate>;
    archived: boolean;
    organisations: number;
};
type Metric = { key: string; label: string; unit: string; per: number };
type Line = { metric: string; label: string; quantity: number; included: number; billable: number; price: number; per: number; unit: string; amount: number };
type Org = {
    companyId: number;
    name: string;
    status: string;
    planId?: string;
    planName?: string;
    discountPercent: number;
    estimate: { currency: string; lines?: Array<Line>; subtotal?: number; discount?: number; total?: number };
    agentLimit?: number | null;
    monthlyAgentSpendUsd?: number | null;
};
/** Saves a company's agent limits; an empty box means no limit. */
const saveAgentLimits = async (org: Org, form: HTMLElement) => {
    const read = (name: string) => {
        const text = (form.querySelector(`[name="${name}"]`) as HTMLInputElement).value.trim();
        return text ? Number(text) : null;
    };
    try {
        await api(`/bo/billing/organisations/${org.companyId}/agent-limits`, {
            method: "PUT",
            body: JSON.stringify({ agentLimit: read("agentLimit"), monthlySpendUsd: read("agentSpend") }),
        });
        org.agentLimit = read("agentLimit");
        org.monthlyAgentSpendUsd = read("agentSpend");
        $U.toast.open({ type: "success", message: `${org.name} · ${$L.l5658}` });
    } catch (e: any) {
        $U.toast.open({ type: "error", message: e.message });
    }
    m.redraw();
};
type Statement = {
    id: string;
    companyId: number;
    name: string;
    plan?: string;
    currency: string;
    subtotal: number;
    discount: number;
    total: number;
    closedAt: string;
    closedBy?: string;
    lines: Array<Line>;
    agents?: Array<{ name: string; requests: number; costUsd: number }> | null;
};

const api = (path: string, init?: RequestInit) =>
    fetch(`${$V.api.endpoints.root}${path}`, {
        credentials: "include",
        headers: { "Content-Type": "application/json" },
        ...init,
    }).then(async (r) => {
        const body = r.status == 204 ? null : await r.json().catch(() => null);
        if (!r.ok) throw new Error(body?.message || String(r.status));
        return body;
    });
const money = (n: number | undefined, currency = "USD") =>
    new Intl.NumberFormat(undefined, { style: "currency", currency }).format(n ?? 0);
const qty = (n: number) => new Intl.NumberFormat(undefined, { maximumFractionDigits: 3 }).format(n ?? 0);
const perText = (per: number) => (per >= 1_000_000 ? `${per / 1_000_000}M` : per >= 1000 ? `${per / 1000}K` : per == 1 ? "" : String(per));
const lastEndedMonth = () => {
    const d = new Date();
    return new Date(Date.UTC(d.getUTCFullYear(), d.getUTCMonth() - 1, 1)).toISOString().slice(0, 7);
};
const monthName = (ym: string) =>
    new Date(`${ym}-01T00:00:00Z`).toLocaleDateString(undefined, { month: "long", year: "numeric", timeZone: "UTC" });

/** Create or edit a plan. */
interface PlanEditor extends VPTypeApp.DialogAttributes {
    plan?: Plan;
    metrics: Array<Metric>;
    done: () => void;
}
const PlanEditor: m.ClosureComponent<PlanEditor> = ({ attrs }) => {
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>;
    dialog._screen.size = "medium";
    const p = attrs.plan;
    const form = {
        name: p?.name ?? "",
        description: p?.description ?? "",
        currency: p?.currency ?? "USD",
        baseFee: p?.baseFee ?? 0,
        rates: (p?.rates ?? []).map((r) => ({ ...r })) as Array<Rate>,
    };
    let busy = false,
        error = "";
    const unused = () => attrs.metrics.filter((x) => !form.rates.some((r) => r.metric == x.key));
    const save = async () => {
        busy = true;
        error = "";
        try {
            await api(p ? `/bo/billing/plans/${p.id}` : "/bo/billing/plans", {
                method: p ? "PUT" : "POST",
                body: JSON.stringify({ ...form, baseFee: Number(form.baseFee) || 0 }),
            });
            $U.toast.open({ type: "success", message: `${form.name} · ${$L.l5658}` });
            $U.dialog.close(attrs);
            attrs.done();
        } catch (e: any) {
            error = e.message;
        }
        busy = false;
        m.redraw();
    };
    const numberInput = (target: any, field: string, step = "any") => (
        <input
            type="number"
            min="0"
            step={step}
            value={target[field]}
            oninput={(e: Event) => (target[field] = Number((e.target as HTMLInputElement).value))}
        />
    );
    return {
        view: () => (
            <article class="BillingPlanEditor" data-plan-editor>
                <header>
                    <h3 class="vp:sh-text-gradient-linear vp:text-xl">{p ? $L.l5633 : $L.l5624}</h3>
                    {m(DialogControls, { dialog: attrs })}
                </header>
                <fieldset disabled={busy}>
                    <div data-plan-row>
                        <label data-grow>
                            {$L.l5635}
                            <input value={form.name} oninput={(e: Event) => (form.name = (e.target as HTMLInputElement).value)} />
                        </label>
                        <label>
                            {$L.l5637}
                            <input
                                maxlength={3}
                                value={form.currency}
                                oninput={(e: Event) => (form.currency = (e.target as HTMLInputElement).value.toUpperCase())}
                            />
                        </label>
                        <label>
                            {$L.l5625}
                            {numberInput(form, "baseFee")}
                        </label>
                    </div>
                    <label>
                        {$L.l5636}
                        <input value={form.description} oninput={(e: Event) => (form.description = (e.target as HTMLInputElement).value)} />
                    </label>
                    <h4>{$L.l5626}</h4>
                    <table data-rates>
                        <thead>
                            <tr>
                                <th>{$L.l5628}</th>
                                <th>{$L.l5629}</th>
                                <th>{$L.l5630}</th>
                                <th>{$L.l5631}</th>
                                <th />
                            </tr>
                        </thead>
                        <tbody>
                            {form.rates.map((r, i) => {
                                const metric = attrs.metrics.find((x) => x.key == r.metric);
                                return (
                                    <tr>
                                        <td>
                                            <b>{metric?.label ?? r.metric}</b>
                                        </td>
                                        <td>{numberInput(r, "price")}</td>
                                        <td data-per>
                                            {numberInput(r, "per", "1")}
                                            <small>{metric?.unit}</small>
                                        </td>
                                        <td>{numberInput(r, "included")}</td>
                                        <td>
                                            <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs" onclick={() => form.rates.splice(i, 1)}>
                                                <i class="vp:i-[hugeicons--delete-02]" />
                                            </button>
                                        </td>
                                    </tr>
                                );
                            })}
                        </tbody>
                    </table>
                    {unused().length > 0 && (
                        <select
                            data-add-rate
                            onchange={(e: Event) => {
                                const key = (e.target as HTMLSelectElement).value,
                                    metric = attrs.metrics.find((x) => x.key == key);
                                if (metric) form.rates.push({ metric: key, price: key == "aiCost" ? 1.2 : 0, per: metric.per, included: 0 });
                                (e.target as HTMLSelectElement).value = "";
                            }}
                        >
                            <option value="">+ {$L.l5627}</option>
                            {unused().map((x) => (
                                <option value={x.key}>{x.label}</option>
                            ))}
                        </select>
                    )}
                    <p data-hint>{$L.l5657}</p>
                    {error && <p data-error>{error}</p>}
                </fieldset>
                <footer>
                    <button class="vp:btn vp:ml-auto vp:btn-primary" disabled={busy || !form.name.trim()} onclick={save}>
                        {$L.l047}
                    </button>
                </footer>
            </article>
        ),
    };
};

export const BillingPage: m.ClosureComponent = () => {
    // only once the profile has loaded (the server checks access anyway)
    $V.user.me.id && !$V.user.me.isBO && m.route.set($V.routes.list.home);
    let metrics: Array<Metric> = [],
        plans: Array<Plan> = [],
        orgs: Array<Org> = [],
        months: Array<string> = [],
        month: string | null = null,
        statements: Array<Statement> = [],
        statementsTotal = 0,
        open = new Set<string>(),
        closing = false,
        loaded = false;

    const loadPlans = async () => ((plans = await api("/bo/billing/plans").catch(() => [])), m.redraw());
    const loadOrgs = async () => ((orgs = (await api("/bo/billing/organisations").catch(() => null))?.organisations ?? []), m.redraw());
    const loadStatements = async (wanted?: string | null) => {
        const r = await api(`/bo/billing/statements${wanted ? `?month=${wanted}` : ""}`).catch(() => null);
        months = r?.months ?? [];
        month = r?.month ?? null;
        statements = r?.statements ?? [];
        statementsTotal = r?.total ?? 0;
        m.redraw();
    };
    const reload = () => Promise.all([loadPlans(), loadOrgs()]);
    (async () => {
        metrics = await api("/bo/billing/metrics").catch(() => []);
        await Promise.all([reload(), loadStatements()]);
        loaded = true;
        m.redraw();
    })();

    const editPlan = (plan?: Plan) => $U.dialog.open(PlanEditor as any, { plan, metrics, done: reload } as any);
    const removePlan = async (plan: Plan) => {
        const r = await api(`/bo/billing/plans/${plan.id}`, { method: "DELETE" }).catch((e) => ($U.toast.open({ type: "error", message: e.message }), null));
        if (r?.archived) $U.toast.open({ type: "info", message: $L.l5659 });
        reload();
    };
    const assign = async (org: Org, change: Partial<Org>) => {
        const next = { planId: org.planId ?? null, discountPercent: org.discountPercent ?? 0, ...change };
        try {
            await api(`/bo/billing/organisations/${org.companyId}`, { method: "PUT", body: JSON.stringify(next) });
            await loadOrgs();
            loadPlans();
        } catch (e: any) {
            $U.toast.open({ type: "error", message: e.message });
        }
    };
    const closeMonth = async (ym: string, replace: boolean) => {
        closing = true;
        m.redraw();
        try {
            const r = await api(`/bo/billing/statements/close?month=${ym}&replace=${replace}`, { method: "POST" });
            $U.toast.open({ type: "success", message: $L.l5661.replace("%s", String(r.statements)) });
            await loadStatements(ym);
        } catch (e: any) {
            $U.toast.open({ type: "error", message: e.message });
        }
        closing = false;
        m.redraw();
    };
    const csv = async (ym: string) => {
        const res = await fetch(`${$V.api.endpoints.root}/bo/billing/statements/csv?month=${ym}`, { credentials: "include" });
        if (!res.ok) return $U.toast.open({ type: "error", message: String(res.status) });
        const a = document.createElement("a");
        a.href = URL.createObjectURL(await res.blob());
        a.download = `statements-${ym}.csv`;
        a.click();
        URL.revokeObjectURL(a.href);
    };
    const linesTable = (lines: Array<Line>, currency: string) => (
        <table data-lines>
            <thead>
                <tr>
                    <th>{$L.l5652}</th>
                    <th data-num>{$L.l5653}</th>
                    <th data-num>{$L.l5631}</th>
                    <th data-num>{$L.l5654}</th>
                    <th data-num>{$L.l5629}</th>
                    <th data-num>{$L.l5655}</th>
                </tr>
            </thead>
            <tbody>
                {lines.map((l) => (
                    <tr>
                        <td>{l.label}</td>
                        <td data-num>{qty(l.quantity)}</td>
                        <td data-num>{l.included ? qty(l.included) : "–"}</td>
                        <td data-num>{qty(l.billable)}</td>
                        <td data-num>
                            {l.metric == "aiCost" ? `× ${l.price}` : `${money(l.price, currency)}${perText(l.per) ? ` / ${perText(l.per)}` : ""}`}
                        </td>
                        <td data-num>{money(l.amount, currency)}</td>
                    </tr>
                ))}
            </tbody>
        </table>
    );

    return {
        view: () => {
            const ended = lastEndedMonth(),
                active = plans.filter((p) => !p.archived),
                estimateTotal = orgs.reduce((n, o) => n + (o.estimate?.total ?? 0), 0),
                hasEnded = months.includes(ended);
            return m(
                PageWrapper,
                { className: "BillingPage" },
                <section class="vp:sh-container-lg" data-scroll-content data-billing>
                    <div class="vp:sh-page-header">{m(BOLinks)}</div>
                    <header data-billing-head>
                        <h2>{$L.l5621}</h2>
                        <p>{$L.l5622}</p>
                    </header>

                    {/** Plans */}
                    <div data-billing-section>
                        <div data-section-head>
                            <h3>{$L.l5623}</h3>
                            <button type="button" class="vp:btn vp:btn-primary vp:btn-sm" onclick={() => editPlan()} data-new-plan>
                                <i class="vp:i-[hugeicons--add-01]" />
                                {$L.l5624}
                            </button>
                        </div>
                        {loaded && !plans.length && <p data-empty>{$L.l5638}</p>}
                        <div data-plans>
                            {plans.map((p) => (
                                <article data-plan data-archived={p.archived}>
                                    <header>
                                        <b>{p.name}</b>
                                        <span>
                                            {money(p.baseFee, p.currency)}
                                            <small> / mo</small>
                                        </span>
                                    </header>
                                    {p.description && <p>{p.description}</p>}
                                    <ul>
                                        {p.rates.map((r) => {
                                            const metric = metrics.find((x) => x.key == r.metric);
                                            return (
                                                <li>
                                                    {metric?.label ?? r.metric}:{" "}
                                                    <b>
                                                        {r.metric == "aiCost"
                                                            ? `cost × ${r.price}`
                                                            : `${money(r.price, p.currency)} / ${perText(r.per) ? perText(r.per) + " " : ""}${metric?.unit ?? ""}`}
                                                    </b>
                                                    {r.included > 0 && <small> · {qty(r.included)} included</small>}
                                                </li>
                                            );
                                        })}
                                    </ul>
                                    <footer>
                                        <small>
                                            {p.organisations} {p.organisations == 1 ? $L.l5663 : $L.l5632}
                                            {p.archived ? " · archived" : ""}
                                        </small>
                                        <span>
                                            <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs" onclick={() => editPlan(p)}>
                                                {$L.l5633}
                                            </button>
                                            <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs vp:text-error" onclick={() => removePlan(p)}>
                                                {$L.l5634}
                                            </button>
                                        </span>
                                    </footer>
                                </article>
                            ))}
                        </div>
                    </div>

                    {/** Organisations */}
                    <div data-billing-section>
                        <div data-section-head>
                            <h3>{$L.l5639}</h3>
                            <small>
                                {$L.l5642}: <b>{money(estimateTotal)}</b> · {$L.l5662}
                            </small>
                        </div>
                        <div class="vp:sh-list-table">
                            <table class="vp:table" data-orgs>
                                <thead>
                                    <tr>
                                        <th>{$L.l5597}</th>
                                        <th>{$L.l5640}</th>
                                        <th data-num>{$L.l5641}</th>
                                        <th data-num>{$L.l5642}</th>
                                    </tr>
                                </thead>
                                <tbody>
                                    {orgs.map((o) => [
                                        <tr data-org>
                                            <td>
                                                <b>{o.name}</b>
                                                <small>
                                                    #{o.companyId} · {o.status}
                                                </small>
                                            </td>
                                            <td>
                                                <select
                                                    data-org-plan
                                                    value={o.planId ?? ""}
                                                    onchange={(e: Event) => assign(o, { planId: (e.target as HTMLSelectElement).value || undefined })}
                                                >
                                                    <option value="">{$L.l5643}</option>
                                                    {active.map((p) => (
                                                        <option value={p.id}>{p.name}</option>
                                                    ))}
                                                    {o.planId && !active.some((p) => p.id == o.planId) && <option value={o.planId}>{o.planName}</option>}
                                                </select>
                                            </td>
                                            <td data-num>
                                                <input
                                                    type="number"
                                                    min="0"
                                                    max="100"
                                                    value={o.discountPercent ?? 0}
                                                    disabled={!o.planId}
                                                    onchange={(e: Event) => assign(o, { discountPercent: Number((e.target as HTMLInputElement).value) || 0 })}
                                                />
                                            </td>
                                            <td data-num>
                                                <button
                                                    type="button"
                                                    data-estimate
                                                    disabled={!o.estimate?.lines?.length}
                                                    onclick={() => (open.has(`o${o.companyId}`) ? open.delete(`o${o.companyId}`) : open.add(`o${o.companyId}`))}
                                                >
                                                    {o.planId ? money(o.estimate?.total, o.estimate?.currency) : "–"}
                                                </button>
                                            </td>
                                        </tr>,
                                        <tr data-agent-limits={String(o.companyId)}>
                                            <td colspan={4}>
                                                <div class="vp:flex vp:flex-wrap vp:items-center vp:gap-2">
                                                    <label>
                                                        {$L.l9064}{" "}
                                                        <input class="vp:input vp:input-xs vp:w-24" type="number" min="0" name="agentLimit" placeholder={$L.l9069} value={o.agentLimit ?? ""} />
                                                    </label>
                                                    <label>
                                                        {$L.l9065} (USD){" "}
                                                        <input class="vp:input vp:input-xs vp:w-28" type="number" min="0" name="agentSpend" placeholder={$L.l9069} value={o.monthlyAgentSpendUsd ?? ""} />
                                                    </label>
                                                    <button
                                                        type="button"
                                                        class="vp:btn vp:btn-xs"
                                                        data-save-limits
                                                        onclick={(e: Event) => saveAgentLimits(o, (e.target as HTMLElement).closest("tr")!)}
                                                    >
                                                        {$L.l9070}
                                                    </button>
                                                </div>
                                            </td>
                                        </tr>,
                                        open.has(`o${o.companyId}`) && o.estimate?.lines?.length && (
                                            <tr data-detail>
                                                <td colspan={4}>{linesTable(o.estimate.lines, o.estimate.currency)}</td>
                                            </tr>
                                        ),
                                    ])}
                                </tbody>
                            </table>
                        </div>
                    </div>

                    {/** Statements */}
                    <div data-billing-section>
                        <div data-section-head>
                            <h3>{$L.l5644}</h3>
                            <div data-statement-tools>
                                {months.length > 0 && (
                                    <select value={month ?? ""} onchange={(e: Event) => loadStatements((e.target as HTMLSelectElement).value)}>
                                        {months.map((x) => (
                                            <option value={x}>{monthName(x)}</option>
                                        ))}
                                    </select>
                                )}
                                {!hasEnded && (
                                    <button type="button" class="vp:btn vp:btn-sm" disabled={closing} onclick={() => closeMonth(ended, false)} data-close-month>
                                        {$L.l5645.replace("%s", monthName(ended))}
                                    </button>
                                )}
                                {month && (
                                    <button type="button" class="vp:btn vp:btn-sm" disabled={closing} onclick={() => closeMonth(month!, true)}>
                                        {$L.l5646.replace("%s", monthName(month))}
                                    </button>
                                )}
                                {month && (
                                    <button type="button" class="vp:btn vp:btn-sm" onclick={() => csv(month!)} data-statements-csv>
                                        <i class="vp:i-[hugeicons--download-04]" />
                                        CSV
                                    </button>
                                )}
                            </div>
                        </div>
                        {loaded && !statements.length && <p data-empty>{$L.l5647}</p>}
                        {statements.length > 0 && (
                            <div class="vp:sh-list-table">
                                <table class="vp:table" data-statements>
                                    <thead>
                                        <tr>
                                            <th>{$L.l5597}</th>
                                            <th>{$L.l5640}</th>
                                            <th data-num>{$L.l5650}</th>
                                            <th data-num>{$L.l5651}</th>
                                            <th data-num>{$L.l5648}</th>
                                        </tr>
                                    </thead>
                                    <tbody>
                                        {statements.map((s) => [
                                            <tr data-statement onclick={() => (open.has(s.id) ? open.delete(s.id) : open.add(s.id))}>
                                                <td>
                                                    <b>{s.name}</b>
                                                    <small>
                                                        {$L.l5649
                                                            .replace("%s", new Date(/[zZ]$/.test(s.closedAt) ? s.closedAt : s.closedAt + "Z").toLocaleDateString())
                                                            .replace("%s", s.closedBy ?? "")}
                                                    </small>
                                                </td>
                                                <td>{s.plan ?? "–"}</td>
                                                <td data-num>{money(s.subtotal, s.currency)}</td>
                                                <td data-num>{s.discount ? `− ${money(s.discount, s.currency)}` : "–"}</td>
                                                <td data-num>
                                                    <b>{money(s.total, s.currency)}</b>
                                                </td>
                                            </tr>,
                                            open.has(s.id) && s.lines?.length > 0 && (
                                                <tr data-detail>
                                                    <td colspan={5}>{linesTable(s.lines, s.currency)}</td>
                                                </tr>
                                            ),
                                            open.has(s.id) && s.agents?.length ? (
                                                <tr data-statement-agents>
                                                    <td colspan={5}>
                                                        <h4>{$L.l9068}</h4>
                                                        <ul>
                                                            {s.agents.map((a) => (
                                                                <li>
                                                                    {a.name}: <b>{money(a.costUsd)}</b> · {qty(a.requests)}
                                                                </li>
                                                            ))}
                                                        </ul>
                                                    </td>
                                                </tr>
                                            ) : null,
                                        ])}
                                    </tbody>
                                    <tfoot>
                                        <tr>
                                            <td colspan={4}>{month && monthName(month)}</td>
                                            <td data-num>
                                                <b>{money(statementsTotal)}</b>
                                            </td>
                                        </tr>
                                    </tfoot>
                                </table>
                            </div>
                        )}
                    </div>
                </section>,
            );
        },
    };
};
