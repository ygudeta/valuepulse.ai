/**
 * Pure rules for a drawing's shapes: what may be loaded or saved, what Mermaid text may contain before it is drawn, and
 * how redrawn Mermaid keeps the layout people set. No React, no Excalidraw, no network.
 */

export type Element = Record<string, any>;
export type Scene = { elements: Element[]; appState: Record<string, any>; files: Record<string, any> };

/** Links and embedded pages would leave the workspace: they are dropped on the way in and on the way out. */
export const cleanElements = (elements: readonly Element[]): Element[] =>
    elements.filter((e) => e.type != "iframe" && e.type != "embeddable").map((e) => (e.link ? { ...e, link: null } : e));

/** Pictures inside a drawing must be in the file itself; an address would be fetched from outside. */
export const cleanFiles = (files: Record<string, any> | null | undefined): Record<string, any> =>
    Object.fromEntries(Object.entries(files ?? {}).filter(([, f]) => String(f?.dataURL ?? "").startsWith("data:")));

/**
 * The editor's own dialogs (help, text-to-diagram, its export screens) link to outside sites or aren't offered here, and
 * a key press can open them, so they are closed as they open. Picking another element to link to stays.
 */
export const blockedDialog = (state: { openDialog?: { name: string } | null }): boolean =>
    !!state.openDialog && state.openDialog.name != "elementLinkSelector";

/** Ctrl/Cmd+F opens the editor's sidebar: searching stays, its public-library tab does not. */
export const blockedSidebar = (state: { openSidebar?: { tab?: string } | null }): boolean =>
    !!state.openSidebar && state.openSidebar.tab != "search";

/**
 * What the editor may do with a paste. Text comes back to be added as plain text: left alone, the editor renders
 * Mermaid text in the app's page, where it can call other hosts. Pasted shapes are cleaned in place (the editor goes on
 * to use the same object).
 */
export const pasteAsText = (data: { text?: string; elements?: readonly Element[]; files?: any }): string | null => {
    if (data.elements) {
        data.elements = cleanElements(data.elements);
        data.files = cleanFiles(data.files);
        return null;
    }
    return data.text || null;
};

/**
 * The editor downloads the pictures that pasted web content points at, without asking onPaste first. The pasted HTML is
 * only scanned as text, never parsed into a document, and the scan fails closed: any picture whose address isn't
 * embedded data (or that offers a srcset) counts as one that would be fetched.
 */
export const fetchesPictures = (html: string): boolean =>
    !!html &&
    [...html.matchAll(/<(?:img|source|image)\b[^>]*>/gi)].some(([tag]) => {
        if (/[\s/](?:srcset|href|xlink:href)\s*=/i.test(tag)) return true;
        const src = /[\s/]src\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s>]+))/i.exec(tag);
        const value = (src?.[1] ?? src?.[2] ?? src?.[3] ?? "").trim().toLowerCase();
        return value != "" && !value.startsWith("data:");
    });

/** Tags that could show or fetch something, removed until none is left (a removal can join the halves of another). */
const UNSAFE_TAG =
    /<\/?(?:a|img|image|iframe|frame|video|audio|source|track|picture|link|style|script|object|embed|svg|use|input|body|table|td|div|span)\b[^>]*>?/gi;
const withoutTags = (text: string): string => {
    let before: string;
    do {
        before = text;
        text = text.replace(UNSAFE_TAG, "");
    } while (text !== before);
    return text;
};

/**
 * Only plain photo formats may be dropped on the canvas. A scene, library, PNG or SVG file can carry a whole drawing
 * whose pictures are web addresses. (The image tool still adds any picture.)
 */
export const droppable = (files: ArrayLike<{ type: string }>): boolean =>
    Array.from(files).every((f) => /^image\/(jpeg|gif|webp)$/.test(f.type));

/** Mermaid 11.17 puts the render's id in front of every element id; the converter looks them up without it. */
export const unprefixIds = (svg: string, renderId: string): string => svg.split(` id="${renderId}-`).join(' id="');

/** An SVG element as XML. outerHTML writes HTML entities (&nbsp;), which an SVG file may not contain. */
export const svgText = (svg: Node): string => new XMLSerializer().serializeToString(svg);

/**
 * Gives the editor's own buttons the names a screen reader needs: the menu button has none, and the zoom button's
 * name ("Reset zoom") does not contain the percentage it shows.
 */
export const nameControls = (root: ParentNode): void => {
    root.querySelectorAll<HTMLElement>("button.main-menu-trigger").forEach((b) => {
        if (!b.getAttribute("aria-label") && !b.textContent?.trim()) b.setAttribute("aria-label", "Canvas menu");
    });
    root.querySelectorAll<HTMLElement>("button.reset-zoom-button").forEach((b) => {
        const shown = b.textContent?.trim() ?? "";
        const name = shown ? `Reset zoom ${shown}` : "Reset zoom";
        if (b.getAttribute("aria-label") !== name) b.setAttribute("aria-label", name);
    });
};

/**
 * Takes config directives, front matter (theme CSS), media tags, images and url() out of Mermaid text. This is a tidy-up,
 * not the protection: text patterns can be worked around, so rendering happens in mermaid-frame.html (mermaidSandbox.ts).
 */
export const safeMermaid = (text: string): string =>
    withoutTags(
        text
            .replace(/\r/g, "")
            .replace(/^\s*---\n[\s\S]*?\n---[ \t]*\n/, "")
            .replace(/%%\{[\s\S]*?\}%%/g, ""),
    )
        .replace(/!\[/g, "[")
        .replace(/\burl\s*\(/gi, "url_(")
        .replace(/@import/gi, "import")
        .replace(/\bimg\s*:/gi, "img_:")
        .replace(/^\s*(?:click|link|links)\s.*$/gm, "");

const SHAPES = ["rectangle", "ellipse", "diamond"];
const STYLE = ["backgroundColor", "strokeColor", "fillStyle", "strokeStyle", "strokeWidth", "roughness", "opacity"];
const words = (s: unknown) =>
    String(s ?? "")
        .replace(/\s+/g, " ")
        .trim()
        .toLowerCase();

const overlaps = (a: Element, b: Element) =>
    a.x < b.x + b.width + 20 && b.x < a.x + a.width + 20 && a.y < b.y + b.height + 20 && b.y < a.y + a.height + 20;

/** Where the line from a box's centre towards a point leaves the box, a little outside the border. */
const edge = (box: Element, to: { x: number; y: number }) => {
    const cx = box.x + box.width / 2,
        cy = box.y + box.height / 2,
        dx = to.x - cx,
        dy = to.y - cy;
    const t = Math.min(
        1,
        dx ? (box.width / 2 + 5) / Math.abs(dx) : 1,
        dy ? (box.height / 2 + 5) / Math.abs(dy) : 1,
    );
    return { x: cx + dx * t, y: cy + dy * t };
};

/**
 * The converter's skeleton, adjusted to the drawing already there: a box that still exists (same id, else same words)
 * stays where people put it and keeps its colours; only new boxes are placed, clear of the others; arrows of anything
 * that moved are re-routed. Ids are made unique, as arrows between the same two boxes share one otherwise.
 */
export const keepLayout = (skeleton: readonly Element[], previous: readonly Element[]): Element[] => {
    const live = previous.filter((e) => !e.isDeleted);
    const words_of = new Map(live.filter((e) => e.type == "text" && e.containerId).map((e) => [e.containerId, words(e.text)]));
    const old = live.filter((e) => SHAPES.includes(e.type));
    const byId = new Map(old.map((e) => [e.id, e]));
    const used = new Set<Element>();
    const seen = new Set<string>();
    const out = skeleton.map((s) => {
        const e: Element = { ...s };
        if (e.id) {
            let id = e.id;
            for (let n = 2; seen.has(id); n++) id = `${e.id}_${n}`;
            seen.add((e.id = id));
        }
        return e;
    });
    const shapes = out.filter((e) => SHAPES.includes(e.type));
    const matched = new Map<Element, Element>();
    for (const s of shapes) {
        const hit = s.id && byId.get(s.id);
        if (hit) (matched.set(s, hit), used.add(hit));
    }
    for (const s of shapes) {
        const label = words(s.label?.text);
        if (matched.has(s) || !label) continue;
        const hit = old.find((o) => !used.has(o) && words_of.get(o.id) == label);
        if (hit) (matched.set(s, hit), used.add(hit));
    }
    if (!matched.size) return out;

    const median = (values: number[]) => values.sort((a, b) => a - b)[Math.floor(values.length / 2)];
    const dx = median([...matched].map(([s, o]) => o.x - s.x)),
        dy = median([...matched].map(([s, o]) => o.y - s.y));
    const moved = new Set<string>();
    for (const [s, o] of matched) {
        if (Math.abs(s.x - o.x) > 1 || Math.abs(s.y - o.y) > 1) moved.add(s.id);
        Object.assign(s, { x: o.x, y: o.y, width: o.width, height: o.height });
        for (const key of STYLE) if (o[key] !== undefined) s[key] = o[key];
    }
    const placed: Element[] = [...matched.keys()];
    for (const s of shapes) {
        if (matched.has(s)) continue;
        s.x += dx;
        s.y += dy;
        // subgraph frames surround their boxes, so only shapes of about the same size push each other apart
        for (let tries = 0; tries < 200 && placed.some((p) => p.width < s.width * 4 && overlaps(s, p)); tries++)
            s.y += s.height + 40;
        placed.push(s);
        moved.add(s.id);
    }
    const shape = new Map(shapes.map((s) => [s.id, s]));
    for (const a of out) {
        if (a.type != "arrow") continue;
        const from = shape.get(a.start?.id),
            to = shape.get(a.end?.id);
        if (!from || !to || from === to || (!moved.has(from.id) && !moved.has(to.id))) continue;
        const start = edge(from, { x: to.x + to.width / 2, y: to.y + to.height / 2 }),
            end = edge(to, { x: from.x + from.width / 2, y: from.y + from.height / 2 });
        Object.assign(a, {
            x: start.x,
            y: start.y,
            width: Math.abs(end.x - start.x),
            height: Math.abs(end.y - start.y),
            points: [
                [0, 0],
                [end.x - start.x, end.y - start.y],
            ],
        });
    }
    return out;
};

/**
 * The redrawn Mermaid shapes (tagged, so the next redraw knows them) together with what people added by hand: those
 * stay, and arrows they tied to a redrawn box stay tied to it.
 */
export const withHandDrawn = (drawn: readonly Element[], previous: readonly Element[]): Element[] => {
    const next = drawn.map((e) => ({ ...e, customData: { ...e.customData, mermaid: true } }) as Element);
    const ids = new Map(next.map((e) => [e.id, e]));
    const hand = previous.filter((e) => !e.isDeleted && !e.customData?.mermaid && !ids.has(e.id));
    const present = new Set([...ids.keys(), ...hand.map((e) => e.id)]);
    const kept = hand
        .filter((e) => !e.containerId || present.has(e.containerId))
        .map((e) => {
            const a = { ...e };
            for (const end of ["startBinding", "endBinding"] as const) {
                const target = a[end]?.elementId;
                if (!target) continue;
                const box = ids.get(target);
                if (!present.has(target)) a[end] = null;
                else if (box && !box.boundElements?.some((b: Element) => b.id == a.id))
                    box.boundElements = [...(box.boundElements ?? []), { id: a.id, type: "arrow" }];
            }
            return a;
        });
    return [...next, ...kept];
};
