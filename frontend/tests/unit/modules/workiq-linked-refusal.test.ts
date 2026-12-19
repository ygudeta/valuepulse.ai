import { describe, expect, it } from "vitest";
import { $L } from "@core/locales";
import { isEditAttempt, touchesRange } from "@modules/workiq/WorkIqLinked";

describe("edit attempts in a locked linked range", () => {
    it("treats typing, delete, paste and cut as edits", () => {
        expect(isEditAttempt({ type: "keydown", key: "a" })).toBe(true);
        expect(isEditAttempt({ type: "keydown", key: "Delete" })).toBe(true);
        expect(isEditAttempt({ type: "paste" })).toBe(true);
        expect(isEditAttempt({ type: "cut" })).toBe(true);
    });
    it("does not treat navigation or shortcuts as edits", () => {
        expect(isEditAttempt({ type: "keydown", key: "ArrowDown" })).toBe(false);
        expect(isEditAttempt({ type: "keydown", key: "c", ctrlKey: true })).toBe(false);
    });
    it("knows whether the selection touches the linked table", () => {
        expect(touchesRange("B3", "A1:D40")).toBe(true);
        expect(touchesRange("D40:F50", "A1:D40")).toBe(true);
        expect(touchesRange("F3", "A1:D40")).toBe(false);
        expect(touchesRange("B41", "A1:D40")).toBe(false);
    });
    it("has a refusal message naming the source", () => {
        expect($L.linkedRefused.replace("%s%", "Sales")).toContain("Sales");
    });
});
