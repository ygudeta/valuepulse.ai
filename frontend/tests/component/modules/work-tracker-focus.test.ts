import m from "mithril";
import { describe, test, expect, afterEach, vi } from "vitest";
import { cleanupComponent, flushRedraw, renderComponent } from "../../helpers/render";
import { $U } from "@core/utilities";
import { WorkPage } from "@modules/work/WorkPage";

vi.mock("@elements/PageWrapper", () => ({ PageWrapper: { view: (v: any) => m("main", v.children) } }));

const settle = async () => {
    for (let i = 0; i < 8; i++) await flushRedraw();
};

describe("Work page keeps keyboard focus and typed text while saving", () => {
    let root: HTMLElement | undefined;
    afterEach(() => {
        root && cleanupComponent(root);
        vi.restoreAllMocks();
    });

    /** A small in-memory server; a save waits until the test lets it finish. */
    const open = async () => {
        const saved: any = {
            id: "1", key: "AIF-1", projectId: "7", title: "factory-test item", description: "", type: "Task", status: "Backlog", priority: "Low",
            assignee: null, labels: [], dueDate: null, linkCount: 0, evidenceCount: 0, commentCount: 0,
        };
        const patches: Array<any> = [];
        let finish: () => void = () => {};
        vi.spyOn($U.http, "query").mockImplementation(((request: any) => {
            const url = String(request.url);
            if (request.method === "PATCH") {
                patches.push(request.body);
                return new Promise<void>((done) => (finish = () => (Object.assign(saved, request.body), done())));
            }
            if (url.startsWith("/work-tracker/projects")) return Promise.resolve({ projects: [{ id: "7", name: "AI factory", key: "AIF" }], canWrite: true, canAdmin: true });
            if (url.startsWith("/work-tracker/assignees")) return Promise.resolve([]);
            if (url.endsWith("/history")) return Promise.resolve([]);
            if (url === "/work-tracker/items/1") return Promise.resolve({ item: { ...saved }, links: [], comments: [], canEdit: true, canComment: true });
            return Promise.resolve({ total: 1, items: [{ ...saved }] });
        }) as any);
        vi.spyOn(m.route, "set").mockImplementation((() => {}) as any);
        root = renderComponent(WorkPage, {});
        await settle();
        m.mount(root, WorkPage); // mounted so that event handlers redraw as they do in the app
        await settle();
        return { page: root!, patches, finish: () => finish() };
    };
    const choose = (control: HTMLSelectElement | HTMLInputElement | HTMLTextAreaElement, value: string) => {
        control.value = value;
        control.dispatchEvent(new Event("input", { bubbles: true }));
        control.dispatchEvent(new Event("change", { bubbles: true }));
    };

    test("a failed load says so in words and does not claim there are no projects", async () => {
        vi.spyOn($U.http, "query").mockImplementation((() => Promise.reject(Object.assign(new Error("null"), { code: 500, response: null }))) as any);
        root = renderComponent(WorkPage, {});
        await settle();
        m.mount(root, WorkPage);
        await settle();
        expect(root.querySelector("[data-error]")?.textContent).toBe("Something went wrong. Try again.");
        expect(root.textContent).not.toContain("No projects yet");
        m.mount(root, null);
    });

    test("a form submitted while the page is still loading is saved once, not dropped", async () => {
        const posts: Array<string> = [];
        let loaded: () => void = () => {};
        vi.spyOn($U.http, "query").mockImplementation(((request: any) => {
            const url = String(request.url);
            if (request.method === "POST") {
                posts.push(url);
                return Promise.resolve({ id: "7", name: "AI factory", key: "AIF" });
            }
            if (url.startsWith("/work-tracker/projects")) return Promise.resolve({ projects: [], canWrite: true, canAdmin: true });
            if (url.startsWith("/work-tracker/assignees")) return new Promise((done) => (loaded = () => done([])));
            return Promise.resolve({ total: 0, items: [] });
        }) as any);
        vi.spyOn(m.route, "set").mockImplementation((() => {}) as any);
        root = renderComponent(WorkPage, {});
        await settle();
        m.mount(root, WorkPage);
        await settle();

        const button = (text: string) => [...root!.querySelectorAll("button")].find((b) => b.textContent?.trim() === text)!;
        button("New project").click();
        await settle();
        const form = root.querySelector<HTMLFormElement>("[data-panel] form")!;
        form.dispatchEvent(new Event("submit", { cancelable: true }));
        form.dispatchEvent(new Event("submit", { cancelable: true })); // a double click
        await settle();
        loaded();
        await settle();

        expect(posts).toEqual(["/work-tracker/projects"]);
        expect(root.querySelector("[data-panel]")).toBeNull();
        m.mount(root, null);
    });

    test("in a panel, keys reach the fields and the submit button submits", async () => {
        const { page } = await open();
        [...page.querySelectorAll("button")].find((b) => b.textContent?.trim() === "New project")!.click();
        await settle();

        const key = new KeyboardEvent("keydown", { key: "a", bubbles: true, cancelable: true });
        page.querySelector("[data-panel] input")!.dispatchEvent(key);
        expect(key.defaultPrevented).toBe(false);

        const click = new MouseEvent("click", { bubbles: true, cancelable: true });
        page.querySelector('[data-panel] button[type="submit"]')!.dispatchEvent(click);
        expect(click.defaultPrevented).toBe(false);
        m.mount(page, null);
    });

    test("changing the link kind drops the other kind's choices at once", async () => {
        const { page } = await open();
        page.querySelector<HTMLButtonElement>("[data-card-open]")!.click();
        await settle();
        const answer = $U.http.query as unknown as ReturnType<typeof vi.fn>;
        const before = answer.getMockImplementation() as unknown as (request: any) => Promise<unknown>;
        answer.mockImplementation((request: any) => {
            const url = String(request.url);
            if (url === "/collab/chat/channels") return Promise.resolve([{ id: "c1", name: "factory-test channel" }]);
            if (url.startsWith("/workiq/files")) return new Promise(() => {}); // documents never arrive
            return before(request);
        });
        const kind = () => page.querySelector<HTMLSelectElement>('[data-panel] [name="kind"]')!;
        const names = () => [...page.querySelectorAll('[data-panel] [name="target"] option')].map((o) => o.textContent);
        choose(kind(), "CollabThread");
        await settle();
        expect(names()).toContain("factory-test channel");
        choose(kind(), "WorkDocument");
        await settle();
        expect(names()).not.toContain("factory-test channel");
        m.mount(page, null);
    });

    test("a card moved from its Move to menu keeps focus on the same card while saving", async () => {
        const { page, finish } = await open();
        const more = page.querySelector<HTMLButtonElement>('[aria-label="Move AIF-1"]')!;
        more.focus();
        more.click();
        await settle();
        [...page.querySelectorAll<HTMLButtonElement>("[data-move-menu] button")].find((b) => b.textContent?.trim() === "Done")!.click();
        await settle();
        finish();
        await settle();
        const card = page.querySelector('[data-column="Done"] [data-card="AIF-1"]');
        expect(card).not.toBeNull();
        expect(document.activeElement).toBe(card);
        m.mount(page, null);
    });

    test("the item panel stays usable during a save, and a redraw does not overwrite what is being typed", async () => {
        const { page, patches, finish } = await open();
        page.querySelector<HTMLButtonElement>("[data-card-open]")!.click();
        await settle();
        const fields = () => [...page.querySelectorAll<HTMLSelectElement>("[data-panel] [data-fields] select")];
        const priority = fields()[1];
        const type = fields()[2];
        const description = page.querySelector<HTMLTextAreaElement>("[data-panel] textarea")!;

        priority.focus();
        choose(priority, "High");
        await settle();
        expect(priority.disabled).toBe(false);
        expect(priority.value).toBe("High");
        expect(document.activeElement).toBe(priority);

        // the person tabs on and types before the first save has landed
        type.focus();
        description.focus();
        description.value = "half a sentence";
        description.dispatchEvent(new Event("input", { bubbles: true }));
        await settle();
        finish();
        await settle();
        expect(description.value).toBe("half a sentence");
        expect(document.activeElement).toBe(description);
        expect(patches).toEqual([{ priority: "High" }]);
        m.mount(page, null);
    });
});
