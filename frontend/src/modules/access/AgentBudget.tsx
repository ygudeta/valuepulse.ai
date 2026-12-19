import m from "mithril";
import { $U } from "@core/utilities";
import { parseLimit, stateText, usd } from "@modules/aimodels/usageModel";

/**
 * Agent page, Budget: a daily and a monthly limit in USD (empty = no limit), what has been spent, the state in words, and
 * "Ask for more budget", which sends a Spend request to the approvals inbox. At 100 % the agent's new events wait.
 */

type Period = { limit: number | null; spent: number; unknownCost: number; state: "none" | "ok" | "warning" | "reached" };
type Budget = {
    daily: Period;
    monthly: Period;
    state: "none" | "ok" | "warning" | "reached";
    heldEvents: number;
    fromProfile: boolean;
    canEdit: boolean;
    canRequest: boolean;
    pendingRequestId?: number | null;
};

const api = <T,>(url: string, method = "GET", body?: unknown): Promise<T> =>
    $U.http.query<any>({ url, method, ...(body !== undefined ? { body } : {}), background: true } as any) as Promise<T>;

const limitText = (p: Period) => (p.limit == null ? "no limit" : usd(p.limit));

export const AgentBudget: m.ClosureComponent<{ agentId: string }> = (vnode) => {
    let budget: Budget | null = null,
        daily = "",
        monthly = "",
        error = "",
        notice = "",
        busy = false,
        asking = false,
        askPeriod: "daily" | "monthly" = "daily",
        askAmount = "",
        askReason = "",
        askError = "",
        id = vnode.attrs.agentId;

    const fill = (b: Budget) => {
        budget = b;
        daily = b.daily.limit == null ? "" : String(b.daily.limit);
        monthly = b.monthly.limit == null ? "" : String(b.monthly.limit);
    };
    const load = async () => {
        try {
            fill(await api<Budget>(`/access/agents/${id}/budget`));
            error = "";
        } catch (e: any) {
            budget = null;
            error = e?.code == 403 ? "" : e?.response?.message || "The budget couldn't be loaded.";
        }
        m.redraw();
    };

    const save = async (e: Event) => {
        e.preventDefault();
        notice = "";
        const d = parseLimit(daily),
            mo = parseLimit(monthly);
        if ("error" in d || "error" in mo) {
            error = ("error" in d ? d.error : "") || ("error" in mo ? mo.error : "");
            return;
        }
        busy = true;
        error = "";
        try {
            fill(await api<Budget>(`/access/agents/${id}/budget`, "PUT", { dailyUsd: d.value, monthlyUsd: mo.value }));
            notice = "Budget saved.";
        } catch (err: any) {
            error = err?.response?.message || "The budget couldn't be saved.";
        } finally {
            busy = false;
            m.redraw();
        }
    };

    const ask = async (e: Event) => {
        e.preventDefault();
        askError = "";
        const amount = parseLimit(askAmount);
        if ("error" in amount || amount.value == null || amount.value <= 0) return void (askError = "Enter an amount above 0 USD.");
        if (!askReason.trim()) return void (askError = "Say why more budget is needed.");
        busy = true;
        try {
            await api(`/access/agents/${id}/budget/request`, "POST", { period: askPeriod, amount: amount.value, reason: askReason.trim() });
            asking = false;
            askAmount = askReason = "";
            notice = "Request sent. An approver will see it in the approvals inbox.";
            await load();
        } catch (err: any) {
            askError = err?.response?.message || "The request couldn't be sent.";
        } finally {
            busy = false;
            m.redraw();
        }
    };

    const row = (label: string, p: Period) =>
        m("div", { "data-budget-period": label.toLowerCase() },
            m("dt", label),
            m("dd", { "data-budget-spent": label.toLowerCase() }, `${usd(p.spent)} of ${limitText(p)} · `, m("b", { "data-budget-state": p.state }, stateText(p.state))),
            p.unknownCost > 0 &&
                m("dd", { class: "vp:text-xs", "data-budget-unknown": label.toLowerCase() },
                    `${p.unknownCost} request${p.unknownCost == 1 ? "" : "s"} with unknown cost (not counted towards the limit)`));

    const field = (label: string, value: string, set: (v: string) => void, name: string, readOnly: boolean) =>
        m("label", { class: "vp:grid vp:gap-1 vp:text-sm" },
            m("span", label),
            m("input", {
                type: "text", inputmode: "decimal", class: "vp:input vp:input-sm vp:min-h-11", name, value, disabled: readOnly || busy, placeholder: "No limit",
                "data-budget-input": name, "aria-describedby": "budget-help", oninput: (e: Event) => set((e.target as HTMLInputElement).value),
            }));

    return {
        oninit: () => void load(),
        onupdate: (v) => {
            if (v.attrs.agentId != id) {
                id = v.attrs.agentId;
                budget = null;
                void load();
            }
        },
        view: () => {
            if (!budget) return error ? m("p", { role: "alert", "data-budget-error": true }, error) : null;
            const b = budget;
            return m("section", { "data-agent-budget-panel": true, "aria-labelledby": "agent-budget-title" },
                m("h4", { id: "agent-budget-title" }, "Budget"),
                m("p", { "data-budget-overall": b.state, role: b.state == "reached" ? "status" : undefined },
                    b.state == "reached"
                        ? `Budget reached. New events wait${b.heldEvents ? ` (${b.heldEvents} waiting)` : ""} until the budget is raised or the period resets.`
                        : b.state == "warning" ? "80% of a limit is used." : b.state == "ok" ? "Within budget." : "No limit is set."),
                m("dl", row("Today", b.daily), row("This month", b.monthly)),
                b.fromProfile && m("p", { class: "vp:text-xs" }, "The daily limit comes from this agent's older setting. Saving here replaces it."),
                m("form", { novalidate: true, onsubmit: save, "data-budget-form": true },
                    field("Daily limit (USD)", daily, (v) => (daily = v), "daily", !b.canEdit),
                    field("Monthly limit (USD)", monthly, (v) => (monthly = v), "monthly", !b.canEdit),
                    m("p", { id: "budget-help", class: "vp:text-xs" }, "Leave a field empty for no limit. Days and months are UTC."),
                    b.canEdit
                        ? m("button", { type: "submit", class: "vp:btn vp:btn-sm vp:btn-primary vp:min-h-11", disabled: busy, "data-budget-save": true }, "Save budget")
                        : m("p", { class: "vp:text-xs", "data-budget-readonly": true }, "Only people who manage agents, or this agent's manager, can change the budget.")),
                error && m("p", { role: "alert", "data-budget-error": true }, error),
                notice && m("p", { role: "status", "data-budget-notice": true }, notice),
                b.pendingRequestId
                    ? m("p", { "data-budget-pending": true },
                        "A Spend request for this agent is waiting for a decision. ",
                        m(m.route.Link, { href: `/approvals/${b.pendingRequestId}` }, "Open the request"))
                    : b.canRequest &&
                      (asking
                          ? m("form", { novalidate: true, onsubmit: ask, "data-budget-ask-form": true },
                              m("label", { class: "vp:grid vp:gap-1 vp:text-sm" }, m("span", "Raise the"),
                                  m("select", { class: "vp:select vp:select-sm vp:min-h-11", "data-budget-ask-period": true, value: askPeriod,
                                      onchange: (e: Event) => (askPeriod = (e.target as HTMLSelectElement).value as "daily" | "monthly") },
                                      m("option", { value: "daily" }, "daily limit"), m("option", { value: "monthly" }, "monthly limit"))),
                              m("label", { class: "vp:grid vp:gap-1 vp:text-sm" }, m("span", "By (USD)"),
                                  m("input", { type: "text", inputmode: "decimal", class: "vp:input vp:input-sm vp:min-h-11", value: askAmount, "data-budget-ask-amount": true,
                                      oninput: (e: Event) => (askAmount = (e.target as HTMLInputElement).value) })),
                              m("label", { class: "vp:grid vp:gap-1 vp:text-sm" }, m("span", "Why is it needed?"),
                                  m("textarea", { class: "vp:textarea vp:textarea-sm", rows: 3, maxlength: 2000, value: askReason, "data-budget-ask-reason": true,
                                      oninput: (e: Event) => (askReason = (e.target as HTMLTextAreaElement).value) })),
                              askError && m("p", { role: "alert", "data-budget-ask-error": true }, askError),
                              m("div", { class: "vp:flex vp:gap-2" },
                                  m("button", { type: "submit", class: "vp:btn vp:btn-sm vp:btn-primary vp:min-h-11", disabled: busy, "data-budget-ask-send": true }, "Send request"),
                                  m("button", { type: "button", class: "vp:btn vp:btn-sm vp:btn-ghost vp:min-h-11", onclick: () => ((asking = false), (askError = "")) }, "Cancel")))
                          : m("button", { type: "button", class: "vp:btn vp:btn-sm vp:min-h-11", "data-budget-ask": true, onclick: () => (asking = true) }, "Ask for more budget")));
        },
    };
};
