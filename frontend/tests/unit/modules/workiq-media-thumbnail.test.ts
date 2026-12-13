import { afterEach, describe, expect, it, vi } from "vitest";
import m from "mithril";
import { VideoPoster } from "@modules/workiq/WorkIqMedia";
import { findPictures, type Bitmap } from "@modules/workiq/WorkIqGif";

afterEach(() => vi.restoreAllMocks());

const row = () => {
    vi.spyOn(m, "redraw").mockImplementation((() => undefined) as any);
    const poster = (VideoPoster as any)({});
    return (id: string) => poster.view({ attrs: { file: { id }, icon: "video-icon" } });
};

describe("video thumbnail fallback", () => {
    it("shows the video icon when the file loads with no picture, which raises no error", () => {
        const view = row();
        view("a").attrs.onloadedmetadata({ target: { videoWidth: 0 } });
        expect(view("a").tag).toBe("i");
    });

    it("keeps the frame when there is a picture", () => {
        const view = row();
        view("a").attrs.onloadedmetadata({ target: { videoWidth: 640 } });
        expect(view("a").tag).toBe("video");
    });

    it("does not carry one file's failure to another file shown in the same row", () => {
        const view = row();
        view("a").attrs.onerror();
        expect(view("a").tag).toBe("i");
        expect(view("b").tag).toBe("video");
    });
});

/** a white bitmap with grey squares */
const sheet = (width: number, height: number, squares: Array<[number, number, number]>): Bitmap => {
    const data = new Uint8Array(width * height * 4).fill(255);
    for (const [left, top, size] of squares)
        for (let y = top; y < top + size; y++)
            for (let x = left; x < left + size; x++) data.fill(225, (y * width + x) * 4, (y * width + x) * 4 + 3);
    return { width, height, data };
};

describe("a mostly white, pale GIF frame", () => {
    // one small pale square in a 90 x 90 white frame: a single sample sees it
    const picture = sheet(90, 90, [[40, 40, 10]]);

    it("is not found on blank paper", () => {
        expect(findPictures(sheet(200, 200, []), picture)).toEqual([]);
    });

    it("is still found where it is drawn", () => {
        const spots = findPictures(sheet(200, 200, [[90, 100, 10]]), picture);
        expect(spots).toHaveLength(1);
        expect(Math.abs(spots[0].x - 50)).toBeLessThanOrEqual(5);
        expect(Math.abs(spots[0].y - 60)).toBeLessThanOrEqual(5);
    });
});
