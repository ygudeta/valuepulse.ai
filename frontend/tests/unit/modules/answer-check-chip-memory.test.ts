import { describe, expect, it } from "vitest";
import { editedCondition, staleChip, type ChipEdit } from "@modules/aichats/AnswerCheck";

// A8: a chip edit is remembered for the rest of the thread. A later answer that still has the old condition is
// rerun with the edit; one that already has the edited condition is left alone.
const chip = (value: string, extra: Record<string, unknown> = {}) => ({
    kind: "filter" as const,
    label: "Filter",
    column: "height_cm",
    numeric: true,
    editable: true,
    value,
    ...extra,
});
const edits: Record<string, ChipEdit> = { "filter|height_cm": { from: "height_cm > 150", operator: ">", value: "190" } };

describe("answer check: chip edits kept for the thread", () => {
    it("writes the condition as the server does", () => {
        expect(editedCondition(chip("x"), edits["filter|height_cm"])).toBe("height_cm > 190");
        expect(editedCondition({ column: "p.publisher_name", numeric: false }, { from: "", operator: "=", value: "O'Neil" })).toBe("p.publisher_name = 'O''Neil'");
        expect(editedCondition(chip("x"), { from: "", operator: ">", value: "" })).toBe("");
    });

    it("finds a later answer that went back to the old condition", () => {
        expect(staleChip([chip("height_cm > 150")], edits)?.value).toBe("height_cm > 150");
    });

    it("leaves an answer that already uses the edit, another column, or a chip that can't be edited", () => {
        expect(staleChip([chip("height_cm > 190")], edits)).toBeUndefined();
        expect(staleChip([chip("weight_kg > 150", { column: "weight_kg" })], edits)).toBeUndefined();
        expect(staleChip([chip("height_cm > 150", { editable: false })], edits)).toBeUndefined();
        expect(staleChip([chip("height_cm > 150")], {})).toBeUndefined();
    });
});
