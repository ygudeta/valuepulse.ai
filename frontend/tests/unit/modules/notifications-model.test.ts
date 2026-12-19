import { describe, expect, test } from "vitest";
import { age, announcement, bellName, countText, FILTERS, safeLink, SWITCHES, withLive, type NotificationItem } from "@modules/notifications/model";

const item = (id: number, type: NotificationItem["type"] = "mention"): NotificationItem => ({
    id, type, sourceKind: "message", sourceId: "1", title: `t${id}`, actorIsAgent: false, createdAt: "2026-12-18T10:00:00Z", read: false, link: "/collab/chat",
});

describe("notification centre words and rules", () => {
    test("the bell number is hidden at zero and capped at 99+", () => {
        expect(countText(0)).toBe("");
        expect(countText(7)).toBe("7");
        expect(countText(99)).toBe("99");
        expect(countText(100)).toBe("99+");
    });

    test("the bell is named with the unread count", () => {
        expect(bellName(3)).toBe("Notifications, 3 unread");
        expect(bellName(0)).toBe("Notifications, 0 unread");
    });

    test("a live item is announced with its type", () => {
        expect(announcement({ type: "mention" })).toBe("1 new notification: Mention");
        expect(announcement({ type: "job_failed" })).toBe("1 new notification: Failed job or check");
    });

    test("ages read as now, minutes, hours and days", () => {
        const now = +new Date("2026-12-18T12:00:00Z");
        expect(age("2026-12-18T11:59:50Z", now)).toBe("now");
        expect(age("2026-12-18T11:55:00Z", now)).toBe("5 min ago");
        expect(age("2026-12-18T09:00:00Z", now)).toBe("3 h ago");
        expect(age("2026-12-16T12:00:00Z", now)).toBe("2 d ago");
    });

    test("a live item goes first, once, and the list stays at the page size", () => {
        const list = [item(2), item(1)];
        expect(withLive(list, item(3), "").map((i) => i.id)).toEqual([3, 2, 1]);
        expect(withLive(list, item(1), "").map((i) => i.id)).toEqual([1, 2]);
        expect(withLive([item(2), item(1)], item(3), "", 2).map((i) => i.id)).toEqual([3, 2]);
    });

    test("a live item that the filter hides is not added", () => {
        expect(withLive([item(1)], item(2, "assigned"), "mention")).toHaveLength(1);
        expect(withLive([item(1)], item(2, "agent_failed"), "agents")).toHaveLength(2);
    });

    test("there are five switches and the two agent types go together", () => {
        expect(SWITCHES).toHaveLength(5);
        expect(SWITCHES.find((s) => s.key === "agents")?.types).toEqual(["agent_finished", "agent_failed"]);
    });

    test("the chips are the ones the spec names", () => {
        expect(FILTERS.map((f) => f.label)).toEqual(["All", "Approvals", "Mentions", "Assigned", "Agents", "Failed jobs"]);
    });

    test("only paths inside the app are followed", () => {
        expect(safeLink("/approvals/5")).toBe("/approvals/5");
        expect(safeLink("https://example.test/x")).toBe("/notifications");
        expect(safeLink("//example.test/x")).toBe("/notifications");
        expect(safeLink("javascript:alert(1)")).toBe("/notifications");
    });
});
