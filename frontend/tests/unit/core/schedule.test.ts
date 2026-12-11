import { describe, expect, it } from "vitest";
import {
    buildCron,
    describeSchedule,
    isPaused,
    isScheduleActive,
    isValidCron,
    nextRun,
    nextRunOfAll,
    nextScheduledRun,
    parseCron,
    primarySchedule,
    readSchedules,
    scheduleText,
    summarizeSchedules,
    withPaused,
} from "@core/schedule";

describe("schedule", () => {
    it("reads the crons the simple picker can show", () => {
        expect(parseCron("15 * * * *")).toMatchObject({ freq: "hour", minute: 15 });
        expect(parseCron("0 6 * * *")).toMatchObject({ freq: "day", hour: 6, minute: 0 });
        expect(parseCron("30 9 * * 1,4")).toMatchObject({ freq: "week", days: [1, 4] });
        expect(parseCron("0 0 * * 7")).toMatchObject({ freq: "week", days: [0] });
        expect(parseCron("0 6 * * 1-5")).toMatchObject({ freq: "week", days: [1, 2, 3, 4, 5] });
        expect(parseCron("0 6 * * MON,THU")).toMatchObject({ freq: "week", days: [1, 4] });
        expect(parseCron("0 6 15 * *")).toMatchObject({ freq: "month", dom: 15 });
        expect(parseCron("@daily")).toMatchObject({ freq: "day", hour: 0 });
        expect(parseCron("*/15 * * * *")).toBeNull();
        expect(parseCron("0 0 1 1 *")).toBeNull();
        expect(parseCron("0 6-18 * * *")).toBeNull();
    });

    it("round-trips what it builds", () => {
        for (const c of ["15 * * * *", "0 6 * * *", "30 9 * * 1,4", "0 6 15 * *"])
            expect(buildCron(parseCron(c)!)).toBe(c);
    });

    it("validates custom crons", () => {
        expect(isValidCron("*/15 9-17 * * 1-5")).toBe(true);
        expect(isValidCron("@weekly")).toBe(true);
        expect(isValidCron("0 6 * *")).toBe(false);
        expect(isValidCron("banana")).toBe(false);
    });

    it("says it in one sentence", () => {
        expect(scheduleText("0 * * * *")).toBe("Every hour");
        expect(scheduleText("15 * * * *")).toBe("Every hour at :15");
        expect(scheduleText("0 6 * * 1-5")).toMatch(/^Weekdays at 6:00/);
        expect(scheduleText("0 6 * * 1,4")).toMatch(/^Every Monday and Thursday at 6:00/);
        expect(scheduleText("0 6 * * *", "Europe/London")).toMatch(/\(London time\)$/);
        expect(scheduleText("")).toBe("Not scheduled");
    });

    it("finds the next run in the schedule's time zone", () => {
        const from = new Date("2026-11-23T03:00:00Z"); // Monday 03:00 UTC = Sunday 22:00 in New York
        expect(nextRun("0 6 * * *", "UTC", from)?.toISOString()).toBe("2026-11-23T06:00:00.000Z");
        expect(nextRun("0 6 * * *", "America/New_York", from)?.toISOString()).toBe("2026-11-23T11:00:00.000Z");
        expect(nextRun("0 9 * * 4", "UTC", from)?.toISOString()).toBe("2026-11-26T09:00:00.000Z");
        expect(nextRun("30 * * * *", "Asia/Kolkata", from)?.toISOString()).toBe("2026-11-23T04:00:00.000Z"); // 08:30 IST is now, so 09:30
        expect(nextRun("0 0 1 * *", "UTC", from)?.toISOString()).toBe("2026-12-01T00:00:00.000Z");
        expect(nextRun("*/5 * * * *", "UTC", from)).toBeNull();
    });

    it("never throws on an empty or missing cron", () => {
        expect(nextRun("", "UTC")).toBeNull();
        expect(nextRun(null, null)).toBeNull();
        expect(nextScheduledRun(null)).toBeNull();
        expect(nextScheduledRun({ cron: "" })).toBeNull();
        expect(describeSchedule(null)).toBe("Not scheduled");
        expect(describeSchedule({ cron: "", paused: true })).toBe("Not scheduled");
        expect(scheduleText(null)).toBe("Not scheduled");
    });

    it("pauses and resumes a schedule without losing its cron or zone", () => {
        const on = { id: "main", cron: "0 6 * * *", timezone: "UTC", mode: "simple" };
        const paused = withPaused(on, true);
        expect(paused).toEqual({ ...on, paused: true });
        expect(isPaused(paused)).toBe(true);
        expect(isScheduleActive(paused)).toBe(false);
        expect(describeSchedule(paused)).toMatch(/^Paused · Every day at 6:00/);
        expect(nextScheduledRun(paused)).toBeNull();
        const resumed = withPaused(paused, false);
        expect(resumed).toEqual(on);
        expect(isScheduleActive(resumed)).toBe(true);
        // an older "off" save reads as paused, and resuming makes it simple again
        expect(isPaused({ cron: "0 6 * * *", mode: "off" })).toBe(true);
        expect(withPaused({ cron: "0 6 * * *", mode: "off" }, false).mode).toBe("simple");
    });

    it("reads an older single schedule as a one-item list and a list as it is", () => {
        expect(readSchedules({ schedule: { cron: "0 6 * * *", timezone: "UTC", mode: "simple" } })).toEqual([
            { id: "main", cron: "0 6 * * *", timezone: "UTC", mode: "simple" },
        ]);
        expect(readSchedules({ schedule: null })).toEqual([]);
        expect(readSchedules({ schedule: { cron: "" } })).toEqual([]);
        expect(readSchedules(null)).toEqual([]);
        // the list wins over the single schedule; an empty list means no schedules (manual runs only)
        expect(readSchedules({ schedule: { cron: "0 6 * * *" }, schedules: [] })).toEqual([]);
        const list = readSchedules({ schedules: [{ cron: "0 6 * * *" }, { id: "b", cron: "0 9 * * 1" }, { id: "b", cron: "0 1 * * *" }] });
        expect(list.map((s) => s.id).slice(0, 2)).toEqual(["main", "b"]);
        expect(new Set(list.map((s) => s.id)).size).toBe(3);
    });

    it("summarizes several schedules and finds the soonest next run", () => {
        const from = new Date("2026-11-23T03:00:00Z"); // Monday
        const list = [
            { id: "main", cron: "0 6 * * *", timezone: "UTC", mode: "simple" },
            { id: "b", cron: "0 4 * * *", timezone: "UTC", mode: "simple", paused: true },
            { id: "c", cron: "0 9 * * 1", timezone: "UTC", mode: "simple" },
        ];
        expect(summarizeSchedules(list)).toBe("3 schedules · 1 paused");
        expect(summarizeSchedules(list.slice(0, 1))).toMatch(/^Every day at 6:00/);
        expect(summarizeSchedules([])).toBe("Not scheduled");
        expect(nextRunOfAll(list, from)?.toISOString()).toBe("2026-11-23T06:00:00.000Z");
        expect(nextRunOfAll([list[1]!], from)).toBeNull();
        expect(primarySchedule([list[1]!, list[2]!])?.id).toBe("c");
        expect(primarySchedule([list[1]!])?.id).toBe("b");
        expect(primarySchedule([])).toBeNull();
    });
});
