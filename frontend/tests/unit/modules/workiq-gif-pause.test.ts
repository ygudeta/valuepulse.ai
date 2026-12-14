import { afterEach, describe, expect, it, vi } from "vitest";
import { followGifs, gifAnimator, type Gif } from "@modules/workiq/WorkIqGif";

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
    return data;
}

function animated() {
    const writes: Array<Uint8Array> = [];
    class GPUQueue {
        writeTexture(_to: unknown, data: Uint8Array) {
            writes.push(data);
        }
    }
    const win = { GPUQueue, Uint8Array, document: { hidden: false } } as any;
    const animator = gifAnimator(() => undefined);
    animator.attach(win);
    const gif: Gif = { width: 80, height: 60, durations: [100, 100], render: (f, w, h) => quarters(w, h, f) };
    animator.show([gif], { pageWidths: [400], sizes: [{ w: 80, h: 60 }] });
    // a white 400x400 page with the first frame at (60, 100)
    const page = new Uint8Array(400 * 400 * 4).fill(255);
    const first = quarters(80, 60);
    for (let y = 0; y < 60; y++) page.set(first.subarray(y * 320, (y + 1) * 320), ((100 + y) * 400 + 60) * 4);
    new win.GPUQueue().writeTexture({ texture: {}, origin: { x: 0, y: 0 } }, page, { bytesPerRow: 1600 }, {
        width: 400,
        height: 400,
    });
    vi.advanceTimersByTime(200);
    return { animator, writes };
}

describe("pausing a GIF inside a document", () => {
    afterEach(() => {
        vi.useRealTimers();
        vi.unstubAllGlobals();
    });

    it("goes back to the first frame and stays there, then plays again", () => {
        vi.useFakeTimers();
        const { animator, writes } = animated();
        animator.tick(1100); // the second frame is on the page
        animator.still(true);
        expect([...writes.at(-1)!.subarray(0, 3)]).toEqual([220, 0, 0]);
        writes.length = 0;
        vi.advanceTimersByTime(1000);
        animator.tick(1100);
        expect(writes).toHaveLength(0);

        animator.still(false);
        animator.tick(1300);
        animator.tick(1400);
        expect(writes.length).toBeGreaterThan(0);
        animator.stop();
    });

    it("starts paused for someone who asks for reduced motion, and they can still play it", () => {
        vi.stubGlobal("matchMedia", (q: string) => ({ matches: q.includes("reduce") }));
        const changed = vi.fn();
        const gifs = followGifs({ editor: () => undefined, doc: () => undefined, content: vi.fn(), changed });
        expect(gifs.paused()).toBe(true);
        gifs.toggle();
        expect(gifs.paused()).toBe(false);
        expect(changed).toHaveBeenCalled();
        gifs.stop();
    });

    it("plays by default, and has no control until a moving GIF is found", () => {
        vi.stubGlobal("matchMedia", () => ({ matches: false }));
        const gifs = followGifs({ editor: () => undefined, doc: () => undefined, content: vi.fn() });
        expect(gifs.paused()).toBe(false);
        expect(gifs.animated()).toBe(false);
        gifs.stop();
    });
});
