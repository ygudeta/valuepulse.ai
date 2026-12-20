import { describe, expect, it } from "vitest";
import { checkedText, groupRows, isInApp, isListRow, relatedLink, stateLabel, summarize, type HealthRow } from "@modules/systemhealth/healthModel";

const row = (key: string, state: HealthRow["state"], group = "Platform"): HealthRow => ({
    key, group, name: key, state, checkedAt: null, cause: "", causeCode: "", fix: "", setUpLink: null,
});

describe("System health model", () => {
    it("names every state in words", () => {
        expect(stateLabel("healthy")).toBe("Healthy");
        expect(stateLabel("failing")).toBe("Failing");
        expect(stateLabel("not_set_up")).toBe("Not set up");
        expect(stateLabel("not_checked")).toBe("Unknown");
    });

    it("never counts Not set up as Failing", () => {
        const s = summarize([row("a", "healthy"), row("b", "failing"), row("c", "not_set_up"), row("d", "not_set_up")]);
        expect(s).toEqual({ healthy: 1, failing: 1, notSetUp: 2 });
    });

    it("groups rows in the order sent", () => {
        const g = groupRows([row("a", "healthy", "Platform"), row("b", "healthy", "Data connections"), row("c", "failing", "Platform")]);
        expect(g.map((x) => [x.group, x.rows.length])).toEqual([["Platform", 2], ["Data connections", 1]]);
    });

    it("words the last checked time", () => {
        const now = Date.parse("2026-12-19T10:00:00Z");
        expect(checkedText(null, now)).toBe("Never");
        expect(checkedText("2026-12-19T09:59:58Z", now)).toBe("just now");
        expect(checkedText("2026-12-19T09:57:00", now)).toBe("3 minutes ago");
        expect(checkedText("2026-12-19T07:00:00Z", now)).toBe("3 hours ago");
        expect(checkedText("2026-12-01T07:00:00Z", now)).toBe("2026-12-01");
    });

    it("sends in-app links through the router and keeps outside links outside", () => {
        expect(isInApp("/connections")).toBe(true);
        expect(isInApp("https://example.org/guide")).toBe(false);
        expect(isInApp("//evil.example")).toBe(false);
        expect(isInApp(null)).toBe(false);
    });

    it("links a failed event to the connection or engine behind it", () => {
        expect(relatedLink("connection:42")).toBe("/connections/42");
        expect(relatedLink("engine:trino1")).toBe("/connections");
        expect(relatedLink(null)).toBeNull();
        expect(relatedLink("database")).toBeNull();
    });

    it("counts every one of 150 rows as Healthy, Failing or Not set up", () => {
        const states: HealthRow["state"][] = ["healthy", "failing", "not_set_up"];
        const rows = Array.from({ length: 150 }, (_, i) => row(`connection:${i}`, states[i % 3], "Data connections"));
        expect(summarize(rows)).toEqual({ healthy: 50, failing: 50, notSetUp: 50 });
        expect(groupRows(rows)[0].rows).toHaveLength(150);
    });

    it("knows the rows that stand for a whole list", () => {
        expect(isListRow("engines")).toBe(true);
        expect(isListRow("connections")).toBe(true);
        expect(isListRow("engine:e1")).toBe(false);
    });
});
