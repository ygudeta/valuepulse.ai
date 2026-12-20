import m from "mithril";
import { describe, test, expect, afterEach, vi } from "vitest";
import { cleanupComponent, flushRedraw, renderComponent } from "../../helpers/render";
import { $U } from "@core/utilities";
import { WorkPage } from "@modules/work/WorkPage";

vi.mock("@elements/PageWrapper", () => ({ PageWrapper: { view: (v: any) => m("main", v.children) } }));

const atlas = { id: "20", name: "Atlas (AI agent)", kind: "agent" };
const item = (n: number, over: any = {}) => ({
    id: String(n), key: `AIF-${n}`, projectId: "7", projectName: "AI factory", title: `factory-test item ${n}`, type: "Task", status: "Backlog", priority: "High",
    assignee: atlas, labels: [], dueDate: null, linkCount: 0, evidenceCount: 0, commentCount: 0, rank: n, ...over,
});
const TOTAL = 150;

describe("Work board loads one page at a time", () => {
    let root: HTMLElement | undefined;
    const urls: string[] = [];
    afterEach(() => {
        root && (m.mount(root, null), cleanupComponent(root));
        vi.restoreAllMocks();
        urls.length = 0;
    });
    const open = async () => {
        vi.spyOn($U.http, "query").mockImplementation(((request: any) => {
            const url = String(request.url);
            urls.push(url);
            if (url.startsWith("/work-tracker/projects")) return Promise.resolve({ projects: [{ id: "7", name: "AI factory", key: "AIF" }], canWrite: true, canAdmin: true });
            if (url.startsWith("/work-tracker/assignees")) return Promise.resolve([atlas]);
            if (url.startsWith("/work-tracker/items?")) {
                if (url.includes("type=Epic")) return Promise.resolve({ total: 0, items: [] });
                const page = Number(/page=(\d+)/.exec(url)?.[1] ?? 1);
                const from = (page - 1) * 100;
                return Promise.resolve({ total: TOTAL, items: Array.from({ length: Math.max(0, Math.min(100, TOTAL - from)) }, (_, k) => item(from + k + 1)) });
            }
            return Promise.resolve({});
        }) as any);
        vi.spyOn(m.route, "set").mockImplementation((() => {}) as any);
        root = renderComponent(WorkPage, {});
        for (let i = 0; i < 8; i++) await flushRedraw();
        m.mount(root, WorkPage);
        for (let i = 0; i < 8; i++) await flushRedraw();
        return root!;
    };

    test("opens with the first page only, says how many are shown, and loads the next page on request", async () => {
        const page = await open();
        const itemRequests = urls.filter((u) => u.startsWith("/work-tracker/items?"));
        expect(itemRequests.some((u) => u.includes("page=1"))).toBe(true);
        expect(itemRequests.some((u) => u.includes("page=2"))).toBe(false); // not everything at once
        expect(itemRequests.every((u) => u.includes("page="))).toBe(true); // every list request is paged
        expect(itemRequests.some((u) => u.includes("type=Epic"))).toBe(true); // epics are asked for as epics, not by loading every item
        expect(page.querySelectorAll("[data-card]")).toHaveLength(100);
        expect(page.querySelector("[data-more-items] [role=status]")?.textContent).toContain("Showing 100 of 150 items");

        (page.querySelector("[data-more-items] button") as HTMLButtonElement).click();
        for (let i = 0; i < 8; i++) await flushRedraw();
        expect(urls.some((u) => u.startsWith("/work-tracker/items?") && u.includes("page=2"))).toBe(true);
        expect(page.querySelectorAll("[data-card]")).toHaveLength(150);
        expect(page.querySelector("[data-more-items]")).toBeNull(); // everything is shown: no more control
    });
});
