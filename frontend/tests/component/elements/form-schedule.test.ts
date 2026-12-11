import m from "mithril";
import { describe, expect, test, afterEach } from "vitest";
import { FormSchedule } from "@elements/FormSchedule";
import { ScheduleStatus } from "@elements/ScheduleStatus";
import { cleanupComponent, renderComponent } from "../../helpers/render";

const click = (el: Element | null | undefined) => {
    (el as HTMLElement).click();
    m.redraw.sync();
};

describe("FormSchedule (several schedules, each pausable)", () => {
    let root: HTMLElement | undefined;
    afterEach(() => root && cleanupComponent(root));

    const mount = (target: Record<string, any>) => {
        root = document.createElement("div");
        document.body.appendChild(root);
        m.mount(root, { view: () => m(FormSchedule, { target, field: "schedule", title: "Schedule" }) });
        return root;
    };

    test("a new item starts with one schedule; an older single schedule reads as a one-item list", () => {
        const fresh: Record<string, any> = { schedule: null };
        mount(fresh);
        expect(fresh.schedules).toHaveLength(1);
        expect(fresh.schedule).toBe(fresh.schedules[0]);
        m.mount(root!, null);

        const old: Record<string, any> = { schedule: { cron: "30 9 * * 1,4", timezone: "UTC", mode: "simple" } };
        mount(old);
        expect(old.schedules).toEqual([{ id: "main", cron: "30 9 * * 1,4", timezone: "UTC", mode: "simple" }]);
        expect(root!.querySelectorAll("[data-schedule-item]")).toHaveLength(1);
    });

    test("pausing keeps the cron and greys the fields; add and delete rows", () => {
        const target: Record<string, any> = { schedule: { cron: "0 6 * * *", timezone: "UTC", mode: "simple" } };
        const el = mount(target);
        click(el.querySelectorAll("[data-schedule-status] button")[1]);
        expect(target.schedules[0]).toMatchObject({ cron: "0 6 * * *", paused: true });
        expect(el.querySelector("[data-schedule-fields]")?.hasAttribute("disabled")).toBe(true);
        expect(el.querySelector("[data-schedule-summary] b")?.textContent).toMatch(/^Paused · Every day at 6:00/);

        click(el.querySelector("[data-schedule-add]"));
        expect(target.schedules).toHaveLength(2);
        expect(target.schedules[1]).toMatchObject({ cron: "0 9 * * 1" });
        // the single field is the first active schedule, for older readers
        expect(target.schedule).toBe(target.schedules[1]);

        // delete asks first
        click(el.querySelectorAll("[data-schedule-delete]")[0]);
        expect(target.schedules).toHaveLength(2);
        click(el.querySelector("[data-schedule-confirm] button"));
        expect(target.schedules).toHaveLength(1);
        click(el.querySelector("[data-schedule-delete]"));
        click(el.querySelector("[data-schedule-confirm] button"));
        expect(target.schedules).toEqual([]);
        expect(target.schedule).toBeNull();
        expect(el.querySelector("[data-schedule-none]")).not.toBeNull();
    });

    test("a list loaded later replaces the seeded one", () => {
        const target: Record<string, any> = { schedule: null, schedules: null };
        mount(target);
        target.schedules = [
            { id: "main", cron: "0 6 * * *", timezone: "UTC", mode: "simple", paused: true },
            { id: "x", cron: "0 9 * * 1", timezone: "UTC", mode: "simple" },
        ];
        m.redraw.sync();
        expect(root!.querySelectorAll("[data-schedule-item]")).toHaveLength(2);
        expect(target.schedule.id).toBe("x");
    });
});

describe("ScheduleStatus", () => {
    let root: HTMLElement | undefined;
    afterEach(() => root && cleanupComponent(root));

    test("lists several schedules and saves one flag on Pause", async () => {
        const item: Record<string, any> = {
            schedules: [
                { id: "main", cron: "0 6 * * *", timezone: "UTC", mode: "simple" },
                { id: "b", cron: "0 9 * * 1", timezone: "UTC", mode: "simple", paused: true },
            ],
        };
        let saved: any;
        root = renderComponent(ScheduleStatus, { item, save: (list: any) => ((saved = list), Promise.resolve()) });
        expect(root.querySelector("[data-schedule-lines] > b")?.textContent).toBe("2 schedules · 1 paused");
        (root.querySelector("[data-schedule-toggle]") as HTMLElement).click();
        await new Promise((r) => setTimeout(r, 0));
        expect(saved.map((s: any) => !!s.paused)).toEqual([true, true]);
        expect(saved[0].cron).toBe("0 6 * * *");
        expect(item.schedules[0].paused).toBe(true);
    });
});
