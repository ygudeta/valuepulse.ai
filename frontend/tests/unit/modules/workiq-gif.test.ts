import { describe, expect, it, vi } from "vitest";
import { deflateRawSync } from "node:zlib";
import { findPictures, frameAt, gifAnimator, gifObjects, gifsInDocx, type Gif } from "@modules/workiq/WorkIqGif";

/** a zip as Word writes it: local headers, then the central directory */
function zip(files: Array<[string, Uint8Array, boolean]>) {
    const parts: Array<Buffer> = [],
        directory: Array<Buffer> = [];
    let at = 0;
    for (const [name, data, deflate] of files) {
        const packed = deflate ? deflateRawSync(data) : Buffer.from(data);
        const local = Buffer.alloc(30);
        local.writeUInt32LE(0x04034b50, 0);
        local.writeUInt16LE(deflate ? 8 : 0, 8);
        local.writeUInt32LE(packed.length, 18);
        local.writeUInt16LE(name.length, 26);
        const central = Buffer.alloc(46);
        central.writeUInt32LE(0x02014b50, 0);
        central.writeUInt16LE(deflate ? 8 : 0, 10);
        central.writeUInt32LE(packed.length, 20);
        central.writeUInt16LE(name.length, 28);
        central.writeUInt32LE(at, 42);
        parts.push(local, Buffer.from(name), packed);
        directory.push(central, Buffer.from(name));
        at += 30 + name.length + packed.length;
    }
    const end = Buffer.alloc(22);
    end.writeUInt32LE(0x06054b50, 0);
    end.writeUInt16LE(files.length, 10);
    end.writeUInt32LE(at, 16);
    const all = Buffer.concat([...parts, ...directory, end]);
    return all.buffer.slice(all.byteOffset, all.byteOffset + all.length) as ArrayBuffer;
}

/** a picture with four coloured quarters; `shift` swaps the colours, like the next frame of an animation */
function quarters(w: number, h: number, shift = 0) {
    const colours = [
        [220, 0, 0],
        [0, 160, 0],
        [0, 0, 220],
        [20, 20, 20],
    ];
    const data = new Uint8ClampedArray(w * h * 4);
    for (let y = 0; y < h; y++)
        for (let x = 0; x < w; x++)
            data.set([...colours[((x * 2 >= w ? 1 : 0) + (y * 2 >= h ? 2 : 0) + shift) % 4], 255], (y * w + x) * 4);
    return { width: w, height: h, data };
}

function paper(w: number, h: number, ...pictures: Array<[ReturnType<typeof quarters>, number, number]>) {
    const data = new Uint8Array(w * h * 4).fill(255);
    for (const [p, px, py] of pictures)
        for (let y = 0; y < p.height; y++)
            data.set(p.data.subarray(y * p.width * 4, (y + 1) * p.width * 4), ((py + y) * w + px) * 4);
    return { width: w, height: h, data };
}

describe("GIFs inside a document", () => {
    it("reads only the GIF files from a .docx, compressed or stored", async () => {
        const gif = new TextEncoder().encode("GIF89a-factory-test".repeat(20));
        const found = await gifsInDocx(
            zip([
                ["word/document.xml", new Uint8Array([1, 2, 3]), true],
                ["word/media/image1.gif", gif, true],
                ["word/media/image2.png", new Uint8Array([4]), false],
                ["word/media/image3.gif", gif, false],
            ]),
        );
        expect([...found.keys()]).toEqual(["image1.gif", "image3.gif"]);
        expect(found.get("image1.gif")).toEqual(gif);
        expect(found.get("image3.gif")).toEqual(gif);
    });

    it("holds nothing for bytes that are not a zip", async () => {
        expect((await gifsInDocx(new ArrayBuffer(64))).size).toBe(0);
    });

    it("finds each place a picture is drawn, despite the editor's slightly different pixels", () => {
        const picture = quarters(40, 30);
        const page = paper(200, 160, [picture, 17, 9], [picture, 120, 100]);
        for (let i = 0; i < page.data.length; i += 4) if (page.data[i] < 250) page.data[i] += 5;
        const spots = findPictures(page, picture);
        expect(spots).toHaveLength(2);
        expect(Math.abs(spots[0].x - 17)).toBeLessThanOrEqual(2);
        expect(Math.abs(spots[0].y - 9)).toBeLessThanOrEqual(2);
        expect(Math.abs(spots[1].x - 120)).toBeLessThanOrEqual(2);
    });

    it("finds nothing on a page without the picture, and never looks for a flat one", () => {
        expect(findPictures(paper(120, 90), quarters(40, 30))).toEqual([]);
        const white = { width: 40, height: 30, data: new Uint8ClampedArray(40 * 30 * 4).fill(255) };
        expect(findPictures(paper(120, 90), white)).toEqual([]);
    });

    it("loops through the frames by their own delays", () => {
        expect([0, 99, 100, 299, 300, 400].map((t) => frameAt([100, 200], t))).toEqual([0, 0, 1, 1, 0, 1]);
    });

    it("lists the GIF pictures of a document, also inside a table", () => {
        const picture = { type: "image", media: "image1.gif", w: 180, h: 120 };
        const doc = {
            blocks: [
                { objects: [{ type: "image", media: "image2.png", w: 9, h: 9 }] },
                { type: "table", rows: [{ cells: [{ blocks: [{ objects: [picture] }] }] }] },
            ],
        };
        expect(gifObjects(doc)).toEqual([{ media: "image1.gif", w: 180, h: 120 }]);
    });
});

describe("GIF playback over the editor's page picture (WebGPU)", () => {
    const setup = () => {
        const writes: Array<{ to: any; data: Uint8Array; size: any }> = [];
        class GPUQueue {
            writeTexture(to: any, data: Uint8Array, _layout: unknown, size: any) {
                writes.push({ to, data, size });
            }
        }
        const win = { GPUQueue, Uint8Array, document: { hidden: false } } as any;
        const repaint = vi.fn();
        const animator = gifAnimator(repaint);
        animator.attach(win);
        const gif: Gif = {
            width: 80,
            height: 60,
            durations: [100, 100],
            render: (frame, w, h) => quarters(w, h, frame).data,
        };
        // a 400x400 page picture of a 200-unit page: the 40x30 picture is 80x60 pixels
        animator.show([gif], { pageWidths: [200], sizes: [{ w: 40, h: 30 }] });
        const texture = {};
        const queue = new win.GPUQueue();
        const upload = (page: ReturnType<typeof paper>, origin = { x: 0, y: 0 }) =>
            queue.writeTexture({ texture, origin }, page.data, { bytesPerRow: page.width * 4 }, {
                width: page.width,
                height: page.height,
            });
        return { writes, repaint, animator, upload };
    };

    it("redraws only the picture's rectangle with the frame that is due, then asks for a repaint", () => {
        vi.useFakeTimers();
        const { writes, repaint, animator, upload } = setup();
        upload(paper(400, 400, [quarters(80, 60), 60, 100]));
        vi.advanceTimersByTime(200);
        writes.length = 0;
        repaint.mockClear();

        animator.tick(1000); // frame 0: what the page already shows, or the frame after the last one drawn
        animator.tick(1100);
        expect(writes.at(-1)!.size).toMatchObject({ width: 80, height: 60 });
        expect(Math.abs(writes.at(-1)!.to.origin.x - 60)).toBeLessThanOrEqual(3);
        expect(Math.abs(writes.at(-1)!.to.origin.y - 100)).toBeLessThanOrEqual(3);
        expect([...writes.at(-1)!.data.subarray(0, 3)]).toEqual([0, 160, 0]);
        expect(repaint).toHaveBeenCalled();
        expect(animator.playing()).toBe(1);
        animator.stop();
        vi.useRealTimers();
    });

    it("stops drawing when the editor changes only part of that page picture", () => {
        vi.useFakeTimers();
        const { writes, animator, upload } = setup();
        upload(paper(400, 400, [quarters(80, 60), 60, 100]));
        vi.advanceTimersByTime(200);
        upload(paper(400, 400), { x: 0, y: 50 });
        writes.length = 0;
        vi.advanceTimersByTime(500);
        expect(writes).toHaveLength(0);
        expect(animator.playing()).toBe(0);
        animator.stop();
        vi.useRealTimers();
    });
});
