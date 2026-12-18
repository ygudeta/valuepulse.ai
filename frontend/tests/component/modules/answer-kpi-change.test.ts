import { describe, expect, it } from "vitest";
import m from "mithril";
import { KpiCompare, kpiChangeWords } from "@elements/KpiStates";

const recent = { current: 110, previous: 100, days: 30, betterWhen: "lower", asOf: "2025-03-01" };

describe("the change line shared by answer and dashboard KPI cards", () => {
    it("prints an arrow and a signed value as well as the good/bad tone", () => {
        const root = document.createElement("div");
        m.render(root, KpiCompare(recent));
        const line = root.querySelector("[data-kpi-compare]")!;
        expect(line.getAttribute("data-kpi-compare")).toBe("bad");
        expect(line.textContent).toContain("▲");
        expect(line.textContent).toContain("10.0%");
        expect(kpiChangeWords(recent)).toContain("10.0%");
    });
    it("says nothing when there is nothing to compare", () => {
        expect(KpiCompare(undefined)).toBeNull();
        expect(kpiChangeWords(undefined)).toBe("");
    });
});
