import { describe, test, expect } from "vitest";
import { shown, toTyped, fromTyped, cadence } from "@modules/bi/BIBoardDeliveries";

describe("board alerts and subscriptions: helpers", () => {
    test("KPI numbers read as on the card", () => {
        expect(shown(0.75805, "percent")).toBe("75.8%");
        expect(shown(75.8, "percent100")).toBe("75.8%");
        expect(shown(99100000, "currency")).toBe("$99.1M");
        expect(shown(null, "number")).toBe("—");
    });
    test("a percent threshold is typed as 90 and stored as 0.9", () => {
        expect(fromTyped(90, "percent")).toBe(0.9);
        expect(toTyped(0.9, "percent")).toBe(90);
        expect(fromTyped(5000, "number")).toBe(5000);
    });
    test("cadence reads like a schedule", () => {
        expect(cadence({ frequency: "weekly", hour: 8, weekday: 1, day: 1 })).toMatch(/^Monday · 8/);
        expect(cadence({ frequency: "monthly", hour: 9, weekday: 0, day: 15 })).toMatch(/day 15/);
    });
});
