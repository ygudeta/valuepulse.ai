import { describe, test, expect } from "vitest";
import { normalizeHex, hexToRgb, rgbToHex, rgbToHsv, hsvToRgb, STANDARD_COLORS } from "@elements/ColorPicker";

describe("colour picker maths", () => {
    test("hex is read in the forms people type", () => {
        expect(normalizeHex("#FF0000")).toBe("#ff0000");
        expect(normalizeHex("f00")).toBe("#ff0000");
        expect(normalizeHex("e07a3f")).toBe("#e07a3f");
        expect(normalizeHex("#12345")).toBeNull();
    });
    test("hex, rgb and hsv round-trip", () => {
        for (const hex of ["#e07a3f", "#4a86e8", "#000000", "#ffffff", "#38761d"]) {
            const [r, g, b] = hexToRgb(hex);
            expect(rgbToHex(r, g, b)).toBe(hex);
            expect(rgbToHex(...hsvToRgb(...rgbToHsv(r, g, b)))).toBe(hex);
        }
    });
    test("the standard grid is 8 rows of 10", () => {
        expect(STANDARD_COLORS).toHaveLength(8);
        expect(STANDARD_COLORS.every((row) => row.length == 10)).toBe(true);
    });
});
