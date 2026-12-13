/**
 * Animated GIFs inside a Word document. The editor draws each page as one picture and shows only a GIF's first
 * frame. It runs in a same-origin frame, so WorkIQ watches the page pictures it hands to the graphics card, finds the
 * GIF's first frame in them, and then redraws just that rectangle, frame by frame. Menus, selection and scrolling stay
 * the editor's own, and the document is never changed. Where this cannot work (a cropped or rotated picture, a browser
 * without ImageDecoder) the GIF stays on its first frame.
 */

/** RGBA pixels */
export type Bitmap = { width: number; height: number; data: Uint8Array | Uint8ClampedArray };
export type Spot = { x: number; y: number };

/** The GIF files a saved .docx holds (a .docx is a zip file). */
export async function gifsInDocx(docx: ArrayBuffer): Promise<Map<string, Uint8Array>> {
    const found = new Map<string, Uint8Array>();
    const view = new DataView(docx);
    let end = docx.byteLength - 22;
    while (end >= 0 && view.getUint32(end, true) != 0x06054b50) end--;
    if (end < 0) return found;
    let at = view.getUint32(end + 16, true);
    for (let n = view.getUint16(end + 10, true); n > 0; n--) {
        const method = view.getUint16(at + 10, true),
            size = view.getUint32(at + 20, true),
            nameLength = view.getUint16(at + 28, true),
            local = view.getUint32(at + 42, true);
        const name = new TextDecoder().decode(new Uint8Array(docx, at + 46, nameLength));
        at += 46 + nameLength + view.getUint16(at + 30, true) + view.getUint16(at + 32, true);
        if (!/^word\/media\/[^/]+\.gif$/i.test(name)) continue;
        const start = local + 30 + view.getUint16(local + 26, true) + view.getUint16(local + 28, true);
        const packed = new Uint8Array(docx, start, size);
        const bytes =
            method == 0
                ? packed.slice()
                : new Uint8Array(
                      await new Response(
                          new Blob([packed.slice()]).stream().pipeThrough(new DecompressionStream("deflate-raw")),
                      ).arrayBuffer(),
                  );
        found.set(name.slice("word/media/".length), bytes);
    }
    return found;
}

/**
 * Every place the picture is drawn on the page. A spread of its pixels is compared, with room for the editor's own
 * scaling. A picture of one flat colour is never looked for: it would be "found" all over an empty page.
 */
export function findPictures(page: Bitmap, picture: Bitmap): Array<Spot> {
    const { width: w, height: h } = picture;
    if (w < 8 || h < 8 || w > page.width || h > page.height) return [];
    const samples: Array<{ x: number; y: number; at: number; contrast: number }> = [];
    for (let j = 0; j < 9; j++)
        for (let i = 0; i < 9; i++) {
            const x = Math.floor(((i + 0.5) * w) / 9),
                y = Math.floor(((j + 0.5) * h) / 9),
                at = (y * w + x) * 4;
            const d = picture.data;
            samples.push({ x, y, at, contrast: 765 - d[at] - d[at + 1] - d[at + 2] });
        }
    // the least white pixels first: blank paper is ruled out at once
    samples.sort((a, b) => b.contrast - a.contrast);
    if (samples[0].contrast - samples[samples.length - 1].contrast < 48) return [];
    const limit = 14 * 3,
        first = 8;
    // the samples that are not blank paper: they must match by themselves, or a pale picture that is mostly white
    // would be "found" on an empty page and painted over it
    const ink = samples.filter((s) => s.contrast > limit).length;
    const difference = (x: number, y: number, from: number, to: number) => {
        let sum = 0;
        for (let k = from; k < to; k++) {
            const s = samples[k],
                p = ((y + s.y) * page.width + x + s.x) * 4;
            sum +=
                Math.abs(page.data[p] - picture.data[s.at]) +
                Math.abs(page.data[p + 1] - picture.data[s.at + 1]) +
                Math.abs(page.data[p + 2] - picture.data[s.at + 2]);
        }
        return sum;
    };
    const hits: Array<Spot & { score: number }> = [];
    for (let y = 0; y <= page.height - h; y++)
        for (let x = 0; x <= page.width - w; x++) {
            // most of a page is ruled out by one pixel
            if (difference(x, y, 0, 1) > limit * first) continue;
            const head = difference(x, y, 0, first);
            if (head > limit * first) continue;
            const score = (head + difference(x, y, first, samples.length)) / samples.length;
            if (score > limit || difference(x, y, 0, ink) > limit * ink) continue;
            // neighbouring positions are the same picture: keep the closest match
            const near = hits.find((o) => Math.abs(o.x - x) < w / 2 && Math.abs(o.y - y) < h / 2);
            if (!near) hits.push({ x, y, score });
            else if (score < near.score) Object.assign(near, { x, y, score });
        }
    return hits.map(({ x, y }) => ({ x, y }));
}

/** which frame shows at this moment of a looping animation */
export function frameAt(durations: Array<number>, elapsed: number) {
    let t = elapsed % durations.reduce((a, b) => a + b, 0);
    for (let i = 0; i < durations.length; i++) {
        if (t < durations[i]) return i;
        t -= durations[i];
    }
    return 0;
}

type PageTexture = {
    bitmap: Bitmap;
    put: (x: number, y: number, w: number, h: number, rgba: Uint8ClampedArray) => void;
    /** null until searched */
    hits: Array<Spot & { gif: Gif; w: number; h: number; drawn: number }> | null;
};
export type Gif = {
    width: number;
    height: number;
    durations: Array<number>;
    /** a frame as RGBA pixels at the size it is drawn on the page */
    render: (frame: number, w: number, h: number) => Uint8ClampedArray;
    close?: () => void;
};
/** how big each GIF is shown, in the page's own units */
export type Shown = { pageWidths: Array<number>; sizes: Array<{ w: number; h: number }> };

/** Tells a frame apart as a page picture: smaller uploads are letters and icons. */
const PAGE_MIN = 300;
/** memory kept for page pictures: the pages near the screen, on a high-density display too */
const KEEP_BYTES = 64e6;

/**
 * Watches one editor window's picture uploads (WebGPU or WebGL) and plays the given GIFs inside them. Call `attach`
 * when the frame has loaded, before the document is drawn.
 */
export function gifAnimator(repaint: (win: Window) => void = (w: any) => w.dispatchEvent(new w.Event("pageshow"))) {
    const pages = new Map<unknown, PageTexture>();
    let gifs: Array<Gif> = [],
        shown: Shown = { pageWidths: [], sizes: [] },
        win: any = null,
        uploadedAt = 0,
        still = false;
    const forget = (key: unknown) => pages.delete(key);
    const keep = (key: unknown, bitmap: Bitmap, put: PageTexture["put"]) => {
        pages.delete(key);
        pages.set(key, { bitmap, put, hits: null });
        let held = [...pages.values()].reduce((n, p) => n + p.bitmap.data.length, 0);
        for (const [old, page] of pages) {
            if (held <= KEEP_BYTES || pages.size == 1) break;
            held -= page.bitmap.data.length;
            pages.delete(old);
        }
        uploadedAt = Date.now();
    };
    /** tightly packed copy: the editor's memory is reused after the upload returns */
    const copy = (data: ArrayBufferView | ArrayBuffer, offset: number, stride: number, w: number, h: number) => {
        const all = ArrayBuffer.isView(data)
            ? new Uint8Array(data.buffer, data.byteOffset, data.byteLength)
            : new Uint8Array(data);
        const out = new Uint8Array(w * h * 4);
        for (let y = 0; y < h; y++)
            out.set(all.subarray(offset + y * stride, offset + y * stride + w * 4), y * w * 4);
        return out;
    };

    const hookWebGL = (W: any) => {
        const proto = W.WebGL2RenderingContext?.prototype;
        if (!proto) return;
        const upload = proto.texSubImage2D,
            remove = proto.deleteTexture;
        proto.texSubImage2D = function (this: any, ...a: Array<any>) {
            const result = upload.apply(this, a);
            // (target, level, x, y, width, height, RGBA, UNSIGNED_BYTE, pixels, offset?)
            const [target, level, x, y, w, h, format, type, pixels, from] = a;
            if (a.length < 9 || target != 0x0de1 || level != 0) return result;
            const texture = this.getParameter(0x8069);
            if (x == 0 && y == 0 && w >= PAGE_MIN && h >= PAGE_MIN && format == 0x1908 && type == 0x1401 && pixels?.buffer) {
                const stride = (this.getParameter(0x0cf2) || w) * 4;
                keep(texture, { width: w, height: h, data: copy(pixels, from ?? 0, stride, w, h) }, (px, py, pw, ph, rgba) => {
                    // the editor's own GL state is put back as it was
                    const settings = [0x0cf2, 0x0cf3, 0x0cf4, 0x0cf5].map((n) => [n, this.getParameter(n)]);
                    const bound = this.getParameter(0x8069),
                        buffer = this.getParameter(0x88ef);
                    this.bindBuffer(0x88ec, null);
                    this.bindTexture(0x0de1, texture);
                    for (const [n] of settings) this.pixelStorei(n, n == 0x0cf5 ? 4 : 0);
                    upload.call(this, 0x0de1, 0, px, py, pw, ph, 0x1908, 0x1401, new W.Uint8Array(rgba));
                    for (const [n, v] of settings) this.pixelStorei(n, v);
                    this.bindTexture(0x0de1, bound);
                    this.bindBuffer(0x88ec, buffer);
                });
            } else forget(texture); // part of a page changed: what was kept is out of date
            return result;
        };
        proto.deleteTexture = function (this: any, texture: unknown) {
            forget(texture);
            return remove.call(this, texture);
        };
    };

    const hookWebGPU = (W: any) => {
        const proto = W.GPUQueue?.prototype;
        if (!proto) return;
        const upload = proto.writeTexture;
        proto.writeTexture = function (this: any, to: any, data: any, layout: any, size: any) {
            const result = upload.call(this, to, data, layout, size);
            const w = size?.width ?? size?.[0],
                h = size?.height ?? size?.[1];
            const x = to.origin?.x ?? to.origin?.[0] ?? 0,
                y = to.origin?.y ?? to.origin?.[1] ?? 0;
            if (!to.mipLevel && x == 0 && y == 0 && w >= PAGE_MIN && h >= PAGE_MIN && layout.bytesPerRow >= w * 4) {
                // `offset` counts from the start of the view that was passed
                const bitmap = { width: w, height: h, data: copy(data, layout.offset ?? 0, layout.bytesPerRow, w, h) };
                keep(to.texture, bitmap, (px, py, pw, ph, rgba) =>
                    upload.call(
                        this,
                        { texture: to.texture, origin: { x: px, y: py } },
                        new W.Uint8Array(rgba),
                        { bytesPerRow: pw * 4, rowsPerImage: ph },
                        { width: pw, height: ph, depthOrArrayLayers: 1 },
                    ),
                );
            } else forget(to.texture);
            return result;
        };
        const texture = W.GPUTexture?.prototype;
        const destroy = texture?.destroy;
        if (destroy)
            texture.destroy = function (this: unknown) {
                forget(this);
                return destroy.call(this);
            };
    };

    const search = (page: PageTexture) => {
        page.hits = [];
        for (const pageWidth of shown.pageWidths) {
            // pixels per page unit, from how wide this page picture is
            const k = page.bitmap.width / pageWidth;
            for (const gif of gifs)
                for (const size of shown.sizes) {
                    const w = Math.round(size.w * k),
                        h = Math.round(size.h * k);
                    if (!(w > 0 && h > 0 && w <= page.bitmap.width && h <= page.bitmap.height)) continue;
                    const first = { width: w, height: h, data: gif.render(0, w, h) };
                    for (const spot of findPictures(page.bitmap, first))
                        if (!page.hits.some((o) => Math.abs(o.x - spot.x) < w / 2 && Math.abs(o.y - spot.y) < h / 2))
                            page.hits.push({ ...spot, gif, w, h, drawn: 0 });
                }
        }
    };

    /** draw whatever frame is due; `now` in milliseconds */
    const tick = (now = Date.now()) => {
        if (!gifs.length || !shown.pageWidths.length || win?.document?.hidden) return;
        // while someone types, pages are redrawn many times a second: search once it pauses
        const settled = Date.now() - uploadedAt >= 150;
        let drew = false;
        for (const page of pages.values()) {
            if (!page.hits) {
                if (!settled) continue;
                search(page);
            }
            for (const hit of page.hits!) {
                // paused: the first frame, the same still picture the editor draws itself
                const frame = still ? 0 : frameAt(hit.gif.durations, now);
                if (frame == hit.drawn) continue;
                page.put(hit.x, hit.y, hit.w, hit.h, hit.gif.render(frame, hit.w, hit.h));
                hit.drawn = frame;
                drew = true;
            }
        }
        if (drew) repaint(win);
    };
    const timer = setInterval(() => tick(), 40);

    return {
        attach(frame: Window) {
            const W = frame as any;
            win = W;
            if (W.__workiqGif) return;
            W.__workiqGif = true;
            pages.clear();
            hookWebGPU(W);
            hookWebGL(W);
        },
        show(next: Array<Gif>, how: Shown) {
            if (next.length == gifs.length && next.every((g, i) => g == gifs[i]) && JSON.stringify(how) == JSON.stringify(shown))
                return;
            gifs = next;
            shown = how;
            for (const page of pages.values()) page.hits = null;
        },
        tick,
        /** pause every GIF on its first frame, or play them again */
        still(value: boolean) {
            still = value;
            tick();
        },
        /** how many pictures are playing */
        playing: () => [...pages.values()].reduce((n, p) => n + (p.hits?.length ?? 0), 0),
        /** the frames belong to whoever decoded them, who closes them */
        stop() {
            clearInterval(timer);
            pages.clear();
            gifs = [];
        },
    };
}

export const canDecodeGif = () => typeof (globalThis as any).ImageDecoder == "function";

/** A GIF's frames. Null for a single-frame GIF (nothing to play) or where the browser cannot decode one. */
export async function decodeGif(bytes: Uint8Array): Promise<Gif | null> {
    if (!canDecodeGif()) return null;
    const decoder = new (globalThis as any).ImageDecoder({ data: bytes, type: "image/gif" });
    await decoder.tracks.ready;
    await decoder.completed;
    const count = Math.min(decoder.tracks.selectedTrack?.frameCount ?? 0, 600);
    if (count < 2) return (decoder.close(), null);
    const frames: Array<any> = [];
    for (let i = 0; i < count; i++) frames.push((await decoder.decode({ frameIndex: i })).image);
    decoder.close();
    const width = frames[0].displayWidth,
        height = frames[0].displayHeight;
    const canvas = document.createElement("canvas");
    const cache = new Map<string, Uint8ClampedArray>();
    let cached = 0;
    return {
        width,
        height,
        // like browsers: a delay too small to see is shown for 100 ms
        durations: frames.map((f) => (f.duration > 10000 ? f.duration / 1000 : 100)),
        render(frame, w, h) {
            const key = `${frame}:${w}x${h}`;
            let out = cache.get(key);
            if (out) return out;
            canvas.width = w;
            canvas.height = h;
            const ctx = canvas.getContext("2d", { willReadFrequently: true })!;
            // the page is white under a transparent GIF
            ctx.fillStyle = "#fff";
            ctx.fillRect(0, 0, w, h);
            ctx.drawImage(frames[frame], 0, 0, w, h);
            out = ctx.getImageData(0, 0, w, h).data;
            if (cached + out.length <= 48e6) (cache.set(key, out), (cached += out.length));
            return out;
        },
        close: () => frames.forEach((f) => f.close()),
    };
}

/** the pictures the open document shows that are GIFs, with their sizes (tables and text boxes included) */
export function gifObjects(doc: unknown): Array<{ media: string; w: number; h: number }> {
    const out: Array<{ media: string; w: number; h: number }> = [];
    const walk = (v: any) => {
        if (!v || typeof v != "object") return;
        if (v.type == "image" && /\.gif$/i.test(v.media ?? "")) out.push({ media: v.media, w: v.w, h: v.h });
        Object.values(v).forEach(walk);
    };
    walk(doc);
    return out;
}

/**
 * Keeps an animator up to date with the open document: which GIFs it shows and how big. Their bytes come from the
 * saved document, so this works for everyone who can open it, after a reload, and for a picture that was pasted in.
 */
export function followGifs(source: {
    /** the Word editor, when one is loaded */
    editor: () => { docInspect?: (p: unknown) => Promise<any> } | undefined;
    /** the open document's id */
    doc: () => string | undefined;
    content: (id: string) => Promise<ArrayBuffer>;
    /** the pause control has to appear, go or change */
    changed?: () => void;
}) {
    const animator = gifAnimator();
    // someone who asks their system for less motion starts paused, and can still press play
    const motion = globalThis.matchMedia?.("(prefers-reduced-motion: reduce)");
    let chosen: boolean | null = null,
        any = false;
    const paused = () => chosen ?? !!motion?.matches;
    const apply = () => {
        animator.still(paused());
        source.changed?.();
    };
    animator.still(paused());
    motion?.addEventListener?.("change", apply);
    const found = (value: boolean) => {
        if (value == any) return;
        any = value;
        source.changed?.();
    };
    const known = new Map<string, Gif | null>();
    let of: string | undefined,
        readAt = 0,
        busy = false,
        stopped = false;
    /** decoded frames are held outside the script's memory: they are freed only when closed */
    const drop = () => {
        animator.show([], { pageWidths: [], sizes: [] });
        known.forEach((g) => g?.close?.());
        known.clear();
        found(false);
    };
    const look = async () => {
        const id = source.doc(),
            editor = source.editor();
        if (busy || !id || !editor?.docInspect || !canDecodeGif() || document.hidden) return;
        busy = true;
        try {
            const d = await editor.docInspect({});
            if (stopped) return;
            const objects = gifObjects(d);
            if (id != of) {
                of = id;
                drop();
                readAt = 0;
            }
            // a picture not read yet: read the saved document again (not saved yet: try again shortly)
            if (objects.some((o) => !known.has(o.media)) && Date.now() - readAt > 4000) {
                readAt = Date.now();
                for (const [name, bytes] of await gifsInDocx(await source.content(id)))
                    if (!known.has(name)) {
                        const gif = await decodeGif(bytes).catch(() => null);
                        if (stopped) return void gif?.close?.();
                        known.set(name, gif);
                    }
            }
            if (stopped) return;
            const gifs = objects.length ? [...known.values()].filter((g): g is Gif => !!g) : [];
            const sizes = [...new Map(objects.map((o) => [`${o.w}x${o.h}`, { w: o.w, h: o.h }])).values()];
            const widths = (d?.sections ?? []).map((s: any) => s?.props?.pageW).filter((w: unknown) => Number(w) > 0);
            animator.show(gifs, { pageWidths: widths.length ? [...new Set<number>(widths)] : [612], sizes });
            found(gifs.length > 0);
        } catch {
            /* the editor is closing or reloading: the next look tries again */
        } finally {
            busy = false;
        }
    };
    const timer = setInterval(look, 1000);
    return {
        attach: animator.attach,
        /** does the open document hold a GIF that moves */
        animated: () => any,
        paused,
        toggle() {
            chosen = !paused();
            apply();
        },
        stop() {
            motion?.removeEventListener?.("change", apply);
            stopped = true;
            clearInterval(timer);
            drop();
            animator.stop();
        },
    };
}
