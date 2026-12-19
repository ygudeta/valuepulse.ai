import { describe, expect, test } from "vitest";
import { pointTone, seriesColours } from "@modules/home/WorkPreview";

/** A26 A10: the PDF (drawn from the deck preview) shows the board's targets, reference lines and rule colours. */
describe("deck preview signals", () => {
    const s = (name: string, reference = false, pointColors: Array<string | null> | null = null) => ({ name, values: [1, 2, 3], reference, pointColors });
    test("data series and reference lines each have a colour, however many there are", () => {
        const colours = seriesColours([s("Points"), s("Wins"), s("Target", true), s("Average", true), s("Median", true), s("Extra"), s("More")]);
        expect(colours.every(Boolean)).toBe(true);
        expect(colours[0]).toBe("#3b4cca");
        expect(colours[2]).toBe("#15803d"); // the target line: the first reference colour
        expect(new Set(colours.slice(2, 5)).size).toBe(3);
        expect(colours[6]).toBe(colours[0]); // past the palette: it wraps instead of being undefined
    });
    test("a rule's tone colours its point; anything that is not a hex colour is ignored", () => {
        const ruled = s("Points", false, [null, "B91C1C", "red; background:url(x)"]);
        expect(pointTone(ruled, 0)).toBeNull();
        expect(pointTone(ruled, 1)).toBe("#B91C1C");
        expect(pointTone(ruled, 2)).toBeNull();
        expect(pointTone(s("Wins"), 1)).toBeNull();
    });
});
