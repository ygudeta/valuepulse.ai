import { describe, expect, it } from "vitest";
import { activeFilters, checkState, stateLink } from "@modules/bi/BIBoardViews";

const board: any = {
    id: "b1",
    pages: [{ id: "p1" }, { id: "p2" }],
    widgets: [{ id: "w1" }, { id: "w2" }],
    filters: [
        { id: "f1", type: "select", label: "Region", options: [{ id: "West", label: "West" }, { id: "East", label: "East" }] },
    ],
};

describe("saved views and links", () => {
    it("keeps what the board still has", () => {
        const r = checkState(board, { page: "p2", filters: { f1: ["West"] }, drill: "w1.abc" });
        expect(r.ignored).toEqual([]);
        expect(r.state).toEqual({ page: "p2", filters: { f1: ["West"] }, drill: "w1.abc" });
    });

    it("drops a removed chart, a gone filter and a stale value, and says so", () => {
        const r = checkState(board, { page: "p9", filters: { f1: ["West", "North"], gone: ["x"] }, drill: "w1.abc;w9.zzz" });
        expect(r.state).toEqual({ filters: { f1: ["West"] }, drill: "w1.abc" });
        expect(r.ignored.length).toBe(4);
        expect(r.ignored.join(" ")).toContain("North");
    });

    it("lists only filters with a value, as copies", () => {
        const payload = { a: [], b: ["x"], c: { min: null, max: null }, d: { min: "2025-01-01", max: null } };
        const out = activeFilters(payload);
        expect(Object.keys(out)).toEqual(["b", "d"]);
        out.b.push("y");
        expect(payload.b).toEqual(["x"]);
    });

    it("builds a link with only page, filters and drill", () => {
        const link = new URL(stateLink({ page: "p1", filters: { f1: ["West"] }, drill: "w1.abc" }));
        expect([...link.searchParams.keys()].sort()).toEqual(["drill", "f", "page"]);
        expect(link.search).not.toMatch(/token|view|user/i);
    });
});
