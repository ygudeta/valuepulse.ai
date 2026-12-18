import { describe, expect, it } from "vitest";
import { $U } from "@core/utilities";

const M = "−";

describe("$U.number.kpi: one number look for answers, tiles, dashboards and charts", () => {
    it("separates thousands under 10,000 and trims zeros", () => {
        expect($U.number.kpi(18402 - 10000)).toBe("8,402");
        expect($U.number.kpi(249.0)).toBe("249");
        expect($U.number.kpi("249.00")).toBe("249");
        expect($U.number.kpi(1234.5)).toBe("1,234.5");
        expect($U.number.kpi(1234.567)).toBe("1,234.57");
    });
    it("compacts from 10,000 with one decimal at most", () => {
        expect($U.number.kpi(12400)).toBe("12.4K");
        expect($U.number.kpi(18402)).toBe("18.4K");
        expect($U.number.kpi(1240000)).toBe("1.2M");
        expect($U.number.kpi(3000000000)).toBe("3B");
        expect($U.number.kpi(2e12)).toBe("2T");
        expect($U.number.kpi(999950)).toBe("1M");
    });
    it("shows percent with one decimal under 100", () => {
        expect($U.number.kpi(0.047, "percent")).toBe("4.7%");
        expect($U.number.kpi(8.2, "percent100")).toBe("8.2%");
        expect($U.number.kpi(250, "percent100")).toBe("250%");
    });
    it("puts the currency symbol first, no space", () => {
        expect($U.number.kpi(1240000, "currency")).toBe("$1.2M");
        expect($U.number.kpi(-1240000, "currency")).toBe(`${M}$1.2M`);
    });
    it("uses a true minus and an em dash for a missing value", () => {
        expect($U.number.kpi(-4)).toBe(`${M}4`);
        expect($U.number.kpi(null)).toBe("—");
        expect($U.number.kpi(undefined)).toBe("—");
        expect($U.number.kpi("")).toBe("—");
        expect($U.number.kpi(NaN)).toBe("—");
    });
    it("keeps text that is not a number", () => {
        expect($U.number.kpi("Premium")).toBe("Premium");
    });
    it("keeps a decimals override the user set in the widget editor", () => {
        expect($U.number.kpi(1234.5678, "exact|3")).toBe("1,234.568");
        expect($U.number.kpi(0.12345, "percent|2")).toBe("12.35%");
    });
    it("gives the same text for the same number on every surface", () => {
        // the chat tile, AutoChart tile, dashboard widget and chart axes all call this one helper
        for (const v of [1240000, 0.047, 18402])
            expect($U.number.kpi(v, "currency")).toBe($U.number.kpi(String(v), "currency"));
    });
    it("builds one screen-reader sentence", () => {
        expect($U.number.kpiSentence("Net revenue", "$1.2M", "up")).toBe("Net revenue $1.2M, up");
        expect($U.number.kpiSentence("Orders", "249")).toBe("Orders 249");
    });
});
