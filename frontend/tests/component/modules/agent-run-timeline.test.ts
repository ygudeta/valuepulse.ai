import m from "mithril";
import { describe, test, expect, afterEach, vi } from "vitest";
import { cleanupComponent, flushRedraw, renderComponent } from "../../helpers/render";
import { $U } from "@core/utilities";
import { AgentPage } from "@modules/access/AgentPage";

const settle = async () => {
    for (let i = 0; i < 8; i++) await flushRedraw();
};

const event = {
    id: 1,
    source: "schedule",
    state: "done",
    requester: { name: "factory-test person" },
    summary: "factory-test run",
    step: 1,
    createdAt: "2026-12-13T10:00:00Z",
};
const agent = {
    id: "7",
    name: "factory-test · Runner (AI agent)",
    clientId: "factory-test-client",
    canManage: true,
    agentAccount: true,
    isAgent: true,
    paused: false,
    ratePerHour: 30,
    triggers: {},
    hasSecret: false,
    counts: { pending: 0, inProgress: 0, done: 1, failed: 0 },
    events: [{ e: event }],
};
const at = "2026-12-13T10:00:00Z";
const steps = {
    keepDays: 30,
    steps: [
        { id: 1, sequence: 1, kind: "claimed", outcome: "ok", at },
        { id: 2, sequence: 2, kind: "call", tool: "get_rows", outcome: "ok", durationMs: 12, rows: 3, at, target: { kind: "document", id: "d1", label: "Plan", link: "/workiq/file/d1" } },
        { id: 3, sequence: 3, kind: "call", tool: "ask", outcome: "refused", errorCode: "not_allowed", durationMs: 4, at },
        { id: 4, sequence: 4, kind: "approval", outcome: "ok", at, approval: { status: "approved", decidedBy: "Pat" } },
        { id: 5, sequence: 5, kind: "reply", outcome: "ok", at },
    ],
};

describe("Agent run timeline", () => {
    let root: HTMLElement | undefined;
    afterEach(() => {
        if (root) {
            m.mount(root, null);
            cleanupComponent(root);
        }
        vi.restoreAllMocks();
    });

    const open = async () => {
        vi.spyOn($U.http, "query").mockImplementation(((request: any) => {
            const url = String(request.url);
            if (/\/steps$/.test(url)) return Promise.resolve(steps);
            if (/\/events\/\d+$/.test(url)) return Promise.resolve({ e: event, chain: [], trail: [] });
            return Promise.resolve(agent);
        }) as any);
        root = renderComponent(AgentPage, { id: "7" });
        await settle();
        m.mount(root, { view: () => m(AgentPage, { id: "7" }) });
        await settle();
        root.querySelector<HTMLButtonElement>(`[data-agent-row="1"] button`)!.click();
        await settle();
        return root;
    };

    test("lists the steps in order, says Not recorded for missing cost and tokens, and links only what the server linked", async () => {
        const page = await open();
        const items = [...page.querySelectorAll<HTMLElement>("[data-timeline-list] > li")];
        expect(items.map((li) => li.dataset.step)).toEqual(["1", "2", "3", "4", "5"]);
        expect(page.querySelector("[data-agent-timeline]")!.textContent).toContain("Steps are kept for 30 days");
        expect(items[1].querySelector("[data-step-cost]")!.textContent).toBe("Not recorded");
        expect(items[1].querySelector("[data-step-tokens]")!.textContent).toBe("Not recorded");
        expect(items[1].querySelector("a")?.getAttribute("href")).toBe("/workiq/file/d1");
        expect(items[2].querySelector("a")).toBeNull();
        expect(items[2].querySelector("[data-step-reason]")!.textContent).toBe("not_allowed");
        expect(items[3].textContent).toContain("approved by Pat");
    });

    test("the failed-steps filter keeps the refused step and announces the count", async () => {
        const page = await open();
        const box = page.querySelector<HTMLInputElement>("[data-failed-only]")!;
        box.checked = true;
        box.dispatchEvent(new Event("change"));
        await settle();
        expect([...page.querySelectorAll<HTMLElement>("[data-timeline-list] > li")].map((li) => li.dataset.step)).toEqual(["3"]);
        const live = page.querySelector("[data-timeline-count]")!;
        expect(live.textContent).toBe("1 of 5 steps shown");
        expect(live.getAttribute("role")).toBe("status");
    });

    test("the list has a name, one tab stop, and arrow keys move between steps", async () => {
        const page = await open();
        const list = page.querySelector<HTMLElement>("[data-timeline-list]")!;
        expect(list.getAttribute("aria-label")).toBe("Run timeline");
        const items = () => [...list.querySelectorAll<HTMLElement>(":scope > li")];
        expect(items().filter((li) => li.tabIndex == 0)).toHaveLength(1);
        expect(items()[2].getAttribute("aria-label")).toContain("Refused");
        items()[0].focus();
        items()[0].dispatchEvent(new KeyboardEvent("keydown", { key: "ArrowDown", bubbles: true }));
        await settle();
        expect(document.activeElement).toBe(items()[1]);
    });
});
