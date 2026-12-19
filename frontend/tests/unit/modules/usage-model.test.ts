import { describe, expect, it } from "vitest";
import { barPercent, costText, parseLimit, periodDays, stateText, toCsv, unknownNote, usd, type UsageReport } from "@modules/aimodels/usageModel";

const line = (label: string, cost: number | null, unknownCost = 0) => ({ key: label, label, requests: 2, tokens: 100, cost, unknownCost });

describe("AI usage model", () => {
    it("shows unknown cost as Unknown, never as $0", () => {
        expect(costText(line("a", null, 2))).toBe("Unknown");
        expect(costText(line("a", 0))).toBe("$0.00");
        expect(costText(line("a", 1.5, 1))).toBe("$1.50 + 1 unknown");
        expect(usd(0.0123)).toBe("$0.0123");
    });

    it("words the unknown-cost note", () => {
        expect(unknownNote(0)).toBe("");
        expect(unknownNote(1)).toBe("plus 1 request with unknown cost");
        expect(unknownNote(3)).toBe("plus 3 requests with unknown cost");
    });

    it("works out the preset periods in UTC days", () => {
        const now = new Date(Date.UTC(2026, 11, 18, 15));
        expect(periodDays("7d", now)).toEqual({ from: "2026-12-12", to: "2026-12-18" });
        expect(periodDays("30d", now)).toEqual({ from: "2026-11-19", to: "2026-12-18" });
        expect(periodDays("month", now)).toEqual({ from: "2026-12-01", to: "2026-12-18" });
        expect(periodDays("lastMonth", now)).toEqual({ from: "2026-11-01", to: "2026-11-30" });
        expect(periodDays("lastMonth", new Date(Date.UTC(2027, 0, 5)))).toEqual({ from: "2026-12-01", to: "2026-12-31" });
    });

    it("draws no bar for an unknown cost", () => {
        const lines = [line("a", 4), line("b", 1), line("c", null, 1)];
        expect(barPercent(lines[0], lines)).toBe(100);
        expect(barPercent(lines[1], lines)).toBe(25);
        expect(barPercent(lines[2], lines)).toBe(0);
    });

    it("writes the CSV of the breakdown on screen, with unknown where the cost is unknown", () => {
        const r: UsageReport = {
            from: "2026-12-01T00:00:00Z", to: "2026-12-18T00:00:00Z", total: line("Total", 2, 1),
            breakdowns: { model: [line("m1", 2), line("=bad,\"x\"", null, 1)], feature: [], person: [], agent: [] },
        };
        const csv = toCsv(r, "model").split("\n");
        expect(csv[0]).toBe("Period,2026-12-01 to 2026-12-18");
        expect(csv[1]).toBe("Model,Requests,Tokens,Cost USD,Requests with unknown cost");
        expect(csv[2]).toBe("m1,2,100,2.0000,0");
        expect(csv[3]).toBe("\"'=bad,\"\"x\"\"\",2,100,unknown,1");
        expect(csv[4]).toBe("Total,2,100,2.0000,1");
    });

    it("parses a limit field: empty is no limit, bad input is a message", () => {
        expect(parseLimit("")).toEqual({ value: null });
        expect(parseLimit(" 12.5 ")).toEqual({ value: 12.5 });
        expect(parseLimit("0")).toEqual({ value: 0 });
        for (const bad of ["-1", "abc", "1e3", "100001", "1,5"]) expect(parseLimit(bad)).toHaveProperty("error");
    });

    it("says the budget state in words, not colour alone", () => {
        expect(stateText("reached")).toBe("Budget reached");
        expect(stateText("warning")).toBe("Warning: 80% used");
        expect(stateText("ok")).toBe("OK");
        expect(stateText("none")).toBe("No limit");
    });
});
