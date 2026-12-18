import m from "mithril";
import { describe, test, expect, afterEach, vi } from "vitest";
import { $U } from "@core/utilities";
import { MyWork } from "@modules/work/MyWork";
import { Inbox } from "@modules/work/Inbox";
import { installWorkShortcuts, remember, undoLast } from "@modules/work/global";
import { addDays, groupFor, mentionAt, rescheduleTo } from "@modules/work/model";

const today = new Date().toLocaleDateString("en-CA");
const item = (over: any = {}) => ({
    id: "1", key: "FT-1", projectId: "7", projectName: "Factory test", title: "factory-test item", type: "Task", status: "Backlog",
    priority: "Medium", labels: [], dueDate: null, linkCount: 0, evidenceCount: 0, commentCount: 0, ...over,
});
const settle = () => new Promise((r) => setTimeout(r, 20));

let root: HTMLElement;
const show = async (component: any, attrs: any = {}) => {
    root = document.createElement("div");
    document.body.appendChild(root);
    m.mount(root, { view: () => m(component, attrs) });
    await settle();
    m.redraw.sync();
    return root;
};
const button = (text: string) => [...root.querySelectorAll("button")].find((b) => b.textContent?.trim() === text)!;
const choose = (el: HTMLSelectElement, v: string) => {
    el.value = v;
    el.dispatchEvent(new Event("change"));
};
const press = (target: Element | Window, key: string, type = "keydown") => {
    target.dispatchEvent(new KeyboardEvent(type, { key, bubbles: true, cancelable: true }));
};

afterEach(() => {
    if (root) (m.mount(root, null), root.remove());
    document.querySelector("[data-work-global]")?.remove();
    vi.restoreAllMocks();
});

describe("dates and mentions", () => {
    test("quick reschedule days and groups", () => {
        // 2026-12-16 is a Wednesday, 2026-12-21 the Monday after
        expect(rescheduleTo("today", "2026-12-16")).toBe("2026-12-16");
        expect(rescheduleTo("tomorrow", "2026-12-31")).toBe("2027-01-01");
        expect(rescheduleTo("nextWeek", "2026-12-16")).toBe("2026-12-21");
        expect(rescheduleTo("none", "2026-12-16")).toBe("");
        expect(groupFor("2026-12-10", "later", "2026-12-16")).toBe("today");
        expect(groupFor(addDays("2026-12-16", 7), "today", "2026-12-16")).toBe("upcoming");
        expect(groupFor("", "today", "2026-12-16")).toBe("later");
        expect(groupFor("", "recent", "2026-12-16")).toBe("recent");
    });
    test("only an @ that starts a word is a mention", () => {
        expect(mentionAt("hello @An", 9)).toBe("An");
        expect(mentionAt("@", 1)).toBe("");
        expect(mentionAt("ana@example", 11)).toBeNull();
        expect(mentionAt("no mention", 10)).toBeNull();
    });
});

describe("My work", () => {
    test("groups in order, reschedules at once, and puts the date back when refused", async () => {
        let refuse = false;
        const sent: any[] = [];
        vi.spyOn($U.http, "query").mockImplementation(((r: any) => {
            if (r.method === "PATCH") {
                sent.push(r.body);
                return refuse ? Promise.reject({ response: { message: "You can read work items but not change them." } }) : Promise.resolve({ undoBatch: "b1" });
            }
            const due = sent.length && !refuse ? sent[0].dueDate : null;
            return Promise.resolve({ canWrite: true, items: [{ group: due ? "upcoming" : "later", item: item({ dueDate: due }) }] });
        }) as any);
        await show(MyWork, { onopen: () => {} });
        expect([...root.querySelectorAll("[data-group]")].map((g) => g.getAttribute("aria-label"))).toEqual(["Recently assigned", "Today", "Upcoming", "Later"]);

        choose(root.querySelector('[aria-label="Reschedule FT-1"]')!, "tomorrow");
        m.redraw.sync();
        expect(root.querySelector('[data-group="upcoming"] [data-row="FT-1"]')).not.toBeNull();
        await settle();
        expect(sent[0].dueDate).toBe(addDays(today, 1));
        m.redraw.sync();
        // the change can be undone from the toast
        expect(document.querySelector("[data-work-global] [data-toast]")?.textContent).toContain("FT-1 changed");
        await undoLast();
        expect($U.http.query).toHaveBeenCalledWith(expect.objectContaining({ url: "/work-tracker/undo", body: { batches: ["b1"] } }));

        refuse = true;
        choose(root.querySelector('[aria-label="Reschedule FT-1"]')!, "today");
        await settle();
        m.redraw.sync();
        expect(root.querySelector('[data-group="upcoming"] [data-row="FT-1"]')).not.toBeNull();
        expect(root.querySelector("[role='alert']")?.textContent).toContain("not change them");
    });
});

describe("Inbox", () => {
    test("marks, archives and offers a decision on an approval assigned to me", async () => {
        const calls: Array<[string, string, any]> = [];
        vi.spyOn($U.http, "query").mockImplementation(((r: any) => {
            calls.push([r.method, String(r.url), r.body]);
            if (String(r.url).startsWith("/work-tracker/projects")) return Promise.resolve({ me: "10" });
            if (String(r.url).startsWith("/work-tracker/inbox?"))
                return Promise.resolve({
                    entries: [
                        { id: "5", kind: "assigned", text: "assigned it to you", at: "2026-12-14T10:00:00Z", read: false, archived: false,
                          actor: { id: "15", name: "Ana Analyst", kind: "person" }, item: item({ type: "Approval", assignee: { id: "10" } }) },
                    ],
                });
            return Promise.resolve({});
        }) as any);
        await show(Inbox, { onopen: () => {} });
        expect(root.querySelector("[data-entry]")?.getAttribute("data-unread")).toBe("true");
        expect(root.textContent).toContain("Ana Analyst assigned it to you");

        button("Mark read").click();
        await settle();
        button("Archive").click();
        await settle();
        button("Approve").click();
        await settle();
        const writes = calls.filter(([method]) => method !== "GET");
        expect(writes).toEqual([
            ["PATCH", "/work-tracker/inbox/5", { read: true }],
            ["PATCH", "/work-tracker/inbox/5", { archived: true }],
            ["POST", "/work-tracker/items/1/decision", { decision: "approve" }],
        ]);
    });
});

describe("shortcuts", () => {
    installWorkShortcuts();
    const dialog = () => document.querySelector("[data-work-global] [role='dialog']")?.getAttribute("aria-label");
    const page = async () => {
        vi.spyOn(m.route, "get").mockReturnValue("/workiq");
        vi.spyOn($U.http, "query").mockResolvedValue({ projects: [], canWrite: true, me: "10" } as any);
        return show({ view: () => m("input") });
    };
    const escape = () => (press(window, "Escape"), m.redraw.sync());

    test("Q and held Tab+Q open quick add; q in a field and Tab alone do not", async () => {
        await page();
        const field = root.querySelector("input")!;
        press(field, "q");
        press(field, "Tab");
        press(field, "Tab", "keyup");
        press(field, "q");
        expect(dialog()).toBeUndefined();

        press(field, "Tab");
        press(field, "q");
        m.redraw.sync();
        expect(dialog()).toBe("Quick add");
        press(field, "Tab", "keyup");
        escape();
        expect(dialog()).toBeUndefined();

        press(document.body, "q");
        m.redraw.sync();
        expect(dialog()).toBe("Quick add");
        escape();
    });

    test("Ctrl/Cmd+Z undoes from a select or date field, but not from text being written or a file editor", async () => {
        const route = vi.spyOn(m.route, "get").mockReturnValue("/workiq/work");
        const sent = vi.spyOn($U.http, "query").mockResolvedValue({} as any);
        await show({
            view: () => [m("select", m("option", "a")), m("input[type=date]"), m("input[type=checkbox]"), m("input"), m("input[type=search]"), m("textarea"), m("div[contenteditable=true]")],
        });
        const undos = () => sent.mock.calls.filter(([r]: any) => r.url === "/work-tracker/undo").length;
        const undo = async (selector: string, mod: "ctrlKey" | "metaKey" = "ctrlKey") => {
            const before = undos();
            remember(["b"], "changed");
            root.querySelector(selector)!.dispatchEvent(new KeyboardEvent("keydown", { key: "z", [mod]: true, bubbles: true, cancelable: true }));
            await settle();
            return undos() - before;
        };

        for (const field of ["select", "input[type=date]", "input[type=checkbox]"]) expect(await undo(field), field).toBe(1);
        expect(await undo("select", "metaKey")).toBe(1);
        for (const field of ["input:not([type])", "input[type=search]", "textarea", "[contenteditable]"]) expect(await undo(field), field).toBe(0);
        route.mockReturnValue("/workiq/file/abc");
        expect(await undo("select")).toBe(0);
    });

    test("? lists the shortcuts, and switching single keys off stops Q", async () => {
        await page();
        press(document.body, "?");
        m.redraw.sync();
        expect(dialog()).toBe("Keyboard shortcuts");
        const toggle = document.querySelector<HTMLInputElement>("[data-work-global] input[type='checkbox']")!;
        toggle.checked = false;
        toggle.dispatchEvent(new Event("change"));
        escape();
        press(document.body, "q");
        m.redraw.sync();
        expect(dialog()).toBeUndefined();
        localStorage.clear();
    });
});
