import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { Modal } from "@modules/access/AccessManagementPage";
import { SymbolSelect } from "@elements/SymbolSelect";

/**
 * Data access by request: people ask for read-only access to a data product (360 or asset) with a reason and a
 * duration; the product's owner or an access approver approves (the access is given, ending on the approved date) or
 * declines with a note. "Data access" lists who holds access to every product and asset, how they got it and when it
 * ends, with Extend and Remove.
 */
type Product = { id: number; name: string; kit: string; owner?: string; sensitivity?: string };
/**
 * Products the person can find but maybe not read (name, id, owner, sensitivity only): the request form must
 * work for exactly the people who don't have access yet (GET /products/{id} and PulseIQ's list need read access).
 */
const discoverable = (params: string) =>
    api<Array<any>>(`/products/discoverable?${params}`).then((r) =>
        (r ?? []).map(
            (x): Product => ({
                id: Number(x.id),
                name: x.name,
                kit: x.kit ?? "",
                owner: x.owner?.name ?? undefined,
                sensitivity: x.sensitivity ?? undefined,
            }),
        ),
    );
type Request = {
    id: number;
    status: "pending" | "approved" | "rejected" | "withdrawn";
    product: Product;
    requester: { id: number; name: string; email?: string };
    justification: string;
    access: string;
    days: number;
    created: string;
    decidedBy?: string;
    decidedAt?: string;
    note?: string;
    expiry?: string;
    grantStatus: "none" | "active" | "expiring" | "expired" | "revoked";
    canDecide: boolean;
    mine: boolean;
};
type Grant = {
    grantId: string;
    name: string;
    product: Product;
    principals: Array<{ kind: "user" | "role" | "department"; id: number; name: string; detail?: string }>;
    access: "read" | "elevated" | "find";
    source: "request" | "direct" | "department";
    requestId?: number;
    justification?: string;
    grantedBy: string;
    granted: string;
    expiry?: string;
    lastUsed?: string;
    status: "active" | "expiring" | "expired";
    canManage: boolean;
};
type Policy = { defaultDays: number; maxDays: number; approver: boolean };

const api = <T,>(url: string, method = "GET", body?: unknown): Promise<T> =>
    $U.http
        .query<any>({ url, method, ...(body !== undefined ? { body } : {}), background: true } as any)
        .then((r: any) => (r?.data !== undefined && !Array.isArray(r) ? r.data : r) as T);
const errorOf = (e: any) => e?.response?.message || e?.response?.title || e?.message || $L.l104;
const fmtDate = (s?: string | null) =>
    s ? new Date(s).toLocaleDateString(undefined, { month: "short", day: "numeric", year: "numeric" }) : "";
const dayDiff = (s: string) => Math.round((new Date(s).getTime() - Date.now()) / 86400000);
/** "in 12 days", "tomorrow", "today", "3 days ago" */
const relative = (s?: string | null) => {
    if (!s) return "";
    const d = dayDiff(s);
    return d == 0
        ? $L.l5054
        : d == 1
          ? $L.l5055
          : d == -1
            ? $L.l2856
            : d > 0
              ? $L.l5056.replace("%n%", String(d))
              : $L.l5057.replace("%n%", String(-d));
};
const isoDay = (d: Date) => d.toISOString().slice(0, 10);
const kitLabel = (k: string) => (k == "department" ? $L.l094 : k == "asset" ? $L.l159 : $L.l160);
const KitChip: m.Component<{ kit: string }> = {
    view: ({ attrs }) => <em data-kit={attrs.kit}>{kitLabel(attrs.kit)}</em>,
};

let policyCache: Policy | null = null;
const policy = async () => (policyCache ??= await api<Policy>("/access/data/policy"));

// =============================================================== request form

/** The request form: read-only, a reason, how long. `product` given: asked from that product (PulseIQ, a product page). */
export const RequestForm: m.ClosureComponent<{ product?: Product; done: () => void; close: () => void }> = ({ attrs }) => {
    const s = {
        product: attrs.product ?? (null as Product | null),
        q: "",
        hits: [] as Array<Product>,
        why: "",
        days: 30,
        max: 90,
        busy: false,
        error: "",
    };
    /** the chosen product's limits (its sensitivity caps the days) */
    const limits = (pid?: number) =>
        api<Policy>(`/access/data/policy${pid ? `?productId=${pid}` : ""}`).then(
            (p) => ((s.max = p.maxDays), (s.days = Math.min(s.days || p.defaultDays, p.maxDays)), m.redraw()),
        );
    s.days = 0;
    limits(s.product?.id);
    let timer = 0;
    const search = () =>
        discoverable(`q=${encodeURIComponent(s.q)}&limit=8`)
            .then((r) => (s.hits = r))
            .catch(() => (s.hits = []))
            .finally(m.redraw);
    if (!s.product) search();
    const submit = async () => {
        // the only match under the search box reads as chosen: take it (and its day limits) rather than refuse
        if (!s.product && s.hits.length == 1) {
            s.product = s.hits[0];
            await limits(s.product.id).catch(() => undefined);
        }
        if (!s.product) return (s.error = $L.l5058);
        if (s.why.trim().length < 10) return (s.error = $L.l5059);
        s.busy = true;
        s.error = "";
        try {
            await api("/access/data/requests", "POST", {
                productId: s.product.id,
                justification: s.why.trim(),
                days: s.days,
            });
            $U.toast.open({ type: "success", message: $L.l5060 });
            attrs.done();
        } catch (e) {
            s.error = errorOf(e);
        } finally {
            s.busy = false;
            m.redraw();
        }
    };
    return {
        view: () =>
            m(
                Modal,
                {
                    title: $L.l5061,
                    subtitle: $L.l5062,
                    icon: "vp:i-[hugeicons--key-01]",
                    onclose: attrs.close,
                    footer: [
                        <button type="button" class="vp:btn vp:btn-ghost vp:btn-sm" onclick={attrs.close}>
                            {$L.l080}
                        </button>,
                        <button
                            type="button"
                            class="vp:btn vp:btn-primary vp:btn-sm"
                            disabled={s.busy}
                            onclick={submit}
                        >
                            {s.busy ? (
                                <i class="vp:i-[svg-spinners--ring-resize]" />
                            ) : (
                                <i class="vp:i-[hugeicons--sent]" />
                            )}
                            {$L.l4476}
                        </button>,
                    ],
                },
                <div data-da-form>
                    <label>
                        <b>{$L.l5063}</b>
                        {s.product ? (
                            <span data-da-picked>
                                <i class="vp:i-[hugeicons--database]" />
                                {s.product.name}
                                {s.product.kit && m(KitChip, { kit: s.product.kit })}
                                {!attrs.product && (
                                    <button
                                        type="button"
                                        title={$L.l1011}
                                        onclick={() => ((s.product = null), search())}
                                    >
                                        <i class="vp:i-[hugeicons--cancel-01]" />
                                    </button>
                                )}
                            </span>
                        ) : (
                            <div data-da-search>
                                <input
                                    class="vp:input vp:w-full vp:input-sm"
                                    placeholder={$L.l5064}
                                    value={s.q}
                                    oninput={(e: Event) => {
                                        s.q = (e.target as HTMLInputElement).value;
                                        clearTimeout(timer);
                                        timer = window.setTimeout(search, 200);
                                    }}
                                />
                                {s.hits.length > 1 && <small data-da-note>{$L.l5058}</small>}
                                <ul>
                                    {s.hits.map((h) => (
                                        <li>
                                            <button type="button" onclick={() => ((s.product = h), limits(h.id))}>
                                                <i class="vp:i-[hugeicons--database]" />
                                                {h.name}
                                                {h.kit && m(KitChip, { kit: h.kit })}
                                                {h.owner && <small class="vp:ml-auto vp:opacity-60">{h.owner}</small>}
                                            </button>
                                        </li>
                                    ))}
                                </ul>
                            </div>
                        )}
                    </label>
                    <label>
                        <b>{$L.l870}</b>
                        <span data-da-level>
                            <i class="vp:i-[hugeicons--view]" />
                            <span>
                                <b>{$L.l5065}</b>
                                <small>{$L.l5066}</small>
                            </span>
                        </span>
                    </label>
                    <label>
                        <b>{$L.l5067}</b>
                        <textarea
                            class="vp:textarea vp:w-full vp:textarea-sm"
                            rows={4}
                            placeholder={$L.l5068}
                            value={s.why}
                            oninput={(e: Event) => (s.why = (e.target as HTMLTextAreaElement).value)}
                        />
                    </label>
                    <label>
                        <b>{$L.l5069}</b>
                        <select
                            class="vp:select vp:select-sm"
                            onchange={(e: Event) => (s.days = Number((e.target as HTMLSelectElement).value))}
                        >
                            {[7, 14, 30, 60, 90]
                                .filter((d) => d <= s.max)
                                .map((d) => (
                                    <option value={d} selected={d == s.days}>
                                        {$L.l866.replace("%n%", String(d))}
                                        {d == s.days
                                            ? ` · ${$L.l3683} ${fmtDate(new Date(Date.now() + d * 86400000).toISOString())}`
                                            : ""}
                                    </option>
                                ))}
                        </select>
                    </label>
                    {s.error && <p data-error>{s.error}</p>}
                </div>,
            ),
    };
};

// =============================================================== access requests

const StatusOf: m.Component<{ r: Request }> = {
    view: ({ attrs: { r } }) =>
        r.status == "approved" ? (
            <span data-status={r.grantStatus == "active" ? "active" : r.grantStatus}>
                {r.grantStatus == "expired"
                    ? $L.l5070.replace("%d%", fmtDate(r.expiry))
                    : r.grantStatus == "revoked"
                      ? $L.l5071
                      : $L.l5072.replace("%d%", fmtDate(r.expiry))}
            </span>
        ) : (
            <span data-status={r.status}>
                {{ pending: $L.l760, rejected: $L.l3287, withdrawn: $L.l1329 }[r.status]}
            </span>
        ),
};

export const AccessRequestsSection: m.ClosureComponent<{ newProduct?: string }> = ({ attrs }) => {
    let rows: Array<Request> | null = null,
        pol: Policy | null = null,
        tab: "review" | "mine" = "mine",
        status = "pending",
        error = "",
        form: Product | true | null = null,
        deciding: { r: Request; approve: boolean } | null = null;
    const load = () =>
        api<Array<Request>>(`/access/data/requests?status=${tab == "review" ? status : "all"}&mine=${tab == "mine"}`)
            .then((r) => (rows = r))
            .catch((e) => (error = errorOf(e)))
            .finally(m.redraw);
    policy().then((p) => {
        pol = p;
        tab = p.approver ? "review" : "mine";
        load();
    });
    // asked from a product (its menu, PulseIQ's "Request access"): the form opens on it
    if (attrs.newProduct)
        discoverable(`id=${encodeURIComponent(attrs.newProduct)}&limit=1`)
            .then((r) => ((form = r[0] ?? true), m.redraw()))
            .catch(() => ((form = true), m.redraw()));
    return {
        view: () => (
            <div data-section>
                <header data-section-head>
                    <h2>{$L.l4398}</h2>
                    <button type="button" class="vp:btn vp:btn-primary vp:btn-sm" onclick={() => (form = true)}>
                        <i class="vp:i-[hugeicons--key-01]" /> {$L.l5061}
                    </button>
                </header>
                <p data-explain>{$L.l5073}</p>
                <div data-tools>
                    {pol?.approver && (
                        <div role="tablist">
                            {(["review", "mine"] as const).map((k) => (
                                <button
                                    type="button"
                                    role="tab"
                                    aria-selected={tab == k ? "true" : "false"}
                                    onclick={() => ((tab = k), (rows = null), load())}
                                >
                                    {k == "review" ? $L.l5074 : $L.l5075}
                                </button>
                            ))}
                        </div>
                    )}
                    {tab == "review" && (
                        <div role="tablist">
                            {["pending", "approved", "rejected", "all"].map((k) => (
                                <button
                                    type="button"
                                    role="tab"
                                    aria-selected={status == k ? "true" : "false"}
                                    onclick={() => ((status = k), (rows = null), load())}
                                >
                                    {{ pending: $L.l760, approved: $L.l126, rejected: $L.l3287, all: $L.l751 }[k]}
                                </button>
                            ))}
                        </div>
                    )}
                </div>
                {error && <p data-error>{error}</p>}
                <table data-am-table data-da-requests>
                    <thead>
                        <tr>
                            {tab == "review" && <th>{$L.l5076}</th>}
                            <th>{$L.l5063}</th>
                            <th>{$L.l920}</th>
                            <th>{$L.l1049}</th>
                            <th>{$L.l1908}</th>
                            <th>{$L.l040}</th>
                            <th />
                        </tr>
                    </thead>
                    <tbody>
                        {!rows ? (
                            [1, 2, 3].map(() => (
                                <tr>
                                    <td colspan="7">
                                        <p class="vp:h-6 vp:skeleton" />
                                    </td>
                                </tr>
                            ))
                        ) : rows.length == 0 ? (
                            <tr>
                                <td colspan="7">
                                    <p data-none>{tab == "review" ? $L.l5077 : $L.l5078}</p>
                                </td>
                            </tr>
                        ) : (
                            rows.map((r) => (
                                <tr>
                                    {tab == "review" && (
                                        <td>
                                            <span data-who>
                                                <span data-avatar>
                                                    {r.requester.name
                                                        .split(/\s+/)
                                                        .slice(0, 2)
                                                        .map((x) => x[0])
                                                        .join("")}
                                                </span>
                                                <span>
                                                    <b>{r.requester.name}</b>
                                                    <small>{r.requester.email}</small>
                                                </span>
                                            </span>
                                        </td>
                                    )}
                                    <td>
                                        <span data-da-product>
                                            {r.product.name} {m(KitChip, { kit: r.product.kit })}
                                        </span>
                                    </td>
                                    <td title={r.justification}>
                                        <span data-da-why>{r.justification}</span>
                                        {r.note && (
                                            <small data-da-note>
                                                {(r.status == "rejected" ? $L.l5079 : $L.l5080) + r.note}
                                            </small>
                                        )}
                                    </td>
                                    <td>{$L.l866.replace("%n%", String(r.days))}</td>
                                    <td>
                                        {fmtDate(r.created)}
                                        {r.decidedBy && <small>{$L.l5081.replace("%name%", r.decidedBy)}</small>}
                                    </td>
                                    <td>{m(StatusOf, { r })}</td>
                                    <td data-da-actions>
                                        {r.canDecide && [
                                            <button
                                                type="button"
                                                class="vp:btn vp:btn-primary vp:btn-xs"
                                                onclick={() => (deciding = { r, approve: true })}
                                            >
                                                {$L.l176}
                                            </button>,
                                            <button
                                                type="button"
                                                class="vp:btn vp:btn-ghost vp:btn-xs"
                                                onclick={() => (deciding = { r, approve: false })}
                                            >
                                                {$L.l3280}
                                            </button>,
                                        ]}
                                        {r.mine && r.status == "pending" && (
                                            <button
                                                type="button"
                                                class="vp:btn vp:btn-ghost vp:btn-xs"
                                                onclick={() =>
                                                    api(`/access/data/requests/${r.id}/withdraw`, "POST", {})
                                                        .then(load)
                                                        .catch((e) =>
                                                            $U.toast.open({ type: "warning", message: errorOf(e) }),
                                                        )
                                                }
                                            >
                                                {$L.l5082}
                                            </button>
                                        )}
                                    </td>
                                </tr>
                            ))
                        )}
                    </tbody>
                </table>
                {form &&
                    m(RequestForm, {
                        product: form === true ? undefined : form,
                        close: () => (form = null),
                        done: () => {
                            form = null;
                            tab = "mine";
                            rows = null;
                            load();
                        },
                    })}
                {deciding &&
                    m(Decide, {
                        ...deciding,
                        close: () => (deciding = null),
                        done: () => ((deciding = null), (rows = null), load()),
                    })}
            </div>
        ),
    };
};

/** Approve (with an end date and a note) or decline (a note the requester sees). */
const Decide: m.ClosureComponent<{ r: Request; approve: boolean; close: () => void; done: () => void }> = ({
    attrs,
}) => {
    const { r, approve } = attrs;
    const s = { until: isoDay(new Date(Date.now() + r.days * 86400000)), note: "", busy: false, error: "", max: 90 };
    policy().then((p) => ((s.max = p.maxDays), m.redraw()));
    const submit = async () => {
        if (!approve && !s.note.trim()) return (s.error = $L.l5083);
        s.busy = true;
        s.error = "";
        try {
            await api(
                `/access/data/requests/${r.id}/${approve ? "approve" : "reject"}`,
                "POST",
                approve ? { until: `${s.until}T23:59:00Z`, note: s.note || null } : { note: s.note },
            );
            $U.toast.open({
                type: "success",
                message: approve ? $L.l5084.replace("%name%", r.requester.name) : $L.l5085,
            });
            attrs.done();
        } catch (e) {
            s.error = errorOf(e);
        } finally {
            s.busy = false;
            m.redraw();
        }
    };
    return {
        view: () =>
            m(
                Modal,
                {
                    title: approve ? $L.l5086 : $L.l5087,
                    subtitle: `${r.requester.name} · ${r.product.name}`,
                    icon: approve ? "vp:i-[hugeicons--checkmark-circle-02]" : "vp:i-[hugeicons--cancel-circle]",
                    tone: approve ? undefined : "danger",
                    onclose: attrs.close,
                    footer: [
                        <button type="button" class="vp:btn vp:btn-ghost vp:btn-sm" onclick={attrs.close}>
                            {$L.l080}
                        </button>,
                        <button
                            type="button"
                            class={`vp:btn vp:btn-sm ${approve ? "vp:btn-primary" : "vp:btn-error"}`}
                            disabled={s.busy}
                            onclick={submit}
                        >
                            {approve ? $L.l176 : $L.l3280}
                        </button>,
                    ],
                },
                <div data-da-form>
                    <blockquote data-da-quote>
                        <b>{$L.l5088}</b> {r.justification}
                    </blockquote>
                    {approve && (
                        <label>
                            <b>{$L.l5089}</b>
                            <input
                                type="date"
                                class="vp:input vp:input-sm"
                                value={s.until}
                                min={isoDay(new Date(Date.now() + 86400000))}
                                max={isoDay(new Date(Date.now() + s.max * 86400000))}
                                onchange={(e: Event) => (s.until = (e.target as HTMLInputElement).value)}
                            />
                            <small>{$L.l5090.replace("%n%", String(r.days)).replace("%m%", String(s.max))}</small>
                        </label>
                    )}
                    <label>
                        <b>{approve ? $L.l5091 : $L.l5092}</b>
                        <textarea
                            class="vp:textarea vp:w-full vp:textarea-sm"
                            rows={3}
                            value={s.note}
                            oninput={(e: Event) => (s.note = (e.target as HTMLTextAreaElement).value)}
                        />
                    </label>
                    {s.error && <p data-error>{s.error}</p>}
                </div>,
            ),
    };
};

// =============================================================== who has access

export const DataAccessSection: m.ClosureComponent = () => {
    let rows: Array<Grant> | null = null,
        error = "",
        q = "",
        status = "all",
        source = "all",
        kit = "all",
        extending: Grant | null = null,
        removing: Grant | null = null;
    const load = () =>
        api<Array<Grant>>("/access/data/grants")
            .then((r) => (rows = r))
            .catch((e) => (error = errorOf(e)))
            .finally(m.redraw);
    load();
    const icon = (k: string) =>
        k == "user"
            ? "vp:i-[hugeicons--user]"
            : k == "role"
              ? "vp:i-[hugeicons--user-shield-01]"
              : "vp:i-[hugeicons--building-03]";
    return {
        view: () => {
            const all = rows ?? [];
            const list = all.filter(
                (g) =>
                    (status == "all" || g.status == status) &&
                    (source == "all" || g.source == source) &&
                    (kit == "all" || g.product.kit == kit) &&
                    (!q ||
                        `${g.product.name} ${g.principals.map((p) => p.name).join(" ")}`
                            .toLowerCase()
                            .includes(q.toLowerCase())),
            );
            const count = (st: string) => all.filter((g) => g.status == st).length;
            return (
                <div data-section>
                    <header data-section-head>
                        <h2>{$L.l4306}</h2>
                        <label class="vp:input vp:input-sm">
                            <i class={$A.icons.ui.searchBold} />
                            <input
                                type="search"
                                placeholder={$L.l5093}
                                value={q}
                                oninput={(e: Event) => (q = (e.target as HTMLInputElement).value)}
                            />
                        </label>
                    </header>
                    <p data-explain>{$L.l5094}</p>
                    <p data-hint>
                        <i class="vp:i-[hugeicons--information-circle]" /> {$L.l5117}
                    </p>
                    <div data-da-stats>
                        <span>
                            <b>{count("active") + count("expiring")}</b> {$L.l5095}
                        </span>
                        <span data-tone="warn">
                            <b>{count("expiring")}</b> {$L.l5096}
                        </span>
                        <span data-tone="muted">
                            <b>{count("expired")}</b> {$L.l5097}
                        </span>
                        <span>
                            <b>{all.filter((g) => g.source == "request").length}</b> {$L.l5098}
                        </span>
                    </div>
                    <div data-tools>
                        <div role="tablist">
                            {["all", "active", "expiring", "expired"].map((k) => (
                                <button
                                    type="button"
                                    role="tab"
                                    aria-selected={status == k ? "true" : "false"}
                                    onclick={() => (status = k)}
                                >
                                    {{ all: $L.l751, active: $L.l076, expiring: $L.l5099, expired: $L.l128 }[k]}
                                </button>
                            ))}
                        </div>
                        <div role="tablist">
                            {["all", "request", "direct", "department"].map((k) => (
                                <button
                                    type="button"
                                    role="tab"
                                    aria-selected={source == k ? "true" : "false"}
                                    onclick={() => (source = k)}
                                >
                                    {{ all: $L.l5100, request: $L.l5101, direct: $L.l5102, department: $L.l5143 }[k]}
                                </button>
                            ))}
                        </div>
                        <div role="tablist">
                            {["all", "360", "asset"].map((k) => (
                                <button
                                    type="button"
                                    role="tab"
                                    aria-selected={kit == k ? "true" : "false"}
                                    onclick={() => (kit = k)}
                                >
                                    {{ all: $L.l5103, "360": $L.l5104, asset: $L.l169 }[k]}
                                </button>
                            ))}
                        </div>
                    </div>
                    {error && <p data-error>{error}</p>}
                    <table data-am-table data-da-grants>
                        <thead>
                            <tr>
                                <th>{$L.l5063}</th>
                                <th>{$L.l911}</th>
                                <th>{$L.l870}</th>
                                <th>{$L.l1009}</th>
                                <th>{$L.l5105}</th>
                                <th>{$L.l3693}</th>
                                <th>{$L.l871}</th>
                                <th />
                            </tr>
                        </thead>
                        <tbody>
                            {!rows ? (
                                [1, 2, 3].map(() => (
                                    <tr>
                                        <td colspan="8">
                                            <p class="vp:h-6 vp:skeleton" />
                                        </td>
                                    </tr>
                                ))
                            ) : list.length == 0 ? (
                                <tr>
                                    <td colspan="8">
                                        <p data-none>{$L.l5106}</p>
                                    </td>
                                </tr>
                            ) : (
                                list.map((g) => (
                                    <tr data-ended={g.status == "expired" ? "" : undefined}>
                                        <td>
                                            <span data-da-product>
                                                {g.product.name} {m(KitChip, { kit: g.product.kit })}
                                            </span>
                                        </td>
                                        <td>
                                            <span data-chips>
                                                {g.principals.map((p) => (
                                                    <em title={p.detail ?? p.kind}>
                                                        <i class={icon(p.kind)} /> {p.name}
                                                    </em>
                                                ))}
                                            </span>
                                        </td>
                                        <td>
                                            <span data-da-access={g.access}>
                                                {g.source == "department" && g.access == ("find" as any)
                                                    ? $L.l5124
                                                    : g.access == "read"
                                                      ? $L.l5065
                                                      : $L.l894}
                                            </span>
                                        </td>
                                        <td title={g.justification ?? ""}>
                                            {g.source == "request" ? (
                                                <span>
                                                    {$L.l5107.replace("%n%", String(g.requestId))}
                                                    {g.justification && <small data-da-why>{g.justification}</small>}
                                                </span>
                                            ) : g.source == "department" ? (
                                                <span>
                                                    {$L.l5142}
                                                    {g.justification && <small data-da-why>{g.justification}</small>}
                                                </span>
                                            ) : (
                                                $L.l5102
                                            )}
                                        </td>
                                        <td>
                                            {fmtDate(g.granted)}
                                            {g.grantedBy && <small>{$L.l5081.replace("%name%", g.grantedBy)}</small>}
                                        </td>
                                        <td>
                                            {g.expiry ? (
                                                <span data-status={g.status == "active" ? "active" : g.status}>
                                                    {fmtDate(g.expiry)}
                                                    <small>{relative(g.expiry)}</small>
                                                </span>
                                            ) : (
                                                <span data-status="never">{$L.l5108}</span>
                                            )}
                                        </td>
                                        <td>{g.lastUsed ? relative(g.lastUsed) : <small>{$L.l858}</small>}</td>
                                        <td data-da-actions>
                                            {g.canManage && [
                                                <button
                                                    type="button"
                                                    class="vp:btn vp:btn-ghost vp:btn-xs"
                                                    onclick={() => (extending = g)}
                                                >
                                                    {g.status == "expired" ? $L.l5109 : $L.l5110}
                                                </button>,
                                                <button
                                                    type="button"
                                                    class="vp:btn vp:btn-ghost vp:text-error vp:btn-xs"
                                                    onclick={() => (removing = g)}
                                                >
                                                    {$L.l079}
                                                </button>,
                                            ]}
                                        </td>
                                    </tr>
                                ))
                            )}
                        </tbody>
                    </table>
                    {extending &&
                        m(Extend, {
                            g: extending,
                            close: () => (extending = null),
                            done: () => ((extending = null), load()),
                        })}
                    {removing &&
                        m(
                            Modal,
                            {
                                title: $L.l5111,
                                subtitle: `${removing.principals.map((p) => p.name).join(", ")} · ${removing.product.name}`,
                                icon: "vp:i-[hugeicons--delete-02]",
                                tone: "danger",
                                onclose: () => (removing = null),
                                footer: [
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-ghost vp:btn-sm"
                                        onclick={() => (removing = null)}
                                    >
                                        {$L.l080}
                                    </button>,
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-error vp:btn-sm"
                                        onclick={() =>
                                            api(`/access/data/grants/${removing!.grantId}`, "DELETE")
                                                .then(() => ((removing = null), load()))
                                                .catch((e) => $U.toast.open({ type: "warning", message: errorOf(e) }))
                                        }
                                    >
                                        {$L.l079}
                                    </button>,
                                ],
                            },
                            <p data-explain>{$L.l5112}</p>,
                        )}
                </div>
            );
        },
    };
};

const Extend: m.ClosureComponent<{ g: Grant; close: () => void; done: () => void }> = ({ attrs }) => {
    const base = attrs.g.expiry && dayDiff(attrs.g.expiry) > 0 ? new Date(attrs.g.expiry) : new Date();
    const s = {
        until: isoDay(new Date(Math.min(base.getTime() + 30 * 86400000, Date.now() + 90 * 86400000))),
        busy: false,
        error: "",
        max: 90,
    };
    policy().then((p) => ((s.max = p.maxDays), m.redraw()));
    const save = async () => {
        s.busy = true;
        try {
            await api(`/access/data/grants/${attrs.g.grantId}/expiry`, "PUT", { until: `${s.until}T23:59:00Z` });
            $U.toast.open({ type: "success", message: $L.l5113.replace("%d%", fmtDate(s.until)) });
            attrs.done();
        } catch (e) {
            s.error = errorOf(e);
        } finally {
            s.busy = false;
            m.redraw();
        }
    };
    return {
        view: () =>
            m(
                Modal,
                {
                    title: attrs.g.status == "expired" ? $L.l5114 : $L.l5115,
                    subtitle: `${attrs.g.principals.map((p) => p.name).join(", ")} · ${attrs.g.product.name}`,
                    icon: "vp:i-[hugeicons--calendar-03]",
                    onclose: attrs.close,
                    footer: [
                        <button type="button" class="vp:btn vp:btn-ghost vp:btn-sm" onclick={attrs.close}>
                            {$L.l080}
                        </button>,
                        <button type="button" class="vp:btn vp:btn-primary vp:btn-sm" disabled={s.busy} onclick={save}>
                            {$L.l047}
                        </button>,
                    ],
                },
                <div data-da-form>
                    <label>
                        <b>{$L.l5089}</b>
                        <input
                            type="date"
                            class="vp:input vp:input-sm"
                            value={s.until}
                            min={isoDay(new Date(Date.now() + 86400000))}
                            max={isoDay(new Date(Date.now() + s.max * 86400000))}
                            onchange={(e: Event) => (s.until = (e.target as HTMLInputElement).value)}
                        />
                        <small>{$L.l5116.replace("%m%", String(s.max))}</small>
                    </label>
                    {s.error && <p data-error>{s.error}</p>}
                </div>,
            ),
    };
};

// =============================================================== departments: groups tagged to them

type DeptGroup = { kind: "role" | "team"; id: string; name: string; level: "find" | "read" };
type Dept = {
    id: string;
    name: string;
    short?: string;
    color?: string;
    symbol?: string;
    people?: number;
    products: Record<string, number>;
    groups: Array<DeptGroup>;
};
const levelLabel = (l: string) => (l == "read" ? $L.l5123 : $L.l5124);

/**
 * Departments (Settings › Departments) with the groups — roles and teams — tagged to them. Members of a tagged group
 * find the department's data products (and their docs); "Can read data" also gives the data of its Internal products.
 * Sensitivity sets the rest: Confidential data and Restricted products always need a request.
 */
export const DepartmentsSection: m.ClosureComponent = () => {
    let rows: Array<Dept> | null = null,
        error = "",
        canManage = false,
        canDomains = false,
        editing: Dept | null = null,
        domainForm: Dept | true | null = null,
        deleting: Dept | null = null;
    const load = () =>
        api<Array<Dept>>("/access/data/departments")
            .then((r) => (rows = r))
            .catch((e) => (error = errorOf(e)))
            .finally(m.redraw);
    load();
    policy().then((p: any) => ((canManage = !!p.managesDepartments), (canDomains = !!p.managesDomains), m.redraw()));
    const count = (d: Dept, k: string) => d.products[k] ?? 0;
    return {
        view: () => (
            <div data-section>
                <header data-section-head>
                    <h2>{$L.l5125}</h2>
                    {canDomains && (
                        <button
                            type="button"
                            class="vp:btn vp:btn-primary vp:btn-sm"
                            onclick={() => (domainForm = true)}
                        >
                            <i class="vp:i-[hugeicons--add-01]" /> {$L.l5147}
                        </button>
                    )}
                </header>
                <p data-explain>{$L.l5154}</p>
                <div data-da-legend>
                    <span>
                        <em data-sens="internal">{$L.l1468}</em> {$L.l5127}
                    </span>
                    <span>
                        <em data-sens="confidential">{$L.l1469}</em> {$L.l5128}
                    </span>
                    <span>
                        <em data-sens="restricted">{$L.l960}</em> {$L.l5129}
                    </span>
                </div>
                {error && <p data-error>{error}</p>}
                <table data-am-table data-da-depts>
                    <thead>
                        <tr>
                            <th>{$L.l094}</th>
                            <th>{$L.l951}</th>
                            <th>{$L.l1020}</th>
                            <th>{$L.l5130}</th>
                            <th />
                        </tr>
                    </thead>
                    <tbody>
                        {!rows ? (
                            [1, 2, 3].map(() => (
                                <tr>
                                    <td colspan="5">
                                        <p class="vp:h-6 vp:skeleton" />
                                    </td>
                                </tr>
                            ))
                        ) : rows.length == 0 ? (
                            <tr>
                                <td colspan="5">
                                    <p data-none>{$L.l5131}</p>
                                </td>
                            </tr>
                        ) : (
                            rows.map((d) => (
                                <tr>
                                    <td>
                                        <span data-da-dept>
                                            {d.symbol ? (
                                                <i
                                                    class={d.symbol}
                                                    data-sym
                                                    style={`color:${d.color ?? "var(--color-primary)"}`}
                                                />
                                            ) : (
                                                <i style={`background:${d.color ?? "var(--color-primary)"}`} />
                                            )}
                                            <b>{d.name}</b>
                                            {d.short && <small>{d.short}</small>}
                                        </span>
                                    </td>
                                    <td>
                                        <span data-da-counts>
                                            {(["internal", "confidential", "restricted"] as const).map(
                                                (k) =>
                                                    count(d, k) > 0 && (
                                                        <em data-sens={k} title={k}>
                                                            {count(d, k)}{" "}
                                                            {k == "internal"
                                                                ? $L.l1468
                                                                : k == "confidential"
                                                                  ? $L.l1469
                                                                  : $L.l960}
                                                        </em>
                                                    ),
                                            )}
                                            {Object.values(d.products).reduce((a, b) => a + b, 0) == 0 && (
                                                <small>{$L.l2550}</small>
                                            )}
                                        </span>
                                    </td>
                                    <td>{d.people ?? 0}</td>
                                    <td>
                                        <span data-chips>
                                            {d.groups.length == 0 ? (
                                                <small>{$L.l5132}</small>
                                            ) : (
                                                d.groups.map((g) => (
                                                    <em data-level={g.level} title={levelLabel(g.level)}>
                                                        <i
                                                            class={
                                                                g.kind == "team"
                                                                    ? "vp:i-[hugeicons--user-group]"
                                                                    : "vp:i-[hugeicons--user-shield-01]"
                                                            }
                                                        />{" "}
                                                        {g.name}
                                                        <small>{levelLabel(g.level)}</small>
                                                    </em>
                                                ))
                                            )}
                                        </span>
                                    </td>
                                    <td data-da-actions>
                                        {(canDomains || canManage) && (
                                            <button
                                                type="button"
                                                class="vp:btn vp:btn-ghost vp:btn-xs"
                                                onclick={() => (editing = d)}
                                            >
                                                <i class="vp:i-[hugeicons--edit-02]" /> {$L.l044}
                                            </button>
                                        )}
                                    </td>
                                </tr>
                            ))
                        )}
                    </tbody>
                </table>
                {editing &&
                    m(EditDeptGroups, {
                        canDomains,
                        canManage,
                        onDelete: (d: Dept) => ((editing = null), (deleting = d)),
                        d: editing,
                        close: () => (editing = null),
                        done: () => ((editing = null), load()),
                    })}
                {domainForm &&
                    m(DomainForm, {
                        d: domainForm === true ? undefined : domainForm,
                        close: () => (domainForm = null),
                        done: () => ((domainForm = null), load()),
                    })}
                {deleting &&
                    m(
                        Modal,
                        {
                            title: $L.l5150,
                            subtitle: deleting.name,
                            icon: "vp:i-[hugeicons--delete-02]",
                            tone: "danger",
                            onclose: () => (deleting = null),
                            footer: [
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-ghost vp:btn-sm"
                                    onclick={() => (deleting = null)}
                                >
                                    {$L.l080}
                                </button>,
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-error vp:btn-sm"
                                    onclick={() =>
                                        api(`/access/data/domains/${encodeURIComponent(deleting!.id)}`, "DELETE")
                                            .then(() => {
                                                $U.toast.open({ type: "success", message: $L.l5153 });
                                                deleting = null;
                                                load();
                                            })
                                            .catch((e) => $U.toast.open({ type: "warning", message: errorOf(e) }))
                                    }
                                >
                                    {$L.l045}
                                </button>,
                            ],
                        },
                        <p data-explain>{$L.l5151}</p>,
                    )}
            </div>
        ),
    };
};

const EditDeptGroups: m.ClosureComponent<{
    d: Dept;
    canDomains: boolean;
    canManage: boolean;
    onDelete: (d: Dept) => void;
    close: () => void;
    done: () => void;
}> = ({ attrs }) => {
    const v = { name: attrs.d.name, short: attrs.d.short ?? "", symbol: attrs.d.symbol, color: attrs.d.color } as {
        name: string;
        short: string;
        symbol?: string;
        color?: string;
    };
    const s = {
        groups: attrs.d.groups.map((g) => ({ ...g })) as Array<DeptGroup>,
        options: [] as Array<{ kind: "role" | "team"; id: string; name: string }>,
        busy: false,
        error: "",
    };
    Promise.all([
        api<Array<any>>("/access/roles").catch(() => []),
        api<any>("/access/teams").catch(() => ({ teams: [] })),
    ]).then(([roles, teams]) => {
        s.options = [
            ...(roles ?? []).map((r: any) => ({ kind: "role" as const, id: String(r.id), name: r.name })),
            ...((teams?.teams ?? teams ?? []) as Array<any>).map((t: any) => ({
                kind: "team" as const,
                id: String(t.key),
                name: t.name,
            })),
        ];
        m.redraw();
    });
    const save = async () => {
        s.busy = true;
        s.error = "";
        try {
            const d = attrs.d;
            if (
                attrs.canDomains &&
                (v.name != d.name || v.short != (d.short ?? "") || v.symbol != d.symbol || v.color != d.color)
            )
                await api(`/access/data/domains/${encodeURIComponent(d.id)}`, "PUT", v);
            if (attrs.canManage)
                await api(
                    `/access/data/domains/${encodeURIComponent(attrs.d.id)}/groups`,
                    "PUT",
                    s.groups.map(({ kind, id, level }) => ({ kind, id, level })),
                );
            $U.toast.open({ type: "success", message: $L.l5134.replace("%name%", attrs.d.name) });
            attrs.done();
        } catch (e) {
            s.error = errorOf(e);
        } finally {
            s.busy = false;
            m.redraw();
        }
    };
    const free = () => s.options.filter((o) => !s.groups.some((g) => g.kind == o.kind && g.id == o.id));
    return {
        view: () =>
            m(
                Modal,
                {
                    title: $L.l5135.replace("%name%", attrs.d.name),
                    subtitle: $L.l5136,
                    icon: attrs.d.symbol || "vp:i-[hugeicons--building-03]",
                    onclose: attrs.close,
                    footer: [
                        attrs.canDomains && (
                            <button
                                type="button"
                                class="vp:btn vp:mr-auto vp:btn-ghost vp:text-error vp:btn-sm"
                                onclick={() => attrs.onDelete(attrs.d)}
                            >
                                <i class="vp:i-[hugeicons--delete-02]" /> {$L.l045}
                            </button>
                        ),
                        <button type="button" class="vp:btn vp:btn-ghost vp:btn-sm" onclick={attrs.close}>
                            {$L.l080}
                        </button>,
                        <button
                            type="button"
                            class="vp:btn vp:btn-primary vp:btn-sm"
                            disabled={s.busy || !v.name.trim()}
                            onclick={save}
                        >
                            {$L.l047}
                        </button>,
                    ],
                },
                <div data-da-form>
                    {attrs.canDomains && [
                        <h4 data-da-subhead>{$L.l5157}</h4>,
                        <div data-da-domainrow>
                            <span data-da-symbol>{m(SymbolSelect, { target: v })}</span>
                            <input
                                class="vp:input vp:flex-2 vp:input-sm"
                                aria-label={$L.l064}
                                placeholder={$L.l064}
                                value={v.name}
                                oninput={(e: Event) => (v.name = (e.target as HTMLInputElement).value)}
                            />
                            <input
                                class="vp:input vp:w-28 vp:input-sm"
                                aria-label={$L.l078}
                                placeholder={$L.l078}
                                maxLength={8}
                                value={v.short}
                                oninput={(e: Event) => (v.short = (e.target as HTMLInputElement).value)}
                            />
                        </div>,
                    ]}
                    {attrs.canManage && <h4 data-da-subhead>{$L.l5158}</h4>}
                    {attrs.canManage && (
                        <ul data-da-grouprows>
                            {s.groups.map((g, i) => (
                                <li>
                                    <i
                                        class={
                                            g.kind == "team"
                                                ? "vp:i-[hugeicons--user-group]"
                                                : "vp:i-[hugeicons--user-shield-01]"
                                        }
                                    />
                                    <span>
                                        <b>{g.name}</b>
                                        <small>{g.kind == "team" ? $L.l5137 : $L.l093}</small>
                                    </span>
                                    <select
                                        class="vp:select vp:select-sm"
                                        onchange={(e: Event) =>
                                            (g.level = (e.target as HTMLSelectElement).value as any)
                                        }
                                    >
                                        <option value="find" selected={g.level == "find"}>
                                            {$L.l5124}
                                        </option>
                                        <option value="read" selected={g.level == "read"}>
                                            {$L.l5123}
                                        </option>
                                    </select>
                                    <button type="button" title={$L.l079} onclick={() => s.groups.splice(i, 1)}>
                                        <i class="vp:i-[hugeicons--cancel-01]" />
                                    </button>
                                </li>
                            ))}
                            {s.groups.length == 0 && <li data-none>{$L.l5138}</li>}
                        </ul>
                    )}
                    {attrs.canManage && (
                        <label>
                            <b>{$L.l5139}</b>
                            <select
                                class="vp:select vp:select-sm"
                                onchange={(e: Event) => {
                                    const v = (e.target as HTMLSelectElement).value;
                                    const o = s.options.find((x) => `${x.kind}:${x.id}` == v);
                                    if (o) s.groups.push({ ...o, level: "find" });
                                    (e.target as HTMLSelectElement).value = "";
                                }}
                            >
                                <option value="">{$L.l5140}</option>
                                <optgroup label={$L.l036}>
                                    {free()
                                        .filter((o) => o.kind == "role")
                                        .map((o) => (
                                            <option value={`role:${o.id}`}>{o.name}</option>
                                        ))}
                                </optgroup>
                                <optgroup label={$L.l4334}>
                                    {free()
                                        .filter((o) => o.kind == "team")
                                        .map((o) => (
                                            <option value={`team:${o.id}`}>{o.name}</option>
                                        ))}
                                </optgroup>
                            </select>
                            <small>{$L.l5141}</small>
                        </label>
                    )}
                    {s.error && <p data-error>{s.error}</p>}
                </div>,
            ),
    };
};

/** Add or edit a domain: symbol, name, acronym (the same fields as Company › Domains). */
const DomainForm: m.ClosureComponent<{ d?: Dept; close: () => void; done: () => void }> = ({ attrs }) => {
    const v = {
        name: attrs.d?.name ?? "",
        short: attrs.d?.short ?? "",
        symbol: attrs.d?.symbol,
        color: attrs.d?.color,
    } as {
        name: string;
        short: string;
        symbol?: string;
        color?: string;
    };
    const s = { busy: false, error: "" };
    const save = async () => {
        s.busy = true;
        s.error = "";
        try {
            await api(
                attrs.d ? `/access/data/domains/${encodeURIComponent(attrs.d.id)}` : "/access/data/domains",
                attrs.d ? "PUT" : "POST",
                v,
            );
            $U.toast.open({ type: "success", message: $L.l5152 });
            attrs.done();
        } catch (e) {
            s.error = errorOf(e);
        } finally {
            s.busy = false;
            m.redraw();
        }
    };
    return {
        view: () =>
            m(
                Modal,
                {
                    title: attrs.d ? $L.l5148 : $L.l5149,
                    icon: "vp:i-[hugeicons--building-03]",
                    onclose: attrs.close,
                    footer: [
                        <button type="button" class="vp:btn vp:btn-ghost vp:btn-sm" onclick={attrs.close}>
                            {$L.l080}
                        </button>,
                        <button
                            type="button"
                            class="vp:btn vp:btn-primary vp:btn-sm"
                            disabled={s.busy || !v.name.trim()}
                            onclick={save}
                        >
                            {$L.l047}
                        </button>,
                    ],
                },
                <div data-da-form>
                    <label>
                        <b>{$L.l101}</b>
                        <span data-da-symbol>{m(SymbolSelect, { target: v })}</span>
                    </label>
                    <label>
                        <b>{$L.l064}</b>
                        <input
                            class="vp:input vp:w-full vp:input-sm"
                            value={v.name}
                            oninput={(e: Event) => (v.name = (e.target as HTMLInputElement).value)}
                        />
                    </label>
                    <label>
                        <b>{$L.l078}</b>
                        <input
                            class="vp:input vp:w-32 vp:input-sm"
                            maxLength={8}
                            value={v.short}
                            oninput={(e: Event) => (v.short = (e.target as HTMLInputElement).value)}
                        />
                    </label>
                    {s.error && <p data-error>{s.error}</p>}
                </div>,
            ),
    };
};
