import m from "mithril";
import { afterEach, describe, expect, it, vi } from "vitest";

// the report only talks to the work tracker API; answer it with one planned sprint and no completed ones
const sprint = { id: "s1", name: "Sprint 1", state: "Planned", startDate: "2026-12-21", endDate: "2027-01-03" };
const answers: Record<string, unknown> = {
    "/work-tracker/projects/p1/sprints": { sprints: [sprint] },
    "/work-tracker/sprints/s1/burndown": { state: "Planned", sprint, planned: { items: 2, points: 5, notEstimated: 0 } },
    "/work-tracker/projects/p1/velocity": { sprints: [], completedSprints: 0, shown: 0, average: null, averageOf: 0, hidden: 0, items: {} },
};
vi.mock("@core/utilities", () => ({ $U: { http: { query: ({ url }: { url: string }) => Promise.resolve(answers[url]) } } }));
vi.mock("@core/values", () => ({ $V: { api: { endpoints: { root: "" } } } }));

import { ReportView } from "@modules/work/Reports";

const roots: HTMLElement[] = [];
const mount = async () => {
    const root = document.createElement("div");
    document.body.appendChild(root);
    roots.push(root);
    m.mount(root, { view: () => m(ReportView, { projectId: "p1", onopen: () => {} }) });
    for (let i = 0; i < 5; i++) await new Promise((r) => setTimeout(r, 0));
    m.redraw.sync();
    return root;
};
afterEach(() => {
    for (const r of roots.splice(0)) {
        m.mount(r, null);
        r.remove();
    }
});

describe("work report tabs (R30 accessibility)", () => {
    it("the tablist holds only tabs; the sprint picker sits beside it, not inside", async () => {
        const root = await mount();
        const list = root.querySelector('[role="tablist"]')!;
        expect(list).not.toBeNull();
        const kids = [...list.children];
        expect(kids).toHaveLength(2);
        expect(kids.every((k) => k.getAttribute("role") === "tab")).toBe(true);
        const select = root.querySelector('select[name="report-sprint"]')!;
        expect(select).not.toBeNull();
        expect(list.contains(select)).toBe(false);
    });

    it("each tab says whether it is chosen and which panel it controls; the panel is labelled by the chosen tab", async () => {
        const root = await mount();
        const burn = root.querySelector<HTMLElement>('[data-report-tab="burndown"]')!;
        const vel = root.querySelector<HTMLElement>('[data-report-tab="velocity"]')!;
        expect(burn.getAttribute("aria-selected")).toBe("true");
        expect(vel.getAttribute("aria-selected")).toBe("false");
        expect(burn.getAttribute("tabindex")).toBe("0");
        expect(vel.getAttribute("tabindex")).toBe("-1");
        const panel = root.querySelector('[role="tabpanel"]')!;
        expect(burn.getAttribute("aria-controls")).toBe(panel.id);
        expect(vel.getAttribute("aria-controls")).toBe(panel.id);
        expect(panel.getAttribute("aria-labelledby")).toBe(burn.id);
        expect(panel.querySelector('[data-report-state="planned"]')).not.toBeNull();
    });

    it("arrow keys, Home and End move between tabs and focus follows", async () => {
        const root = await mount();
        const tab = (t: string) => root.querySelector<HTMLElement>(`[data-report-tab="${t}"]`)!;
        const press = (key: string) => document.activeElement!.dispatchEvent(new KeyboardEvent("keydown", { key, bubbles: true }));
        tab("burndown").focus();
        press("ArrowRight");
        m.redraw.sync();
        expect(tab("velocity").getAttribute("aria-selected")).toBe("true");
        expect(document.activeElement).toBe(tab("velocity"));
        expect(root.querySelector('[role="tabpanel"]')!.getAttribute("aria-labelledby")).toBe("report-tab-velocity");
        expect(root.querySelector('[data-report-state="no-sprints"]')).not.toBeNull();
        // the sprint picker belongs to the burndown only
        expect(root.querySelector('select[name="report-sprint"]')).toBeNull();
        press("ArrowRight");
        m.redraw.sync();
        expect(document.activeElement).toBe(tab("burndown"));
        press("End");
        m.redraw.sync();
        expect(document.activeElement).toBe(tab("velocity"));
        press("Home");
        m.redraw.sync();
        expect(document.activeElement).toBe(tab("burndown"));
        press("ArrowLeft");
        m.redraw.sync();
        expect(tab("velocity").getAttribute("aria-selected")).toBe("true");
    });
});
