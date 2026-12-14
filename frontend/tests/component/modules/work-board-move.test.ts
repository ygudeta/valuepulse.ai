import m from "mithril";
import { describe, test, expect, afterEach, vi } from "vitest";
import { cleanupComponent, flushRedraw, renderComponent } from "../../helpers/render";
import { $U } from "@core/utilities";
import { WorkPage } from "@modules/work/WorkPage";

vi.mock("@elements/PageWrapper", () => ({ PageWrapper: { view: (v: any) => m("main", v.children) } }));

const settle = async () => {
    for (let i = 0; i < 8; i++) await flushRedraw();
};

describe("Work board card menu", () => {
    let root: HTMLElement | undefined;
    afterEach(() => {
        root && (m.mount(root, null), cleanupComponent(root));
        vi.restoreAllMocks();
    });

    /** A small in-memory server; a save waits until the test lets it finish. */
    const open = async (canWrite: boolean) => {
        const saved: any = {
            id: "1", key: "AIF-1", projectId: "7", projectName: "AI factory", title: "factory-test item", type: "Task", status: "Backlog", priority: "Low",
            assignee: null, labels: [], dueDate: null, linkCount: 0, evidenceCount: 0, commentCount: 0, rank: 1,
        };
        const patches: Array<any> = [];
        let finish: () => void = () => {};
        vi.spyOn($U.http, "query").mockImplementation(((request: any) => {
            const url = String(request.url);
            if (request.method === "PATCH") {
                patches.push(request.body);
                return new Promise<void>((done) => (finish = () => (Object.assign(saved, request.body), done())));
            }
            if (url.startsWith("/work-tracker/projects")) return Promise.resolve({ projects: [{ id: "7", name: "AI factory", key: "AIF" }], canWrite, canAdmin: canWrite });
            if (url.startsWith("/work-tracker/assignees")) return Promise.resolve([]);
            return Promise.resolve({ total: 1, items: [{ ...saved }] });
        }) as any);
        vi.spyOn(m.route, "set").mockImplementation((() => {}) as any);
        root = renderComponent(WorkPage, {});
        await settle();
        m.mount(root, WorkPage);
        await settle();
        return { page: root!, patches, finish: () => finish() };
    };
    const button = (page: HTMLElement, text: string) => [...page.querySelectorAll("button")].find((b) => b.textContent?.trim() === text)!;

    test("moving from the card's Move to menu saves the status and leaves focus on that card", async () => {
        const { page, patches, finish } = await open(true);
        const more = page.querySelector<HTMLButtonElement>('[aria-label="Move AIF-1"]')!;
        more.focus();
        more.click();
        await settle();
        button(page.querySelector<HTMLElement>("[data-move-menu]")!, "Done").click();
        await settle();
        finish();
        await settle();
        expect(patches).toEqual([expect.objectContaining({ status: "Done" })]);
        const card = page.querySelector('[data-column="Done"] [data-card="AIF-1"]');
        expect(card).not.toBeNull();
        expect(document.activeElement).toBe(card);
    });

    test("a writer can add items and see agent actions; a reader can do neither", async () => {
        const writer = await open(true);
        expect(button(writer.page, "New work item")).toBeDefined();
        expect(writer.page.textContent).toContain("Agent actions only");
        m.mount(root!, null);
        cleanupComponent(root!);
        vi.restoreAllMocks();

        const reader = await open(false);
        expect(reader.page.querySelector('[data-card="AIF-1"]')?.getAttribute("draggable")).toBe("false");
        expect(reader.page.querySelector('[aria-label="Move AIF-1"]')).toBeNull();
        expect(reader.page.textContent).not.toContain("Add item");
        expect(reader.page.textContent).not.toContain("New project");
        expect(reader.page.textContent).not.toContain("Agent actions only");
    });
});
