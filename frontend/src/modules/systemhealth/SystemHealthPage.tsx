import m from "mithril";
import { $U } from "@core/utilities";
import { PageWrapper } from "@elements/PageWrapper";
import { checkedText, groupRows, isInApp, isListRow, relatedLink, stateLabel, summarize, type HealthReport, type HealthRow } from "./healthModel";

/**
 * Admin, System health: which part of the install is failing, why in plain words, and what to do next.
 * The server sends only fixed plain causes (never an error text), and a result is cached for a short time.
 */

const get = (url: string): Promise<HealthReport> => $U.http.query<any>({ url, method: "GET", background: true } as any) as Promise<HealthReport>;
const post = (url: string, body: object): Promise<HealthRow> => $U.http.query<any>({ url, method: "POST", body, background: true } as any) as Promise<HealthRow>;

const STATE_CLASS: Record<string, string> = {
    healthy: "vp:badge vp:badge-success vp:badge-outline",
    failing: "vp:badge vp:badge-error",
    not_set_up: "vp:badge vp:badge-ghost vp:border vp:border-base-content/30",
    not_checked: "vp:badge vp:badge-ghost vp:border vp:border-dashed vp:border-base-content/30",
};

/** A link inside the app goes through the router; an outside one opens in a new tab. */
const link = (href: string, text: string, attrs: Record<string, unknown> = {}) =>
    isInApp(href)
        ? m(m.route.Link, { href, class: "vp:link", ...attrs }, text)
        : m("a", { href, class: "vp:link", target: "_blank", rel: "noopener noreferrer", ...attrs }, text);

export const SystemHealth: m.ClosureComponent = () => {
    let report: HealthReport | null = null,
        error = "",
        loading = true;
    const busy = new Set<string>(),
        rowError: Record<string, string> = {};

    const refused = (e: any) => (e?.code == 403 ? "You don't have access to System health." : e?.response?.message || "System health couldn't be loaded. Try again.");

    const load = async () => {
        loading = true;
        error = "";
        m.redraw();
        try {
            report = await get("/system/health");
        } catch (e: any) {
            report = null;
            error = refused(e);
        } finally {
            loading = false;
            m.redraw();
        }
    };

    const checkNow = async (row: HealthRow) => {
        if (!report || busy.has(row.key)) return;
        // a list that could not be read: read the whole page again, the rows behind it may be back
        if (isListRow(row.key) && row.state == "failing") return load();
        busy.add(row.key);
        delete rowError[row.key];
        m.redraw();
        try {
            const updated = await post("/system/health/check", { key: row.key });
            report.rows = report.rows.map((r) => (r.key == row.key ? updated : r));
        } catch (e: any) {
            rowError[row.key] = e?.response?.message || "The check couldn't be run. Try again.";
        } finally {
            busy.delete(row.key);
            m.redraw();
        }
    };

    /** Checks the rows not checked yet, a few at a time, only when the admin asks. */
    let checkingRest = false;
    const checkRest = async () => {
        if (!report || checkingRest) return;
        checkingRest = true;
        m.redraw();
        const queue = report.rows.filter((r) => r.state == "not_checked");
        const worker = async () => {
            for (let r = queue.shift(); r; r = queue.shift()) await checkNow(r);
        };
        try {
            await Promise.all([worker(), worker(), worker(), worker()]);
        } finally {
            checkingRest = false;
            m.redraw();
        }
    };

    const summary = () => {
        const s = summarize(report!.rows);
        return m("div", { class: "vp:flex vp:flex-wrap vp:items-center vp:gap-2" },
            m("p", { class: "vp:text-sm", "data-health-summary": true, "aria-live": "polite" },
                m("span", { "data-health-count": "failing" }, `${s.failing} failing`), " · ",
                m("span", { "data-health-count": "healthy" }, `${s.healthy} healthy`), " · ",
                m("span", { "data-health-count": "not_set_up" }, `${s.notSetUp} not set up`),
                s.notChecked > 0 && [" · ", m("span", { "data-health-count": "not_checked" }, `${s.notChecked} not checked yet`)]),
            s.notChecked > 0 && m("button", {
                type: "button", class: "vp:btn vp:btn-sm vp:min-h-11", "data-health-check-rest": true,
                "aria-disabled": checkingRest ? "true" : "false", "aria-busy": checkingRest ? "true" : "false",
                onclick: () => { if (!checkingRest) void checkRest(); },
            }, checkingRest ? "Checking the rest…" : `Check the rest (${s.notChecked})`));
    };

    const rowView = (r: HealthRow) =>
        m("tr", { key: r.key, "data-health-row": r.key, "data-health-state": r.state, class: r.state == "failing" ? "vp:bg-error/5" : "" },
            m("th", { scope: "row", class: "vp:font-medium vp:align-top" }, r.name),
            m("td", { class: "vp:align-top" }, m("span", { class: STATE_CLASS[r.state] ?? "vp:badge", "data-health-badge": true }, stateLabel(r.state))),
            m("td", { class: "vp:align-top vp:text-sm vp:whitespace-nowrap", "data-health-checked": true, title: r.checkedAt ?? "" }, checkedText(r.checkedAt)),
            m("td", { class: "vp:align-top vp:text-sm", "data-health-cause": true }, r.cause,
                rowError[r.key] && m("p", { role: "alert", class: "vp:text-error", "data-health-row-error": true }, rowError[r.key])),
            m("td", { class: "vp:align-top vp:text-sm", "data-health-fix": true },
                r.state == "healthy" ? "" : r.fix,
                r.state == "not_set_up" && r.setUpLink && m("span", [" ", link(r.setUpLink, "Set it up", { "data-health-setup": true })])),
            m("td", { class: "vp:align-top" },
                m("button", {
                    type: "button", class: "vp:btn vp:btn-sm vp:min-h-11", "data-health-check-now": r.key,
                    "aria-label": `Check now, ${r.name}`, "aria-disabled": busy.has(r.key) ? "true" : "false", "aria-busy": busy.has(r.key) ? "true" : "false",
                    onclick: () => { if (!busy.has(r.key)) void checkNow(r); },
                }, busy.has(r.key) ? "Checking…" : "Check now")));

    const groupView = (g: { group: string; rows: HealthRow[] }, i: number) =>
        m("section", { class: "vp:grid vp:gap-2 vp:rounded-box vp:border vp:border-base-content/10 vp:p-3", "aria-labelledby": `health-g${i}`, "data-health-group": g.group },
            m("h2", { id: `health-g${i}`, class: "vp:text-base vp:font-semibold" }, g.group),
            m("div", { class: "vp:overflow-x-auto" },
                m("table", { class: "vp:table vp:table-sm", "data-health-table": g.group },
                    m("caption", { class: "vp:sr-only" }, `${g.group}: state, last checked, cause and suggested fix`),
                    m("thead", m("tr",
                        ["Name", "State", "Last checked", "Cause", "Suggested fix", "Check"].map((h) => m("th", { scope: "col" }, h)))),
                    m("tbody", g.rows.map(rowView)))));

    const eventsView = () => {
        const events = report!.events;
        return m("section", { class: "vp:grid vp:gap-2 vp:rounded-box vp:border vp:border-base-content/10 vp:p-3", "aria-labelledby": "health-events", "data-health-events": true },
            m("h2", { id: "health-events", class: "vp:text-base vp:font-semibold" }, "Recent failed jobs and agent events"),
            m("p", { class: "vp:text-sm vp:opacity-70" }, "The last 7 days, newest first."),
            events.length == 0
                ? m("p", { class: "vp:text-sm", "data-health-no-events": true }, "No failed jobs or agent events in the last 7 days.")
                : m("div", { class: "vp:overflow-x-auto" },
                    m("table", { class: "vp:table vp:table-sm" },
                        m("caption", { class: "vp:sr-only" }, "Failed jobs and agent events from the last 7 days"),
                        m("thead", m("tr", ["What", "Kind", "When", "Cause", "Suggested fix", "Related"].map((h) => m("th", { scope: "col" }, h)))),
                        m("tbody", events.map((e) => {
                            const href = relatedLink(e.relatedKey);
                            return m("tr", { key: `${e.kind}:${e.id}`, "data-health-event": e.kind },
                                m("th", { scope: "row", class: "vp:font-medium vp:align-top" }, e.name),
                                m("td", { class: "vp:align-top" }, e.kind == "job" ? "Job" : "Agent event"),
                                m("td", { class: "vp:align-top vp:text-sm vp:whitespace-nowrap", title: e.at }, checkedText(e.at)),
                                m("td", { class: "vp:align-top vp:text-sm", "data-health-event-cause": true }, e.cause),
                                m("td", { class: "vp:align-top vp:text-sm" }, e.fix),
                                m("td", { class: "vp:align-top vp:text-sm" },
                                    href ? link(href, e.relatedName ?? "Open", { "data-health-related": e.relatedKey }) : "–"));
                        })))));
    };

    return {
        oninit: () => void load(),
        view: () =>
            m("div", { class: "vp:mx-auto vp:grid vp:w-full vp:max-w-6xl vp:content-start vp:gap-3 vp:p-3", "data-system-health-page": true },
                m("h1", { class: "vp:text-xl vp:font-semibold" }, "System health"),
                m("p", { class: "vp:text-sm vp:opacity-80" },
                    "Which parts of this install work, which don't and why. Results are kept for a few minutes; Check now re-checks one row. Not set up is not a failure."),
                error && m("p", { role: "alert", class: "vp:text-sm vp:text-error", "data-health-error": true }, error),
                loading && !report && m("p", { class: "vp:text-sm", "data-health-loading": true }, "Checking…"),
                report && [summary(), groupRows(report.rows).map(groupView), eventsView()]),
    };
};

export const SystemHealthPage: m.Component = {
    view: () => m(PageWrapper, { className: "SystemHealthPage" }, m(SystemHealth)),
};
