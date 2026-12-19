import m from "mithril";
import { $U } from "@core/utilities";
import { PageWrapper } from "@elements/PageWrapper";
import { GROUPS, PERIODS, barPercent, costText, periodDays, toCsv, unknownNote, type GroupKey, type PeriodKey, type UsageReport } from "./usageModel";

/**
 * Admin, AI usage: what AI costs, by model, feature, person and agent, for a period. The same permission as AI Models.
 * Every chart has a Table view with the same numbers; a cost that cannot be worked out reads "Unknown", never $0.
 */

const api = <T,>(url: string): Promise<T> => $U.http.query<any>({ url, method: "GET", background: true } as any) as Promise<T>;

const number = (n: number) => n.toLocaleString("en-US");

export const AiUsage: m.ClosureComponent = () => {
    let period: PeriodKey = "30d",
        custom = periodDays("30d"),
        report: UsageReport | null = null,
        error = "",
        loading = true;
    const views: Record<GroupKey, "chart" | "table"> = { model: "chart", feature: "chart", person: "chart", agent: "chart" };

    const range = () => (period == "custom" ? custom : periodDays(period));

    const load = async () => {
        loading = true;
        error = "";
        m.redraw();
        const { from, to } = range();
        try {
            report = await api<UsageReport>(`/aimodels/usage/report?from=${from}&to=${to}`);
        } catch (e: any) {
            report = null;
            error = e?.code == 403 ? "You don't have access to AI usage." : e?.response?.message || "The usage couldn't be loaded. Try again.";
        } finally {
            loading = false;
            m.redraw();
        }
    };

    const download = (group: GroupKey) => {
        if (!report) return;
        const { from, to } = range();
        $U.export.text(toCsv(report, group), `ai-usage-${group}-${from}-${to}`, "csv");
    };

    const totals = () =>
        report &&
        m("dl", { class: "vp:grid vp:grid-cols-2 vp:gap-3 md:vp:grid-cols-4", "data-usage-totals": true },
            m("div", { class: "vp:rounded-box vp:border vp:border-base-content/10 vp:p-3" },
                m("dt", { class: "vp:text-xs vp:opacity-70" }, "Spend"),
                m("dd", { class: "vp:text-xl vp:font-semibold", "data-usage-spend": true }, costText({ cost: report.total.cost, unknownCost: 0 })),
                m("dd", { class: "vp:text-xs", "data-usage-unknown-note": true }, unknownNote(report.total.unknownCost))),
            m("div", { class: "vp:rounded-box vp:border vp:border-base-content/10 vp:p-3" },
                m("dt", { class: "vp:text-xs vp:opacity-70" }, "Tokens"),
                m("dd", { class: "vp:text-xl vp:font-semibold", "data-usage-tokens": true }, number(report.total.tokens))),
            m("div", { class: "vp:rounded-box vp:border vp:border-base-content/10 vp:p-3" },
                m("dt", { class: "vp:text-xs vp:opacity-70" }, "Requests"),
                m("dd", { class: "vp:text-xl vp:font-semibold", "data-usage-requests": true }, number(report.total.requests))),
            m("div", { class: "vp:rounded-box vp:border vp:border-base-content/10 vp:p-3" },
                m("dt", { class: "vp:text-xs vp:opacity-70" }, "Requests with unknown cost"),
                m("dd", { class: "vp:text-xl vp:font-semibold", "data-usage-unknown": true }, number(report.total.unknownCost))));

    const chart = (group: GroupKey) => {
        const lines = report!.breakdowns[group];
        return m("ul", { class: "vp:grid vp:gap-2", "data-usage-chart": group, "aria-label": `${GROUPS.find((g) => g.key == group)!.title}, bar chart. Use the Table button for the numbers.` },
            lines.map((l) =>
                m("li", { key: l.key, class: "vp:grid vp:gap-1" },
                    m("div", { class: "vp:flex vp:justify-between vp:gap-3 vp:text-sm" },
                        m("span", { class: "vp:truncate" }, l.label),
                        m("span", { class: "vp:shrink-0 vp:font-medium", "data-usage-cost": true }, costText(l))),
                    m("div", { class: "vp:h-3 vp:rounded vp:bg-base-content/10", "aria-hidden": "true" },
                        m("div", { class: "vp:h-3 vp:rounded vp:bg-primary", style: { width: `${barPercent(l, lines)}%` } })))));
    };

    const table = (group: GroupKey) => {
        const title = GROUPS.find((g) => g.key == group)!.title;
        return m("div", { class: "vp:overflow-x-auto" },
            m("table", { class: "vp:table vp:table-sm", "data-usage-table": group },
                m("caption", { class: "vp:sr-only" }, `${title}: spend and tokens for the chosen period`),
                m("thead", m("tr",
                    m("th", { scope: "col" }, title.replace("By ", "")),
                    m("th", { scope: "col", class: "vp:text-right" }, "Requests"),
                    m("th", { scope: "col", class: "vp:text-right" }, "Tokens"),
                    m("th", { scope: "col", class: "vp:text-right" }, "Spend"))),
                m("tbody", report!.breakdowns[group].map((l) =>
                    m("tr", { key: l.key },
                        m("th", { scope: "row", class: "vp:font-normal" }, l.label),
                        m("td", { class: "vp:text-right" }, number(l.requests)),
                        m("td", { class: "vp:text-right" }, number(l.tokens)),
                        m("td", { class: "vp:text-right", "data-usage-cost": true }, costText(l))))),
                m("tfoot", m("tr",
                    m("th", { scope: "row" }, "Total"),
                    m("td", { class: "vp:text-right" }, number(report!.total.requests)),
                    m("td", { class: "vp:text-right" }, number(report!.total.tokens)),
                    m("td", { class: "vp:text-right" }, costText(report!.total))))));
    };

    const section = (g: { key: GroupKey; title: string }) =>
        m("section", { class: "vp:grid vp:gap-2 vp:rounded-box vp:border vp:border-base-content/10 vp:p-3", "aria-labelledby": `usage-${g.key}`, "data-usage-group": g.key },
            m("div", { class: "vp:flex vp:flex-wrap vp:items-center vp:gap-2" },
                m("h2", { id: `usage-${g.key}`, class: "vp:text-base vp:font-semibold" }, g.title),
                m("div", { class: "vp:ml-auto vp:flex vp:gap-1", role: "group", "aria-label": `${g.title}: view` },
                    (["chart", "table"] as const).map((v) =>
                        m("button", {
                            type: "button", class: "vp:btn vp:btn-xs vp:min-h-11 vp:min-w-11", "aria-pressed": views[g.key] == v ? "true" : "false", "data-usage-view": v,
                            onclick: () => (views[g.key] = v),
                        }, v == "chart" ? "Chart" : "Table")),
                    m("button", { type: "button", class: "vp:btn vp:btn-xs vp:min-h-11", "data-usage-csv": g.key, onclick: () => download(g.key) }, "Download CSV"))),
            report!.breakdowns[g.key].length == 0
                ? m("p", { class: "vp:text-sm" }, "No AI usage in this period.")
                : views[g.key] == "chart" ? chart(g.key) : table(g.key));

    return {
        oninit: () => void load(),
        view: () =>
            m("div", { class: "vp:mx-auto vp:grid vp:w-full vp:max-w-5xl vp:content-start vp:gap-3 vp:p-3", "data-ai-usage-page": true },
                m("h1", { class: "vp:text-xl vp:font-semibold" }, "AI usage"),
                m("p", { class: "vp:text-sm vp:opacity-80" }, "What AI costs, by model, feature, person and agent. Days are UTC days."),
                m("div", { class: "vp:flex vp:flex-wrap vp:items-end vp:gap-3" },
                    m("label", { class: "vp:grid vp:gap-1 vp:text-sm" },
                        m("span", "Period"),
                        m("select", {
                            class: "vp:select vp:select-sm vp:min-h-11", "data-usage-period": true, value: period,
                            onchange: (e: Event) => { period = (e.target as HTMLSelectElement).value as PeriodKey; if (period != "custom") void load(); },
                        }, PERIODS.map((p) => m("option", { value: p.key, selected: p.key == period }, p.label)))),
                    period == "custom" && [
                        m("label", { class: "vp:grid vp:gap-1 vp:text-sm" }, m("span", "From"),
                            m("input", { type: "date", class: "vp:input vp:input-sm vp:min-h-11", value: custom.from, "data-usage-from": true,
                                onchange: (e: Event) => (custom = { ...custom, from: (e.target as HTMLInputElement).value }) })),
                        m("label", { class: "vp:grid vp:gap-1 vp:text-sm" }, m("span", "To"),
                            m("input", { type: "date", class: "vp:input vp:input-sm vp:min-h-11", value: custom.to, "data-usage-to": true,
                                onchange: (e: Event) => (custom = { ...custom, to: (e.target as HTMLInputElement).value }) })),
                        m("button", { type: "button", class: "vp:btn vp:btn-sm vp:btn-primary vp:min-h-11", "data-usage-apply": true, onclick: () => void load() }, "Apply"),
                    ],
                    report && m("span", { class: "vp:text-sm vp:opacity-70", "data-usage-range": true }, `${report.from.slice(0, 10)} to ${report.to.slice(0, 10)}`)),
                error && m("p", { role: "alert", class: "vp:text-sm vp:text-error", "data-usage-error": true }, error),
                loading && !report && m("p", { class: "vp:text-sm" }, "Loading…"),
                report && [totals(), GROUPS.map(section)]),
    };
};

export const AiUsagePage: m.Component = {
    view: () => m(PageWrapper, { className: "AiUsagePage" }, m(AiUsage)),
};
