import { describe, test, expect } from "vitest";
import { answerVisuals } from "@modules/aichats/AddToDashboard";

// a one-figure answer: its KPI tab carries the "vs previous 30 days" computed with the answer
const kpiAnswer = (compare?: any) => ({
    type: "tabs",
    id: "a1",
    title: "Total revenue",
    widget: { sql: "SELECT SUM(revenue) FROM sales", chartType: "kpi", title: "Total revenue" },
    data: [
        { type: "kpis", data: [{ name: "Total revenue", value: "1.2M", ...(compare ? { compare } : {}) }] },
        { type: "sql", data: "SELECT SUM(revenue) FROM sales" },
    ],
});

describe("Add to dashboard: a pinned KPI keeps the answer's comparison", () => {
    test("the KPI widget sent to the dashboard carries the computed comparison", () => {
        const compare = { current: 120, previous: 100, days: 30, betterWhen: "higher", asOf: "2026-12-18" };
        const [visual] = answerVisuals([kpiAnswer(compare)]);
        expect(visual.widget.chartType).toBe("kpi");
        expect(visual.widget.compare).toEqual(compare);
    });

    test("no comparison on the answer, none on the widget", () => {
        const [visual] = answerVisuals([kpiAnswer()]);
        expect(visual.widget.compare).toBeUndefined();
    });

    test("a chart never takes a comparison from a KPI tab", () => {
        const chart = kpiAnswer({ current: 1, previous: 2 });
        chart.widget.chartType = "bar";
        const [visual] = answerVisuals([chart]);
        expect(visual.widget.compare).toBeUndefined();
    });
});
