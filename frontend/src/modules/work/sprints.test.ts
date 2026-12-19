import { describe, expect, it } from "vitest";
import { nextSprintName, POINTS, totalsLine } from "./model";

describe("sprint helpers", () => {
    it("offers exactly the agreed point scale", () => {
        expect(POINTS).toEqual([0, 1, 2, 3, 5, 8, 13, 21]);
    });
    it("names the next sprint", () => {
        expect(nextSprintName("Sprint 1")).toBe("Sprint 2");
        expect(nextSprintName("factory-test Sprint 9")).toBe("factory-test Sprint 10");
        expect(nextSprintName("Spring push")).toBe("Spring push (next)");
    });
    it("says totals in one line, with what is not estimated", () => {
        expect(totalsLine({ items: 3, points: 16, donePoints: 8, notEstimated: 1, perAssignee: [] })).toBe("3 items, 16 points, 8 done, 1 not estimated");
        expect(totalsLine({ items: 1, points: 1, donePoints: 0, notEstimated: 0, perAssignee: [] })).toBe("1 item, 1 point, 0 done");
    });
});
