import { describe, expect, it } from "vitest";
import { canConfirmShift, clashText, describeEvent, effortChange, parentChoices, shiftDates, shiftPayload, type Event, type ShiftLine } from "@modules/work/model";

const event = (over: Partial<Event>): Event => ({ id: "1", at: "", itemId: "5", actor: { id: "10", name: "Olive Owner", kind: "person" }, credential: "session", type: "field", ...over });
const line = (over: Partial<ShiftLine>): ShiftLine => ({ id: "7", key: "FT-7", title: "Build", canChange: true, oldStart: "2027-03-06", oldDue: "2027-03-10", newStart: "2027-03-08", newDue: "2027-03-12", ...over });

describe("Work phase 2 on screen", () => {
    it("clears the effort when the box is emptied and sends hours otherwise", () => {
        expect(effortChange("")).toEqual({ clearEffort: true });
        expect(effortChange(" ")).toEqual({ clearEffort: true });
        expect(effortChange("6.5")).toEqual({ effortHours: 6.5 });
    });

    it("words the date warning and every line of the shift list", () => {
        expect(clashText({ blockerId: "1", blockerKey: "FT-1", blockerDue: "2027-03-08", dependentKey: "FT-2", dependentStart: "2027-03-06" })).toBe(
            "FT-2 starts 2027-03-06, but FT-1 is due 2027-03-08.",
        );
        expect(shiftDates(line({}))).toBe("start 2027-03-06 to 2027-03-08, due 2027-03-10 to 2027-03-12");
        // a milestone has only a due date
        expect(shiftDates(line({ oldStart: null, newStart: null, oldDue: "2027-03-07", newDue: "2027-03-09" }))).toBe("due 2027-03-07 to 2027-03-09");
    });

    it("offers Confirm only when every listed item may move, and sends back exactly what was shown", () => {
        expect(canConfirmShift(null)).toBe(false);
        expect(canConfirmShift([])).toBe(false);
        expect(canConfirmShift([line({}), line({ id: "8", canChange: false })])).toBe(false);
        expect(canConfirmShift([line({}), line({ id: "8" })])).toBe(true);
        expect(shiftPayload([line({ oldStart: undefined })])).toEqual({ items: [{ id: "7", oldStart: null, oldDue: "2027-03-10", newStart: "2027-03-08", newDue: "2027-03-12" }] });
    });

    it("never offers an item, or one of its own subtasks, or another project's item as its parent", () => {
        const all = [
            { id: "1", projectId: "p", parent: null },
            { id: "2", projectId: "p", parent: { id: "1", key: "FT-1", title: "" } },
            { id: "3", projectId: "p", parent: { id: "2", key: "FT-2", title: "" } },
            { id: "4", projectId: "p", parent: null },
            { id: "5", projectId: "q", parent: null },
        ];
        expect(parentChoices(all, all[1]).map((x) => x.id)).toEqual(["1", "4"]);
    });

    it("tells the history of dependencies, projects, repeats and subtasks in plain words", () => {
        expect(describeEvent(event({ type: "dependency.added", field: "blocked by", newValue: "FT-1" }))).toBe("made it wait on FT-1");
        expect(describeEvent(event({ type: "dependency.added", field: "blocking", newValue: "FT-2" }))).toBe("made FT-2 wait on it");
        expect(describeEvent(event({ type: "dependency.removed", field: "blocked by", oldValue: "FT-1" }))).toBe("stopped it waiting on FT-1");
        expect(describeEvent(event({ type: "project.added", field: "project", newValue: "Second" }))).toBe("added it to the project Second");
        expect(describeEvent(event({ type: "project.removed", field: "project", oldValue: "Second" }))).toBe("removed it from the project Second");
        expect(describeEvent(event({ type: "repeat", field: "next", newValue: "FT-9" }))).toBe("made the next repeat, FT-9");
        expect(describeEvent(event({ type: "repeat", field: "previous", newValue: "FT-3" }))).toBe("made it as the next repeat of FT-3");
        expect(describeEvent(event({ field: "subtask", newValue: "Draft" }))).toBe("added the subtask “Draft”");
        expect(describeEvent(event({ field: "start date", newValue: "2027-03-06" }))).toBe("set start date to “2027-03-06”");
        expect(describeEvent(event({ field: "effort", oldValue: "4" }))).toBe("cleared effort (was “4”)");
        expect(describeEvent(event({ field: "due date", oldValue: "2027-03-06", newValue: "2027-03-08" }))).toBe("changed due date from “2027-03-06” to “2027-03-08”");
    });
});
