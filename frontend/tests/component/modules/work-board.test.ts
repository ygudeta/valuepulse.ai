import m from "mithril";
import { describe, test, expect, afterEach, vi } from "vitest";
import { cleanupComponent, flushRedraw, renderComponent } from "../../helpers/render";
import { $U } from "@core/utilities";
import { WorkPage } from "@modules/work/WorkPage";

vi.mock("@elements/PageWrapper", () => ({ PageWrapper: { view: (v: any) => m("main", v.children) } }));

const atlas = { id: "20", name: "Atlas (AI agent)", kind: "agent" };
const item = (over: any) => ({
    id: "1", key: "AIF-1", projectId: "7", projectName: "AI factory", title: "factory-test item", type: "Task", status: "Backlog", priority: "High",
    assignee: atlas, labels: [], dueDate: null, linkCount: 0, evidenceCount: 0, commentCount: 0, rank: 1, ...over,
});

describe("Work board", () => {
    let root: HTMLElement | undefined;
    afterEach(() => {
        root && (m.mount(root, null), cleanupComponent(root));
        vi.restoreAllMocks();
    });
    const open = async (canWrite: boolean) => {
        vi.spyOn($U.http, "query").mockImplementation(((request: any) => {
            const url = String(request.url);
            if (url.startsWith("/work-tracker/projects")) return Promise.resolve({ projects: [{ id: "7", name: "AI factory", key: "AIF" }], canWrite, canAdmin: canWrite });
            if (url.startsWith("/work-tracker/assignees")) return Promise.resolve([atlas]);
            return Promise.resolve({ total: 1, items: [item({})] });
        }) as any);
        vi.spyOn(m.route, "set").mockImplementation((() => {}) as any);
        root = renderComponent(WorkPage, {});
        for (let i = 0; i < 8; i++) await flushRedraw();
        m.mount(root, WorkPage);
        for (let i = 0; i < 8; i++) await flushRedraw();
        return root!;
    };

    test("cards carry the AI agent badge, one status menu and no zero counts; columns can add and collapse", async () => {
        const page = await open(true);
        const card = page.querySelector('[data-card="AIF-1"]')!;
        expect(card.querySelector("[data-ai]")?.textContent).toBe("AI agent");
        expect(card.querySelectorAll("select[data-status-menu]")).toHaveLength(1);
        expect(card.querySelector("[data-count-of]")).toBeNull();
        expect(page.querySelectorAll("[data-column] [data-collapse]")).toHaveLength(4);
        expect(page.querySelectorAll("[data-add-here]")).toHaveLength(4);
    });

    test("a reader gets no add, drag, select or move controls", async () => {
        const page = await open(false);
        const card = page.querySelector('[data-card="AIF-1"]')!;
        expect(card.getAttribute("draggable")).toBe("false");
        expect(card.querySelector("[data-card-tools]")).toBeNull();
        expect(page.querySelector("[data-add-here]")).toBeNull();
        expect([...page.querySelectorAll("button")].map((b) => b.textContent?.trim())).not.toContain("Add item");
    });
});
