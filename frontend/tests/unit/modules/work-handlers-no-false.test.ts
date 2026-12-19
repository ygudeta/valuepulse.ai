import m from "mithril";
import { afterEach, describe, expect, it, vi } from "vitest";

// Mithril treats a handler that returns `false` as preventDefault + stopPropagation. The release dialog's backdrop and
// Escape handlers used `cond && close()`, so every click inside the dialog (Create release did nothing) and every key
// (no typing) was cancelled; the chart points did the same to Tab. These tests drive the real views.
const sprint = { id: "s1", name: "Sprint 1", state: "Active", startDate: "2026-12-15", endDate: "2026-12-21" };
const ref = (id: string, points: number) => ({ id, points });
const day = (n: number, date: string) => ({
    n, date, hasLine: true, remaining: 8, ideal: 8, addedPoints: 0, removedPoints: 0, completedPoints: 0,
    remainingItems: [ref("1", 8)], added: [], removed: [], completed: [],
});
const calls: Array<{ url: string; method: string; body?: any }> = [];
const answers: Record<string, unknown> = {
    "GET /work-tracker/projects/p1/releases": { enabled: true, canWrite: true, releases: [], memberships: {} },
    "POST /work-tracker/projects/p1/releases": { id: "r1", projectId: "p1", name: "factory-test R1", description: null, targetDate: null, state: "Planned", releasedOn: null, openAtRelease: null, overdue: false },
    "GET /work-tracker/releases/r1": {
        release: { id: "r1", projectId: "p1", name: "factory-test R1", description: null, targetDate: null, state: "Planned", releasedOn: null, openAtRelease: null, overdue: false },
        progress: { items: 1, points: 3, donePoints: 3, done: 1, donePercent: 100, blocked: 0, notEstimated: 0, byStatus: { Done: 1 } },
        hidden: 0,
        items: [{ id: "9", key: "FT-9", title: "factory-test release item", type: "Task", status: "Done", points: 3, assignee: null, reasons: [] }],
        blocked: [], canWrite: true, notes: [], history: [],
    },
    "GET /work-tracker/projects/p1/sprints": { sprints: [sprint] },
    "GET /work-tracker/sprints/s1/burndown": {
        state: "Active", sprint, startScope: 8, notEstimated: 0, itemsNow: 1, today: 2, dayCount: 2, hidden: 0,
        days: [day(1, "2026-12-15"), day(2, "2026-12-16")],
        items: { "1": { id: "1", key: "FT-1", title: "factory-test item", type: "Task", assignee: null } },
    },
    "GET /work-tracker/projects/p1/velocity": { sprints: [], completedSprints: 0, shown: 0, average: null, averageOf: 0, hidden: 0, items: {} },
};
vi.mock("@core/utilities", () => ({
    $U: {
        http: {
            query: ({ url, method = "GET", body }: { url: string; method?: string; body?: unknown }) => {
                calls.push({ url, method, body });
                const a = answers[`${method} ${url}`];
                return a === undefined ? Promise.reject({ response: { message: `no answer for ${method} ${url}` } }) : Promise.resolve(a);
            },
        },
    },
}));
vi.mock("@core/values", () => ({ $V: { api: { endpoints: { root: "" } } } }));

import { ReleasesView } from "@modules/work/Releases";
import { ReportView } from "@modules/work/Reports";

// happy-dom's SVG elements have a getter-only `style`; browsers let Mithril assign a style string to it
const svgStyle = Object.getOwnPropertyDescriptor(SVGElement.prototype, "style");
if (svgStyle?.get && !svgStyle.set)
    Object.defineProperty(SVGElement.prototype, "style", {
        configurable: true,
        get: svgStyle.get,
        set(v: string) {
            svgStyle.get!.call(this).cssText = v;
        },
    });

const roots: HTMLElement[] = [];
const settle = async () => {
    for (let i = 0; i < 5; i++) await new Promise((r) => setTimeout(r, 0));
    m.redraw.sync();
};
const mount = async (view: m.ComponentTypes<any>) => {
    const root = document.createElement("div");
    document.body.appendChild(root);
    roots.push(root);
    m.mount(root, { view: () => m(view, { projectId: "p1", onopen: () => {} }) });
    await settle();
    return root;
};
afterEach(() => {
    calls.length = 0;
    for (const r of roots.splice(0)) {
        m.mount(r, null);
        r.remove();
    }
});
const key = (el: Element, k: string) => {
    const e = new KeyboardEvent("keydown", { key: k, bubbles: true, cancelable: true });
    el.dispatchEvent(e);
    return e;
};

describe("release dialog", () => {
    it("lets clicks and typing through: Create release posts the release and opens it", async () => {
        const root = await mount(ReleasesView);
        root.querySelector<HTMLElement>("[data-new-release]")!.click();
        m.redraw.sync();
        const dialog = root.querySelector("[data-release-dialog]")!;
        const name = dialog.querySelector<HTMLInputElement>('input[name="name"]')!;
        expect(key(name, "a").defaultPrevented).toBe(false);
        name.value = "factory-test R1";
        name.dispatchEvent(new Event("input", { bubbles: true }));

        const submit = dialog.querySelector<HTMLButtonElement>('button[type="submit"]')!;
        const click = new MouseEvent("click", { bubbles: true, cancelable: true });
        submit.dispatchEvent(click);
        expect(click.defaultPrevented).toBe(false);
        // the form submits (whether or not the DOM in use runs a submit button's default action)
        dialog.querySelector("form")!.dispatchEvent(new Event("submit", { bubbles: true, cancelable: true }));
        await settle();
        expect(calls.find((c) => c.method === "POST")).toMatchObject({ url: "/work-tracker/projects/p1/releases", body: { name: "factory-test R1" } });
        expect(root.querySelector("[data-release-dialog]")).toBeNull();
        expect(root.querySelector("[data-release-page]")).not.toBeNull();
    });

    it("Escape still closes it and a click on the backdrop closes it", async () => {
        const root = await mount(ReleasesView);
        root.querySelector<HTMLElement>("[data-new-release]")!.click();
        m.redraw.sync();
        key(root.querySelector("[data-release-dialog]")!, "Escape");
        m.redraw.sync();
        expect(root.querySelector("[data-release-dialog]")).toBeNull();
        root.querySelector<HTMLElement>("[data-new-release]")!.click();
        m.redraw.sync();
        root.querySelector<HTMLElement>("[data-backdrop]")!.click();
        m.redraw.sync();
        expect(root.querySelector("[data-release-dialog]")).toBeNull();
    });
});

describe("release item rows", () => {
    it("Take out has its visible words at the start of its accessible name (WCAG 2.5.3)", async () => {
        const root = await mount(ReleasesView);
        root.querySelector<HTMLElement>("[data-new-release]")!.click();
        m.redraw.sync();
        const name = root.querySelector<HTMLInputElement>('[data-release-dialog] input[name="name"]')!;
        name.value = "factory-test R1";
        name.dispatchEvent(new Event("input", { bubbles: true }));
        root.querySelector("[data-release-dialog] form")!.dispatchEvent(new Event("submit", { bubbles: true, cancelable: true }));
        await settle();
        const out = root.querySelector('[data-take-out="FT-9"]')!;
        expect(out.textContent!.trim()).toBe("Take out");
        expect(out.getAttribute("aria-label")).toBe("Take out FT-9");
    });
});

describe("burndown chart points", () => {
    it("Tab moves on from a point; Enter opens its items", async () => {
        const root = await mount(ReportView);
        const point = root.querySelector('[data-point="1"]')!;
        expect(point).not.toBeNull();
        expect(key(point, "Tab").defaultPrevented).toBe(false);
        expect(key(point, "Enter").defaultPrevented).toBe(true);
        m.redraw.sync();
        expect(root.querySelector("[data-drilldown]")).not.toBeNull();
    });
});
