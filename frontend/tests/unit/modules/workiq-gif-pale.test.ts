import { describe, expect, it } from "vitest";
import { findPictures } from "@modules/workiq/WorkIqGif";

/** a mostly white picture with three small pale marks on the spots findPictures samples (a 9x9 grid) */
function sparse() {
    const data = new Uint8ClampedArray(90 * 90 * 4).fill(255);
    for (const at of [5, 45, 85])
        for (let y = at - 2; y <= at + 2; y++)
            for (let x = at - 2; x <= at + 2; x++) data.set([235, 235, 235], (y * 90 + x) * 4);
    return { width: 90, height: 90, data };
}

const blank = () => ({ width: 200, height: 160, data: new Uint8ClampedArray(200 * 160 * 4).fill(255) });

describe("a GIF whose first frame is pale and mostly white", () => {
    it("is not found on blank paper, so nothing is painted over an empty page", () => {
        expect(findPictures(blank(), sparse())).toEqual([]);
    });

    it("is still found where it is drawn", () => {
        const picture = sparse(),
            page = blank();
        for (let y = 0; y < 90; y++)
            page.data.set(picture.data.subarray(y * 90 * 4, (y + 1) * 90 * 4), ((40 + y) * 200 + 60) * 4);
        const spots = findPictures(page, picture);
        expect(spots).toHaveLength(1);
        expect(Math.abs(spots[0].x - 60)).toBeLessThanOrEqual(2);
        expect(Math.abs(spots[0].y - 40)).toBeLessThanOrEqual(2);
    });
});
