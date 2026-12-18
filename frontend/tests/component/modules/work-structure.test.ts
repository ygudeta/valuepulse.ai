import m from "mithril";
import { describe, test, expect, afterEach, vi } from "vitest";
import { cleanupComponent, flushRedraw, renderComponent } from "../../helpers/render";
import { $U } from "@core/utilities";
import { WorkPage } from "@modules/work/WorkPage";

vi.mock("@elements/PageWrapper", () => ({ PageWrapper: { view: (v: any) => m("main", v.children) } }));

const settle = async () => {
    for (let i = 0; i < 8; i++) await flushRedraw();
};
const olive = { id: "10", name: "Olive Owner", kind: "person" };
const base = { projectId: "7", projectName: "AI factory", description: "", status: "Backlog", priority: "Low", assignee: olive, labels: [], linkCount: 0, evidenceCount: 0, commentCount: 0 };
const blocker: any = { ...base, id: "1", key: "AIF-1", title: "factory-test blocker", type: "Task", dueDate: "2027-03-08", subtasks: { done: 1, total: 2 } };
const dependent: any = { ...base, id: "2", key: "AIF-2", title: "factory-test dependent", type: "Task", startDate: "2027-03-06", dueDate: "2027-03-10", effortHours: 6, waiting: { on: ["AIF-1"], rejected: [] } };
const milestone: any = { ...base, id: "3", key: "AIF-3", title: "factory-test launch", type: "Milestone", dueDate: "2027-03-20" };
const preview = [
    { id: "2", key: "AIF-2", title: "factory-test dependent", owner: olive, oldStart: "2027-03-06", oldDue: "2027-03-10", newStart: "2027-03-08", newDue: "2027-03-12", canChange: true },
    { id: "3", key: "AIF-3", title: "factory-test launch", owner: olive, oldStart: null, oldDue: "2027-03-20", newStart: null, newDue: "2027-03-22", canChange: true },
];

describe("Work phase 2 on the board and in the item panel", () => {
    let root: HTMLElement | undefined;
    afterEach(() => {
        root && cleanupComponent(root);
        vi.restoreAllMocks();
    });

    const open = async (canChange = true) => {
        const calls: Array<[string, string, any]> = [];
        vi.spyOn($U.http, "query").mockImplementation(((request: any) => {
            const url = String(request.url);
            if (request.method && request.method !== "GET") {
                calls.push([request.method, url, request.body]);
                if (url.endsWith("/shift")) return Promise.resolve({ moved: 2, undoBatch: "b1" });
                return Promise.resolve({});
            }
            if (url.startsWith("/work-tracker/projects"))
                return Promise.resolve({ projects: [{ id: "7", name: "AI factory", key: "AIF" }, { id: "8", name: "Second", key: "SC" }], canWrite: true, canAdmin: true });
            if (url.startsWith("/work-tracker/assignees")) return Promise.resolve([olive]);
            if (url.endsWith("/history")) return Promise.resolve([]);
            if (url === "/work-tracker/items/1/shift") return Promise.resolve({ items: preview.map((l, n) => ({ ...l, canChange: n === 0 || canChange })) });
            if (url === "/work-tracker/items/1")
                return Promise.resolve({
                    item: blocker, canEdit: true, canComment: true, comments: [],
                    links: [{ id: "9", kind: "Attachment", title: "Restricted file", targetId: null, url: null }],
                    subtasks: [{ ...base, id: "4", key: "AIF-4", title: "factory-test step", type: "Task", status: "Done" }],
                    blockedBy: [{ ...base, id: "5", key: "AIF-5", title: "factory-test earlier", type: "Task", status: "Done" }], blocking: [dependent, milestone],
                    clashes: [{ blockerId: "1", blockerKey: "AIF-1", blockerDue: "2027-03-08", dependentKey: "AIF-2", dependentStart: "2027-03-06" }],
                });
            return Promise.resolve({ total: 3, items: [blocker, dependent, milestone] });
        }) as any);
        vi.spyOn(m.route, "set").mockImplementation((() => {}) as any);
        root = renderComponent(WorkPage, {});
        await settle();
        m.mount(root, WorkPage);
        await settle();
        return { page: root!, calls };
    };
    const button = (page: HTMLElement, text: string) => [...page.querySelectorAll("button")].find((b) => b.textContent?.trim() === text);

    test("cards show the milestone diamond, Waiting in words and subtasks done over total", async () => {
        const { page } = await open();
        expect(page.querySelector('[data-card="AIF-3"] [data-diamond]')?.getAttribute("aria-label")).toBe("Milestone");
        expect(page.querySelector('[data-card="AIF-2"] [data-waiting]')?.textContent).toContain("Waiting on AIF-1");
        expect(page.querySelector('[data-card="AIF-1"] [data-subtasks]')?.textContent).toContain("1/2");
        m.mount(page, null);
    });

    test("the panel lists subtasks, both sides of a dependency, the date clash and a restricted file without its name", async () => {
        const { page } = await open();
        page.querySelector<HTMLButtonElement>('[data-card="AIF-1"] [data-card-open]')!.click();
        await settle();
        const panel = page.querySelector("[data-panel]")!;
        expect(panel.querySelector("[data-subtasks] [data-related='AIF-4']")).not.toBeNull();
        expect(panel.querySelectorAll("[data-blocking] [data-related]").length).toBe(2);
        expect(panel.querySelector("[data-blocked-by] [data-related='AIF-5'] button[aria-label='Remove dependency on AIF-5']")).not.toBeNull();
        expect(panel.querySelector("[data-clash]")?.textContent).toContain("AIF-2 starts");
        const file = panel.querySelector("[data-attachment]")!;
        expect(file.textContent).toContain("Restricted file");
        expect(file.querySelector("a")).toBeNull();
        expect(panel.querySelector("[data-add-subtask]")).not.toBeNull();
        expect(panel.querySelector("[data-add-blocker]")).not.toBeNull();
        expect(panel.querySelector("[data-add-project]")).not.toBeNull();
        m.mount(page, null);
    });

    test("Shift them too lists every new date; Cancel sends nothing and Confirm sends exactly the list", async () => {
        const { page, calls } = await open();
        page.querySelector<HTMLButtonElement>('[data-card="AIF-1"] [data-card-open]')!.click();
        await settle();
        page.querySelector<HTMLButtonElement>("[data-shift-open]")!.click();
        await settle();
        expect([...page.querySelectorAll("[data-shift] li")].map((l) => l.querySelector("b")?.textContent)).toEqual(["AIF-2", "AIF-3"]);
        page.querySelector<HTMLButtonElement>("[data-shift-cancel]")!.click();
        await settle();
        expect(page.querySelector("[data-shift]")).toBeNull();
        expect(calls.filter(([, url]) => url.endsWith("/shift"))).toEqual([]);

        page.querySelector<HTMLButtonElement>("[data-shift-open]")!.click();
        await settle();
        page.querySelector<HTMLButtonElement>("[data-shift-confirm]")!.click();
        await settle();
        const sent = calls.find(([method, url]) => method === "POST" && url.endsWith("/shift"))!;
        expect(sent[2].items.map((l: any) => [l.id, l.newStart, l.newDue])).toEqual([["2", "2027-03-08", "2027-03-12"], ["3", null, "2027-03-22"]]);
        m.mount(page, null);
    });

    test("an item the person may not change blocks Confirm, so nothing moves", async () => {
        const { page } = await open(false);
        page.querySelector<HTMLButtonElement>('[data-card="AIF-1"] [data-card-open]')!.click();
        await settle();
        page.querySelector<HTMLButtonElement>("[data-shift-open]")!.click();
        await settle();
        expect(page.querySelector<HTMLButtonElement>("[data-shift-confirm]")!.disabled).toBe(true);
        expect(page.querySelector("[data-shift] [data-refused]")).not.toBeNull();
        expect(button(page, "Confirm")).toBeDefined();
        m.mount(page, null);
    });
});
