import m from "mithril";
import { describe, test, expect, afterEach, vi } from "vitest";
import { cleanupComponent, flushRedraw, renderComponent } from "../../helpers/render";
import { $U } from "@core/utilities";
import { AgentPage } from "@modules/access/AgentPage";

const settle = async () => {
    for (let i = 0; i < 8; i++) await flushRedraw();
};

const event = (id: number) => ({
    id,
    source: "mention",
    state: "failed",
    requester: { name: "factory-test person" },
    summary: `factory-test request ${id}`,
    step: 1,
    createdAt: "2026-12-13T10:00:00Z",
});

const agent = {
    id: "7",
    name: "factory-test · Runner (AI agent)",
    clientId: "factory-test-client",
    canManage: true,
    agentAccount: true,
    isAgent: true,
    paused: false,
    ratePerHour: 30,
    triggers: { mention: true },
    hasSecret: false,
    counts: { pending: 0, inProgress: 0, done: 0, failed: 2 },
    events: [{ e: event(1) }, { e: event(2) }],
};

describe("Agent page queue", () => {
    let root: HTMLElement | undefined;
    afterEach(() => {
        if (root) {
            m.mount(root, null);
            cleanupComponent(root);
        }
        vi.restoreAllMocks();
    });

    const openPage = async () => {
        vi.spyOn($U.http, "query").mockImplementation(((request: any) => {
            const id = /\/events\/(\d+)$/.exec(String(request.url))?.[1];
            return Promise.resolve(id ? { e: event(Number(id)), chain: [], trail: [] } : agent);
        }) as any);
        root = renderComponent(AgentPage, { id: "7" });
        await settle();
        m.mount(root, { view: () => m(AgentPage, { id: "7" }) });
        await settle();
        return root;
    };
    const click = async (page: HTMLElement, row: number) => {
        page.querySelector<HTMLButtonElement>(`[data-agent-row="${row}"] button`)!.click();
        await settle();
    };

    test("a request opens, another replaces it with focus, and it closes again", async () => {
        const page = await openPage();
        const detail = () => page.querySelector<HTMLElement>("[data-agent-event]");

        await click(page, 1);
        expect(detail()?.getAttribute("aria-label")).toBe("Event 1");
        expect(document.activeElement).toBe(detail());
        // the page is not left busy
        expect(page.querySelector<HTMLInputElement>("[data-agent-switch]")!.disabled).toBe(false);

        await click(page, 2);
        expect(detail()?.getAttribute("aria-label")).toBe("Event 2");
        expect(document.activeElement).toBe(detail());

        await click(page, 2);
        expect(detail()).toBeNull();
    });
});
