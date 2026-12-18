import m from "mithril";
import { $U } from "@core/utilities";
import { PageWrapper } from "@elements/PageWrapper";
import { mcpPending } from "@modules/access/mcpPending";

type Item = {
    id: number; title: string; kind: string; risk: string; status: string; agent: string;
    createdAt: string; expiresAt: string; used: boolean; canDecide: boolean; myAgent: boolean; viewOnly: boolean;
};
type DataItem = { id: number; product: { id: number; name: string }; requester: { name: string }; justification: string; days: number; created: string };
type ActionItem = {
    _key: string; productId: string; actionName: string; entityName: string; keyValue: string; reason?: string;
    changes: Record<string, string | null>; requestedBy?: string; requestedAt: string;
};
type Inbox = { items: Item[]; dataAccess: DataItem[]; actions: ActionItem[]; warnings: string[] };
type Detail = {
    id: number; title: string; why: string; kind: string; risk: string; action: string; status: string; agent: string;
    createdAt: string; expiresAt: string; used: boolean; decidedBy?: string; decidedAt?: string; comment?: string; delegate?: string;
    canDecide: boolean; viewOnly: boolean; mine: boolean;
    evidence: { index: number; label: string; canOpen: boolean; name?: string; opened: boolean }[];
    history: { at: string; type: string; who?: string; text?: string }[];
};

const KINDS: Record<string, string> = { spec: "Spec", merge: "Merge", data_access: "Data access", write_send: "Write or send", spend: "Spend", other: "Other", action: "Data change" };
const RISKS: Record<string, string> = { low: "Low risk", medium: "Medium risk", high: "High risk" };
const STATUS: Record<string, string> = { pending: "Waiting", approved: "Approved", rejected: "Rejected", expired: "Expired: not approved", withdrawn: "Withdrawn" };
const EVENTS: Record<string, string> = {
    created: "Asked", notified: "Notified", opened: "Opened", evidence_opened: "Opened evidence", question: "Question", reply: "Reply",
    delegated: "Delegated", approved: "Approved", rejected: "Rejected", expired: "Expired", withdrawn: "Withdrawn",
    decision_delivered: "Decision delivered", used: "Approval used", refused: "Refused",
};

const api = <T,>(url: string, method = "GET", body?: unknown): Promise<T> =>
    $U.http
        .query<any>({ url, method, ...(body !== undefined ? { body } : {}), background: true } as any)
        .then((r: any) => (r?.data !== undefined && !Array.isArray(r) ? r.data : r) as T);
const errorOf = (e: any) => e?.response?.message || e?.response?.title || e?.message || "Something went wrong.";
const when = (s?: string) => (s ? new Date(s).toLocaleString(undefined, { month: "short", day: "numeric", hour: "2-digit", minute: "2-digit" }) : "");
const span = (ms: number) => {
    const min = Math.round(Math.abs(ms) / 60000);
    return min < 1 ? "under a minute" : min < 60 ? `${min} min` : min < 1440 ? `${Math.round(min / 60)} h` : `${Math.round(min / 1440)} d`;
};
const asked = (s: string) => `asked ${span(Date.now() - +new Date(s))} ago`;
const expires = (s: string) => (+new Date(s) > Date.now() ? `expires in ${span(+new Date(s) - Date.now())}` : "deadline passed");
const badge = (text: string, cls = "", attrs: object = {}) => m("span", { class: `vp:badge vp:badge-sm ${cls}`, ...attrs }, text);
const riskBadge = (r: string) => badge(RISKS[r] || r, r === "high" ? "vp:badge-error" : r === "medium" ? "vp:badge-warning" : "");
const button = (label: string, onclick: () => void, attrs: Record<string, unknown> = {}, primary = false) =>
    m("button", { type: "button", class: `vp:btn vp:btn-sm ${primary ? "vp:btn-primary" : ""}`, onclick, ...attrs }, label);
const field = (label: string, control: m.Children) => m("label.vp:grid.vp:gap-1", m("span.vp:text-sm", label), control);

/** Number waiting for this person, for the top bar (refreshed at most every 30 seconds) */
let waiting = 0;
let countedAt = 0;
const loadInbox = () =>
    api<Inbox>("/api/approvals").then((x) => {
        waiting = x.items.filter((i) => i.canDecide).length + x.dataAccess.length + x.actions.length;
        countedAt = Date.now();
        return x;
    });
export const approvalsWaiting = () => {
    if (Date.now() - countedAt > 30000) {
        countedAt = Date.now();
        loadInbox().then(() => m.redraw()).catch(() => undefined);
    }
    return waiting;
};

const ApprovalList: m.ClosureComponent = () => {
    let inbox: Inbox | null = null;
    let error = "";
    let tab = "decide";
    let timer = 0;
    const filter: Record<string, string> = { agent: "", kind: "", risk: "", age: "" };
    const note: Record<string, string> = {};

    const load = () => loadInbox().then((x) => ((inbox = x), (error = ""))).catch((e) => (error = errorOf(e))).finally(() => m.redraw());
    const passes = (agent: string, kind: string, risk: string, created: string) => {
        const h = (Date.now() - +new Date(created)) / 3600000;
        return (!filter.agent || agent === filter.agent) && (!filter.kind || kind === filter.kind) && (!filter.risk || risk === filter.risk)
            && (!filter.age || (filter.age === "hour" ? h < 1 : filter.age === "day" ? h < 24 : h >= 24));
    };
    const select = (key: string, label: string, options: string[][]) =>
        field(label, m("select", { class: "vp:select vp:select-sm", "data-filter": key, value: filter[key], onchange: (e: Event) => (filter[key] = (e.target as HTMLSelectElement).value) },
            m("option", { value: "" }, "All"), options.map(([v, t]) => m("option", { value: v }, t))));

    // data access and action requests are decided by their own endpoints and rules
    const other = (key: string, kind: string, title: string, who: string, why: string, created: string, base: string) => {
        const decide = (verb: string) =>
            api(`${base}/${verb}`, "POST", { note: note[key] || null }).then(load).catch((e) => ((error = errorOf(e)), m.redraw()));
        return m("li", { key, "data-other": kind, class: "vp:rounded-box vp:border vp:border-base-300 vp:p-3 vp:grid vp:gap-2" },
            m("div.vp:flex.vp:flex-wrap.vp:gap-2.vp:items-center", m("b", title), badge(KINDS[kind])),
            m("small", `${who} · ${asked(created)}`),
            m("p.vp:text-sm.vp:whitespace-pre-wrap", why),
            m("div.vp:flex.vp:flex-wrap.vp:gap-2",
                m("input", { class: "vp:input vp:input-sm", "aria-label": `Comment for ${title}`, placeholder: "Comment", value: note[key] || "", oninput: (e: Event) => (note[key] = (e.target as HTMLInputElement).value) }),
                button("Approve", () => decide("approve"), { "data-approve": true }, true),
                button("Reject", () => decide("reject"), { "data-reject": true })));
    };

    return {
        oninit: () => {
            load();
            timer = window.setInterval(load, 15000);
        },
        onremove: () => clearInterval(timer),
        view: () => {
            if (!inbox) return m("p", { role: "status" }, error || "Loading…");
            const items = inbox.items.filter((i) =>
                (tab === "decide" ? i.canDecide : tab === "agents" ? i.myAgent : i.status !== "pending") && passes(i.agent, i.kind, i.risk, i.createdAt));
            // data access and action requests carry no risk rating, so a risk filter leaves them out
            const data = tab === "decide" ? inbox.dataAccess.filter((d) => passes(d.requester.name, "data_access", "", d.created)) : [];
            const actions = tab === "decide" ? inbox.actions.filter((a) => passes(a.requestedBy || "", "action", "", a.requestedAt)) : [];
            const agents = [...new Set([...inbox.items.map((i) => i.agent), ...inbox.dataAccess.map((d) => d.requester.name), ...inbox.actions.map((a) => a.requestedBy || "")])].filter(Boolean).sort();
            return [
                m("div.vp:flex.vp:flex-wrap.vp:gap-2",
                    [["decide", "To decide"], ["agents", "My agents"], ["decided", "Decided"]].map(([k, label]) =>
                        button(label, () => (tab = k), { "aria-pressed": String(tab === k) }, tab === k))),
                m("div.vp:flex.vp:flex-wrap.vp:gap-3",
                    select("agent", "Agent", agents.map((a) => [a, a])),
                    select("kind", "Kind", Object.entries(KINDS)),
                    select("risk", "Risk", Object.entries(RISKS)),
                    select("age", "Age", [["hour", "Under 1 hour"], ["day", "Under 1 day"], ["older", "Older"]])),
                mcpPending.count > 0 &&
                    m("p", m(m.route.Link, { href: "/approvals/sharing", class: "vp:link", "data-mcp-sharing-link": true },
                        `Sharing asked for by outside AI clients: ${mcpPending.count} waiting`)),
                [error, ...inbox.warnings].filter(Boolean).map((w) => m("p.vp:text-error", { role: "alert" }, w)),
                !items.length && !data.length && !actions.length && m("p.vp:opacity-70", "Nothing here."),
                m("ul.vp:grid.vp:gap-2",
                    items.map((i) =>
                        m("li", { key: `a${i.id}`, "data-request": i.id, class: "vp:rounded-box vp:border vp:border-base-300 vp:p-3 vp:grid vp:gap-1" },
                            m("div.vp:flex.vp:flex-wrap.vp:gap-2.vp:items-center",
                                m(m.route.Link, { href: `/approvals/${i.id}`, class: "vp:link vp:font-semibold" }, i.title),
                                badge(KINDS[i.kind]), riskBadge(i.risk), i.viewOnly && badge("View only")),
                            m("small", `${i.agent} · ${asked(i.createdAt)} · ${i.status === "pending" ? expires(i.expiresAt) : STATUS[i.status]}${i.used ? " · used" : ""}`))),
                    data.map((d) => other(`d${d.id}`, "data_access", `Read access to ${d.product.name} (${d.days} days)`, d.requester.name, d.justification, d.created, `/access/data/requests/${d.id}`)),
                    actions.map((a) =>
                        other(`x${a._key}`, "action", `${a.actionName} · ${a.entityName} ${a.keyValue}`, a.requestedBy || "",
                            [a.reason, ...Object.entries(a.changes).map(([k, v]) => `${k}: ${v ?? "(empty)"}`)].filter(Boolean).join("\n"),
                            a.requestedAt, `/products/${a.productId}/ontology/action-runs/${a._key}`))),
            ];
        },
    };
};

const ApprovalDetail: m.ClosureComponent<{ id: string }> = ({ attrs: { id } }) => {
    let d: Detail | null = null;
    let error = "";
    let comment = "";
    let message = "";
    let note = "";
    let delegateTo = "";
    let delegates: { id: number; name: string }[] = [];
    let acknowledged = false;
    let busy = false;
    let timer = 0;
    const url = `/api/approvals/${id}`;

    const load = () =>
        api<Detail>(url)
            .then((x) => {
                const first = !d;
                d = x;
                if (first && x.canDecide) api<typeof delegates>(`${url}/delegates`).then((p) => ((delegates = p), m.redraw())).catch(() => undefined);
            })
            .catch((e) => (d ? undefined : (error = errorOf(e))))
            .finally(() => m.redraw());
    const act = (path: string, body: unknown, done?: () => void) => {
        busy = true;
        error = "";
        api(`${url}/${path}`, "POST", body)
            .then(() => done?.())
            .catch((e) => (error = errorOf(e)))
            .finally(() => ((busy = false), (countedAt = 0), load()));
    };
    const openEvidence = (index: number) => {
        const tab = window.open("", "_blank"); // opened now, so the browser doesn't block it after the request
        api<{ url: string }>(`${url}/evidence/${index}/open`, "POST", {})
            .then((r) => {
                if (tab) {
                    tab.opener = null;
                    tab.location.href = r.url;
                }
                load();
            })
            .catch((e) => {
                tab?.close();
                error = errorOf(e);
                m.redraw();
            });
    };
    const area = (label: string, value: string, set: (v: string) => void, attr: string) =>
        field(label, m("textarea", { class: "vp:textarea vp:w-full", rows: 2, maxlength: 2000, [attr]: true, value, oninput: (e: Event) => set((e.target as HTMLTextAreaElement).value) }));

    return {
        oninit: () => {
            load();
            timer = window.setInterval(load, 4000);
        },
        onremove: () => clearInterval(timer),
        view: () => {
            const back = m(m.route.Link, { href: "/approvals", class: "vp:link" }, "← Approvals");
            if (!d) return [back, m("p", { role: "status" }, error || "Loading…")];
            const high = d.risk === "high";
            const unopenable = d.evidence.filter((e) => !e.canOpen).length;
            const blocked = high && (!comment.trim() || d.evidence.some((e) => e.canOpen && !e.opened) || (unopenable > 0 && !acknowledged));
            return [
                back,
                m("h1.vp:text-xl.vp:font-semibold", d.title),
                m("div.vp:flex.vp:flex-wrap.vp:gap-2.vp:items-center",
                    badge(STATUS[d.status], "", { "data-status": d.status }),
                    d.used && badge("used", "", { "data-used": true }),
                    badge(KINDS[d.kind]), riskBadge(d.risk), d.viewOnly && badge("View only")),
                m("p.vp:text-sm", `${d.agent} · ${asked(d.createdAt)} · ${d.status === "pending" ? expires(d.expiresAt) + " · " : ""}deadline ${when(d.expiresAt)}`),
                d.delegate && m("p.vp:text-sm", `Delegated to ${d.delegate}`),
                d.decidedBy && m("p", { "data-decision": true }, `${STATUS[d.status]} by ${d.decidedBy}, ${when(d.decidedAt)}${d.comment ? `: “${d.comment}”` : ""}`),
                d.status === "approved" && !d.used && +new Date(d.expiresAt) <= Date.now() && m("p.vp:text-error", "The deadline passed: this approval can no longer be used."),
                m("h2.vp:font-semibold", "Why"),
                m("p.vp:whitespace-pre-wrap", d.why),
                m("h2.vp:font-semibold", "Exact action"),
                m("pre", { class: "vp:whitespace-pre-wrap vp:break-words vp:rounded-box vp:bg-base-200 vp:p-3", "data-action": true }, d.action),
                m("h2.vp:font-semibold", "Evidence"),
                !d.evidence.length && m("p.vp:opacity-70", "No evidence attached."),
                m("ul.vp:grid.vp:gap-2", d.evidence.map((e) =>
                    m("li.vp:flex.vp:flex-wrap.vp:gap-2.vp:items-center", { "data-evidence": e.index },
                        m("span", e.label), e.name && m("small.vp:opacity-70", e.name),
                        e.canOpen
                            ? button("Open", () => openEvidence(e.index), { "aria-label": `Open ${e.label}` })
                            : m("span.vp:text-error", "You can't open this"),
                        e.opened && m("small", "opened")))),
                error && m("p.vp:text-error", { role: "alert" }, error),
                d.canDecide && m("section.vp:grid.vp:gap-2", { "aria-label": "Decide" },
                    area(high ? "Comment (required)" : "Comment (required to reject)", comment, (v) => (comment = v), "data-comment"),
                    high && unopenable > 0 && m("label.vp:flex.vp:gap-2.vp:items-start",
                        m("input", { type: "checkbox", class: "vp:checkbox vp:checkbox-sm", "data-ack": true, checked: acknowledged, onchange: (e: Event) => (acknowledged = (e.target as HTMLInputElement).checked) }),
                        m("span", `Warning: there is evidence I can't open (${unopenable}). I am deciding without it.`)),
                    blocked && m("small", "To approve: open each evidence item, tick the warning if shown, and write a comment."),
                    m("div.vp:flex.vp:flex-wrap.vp:gap-2",
                        button("Approve", () => act("approve", { comment, acknowledgeUnopened: acknowledged }), { "data-approve": true, disabled: busy || blocked }, true),
                        button("Reject", () => act("reject", { comment }), { "data-reject": true, disabled: busy })),
                    // hidden when nobody else may decide this request
                    delegates.length > 0 && m("div.vp:flex.vp:flex-wrap.vp:gap-2.vp:items-end",
                        field("Delegate to", m("select", { class: "vp:select vp:select-sm", "data-delegate": true, value: delegateTo, onchange: (e: Event) => (delegateTo = (e.target as HTMLSelectElement).value) },
                            m("option", { value: "" }, "Pick a person"), delegates.map((p) => m("option", { value: String(p.id) }, p.name)))),
                        field("Note", m("input", { class: "vp:input vp:input-sm", "data-note": true, value: note, oninput: (e: Event) => (note = (e.target as HTMLInputElement).value) })),
                        button("Delegate", () => act("delegate", { userId: +delegateTo, note }, () => (note = "")), { "data-delegate-send": true, disabled: busy || !delegateTo }))),
                d.status === "pending" && (d.canDecide || d.mine) && m("div.vp:grid.vp:gap-2",
                    area(d.mine ? "Reply" : "Ask a question (the request stays waiting)", message, (v) => (message = v), "data-message"),
                    m("div", button("Send", () => act("messages", { text: message }, () => (message = "")), { "data-message-send": true, disabled: busy || !message.trim() }))),
                m("h2.vp:font-semibold", "History"),
                m("ol.vp:grid.vp:gap-1", { "data-history": true }, d.history.map((h) =>
                    m("li.vp:text-sm", { "data-event": h.type },
                        m("b", EVENTS[h.type] || h.type), ` · ${h.who ? h.who + " · " : ""}${when(h.at)}`,
                        h.text && m("div.vp:whitespace-pre-wrap.vp:break-words", h.text)))),
            ];
        },
    };
};

export const ApprovalsPage: m.Component = {
    view: () => {
        const id = m.route.param("id");
        return m(PageWrapper, { className: "ApprovalsPage" },
            m("div", { class: "vp:mx-auto vp:w-full vp:max-w-3xl vp:grid vp:gap-3 vp:p-3 vp:content-start" },
                id ? m(ApprovalDetail, { key: id, id } as any) : [m("h1.vp:text-xl.vp:font-semibold", "Approvals"), m(ApprovalList)]));
    },
};
