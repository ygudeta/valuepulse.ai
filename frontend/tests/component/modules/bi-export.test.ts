import { describe, test, expect } from "vitest";
import { bands } from "@modules/bi/biExport";

describe("board export: slides cut between rows", () => {
    test("a short page is one slide", () => {
        expect(bands(400, 1600, [{ top: 0, bottom: 200 }, { top: 220, bottom: 400 }])).toEqual([{ top: 0, bottom: 400 }]);
    });
    test("a tall page is cut only where no widget spans the line", () => {
        // three rows of 300px on a 1000px-wide page: a slide holds ~520px, so each cut lands after a whole row
        const rows = [
            { top: 0, bottom: 300 },
            { top: 0, bottom: 300 },
            { top: 320, bottom: 620 },
            { top: 640, bottom: 940 },
        ];
        const out = bands(940, 1000, rows, 0.52);
        expect(out.length).toBeGreaterThan(1);
        for (const b of out) for (const w of rows) expect(w.top >= b.bottom - 1 || w.bottom <= b.top + 1 || (w.top >= b.top - 1 && w.bottom <= b.bottom + 1)).toBe(true);
        expect(out.at(-1)!.bottom).toBe(940);
    });
    test("a widget taller than a slide gets its own slide instead of being split", () => {
        const out = bands(1500, 1000, [{ top: 0, bottom: 1200 }, { top: 1220, bottom: 1500 }], 0.5);
        expect(out[0]).toEqual({ top: 0, bottom: 1200 });
        expect(out[1]).toEqual({ top: 1200, bottom: 1500 });
    });
});
