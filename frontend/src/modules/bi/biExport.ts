import * as htmlToImage from "html-to-image";
import { $U } from "@core/utilities";
import { $V } from "@core/values";

/**
 * Board export (PDF / PowerPoint), as Tableau's "Export → PDF / PowerPoint": every page of the board, each cut into
 * 16:9 slides at row boundaries so no widget is ever split, with the board and page name on top. PDF pages are the
 * slides as pictures; in PowerPoint the title is an editable text box and the page section a picture.
 */

export type ExportKind = "pdf" | "pptx";

/** Slide size in px (16:9); PDF pages are 960×540 pt, PowerPoint 13.33×7.5 in. */
const W = 1920,
    H = 1080,
    HEADER = 96,
    PAD = 40;

export type Band = { top: number; bottom: number };

/**
 * Where a page may be cut: between rows, never through a widget. Greedy: each band takes as many whole rows as fit
 * the slide's shape; a single row taller than that gets a band of its own (shrunk to fit).
 */
export const bands = (height: number, width: number, widgets: Array<Band>, ratio = (H - HEADER - PAD) / (W - 2 * PAD)): Array<Band> => {
    const max = Math.max(1, width * ratio),
        inside = (y: number) => widgets.some((w) => w.top < y - 1 && w.bottom > y + 1),
        cuts = [...new Set(widgets.map((w) => Math.round(w.bottom)))]
            .filter((y) => y > 0 && y < height && !inside(y))
            .sort((a, b) => a - b);
    const out: Array<Band> = [];
    let start = 0;
    while (start < height - 2) {
        const fits = cuts.filter((y) => y > start + 2 && y <= start + max),
            next = height - start <= max ? height : (fits.at(-1) ?? cuts.find((y) => y > start + 2) ?? height);
        out.push({ top: start, bottom: next });
        start = next;
    }
    return out;
};

/** A theme colour as a solid rgb() the canvas can paint (theme colours are oklch / color-mix, often transparent). */
const solid = (css: string, fallback: string) => {
    const probe = document.createElement("div");
    probe.style.cssText = `position:fixed;left:-9px;width:1px;height:1px;background:${css}`;
    document.body.appendChild(probe);
    const value = getComputedStyle(probe).backgroundColor;
    probe.remove();
    const c = document.createElement("canvas");
    c.width = c.height = 1;
    const g = c.getContext("2d")!;
    g.fillStyle = fallback;
    g.fillRect(0, 0, 1, 1);
    g.fillStyle = value;
    g.fillRect(0, 0, 1, 1);
    const [r, gg, b] = g.getImageData(0, 0, 1, 1).data;
    return `rgb(${r}, ${gg}, ${b})`;
};
/** the board's page colour behind the cards, and the text colour */
const paper = () => solid("color-mix(in oklab, var(--color-base-200) 60%, var(--color-base-100))", "#f5f6f8");
const ink = () => solid("var(--color-base-content)", "#1f2937");

/** One page of the board as a picture, cut into bands. */
const capture = async (container: HTMLElement, scale: number) => {
    const box = container.getBoundingClientRect(),
        widgets = [...container.querySelectorAll<HTMLElement>("[data-widget-type]")].map((el) => {
            const r = el.getBoundingClientRect();
            return { top: r.top - box.top, bottom: r.bottom - box.top };
        }),
        background = paper(),
        canvas = await htmlToImage.toCanvas(container, {
            pixelRatio: scale,
            backgroundColor: background,
            // tools (move handles, buttons) are not part of the board
            filter: (dom) =>
                !(dom instanceof HTMLElement) ||
                (dom.tagName !== "BUTTON" && !("widgetMove" in (dom.dataset || {})) && !("widgetTools" in (dom.dataset || {}))),
            imagePlaceholder:
                "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==",
        });
    return { canvas, background, list: bands(box.height, box.width, widgets), scale };
};

/** A band drawn on a 16:9 slide, with the title strip (PDF) or room for an editable title (PowerPoint). */
const slide = (
    shot: Awaited<ReturnType<typeof capture>>,
    band: Band,
    title: string,
    subtitle: string,
    drawTitle: boolean,
) => {
    const c = document.createElement("canvas");
    c.width = W;
    c.height = H;
    const g = c.getContext("2d")!;
    g.fillStyle = shot.background;
    g.fillRect(0, 0, W, H);
    if (drawTitle) {
        g.fillStyle = ink();
        g.font = "600 34px RobotoFlex, system-ui, sans-serif";
        g.fillText(title, PAD, 58);
        g.globalAlpha = 0.6;
        g.font = "400 22px RobotoFlex, system-ui, sans-serif";
        const w = g.measureText(subtitle).width;
        g.fillText(subtitle, W - PAD - w, 58);
        g.globalAlpha = 1;
    }
    const sx = 0,
        sy = Math.round(band.top * shot.scale),
        sw = shot.canvas.width,
        sh = Math.max(1, Math.round((band.bottom - band.top) * shot.scale)),
        areaW = W - 2 * PAD,
        areaH = H - HEADER - PAD,
        k = Math.min(areaW / sw, areaH / sh),
        dw = sw * k,
        dh = sh * k;
    g.drawImage(shot.canvas, sx, sy, sw, sh, PAD + (areaW - dw) / 2, HEADER, dw, dh);
    return c;
};

const jpegOf = (c: HTMLCanvasElement) =>
    new Promise<Uint8Array>((resolve, reject) =>
        c.toBlob(
            (b) => (b ? b.arrayBuffer().then((a) => resolve(new Uint8Array(a)), reject) : reject(new Error("no image"))),
            "image/jpeg",
            0.92,
        ),
    );

const fileName = (name: string, ext: string) =>
    `${(name || "dashboard").replace(/[\\/:*?"<>|]+/g, " ").trim().slice(0, 80)}.${ext}`;

const save = (blob: Blob, name: string) => {
    const a = document.createElement("a");
    a.href = URL.createObjectURL(blob);
    a.download = name;
    a.click();
    setTimeout(() => URL.revokeObjectURL(a.href), 2000);
};

/**
 * Exports the board: `show(pageId)` puts a page on screen and resolves to its widget area once drawn; the board
 * returns to the page it was on afterwards. Light theme while capturing (prints and slides read on white).
 */
export const exportBoard = async (opts: {
    kind: ExportKind;
    name: string;
    pages: Array<{ id?: string; name?: string }>;
    /** the page on screen, resolved to the area to capture once drawn (index 0 is the first page) */
    show: (pageId: string | undefined, index: number) => Promise<HTMLElement | null>;
    onProgress?: (done: number, total: number) => void;
}) => {
    const dark = !!$V.storage.theme_dark,
        date = new Date().toLocaleDateString(undefined, { year: "numeric", month: "short", day: "numeric" }),
        slides: Array<{ canvas: HTMLCanvasElement; title: string; subtitle: string; plain: HTMLCanvasElement }> = [];
    try {
        if (dark) $U.theme.set("light");
        for (let i = 0; i < opts.pages.length; i++) {
            const page = opts.pages[i];
            opts.onProgress?.(i, opts.pages.length);
            const el = await opts.show(page.id, i);
            if (!el) continue;
            const shot = await capture(el, 1.5),
                title = page.name ? `${opts.name} · ${page.name}` : opts.name;
            shot.list.forEach((band, k) => {
                const subtitle = shot.list.length > 1 ? `${date} · ${k + 1}/${shot.list.length}` : date;
                slides.push({
                    title,
                    subtitle,
                    canvas: slide(shot, band, title, subtitle, true),
                    plain: slide(shot, band, title, subtitle, false),
                });
            });
        }
    } finally {
        if (dark) $U.theme.set("dark");
    }
    opts.onProgress?.(opts.pages.length, opts.pages.length);
    if (!slides.length) return 0;
    if (opts.kind == "pdf") {
        const { pdfOfJpegs } = await import("@modules/aichats/ResearchSlides"),
            pages = await Promise.all(slides.map(async (s) => ({ jpeg: await jpegOf(s.canvas), width: W, height: H })));
        save(pdfOfJpegs(pages, 960, 540), fileName(opts.name, "pdf"));
    } else {
        const { default: PptxGenJS } = await import("pptxgenjs"),
            pres = new PptxGenJS();
        pres.layout = "LAYOUT_WIDE";
        pres.title = opts.name;
        const inch = 13.333 / W;
        slides.forEach((s) => {
            const sl = pres.addSlide();
            sl.background = { color: "FFFFFF" };
            sl.addImage({ data: s.plain.toDataURL("image/png"), x: 0, y: 0, w: 13.333, h: 7.5 });
            sl.addText(s.title, { x: PAD * inch, y: 0.18, w: 9.5, h: 0.55, fontSize: 20, bold: true, color: "1F2937", fontFace: "Calibri" });
            sl.addText(s.subtitle, { x: 9.6, y: 0.22, w: 13.333 - 9.6 - PAD * inch, h: 0.45, fontSize: 11, color: "6B7280", align: "right", fontFace: "Calibri" });
        });
        await pres.writeFile({ fileName: fileName(opts.name, "pptx") });
    }
    return slides.length;
};
