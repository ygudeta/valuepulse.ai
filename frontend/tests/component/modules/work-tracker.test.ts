import m from "mithril";
import { describe, test, expect, afterEach, vi } from "vitest";
import { cleanupComponent, flushRedraw, renderComponent } from "../../helpers/render";
import { $U } from "@core/utilities";
import { WorkPage } from "@modules/work/WorkPage";
import { describeEvent, label, linkHref, type Event } from "@modules/work/model";

vi.mock("@elements/PageWrapper", () => ({ PageWrapper: { view: (v: any) => m("main", v.children) } }));

const atlas = { id: "20", name: "Atlas (AI agent)", kind: "agent" };
const olive = { id: "10", name: "Olive Owner", kind: "person" };
const item = (over: any) => ({
    id: "1", key: "AIF-1", projectId: "7", title: "factory-test item", type: "Task", status: "Backlog", priority: "High",
    assignee: atlas, labels: ["launch"], dueDate: "2026-12-20", linkCount: 1, evidenceCount: 0, commentCount: 2, ...over,
});
const answers = (canWrite: boolean) => (request: any) => {
    const url = String(request.url);
    if (url.startsWith("/work-tracker/projects"))
        return Promise.resolve({ projects: [{ id: "7", name: "AI factory", key: "AIF", archived: false }], canWrite, canAdmin: canWrite });
    if (url.startsWith("/work-tracker/assignees")) return Promise.resolve([atlas, olive]);
    return Promise.resolve({ total: 2, items: [item({}), item({ id: "2", key: "AIF-2", status: "InReview", assignee: olive })] });
};

describe("Work page", () => {
    let root: HTMLElement | undefined;
    afterEach(() => {
        root && cleanupComponent(root);
        vi.restoreAllMocks();
    });
    const open = async (canWrite: boolean) => {
        vi.spyOn($U.http, "query").mockImplementation(answers(canWrite) as any);
        root = renderComponent(WorkPage, {});
        for (let i = 0; i < 5; i++) await flushRedraw();
        m.render(root, m(WorkPage)); // the helper renders once; re-render after the data arrives
        return root!;
    };

    test("the board has four columns; only agents carry the AI agent badge; every card has a status menu", async () => {
        const page = await open(true);
        expect([...page.querySelectorAll("[data-column]")].map((c) => c.getAttribute("data-column"))).toEqual(["Backlog", "InProgress", "InReview", "Done"]);
        expect(page.querySelector('[data-card="AIF-1"] [data-agent-badge]')?.textContent).toBe("AI agent");
        expect(page.querySelector('[data-card="AIF-2"] [data-agent-badge]')).toBeNull();
        expect(page.querySelector('[data-column="InReview"] [data-card="AIF-2"]')).not.toBeNull();
        expect(page.querySelector('[aria-label="Status of AIF-1"]')).not.toBeNull();
        expect(page.textContent).toContain("New work item");
        expect(page.textContent).toContain("Agent actions only");
    });

    test("a reader sees the board but no way to create or move items", async () => {
        const page = await open(false);
        expect(page.querySelector('[data-card="AIF-1"]')?.getAttribute("draggable")).toBe("false");
        expect((page.querySelector('[aria-label="Status of AIF-1"]') as HTMLSelectElement).disabled).toBe(true);
        expect(page.textContent).not.toContain("New work item");
        expect(page.textContent).not.toContain("New project");
        expect(page.textContent).not.toContain("Agent actions only");
    });

    test("says history and links in plain words", () => {
        const event = (over: Partial<Event>): Event => ({ id: "1", at: "", itemId: "5", actor: atlas as Event["actor"], credential: "agent-credential", type: "field", ...over });
        expect(label("agent-credential")).toBe("agent credential");
        expect(describeEvent(event({ type: "status", oldValue: "Backlog", newValue: "InProgress" }))).toBe("moved it from Backlog to In progress");
        expect(describeEvent(event({ type: "denied", field: "item.update" }))).toContain("refused");
        expect(linkHref({ id: "1", kind: "CollabThread", title: "", targetId: "abc" })).toBe("/collab/chat?c=abc");
        expect(linkHref({ id: "2", kind: "WorkDocument", title: "", targetId: null })).toBe("");
    });
});
