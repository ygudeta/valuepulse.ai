import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { resultLabel } from "@modules/access/AgentActivity";

/** Access management → Audit log: the company's access and change events, filtered, paged, exportable as CSV. */

type AuditEvent = {
    id: number;
    at: string;
    user?: { id: string; name: string; email: string };
    actorType: "user" | "agent" | "integration" | "system" | "support";
    result: "success" | "denied" | "failed";
    summary: string;
    channel?: string;
    action: string;
    kind: string;
    resourceId: string;
    resourceName?: string;
    allowed: boolean;
    via?: string;
    detail?: string;
    rows?: number;
    ip?: string;
    requestId?: string;
};
/** PulseIQ's sources by the names people see in the chat */
const sourceName = (t: string) => {
    const [kind, id] = t.trim().split(/\s+/);
    const name: Record<string, string> = { product: $L.l6700, enterprise: $L.l6701, web: $L.l6702, connectors: $L.l6603, decisions: $L.l6604 };
    return (name[kind] ?? kind) + (kind == "product" && id ? ` (#${id})` : "");
};
/**
 * A chat.sources row says which sources the question was asked of, which were skipped and which found nothing
 * ("asked: product 304, web; skipped: enterprise"): shown as readable lines under the resource.
 */
const sourcesOf = (detail: string) => {
    // newer rows: JSON {"_name", "asked", "skipped", "foundNothing", "why"} with readable source names already
    let parts: Array<[string, string]> = [];
    try {
        const d = JSON.parse(detail);
        if (d && typeof d == "object")
            parts = (["asked", "skipped", "foundNothing", "why"] as const).filter((k) => d[k]).map((k) => [k, String(d[k])]);
    } catch {
        // older rows: "asked: product 304, web; skipped: enterprise"
        parts = detail
            .split(";")
            .map((p) => p.split(":"))
            .filter((p) => p.length == 2)
            .map(([k, v]) => [k.trim() == "found nothing" ? "foundNothing" : k.trim(), v.split(",").map(sourceName).join(", ")]);
    }
    if (!parts.length) return null;
    const label: Record<string, string> = { asked: $L.l6711, skipped: $L.l6712, foundNothing: $L.l6601, why: $L.l6716 };
    return (
        <span data-audit-sources>
            {parts.map(([k, v]) => (
                <span data-audit-source={k}>
                    <b>{label[k] ?? k}</b> {v}
                </span>
            ))}
        </span>
    );
};

/** a JSON detail's "_name" (the chat's title) names the resource when the row has no name of its own */
const detailName = (detail?: string) => {
    if (!detail?.startsWith("{")) return undefined;
    try {
        const n = JSON.parse(detail)?._name;
        return typeof n == "string" && n ? n : undefined;
    } catch {
        return undefined;
    }
};

type Facets = { channels: Array<string>; kinds: Array<string>; actions: Array<string>; people: Array<{ id: string; name: string; kind: string }> };

const kindOf: Record<string, string> = { user: "user", agent: "agent", integration: "service" };
const api = <T,>(url: string): Promise<T> => $U.http.query<any>({ url, method: "GET", background: true } as any) as Promise<T>;
const day = (d: Date) => d.toISOString().slice(0, 10);
const when = (s: string) =>
    new Date(s).toLocaleString(undefined, { month: "short", day: "numeric", hour: "2-digit", minute: "2-digit", second: "2-digit" });

export const AuditLogSection: m.ClosureComponent = () => {
    // the actor and person filters are part of the address, so a view can be linked and survives a reload
    const f = {
        from: day(new Date(Date.now() - 7 * 864e5)),
        to: "",
        user: String(m.route.param("who") ?? ""),
        // an address edited by hand may name no kind we know; the API refuses those
        actor: ["user", "agent", "integration", "system"].find((a) => a == m.route.param("actor")) ?? "",
        channel: "",
        kind: "",
        outcome: "",
        action: "",
        q: "",
    };
    const remember = () => {
        const p = new URLSearchParams();
        if (f.actor) p.set("actor", f.actor);
        if (f.user) p.set("who", f.user);
        const path = m.route.get().split("?")[0];
        history.replaceState(history.state, "", `${m.route.prefix ?? ""}${path}${p.toString() ? `?${p}` : ""}`);
    };
    let events: Array<AuditEvent> = [],
        total = 0,
        retention = 365,
        facets: Facets | null = null,
        loading = false,
        error = "",
        open: number | null = null,
        timer: any;
    const params = (skip: number) => {
        const p = new URLSearchParams({ Skip: String(skip), Limit: "50" });
        if (f.from) p.set("From", f.from);
        if (f.to) p.set("To", day(new Date(new Date(f.to).getTime() + 864e5)));
        // "support" is the generic ValuePulse support entry (all support accounts), not a user id
        if (f.user == "support") p.set("Support", "true");
        else if (f.user) p.set("UserId", f.user);
        if (f.actor) p.set("Actor", f.actor);
        if (f.channel) p.set("Channel", f.channel);
        if (f.kind) p.set("Kind", f.kind);
        if (f.outcome) p.set("Outcome", f.outcome);
        if (f.action) p.set("Action", f.action);
        if (f.q.trim()) p.set("Q", f.q.trim());
        return p;
    };
    const load = async (more = false) => {
        loading = true;
        error = "";
        try {
            const r = await api<{ total: number; retentionDays: number; events: Array<AuditEvent> }>(`/audit/log?${params(more ? events.length : 0)}`);
            events = more ? events.concat(r.events) : r.events;
            total = r.total;
            retention = r.retentionDays;
        } catch (e: any) {
            error = e?.response?.message || $L.l104;
        } finally {
            loading = false;
            m.redraw();
        }
    };
    const set = (k: keyof typeof f, v: string, debounce = false) => {
        f[k] = v;
        // one person and another kind of actor would only ever show nothing
        if (k == "actor" && f.user && v && !facets?.people.some((p) => p.id == f.user && p.kind == kindOf[v])) f.user = "";
        remember();
        clearTimeout(timer);
        timer = setTimeout(() => load(), debounce ? 350 : 0);
    };
    const csv = async () => {
        const p = params(0);
        p.delete("Skip");
        p.delete("Limit");
        const res = await fetch(`${$V.api.endpoints.root}/audit/log/csv?${p}`, { credentials: "include" });
        if (!res.ok) return $U.toast.open({ type: "error", message: $L.l104 });
        const a = document.createElement("a");
        a.href = URL.createObjectURL(await res.blob());
        a.download = `audit-log-${day(new Date())}.csv`;
        a.click();
        setTimeout(() => URL.revokeObjectURL(a.href), 1000);
    };
    const actorBadge: Record<string, string> = { agent: $L.l6905, integration: $L.l5567, service: $L.l5567, support: $L.l5691 };
    const personSelect = () => {
        const people = facets?.people ?? [];
        const option = (p: Facets["people"][number]) => <option value={p.id}>{p.kind == "service" ? `${p.name} (${$L.l5567})` : p.name}</option>;
        // the list arrives after the address was read: the choice is set again once it has
        const keep = (v: m.VnodeDOM) => void ((v.dom as HTMLSelectElement).value = f.user);
        return (
            <select
                class="vp:select vp:select-sm"
                data-audit-person
                aria-label={$L.l5549}
                oncreate={keep}
                onupdate={keep}
                onchange={(e: Event) => set("user", (e.target as HTMLSelectElement).value)}
            >
                <option value="">{$L.l5549}</option>
                {people.filter((p) => p.kind != "agent").map(option)}
                {people.some((p) => p.kind == "agent") ? <optgroup label={$L.l6902}>{people.filter((p) => p.kind == "agent").map(option)}</optgroup> : null}
            </select>
        );
    };
    load();
    api<Facets>("/audit/log/facets").then((x) => ((facets = x), m.redraw())).catch(() => undefined);
    const select = (value: string, onchange: (v: string) => void, first: string, options: Array<[string, string]>) => (
        <select class="vp:select vp:select-sm" value={value} onchange={(e: Event) => onchange((e.target as HTMLSelectElement).value)}>
            <option value="">{first}</option>
            {options.map(([v, l]) => (
                <option value={v}>{l}</option>
            ))}
        </select>
    );
    return {
        view: () => (
            <div data-section data-audit-log>
                <header data-section-head>
                    <h2>{$L.l4400}</h2>
                    <button type="button" class="vp:btn vp:btn-sm" data-audit-csv onclick={csv}>
                        <i class="vp:i-[hugeicons--download-04]" /> {$L.l5556}
                    </button>
                </header>
                <p data-explain>
                    {$L.l5546} {$L.l5566.replace("%s", String(retention))}
                </p>
                <button
                    type="button"
                    class={`vp:btn vp:btn-sm ${f.actor == "agent" ? "vp:btn-primary" : ""}`}
                    data-audit-agents
                    aria-pressed={f.actor == "agent" ? "true" : "false"}
                    onclick={() => set("actor", f.actor == "agent" ? "" : "agent")}
                >
                    <i class="vp:i-[hugeicons--robotic]" /> {$L.l6902}
                </button>
                <div data-audit-filters>
                    <label>
                        <span>{$L.l5547}</span>
                        <input type="date" class="vp:input vp:input-sm" value={f.from} onchange={(e: Event) => set("from", (e.target as HTMLInputElement).value)} />
                    </label>
                    <label>
                        <span>{$L.l5548}</span>
                        <input type="date" class="vp:input vp:input-sm" value={f.to} onchange={(e: Event) => set("to", (e.target as HTMLInputElement).value)} />
                    </label>
                    {select(f.actor, (v) => set("actor", v), $L.l6904, [["user", $L.l6901], ["agent", $L.l6902], ["integration", $L.l6903], ["system", $L.l5568]])}
                    {personSelect()}
                    {select(f.channel, (v) => set("channel", v), $L.l5550, (facets?.channels ?? []).map((c) => [c, c]))}
                    {select(f.kind, (v) => set("kind", v), $L.l5551, (facets?.kinds ?? []).map((k) => [k, k]))}
                    {select(f.outcome, (v) => set("outcome", v), $L.l5552, [["allowed", $L.l5553], ["denied", $L.l5554], ["failed", $L.l6906]])}
                    <input
                        class="vp:input vp:input-sm"
                        data-audit-search
                        placeholder={$L.l5555}
                        value={f.q}
                        oninput={(e: Event) => set("q", (e.target as HTMLInputElement).value, true)}
                    />
                </div>
                {error && <p data-error>{error}</p>}
                <table data-am-table aria-rowcount={Math.max(total, events.length) + 1}>
                    <thead>
                        <tr aria-rowindex={1}>
                            <th>{$L.l5557}</th>
                            <th>{$L.l5558}</th>
                            <th>{$L.l5559}</th>
                            <th>{$L.l5560}</th>
                            <th>{$L.l5561}</th>
                            <th>{$L.l6910}</th>
                            <th>{$L.l5563}</th>
                        </tr>
                    </thead>
                    <tbody>
                        {!events.length && !loading ? (
                            <tr>
                                <td colspan="7" data-empty>
                                    {$L.l5565}
                                </td>
                            </tr>
                        ) : (
                            events.map((e, index) => [
                                <tr data-audit-row aria-rowindex={index + 2}data-denied={e.allowed ? undefined : "true"} data-actor-type={e.actorType} onclick={() => (open = open == e.id ? null : e.id)}>
                                    <td data-nowrap>{when(e.at)}</td>
                                    <td>
                                        {e.user?.name ?? (e.actorType == "system" ? $L.l5568 : "—")}
                                        {actorBadge[e.actorType] && <span data-actor={e.actorType}>{actorBadge[e.actorType]}</span>}
                                    </td>
                                    <td>{e.channel && <span data-channel={e.channel}>{e.channel}</span>}</td>
                                    <td>
                                        <span data-audit-summary>{e.summary}</span>
                                        <code>{e.action}</code>
                                    </td>
                                    <td>
                                        <small>{e.kind}</small> {e.resourceName ?? detailName(e.detail) ?? <span data-resource-id title={e.resourceId}>{e.resourceId}</span>}
                                        {e.action == "chat.sources" && e.detail && sourcesOf(e.detail)}
                                    </td>
                                    <td>
                                        <span data-outcome={e.allowed ? "allowed" : e.result}>{resultLabel(e.result)}</span>
                                        {e.via && ![e.result, "post", "put", "patch", "delete"].includes(e.via) && <small> · {e.via}</small>}
                                    </td>
                                    <td>{e.rows ?? ""}</td>
                                </tr>,
                                open == e.id && (
                                    <tr data-audit-detail>
                                        <td colspan="7">
                                            <dl>
                                                {e.detail && [<dt>{$L.l5569}</dt>, <dd><code>{e.detail}</code></dd>]}
                                                {e.user?.email && [<dt>Email</dt>, <dd>{e.user.email}</dd>]}
                                                {e.ip && [<dt>IP</dt>, <dd>{e.ip}</dd>]}
                                                {e.requestId && [<dt>{$L.l5570}</dt>, <dd><code>{e.requestId}</code></dd>]}
                                            </dl>
                                        </td>
                                    </tr>
                                ),
                            ])
                        )}
                    </tbody>
                </table>
                <footer data-audit-footer>
                    <small>
                        {events.length} / {total} {$L.l5571}
                    </small>
                    {events.length < total && (
                        <button type="button" class="vp:btn vp:btn-sm" disabled={loading} onclick={() => load(true)}>
                            {$L.l5564}
                        </button>
                    )}
                </footer>
            </div>
        ),
    };
};
