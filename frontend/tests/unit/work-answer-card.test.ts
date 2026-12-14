import m from "mithril";
import { describe, expect, it, vi } from "vitest";

// the card only needs the API's address from the app's settings
vi.mock("@core/utilities", () => ({ $U: {} }));
vi.mock("@core/values", () => ({ $V: { api: { endpoints: { root: "" } } } }));

import { answerCard, cardBody } from "@modules/work/cards";
import { looksLikeWorkQuestion, monthGrid, rankBetween, type Item } from "@modules/work/model";

const item: Item = {
    id: "7", key: "FAC-7", projectId: "1", projectName: "Agent factory", title: "factory-test org chart", type: "Task", status: "InProgress", priority: "High",
    assignee: { id: "20", name: "Relay (AI agent)", kind: "agent" }, labels: [], linkCount: 0, evidenceCount: 0, commentCount: 1,
    updatedAt: "2026-12-13T10:00:00Z", blocked: { reason: "factory-test waiting", at: "2026-12-13T09:00:00Z" },
};

const render = (view: m.Children) => {
    const root = document.createElement("div");
    m.render(root, view);
    return root;
};

describe("work answer card", () => {
    it("renders title, status, priority, the agent's avatar with the AI badge, last update and why it is blocked", () => {
        const card = render(m("ul", answerCard(item))).querySelector('[data-answer-card="FAC-7"]')!;
        expect(card.textContent).toContain("factory-test org chart");
        expect(card.querySelector("[data-status]")?.textContent).toBe("In progress");
        expect(card.querySelector("[data-priority]")?.getAttribute("data-priority")).toBe("High");
        expect(card.querySelector("[data-ai]")?.textContent).toBe("AI agent");
        expect(card.textContent).toContain("Updated");
        expect(card.textContent).toContain("factory-test waiting");
        expect(card.querySelector("[data-progress]")).toBeNull();
    });

    it("shows progress when known, and opens the item when clicked", () => {
        const opened = vi.fn();
        const card = render(m("ul", answerCard({ ...item, progress: { done: 1, total: 2 } }, opened)));
        expect(card.querySelector("[data-progress]")?.textContent).toContain("50%");
        card.querySelector("button")!.click();
        expect(opened).toHaveBeenCalledOnce();
    });

    it("leaves zero counts off a board card", () => {
        const body = render(m("div", cardBody(item)));
        expect(body.querySelector('[data-count-of="comments"]')?.textContent).toContain("1");
        expect(body.querySelector('[data-count-of="links"]')).toBeNull();
    });
});

describe("board helpers", () => {
    it("places a card between its neighbours", () => {
        expect(rankBetween(1, 2)).toBe(1.5);
        expect(rankBetween(undefined, 2)).toBe(1);
        expect(rankBetween(2, undefined)).toBe(3);
        expect(rankBetween(undefined, undefined, 9)).toBe(9);
    });

    it("lays a month out in Monday-first weeks", () => {
        const weeks = monthGrid(2026, 11);
        expect(weeks[0][0]).toBeNull();
        expect(weeks[0][1]).toBe("2026-12-01");
        expect(weeks.every((w) => w.length === 7)).toBe(true);
    });

    it("only sends questions about work to the tracker", () => {
        expect(looksLikeWorkQuestion("what is blocked?")).toBe(true);
        expect(looksLikeWorkQuestion("who is working on the org chart?")).toBe(true);
        expect(looksLikeWorkQuestion("what did Forge finish this week?")).toBe(true);
        expect(looksLikeWorkQuestion("which items need me?")).toBe(true);
        expect(looksLikeWorkQuestion("revenue by region")).toBe(false);
    });
});
