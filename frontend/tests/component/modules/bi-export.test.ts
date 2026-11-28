import { describe, test, expect } from "vitest";
import { filterNote } from "@modules/bi/biExport";

describe("board export: the filters on screen, in words", () => {
    const board: any = {
        filters: [
            { id: "region", label: "Region", options: [{ id: "w", label: "West" }, { id: "e", label: "East" }] },
            { id: "fare", label: "Fare" },
        ],
    };
    test("list and range filters read as people say them", () => {
        expect(filterNote(board, { region: ["w"], fare: { min: 100, max: 300 } })).toBe("Region = West; Fare 100–300");
    });
    test("no filters, no note", () => {
        expect(filterNote(board, { region: [], fare: { min: null, max: null } })).toBeUndefined();
    });
});
