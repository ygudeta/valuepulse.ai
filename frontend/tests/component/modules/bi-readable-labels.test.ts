import { describe, test, expect } from "vitest";
import { $U } from "@core/utilities";

describe("readable chart labels", () => {
    test("snake_case values read as words", () => {
        expect($U.chart.readable("call_center")).toBe("Call center");
        expect($U.chart.readable("mobile_app")).toBe("Mobile app");
        expect($U.chart.readable("Main_Cabin")).toBe("Main Cabin");
        expect($U.chart.readable("Delta_Premium_Select")).toBe("Delta Premium Select");
    });

    test("codes, single words, dates and numbers are unchanged", () => {
        for (const v of ["ATL-JFK", "Weather", "2024-01-01", "First", "ATL"]) expect($U.chart.readable(v)).toBe(v);
        expect($U.chart.readable("website")).toBe("Website");
        expect($U.chart.readable(42)).toBe(42);
    });

    test("axis and legend labels: words readable, numbers compact", () => {
        expect($U.chart.valueLabel("travel_agent")).toBe("Travel agent");
        expect(String($U.chart.valueLabel(1500))).toMatch(/^1\.5/);
        expect($U.chart.axisCategoryLabel("call_center")).toBe("Call center");
    });

    test("month labels stay on their month", () => {
        const dataset = { source: [["2024-01-01", 1], ["2024-02-01", 2]] };
        expect($U.chart.axisCategoryLabel("2024-01-01", dataset)).toBe("Jan '24");
    });
});
