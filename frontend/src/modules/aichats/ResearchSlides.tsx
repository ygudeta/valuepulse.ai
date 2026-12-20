import m from "mithril";
import * as htmlToImage from "html-to-image";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { DialogControls } from "@elements/DialogControls";
import { ResponseChunks } from "@modules/aichats/ResponseChunks";
import { emphasize } from "@modules/aichats/AnswerContext";
import { WorkIq } from "@modules/workiq/workiq";
import { stripTags, safeHtml, literalMarkup, modelMarkdown } from "@core/html";


/** Slides are laid out at a fixed 16:9 size and scaled to fit, so the screen and the PDF look the same. */
const W = 1280,
    H = 720;

type Chunk = VPTypeAIChats.ChunkCompound;
type Check = { text: string; status?: "agree" | "differ" };
type Slide =
    | { kind: "cover"; title: string; answer: string; figures?: string; question?: string; product?: string; date: string }
    /** a finding: the topic as a small label, its takeaway as the headline, the supporting points beside the chart */
    | { kind: "section"; title: string; lead?: string; html: string; visual?: Chunk; step?: string }
    | { kind: "checks"; title: string; groups: Array<{ title: string; items: Array<Check> }> }
    | { kind: "text"; title: string; html: string }
    | { kind: "list"; title: string; items: Array<string> };

/** slide text is model text: its formatting renders, markup it quotes (warehouse values) shows as text */
const md = (text: string) => modelMarkdown(text);
/** "[3] Most impacted routes" → { step: "3", title: "Most impacted routes" } */
const stepTitle = (title?: string) => {
    const s = /^\[(\d+)\]\s*(.*)$/.exec(title ?? "");
    return s ? { step: s[1], title: s[2] } : { step: undefined, title: title ?? "" };
};
/** The tab a slide shows: the chart or map first, else the key figures, else the table */
const visualOf = (tabs: VPTypeAIChats.ChunkTabs) =>
    (["chart", "map", "kpis", "table"] as const).map((t) => tabs.data.find((c) => c?.type == t)).find(Boolean) as Chunk | undefined;

/** "- ⚠️ text <sup>2</sup>" lines → cards with their verdict */
const checksOf = (body: string): Array<Check> =>
    body
        .split(/\n/)
        .map((l) => l.replace(/^\s*[-*]\s+/, "").trim())
        .filter(Boolean)
        .map((l) => ({
            status: /^⚠️|^⚠/.test(l) ? ("differ" as const) : /^✅/.test(l) ? ("agree" as const) : undefined,
            text: emphasize(md(l.replace(/^(⚠️|⚠|✅)\s*/, ""))),
        }));

/**
 * A research (or any) PulseIQ answer as a deck: a cover with the answer and its key figures, one slide per finding
 * (its takeaway as the headline, beside the visual that shows it), then the checks, the method and the next questions.
 */
export const slidesOf = (chunks: Array<Chunk>, meta: { question?: string; product?: string; title?: string }): Array<Slide> => {
    const slides: Array<Slide> = [],
        date = new Date().toLocaleDateString(undefined, { year: "numeric", month: "long", day: "numeric" }),
        coverOf = (title: string, html: string): Slide => {
            // the report's key-figure tiles go in their own row on the cover
            // (the on-screen "Evidence: step N" links are for the chat, not the deck)
            const rawTiles = /<ul data-key-figures>[\s\S]*?<\/ul>/.exec(html)?.[0],
                tiles = rawTiles?.replace(/<a [^>]*data-figure-step[^>]*>[\s\S]*?<\/a>/g, "");
            // a cover holds the headline, not the whole summary: a long summary keeps its first paragraph (the rest is on the findings slides)
            let answer = rawTiles ? html.replace(rawTiles, "") : html;
            // parsed inside a <template>: no pictures load and no handlers run
            const box = document.createElement("template").content.appendChild(document.createElement("div"));
            box.innerHTML = answer;
            if ((box.textContent ?? "").length > 420) {
                const first = Array.from(box.children).find((e) => (e.textContent ?? "").trim());
                const lead = first?.matches("ul, ol") ? first.querySelector("li") : first;
                if (lead) answer = `<p>${lead.innerHTML}</p>`;
            }
            // a question as the title: its first sentence ("Why are SFO delays so high…?"), not the instructions after it
            const short = title.length > 90 ? (/^.{20,}?[?.!](?=\s|$)/.exec(title)?.[0] ?? title) : title;
            return {
                kind: "cover",
                title: short,
                figures: tiles,
                answer: emphasize(answer),
                question: meta.question && meta.question.trim() != title.trim() ? meta.question : undefined,
                product: meta.product,
                date,
            };
        },
        finding = (title: string, body: string, next?: any) => {
            // the first paragraph is the takeaway (the headline); the bullets support it
            const parts = body.split(/\n\s*\n/),
                lead = parts.length > 1 || !/^\s*[-*]\s/.test(parts[0] ?? "") ? (parts[0] ?? "").trim() : "",
                rest = lead ? parts.slice(1).join("\n\n") : body,
                st = stepTitle(next?.title);
            return {
                kind: "section" as const,
                title: title || st.title || next?.widget?.title || meta.title || "",
                lead: lead && !/^\s*[-*]\s/.test(lead) ? emphasize(md(lead)) : undefined,
                html: rest.trim() ? emphasize(md(rest)) : "",
                visual: next ? visualOf(next) : undefined,
                step: st.step,
            };
        };
    for (let i = 0; i < chunks.length; i++) {
        const c = chunks[i] as any;
        if (c?.type == "markdown" || c?.type == "html") {
            const text = String(c.data ?? "");
            const cover = /^##\s+(.+)\n+([\s\S]*)$/.exec(text.trim());
            if (!slides.length && cover && !/^###/.test(text.trim())) {
                slides.push(coverOf(cover[1].trim(), md(cover[2].trim())));
                continue;
            }
            // a quick answer: its summary is the cover, under the answer's title
            if (!slides.length && meta.title && !/^#{2,3}\s/.test(text.trim())) {
                slides.push(coverOf(meta.title, c.type == "html" ? literalMarkup(text) : md(text)));
                continue;
            }
            // "### Heading" blocks: a finding, with the visual that follows it
            const blocks = text.split(/\n(?=###\s)/).filter((b) => b.trim());
            blocks.forEach((block, bi) => {
                const head = /^###\s+(.+)\n?([\s\S]*)$/.exec(block.trim()),
                    title = head ? head[1].trim() : "",
                    body = head ? head[2].trim() : block.trim(),
                    next = chunks[i + 1] as any,
                    isLast = bi == blocks.length - 1;
                if (/^(cross-checks|caveats|where sources disagree|what could not be checked)$/i.test(title)) {
                    // cross-checks and caveats share one slide of cards
                    const last = slides[slides.length - 1],
                        group = { title, items: checksOf(body) };
                    if (last?.kind == "checks") last.groups.push(group);
                    else slides.push({ kind: "checks", title: $L.l1910, groups: [group] });
                } else if (isLast && next?.type == "tabs") {
                    slides.push(finding(title, body, next));
                    i++;
                } else if (title || body) slides.push(finding(title || $L.l1909, body));
            });
        } else if (c?.type == "tabs") {
            slides.push(finding("", "", c));
        } else if (c?.type == "evidence") {
            const steps = (c.data ?? []).map((e: any) => stepTitle(e?.title)).filter((s: any) => s.title);
            steps.length && slides.push({ kind: "list", title: $L.l1912, items: steps.map((s: any) => (s.step ? `[${s.step}] ` : "") + s.title) });
        } else if (["cards", "buttons", "list"].includes(c?.type) && (c.data ?? []).some((d: any) => ["follow", "followup"].includes(d?.action?.type))) {
            // next questions: the suggested next steps and related questions (filters only narrow this answer)
            const items = (c.data ?? [])
                .filter((d: any) => !/data-filter-chip/.test(d?.html ?? ""))
                .map((d: any) => {
                    if (c.type != "cards") return d?.html;
                    const div = document.createElement("template").content.appendChild(document.createElement("div"));
                    div.innerHTML = String(d?.html ?? "").replace(/<span data-step-kind[^>]*>.*?<\/span>/, "");
                    const t = div.querySelector("b")?.textContent?.trim(),
                        q = div.querySelector("p")?.textContent?.trim() ?? d?.action?.prompt;
                    return t && q ? `<b>${t}</b>: ${q}` : (t ?? q);
                })
                .filter(Boolean);
            if (items.length) {
                const last = slides[slides.length - 1];
                if (last?.kind == "list" && last.title == $L.l1911) last.items.push(...items);
                else slides.push({ kind: "list", title: $L.l1911, items });
            }
        }
    }
    const text = (html?: string) => stripTags(html).replace(/&nbsp;/g, " ").trim();
    // a heading alone ("Key findings · From US Airline Operations 360") is a divider: it becomes the next slide's label
    const kept: Array<Slide> = [];
    let label = "";
    for (const sl of slides as Array<any>) {
        const bare = sl.kind == "section" && !text(sl.html) && !sl.visual && text(sl.lead).length < 80;
        if (bare) {
            label = text(sl.lead) || sl.title || "";
            continue;
        }
        if (label && sl.kind == "section") sl.title = `${sl.title ? sl.title + " · " : ""}${label}`;
        label = "";
        kept.push(sl);
    }
    return kept;
};

/** Long findings shrink to fit their slide instead of being cut off (down to a readable minimum). */
const fitText = ({ dom }: m.VnodeDOM) => {
    const el = dom as HTMLElement;
    el.style.fontSize = "";
    let size = parseFloat(getComputedStyle(el).fontSize);
    while (el.scrollHeight > el.clientHeight + 1 && size > 13) el.style.fontSize = `${(size -= 1)}px`;
};

/* ---------------------------------------------------------------- PDF (one JPEG per page, no extra library) */

export const FONT_CSS = `@font-face { font-family: 'RobotoFlex'; src: url("/fonts/RobotoFlex-Variable.woff2") format('woff2'); font-weight: 100 900; font-display: swap; }`;

/** Any CSS colour (oklch, color-mix, var-resolved) as plain rgb(), which the image capture understands */
const rgbOf = (css: string, fallback = "#ffffff") => {
    const c = document.createElement("canvas").getContext("2d");
    if (!c) return fallback;
    // paint the fallback first, so a transparent or unknown colour reads as the fallback, not black
    c.fillStyle = fallback;
    c.fillRect(0, 0, 1, 1);
    if (css?.trim()) {
        c.fillStyle = css;
        c.fillRect(0, 0, 1, 1);
    }
    const [r, g, b] = c.getImageData(0, 0, 1, 1).data;
    return `rgb(${r}, ${g}, ${b})`;
};

export const bytesOf = (dataUrl: string) => {
    const raw = atob(dataUrl.split(",")[1]),
        out = new Uint8Array(raw.length);
    for (let k = 0; k < raw.length; k++) out[k] = raw.charCodeAt(k);
    return out;
};

/** A minimal PDF: each page is one full-bleed JPEG (16:9, 960×540 pt). */
export const pdfOfJpegs = (pages: Array<{ jpeg: Uint8Array; width: number; height: number }>, pageW = 960, pageH = 540) => {
    const enc = new TextEncoder(),
        parts: Array<Uint8Array> = [],
        offsets: Array<number> = [];
    let offset = 0;
    const push = (x: string | Uint8Array) => {
            const b = typeof x == "string" ? enc.encode(x) : x;
            parts.push(b);
            offset += b.length;
        },
        obj = (id: number, ...body: Array<string | Uint8Array>) => {
            offsets[id] = offset;
            push(`${id} 0 obj\n`);
            body.forEach(push);
            push("\nendobj\n");
        };
    push("%PDF-1.4\n%âãÏÓ\n");
    const n = pages.length,
        size = 3 + 3 * n;
    obj(1, "<< /Type /Catalog /Pages 2 0 R >>");
    obj(2, `<< /Type /Pages /Kids [${pages.map((_, k) => `${3 + 3 * k} 0 R`).join(" ")}] /Count ${n} >>`);
    pages.forEach((p, k) => {
        const page = 3 + 3 * k,
            content = page + 1,
            image = page + 2,
            draw = `q ${pageW} 0 0 ${pageH} 0 0 cm /Im0 Do Q`;
        obj(page, `<< /Type /Page /Parent 2 0 R /MediaBox [0 0 ${pageW} ${pageH}] /Resources << /XObject << /Im0 ${image} 0 R >> >> /Contents ${content} 0 R >>`);
        obj(content, `<< /Length ${draw.length} >>\nstream\n${draw}\nendstream`);
        obj(
            image,
            `<< /Type /XObject /Subtype /Image /Width ${p.width} /Height ${p.height} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length ${p.jpeg.length} >>\nstream\n`,
            p.jpeg,
            "\nendstream",
        );
    });
    const xref = offset;
    push(`xref\n0 ${size}\n0000000000 65535 f \n`);
    for (let id = 1; id < size; id++) push(`${String(offsets[id]).padStart(10, "0")} 00000 n \n`);
    push(`trailer\n<< /Size ${size} /Root 1 0 R >>\nstartxref\n${xref}\n%%EOF`);
    return new Blob(parts as BlobPart[], { type: "application/pdf" });
};

/* ---------------------------------------------------------------- PowerPoint (editable text, visuals as pictures) */

const hexOf = (css: string, fallback = "#111827") => {
    const m_ = /rgba?\((\d+),\s*(\d+),\s*(\d+)/.exec(rgbOf(css, fallback));
    return m_ ? [m_[1], m_[2], m_[3]].map((v) => Number(v).toString(16).padStart(2, "0")).join("").toUpperCase() : fallback.replace("#", "");
};

/**
 * The deck as a .pptx that people can edit: each slide's headings and text become PowerPoint text boxes at the same
 * place and size, the charts, maps and key-figure tiles become pictures. The slides are laid out at 1280×720 px,
 * which is exactly the 13.33×7.5 in widescreen page at 96 px per inch.
 */
const pptxOf = async (nodes: Array<HTMLElement>, scale: number, title: string, capture: (el: HTMLElement, w: number, h: number) => Promise<string>) => {
    // the PowerPoint writer (and its zip library) is downloaded only when a deck is exported
    const { default: PptxGenJS } = await import("pptxgenjs");
    const pres = new PptxGenJS();
    pres.layout = "LAYOUT_WIDE";
    pres.title = title;
    pres.company = "ValuePulse";
    const inch = (px: number) => Math.max(0, px / 96);
    for (const node of nodes) {
        const slide = pres.addSlide(),
            box = node.getBoundingClientRect(),
            at = (el: Element) => {
                const r = el.getBoundingClientRect();
                return { x: inch((r.left - box.left) / scale), y: inch((r.top - box.top) / scale), w: inch(r.width / scale), h: inch(r.height / scale) };
            };
        slide.background = { color: hexOf(getComputedStyle(node).backgroundColor, "#ffffff") };
        try {
            // pictures: the visual (chart, map, table) and the key-figure tiles
            for (const el of Array.from(node.querySelectorAll<HTMLElement>("[data-slide-visual], [data-slide-figures]"))) {
                const r = at(el);
                if (r.w < 0.2 || r.h < 0.2) continue;
                slide.addImage({ data: await capture(el, el.offsetWidth, el.offsetHeight), ...r });
            }
            // text: headings, the answer, findings, lists and checks, as editable boxes
            const texts = Array.from(
                node.querySelectorAll<HTMLElement>(
                    "h1, h2, [data-slide-kicker], [data-slide-topic], [data-slide-answer], [data-slide-text], [data-slide-list], [data-slide-checks] ul, footer, [data-slide-number], [data-slide-brand]",
                ),
            ).filter((el) => !el.closest("[data-slide-visual], [data-slide-figures]") && !(el.parentElement?.closest("[data-slide-text], [data-slide-answer]")));
            for (const el of texts) {
                const text = el.innerText.replace(/\n{3,}/g, "\n\n").trim();
                if (!text) continue;
                const cs = getComputedStyle(el),
                    r = at(el);
                slide.addText(text, {
                    ...r,
                    fontFace: "Calibri",
                    fontSize: Math.max(8, Math.round(parseFloat(cs.fontSize) * 0.75)),
                    bold: Number(cs.fontWeight) >= 600,
                    color: hexOf(cs.color),
                    valign: "top",
                    margin: 0,
                    fit: "shrink",
                    paraSpaceAfter: 4,
                });
            }
        } catch {
            // anything the boxes can't express: the slide as one picture
            slide.addImage({ data: await capture(node, 1280, 720), x: 0, y: 0, w: 13.333, h: 7.5 });
        }
    }
    return new Blob([(await pres.write({ outputType: "arraybuffer" })) as ArrayBuffer], {
        type: "application/vnd.openxmlformats-officedocument.presentationml.presentation",
    });
};

/* ---------------------------------------------------------------- the deck */

interface ResearchSlides extends VPTypeApp.DialogAttributes {
    chunks: Array<Chunk>;
    /** a quick answer's title (a research report carries its own) */
    title?: string;
    research?: boolean;
    question?: string;
    product?: string;
    colorStore?: VPTypeApp.ColorStore;
    /** opened from "Save to WorkIQ": the save menu shows straight away */
    save?: boolean;
}

const fileName = (title: string) => (title || "PulseIQ research").replace(/[^\w\- ]+/g, "").trim().replace(/\s+/g, "-").slice(0, 80) || "pulseiq-research";

export const ResearchSlides: m.ClosureComponent<ResearchSlides> = ({ attrs }) => {
    let index = 0,
        scale = 0.5,
        exporting = false as false | "pdf" | "pptx",

        saved = null as null | { id: string; kind: "pdf" | "pptx" },
        stage: HTMLElement | undefined,
        root: HTMLElement | undefined,
        strip: HTMLElement | undefined,
        presenting = false;
    /** filmstrip pictures of every slide (small JPEGs), made once the slides have drawn */
    const thumbs = new Map<number, string>();
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        slides = slidesOf(attrs.chunks, { question: attrs.question, product: attrs.product, title: attrs.title }),
        title = slides[0]?.kind == "cover" ? slides[0].title : stepTitle((attrs.chunks.find((c: any) => c?.title) as any)?.title).title,
        fit = () => {
            if (!stage) return;
            const next = Math.min(stage.clientWidth / W, stage.clientHeight / H);
            if (Math.abs(next - scale) > 0.001) ((scale = next), m.redraw());
        },
        go = (to: number) => {
            index = Math.max(0, Math.min(slides.length - 1, to));
            requestAnimationFrame(() =>
                strip?.querySelector<HTMLElement>(`[data-thumb="${index}"]`)?.scrollIntoView({ block: "nearest", inline: "nearest", behavior: "smooth" }),
            );
        },
        onkey = (e: KeyboardEvent) => {
            if ((e.target as HTMLElement)?.closest?.("input, textarea")) return;
            if (e.key == "ArrowRight" || e.key == "PageDown" || e.key == " ") (go(index + 1), e.preventDefault(), m.redraw());
            if (e.key == "ArrowLeft" || e.key == "PageUp") (go(index - 1), e.preventDefault(), m.redraw());
            if (e.key == "Home") (go(0), m.redraw());
            if (e.key == "End") (go(slides.length - 1), m.redraw());
        },
        /** the slide pictures: the capture only understands plain colours, so the background is painted in rgb */
        colours = () => {
            const root = getComputedStyle(document.documentElement),
                background = rgbOf(root.getPropertyValue("--color-base-100") || "#ffffff"),
                tint = rgbOf(`color-mix(in srgb, ${root.getPropertyValue("--color-primary")} 9%, ${background})`, background);
            return { background, tint };
        },
        pdfBlob = async (nodes: Array<HTMLElement>) => {
            const { background, tint } = colours(),
                pages = [] as Array<{ jpeg: Uint8Array; width: number; height: number }>;
            for (const node of nodes) {
                const fill = node.dataset.slide == "cover" ? `linear-gradient(135deg, ${tint} 0%, ${background} 60%)` : background;
                const url = await htmlToImage.toJpeg(node, {
                    quality: 0.92,
                    pixelRatio: 2,
                    width: W,
                    height: H,
                    backgroundColor: background,
                    style: { background: fill, transform: "none" },
                    fontEmbedCSS: FONT_CSS,
                    filter: (el) => !(el as HTMLElement)?.dataset || !("slideSkip" in (el as HTMLElement).dataset),
                });
                pages.push({ jpeg: bytesOf(url), width: W * 2, height: H * 2 });
            }
            return pdfOfJpegs(pages);
        },
        pptxBlob = (nodes: Array<HTMLElement>) =>
            pptxOf(nodes, scale, title, (el, w, h) =>
                htmlToImage.toPng(el, {
                    pixelRatio: 2,
                    width: w,
                    height: h,
                    backgroundColor: colours().background,
                    style: { transform: "none", margin: "0" },
                    fontEmbedCSS: FONT_CSS,
                }),
            ),
        /** PDF or PowerPoint: downloaded, or saved to the person's WorkIQ drive (My Drive) */
        exportAs = async (kind: "pdf" | "pptx", to: "download" | "workiq") => {
            if (!stage || exporting) return;
            exporting = kind;
            m.redraw();
            try {
                const nodes = Array.from(stage.querySelectorAll<HTMLElement>("[data-slide]")),
                    blob = kind == "pdf" ? await pdfBlob(nodes) : await pptxBlob(nodes),
                    name = `${fileName(title)}.${kind}`;
                if (to == "download") {
                    const a = document.createElement("a");
                    a.href = URL.createObjectURL(blob);
                    a.download = name;
                    a.click();
                    setTimeout(() => URL.revokeObjectURL(a.href), 2000);
                    $U.toast.open({ type: "success", message: kind == "pdf" ? $L.l1927 : $L.l2845 });
                } else {
                    const [file] = await WorkIq.api.upload([new File([blob], name, { type: blob.type })]);
                    saved = file?.id ? { id: String(file.id), kind } : null;
                    $U.toast.open({ type: "success", message: kind == "pdf" ? $L.l2846 : $L.l2847 });
                }
            } catch (e) {
                console.error(e);
                $U.toast.open({ type: "warning", message: to == "workiq" ? `${$L.l2848}: ${(e as Error).message || e}` : $L.l1928 });
            } finally {
                exporting = false;
                m.redraw();
            }
        },
        makeThumbs = async () => {
            if (!stage) return;
            const { background, tint } = colours();
            const nodes = Array.from(stage.querySelectorAll<HTMLElement>("[data-slide]"));
            for (let k = 0; k < nodes.length; k++) {
                const node = nodes[k]!;
                try {
                    const fill = node.dataset.slide == "cover" ? `linear-gradient(135deg, ${tint} 0%, ${background} 60%)` : background;
                    thumbs.set(
                        k,
                        await htmlToImage.toJpeg(node, {
                            quality: 0.8,
                            // full-size layout, drawn onto a small canvas (a tiny pixelRatio misplaces the content)
                            pixelRatio: 1,
                            width: W,
                            height: H,
                            canvasWidth: 384,
                            canvasHeight: 216,
                            backgroundColor: background,
                            style: { background: fill, transform: "none" },
                            fontEmbedCSS: FONT_CSS,
                            filter: (el) => !(el as HTMLElement)?.dataset || !("slideSkip" in (el as HTMLElement).dataset),
                        }),
                    );
                    m.redraw();
                } catch {
                    /* the title card stays */
                }
            }
        },
        /** full screen: the slide alone; click, arrows or space advance, Esc leaves */
        present = async () => {
            if (!root) return;
            try {
                await root.requestFullscreen();
            } catch {
                /* the dialog view still works */
            }
            presenting = true;
            m.redraw();
            requestAnimationFrame(fit);
        },
        onfull = () => {
            if (!document.fullscreenElement && presenting) ((presenting = false), m.redraw(), requestAnimationFrame(fit));
        },
        observer = new ResizeObserver(() => fit());
    dialog._screen.size = "full";
    return {
        oncreate: () => {
            window.addEventListener("keydown", onkey);
            document.addEventListener("fullscreenchange", onfull);
            // charts and fonts draw first, then the filmstrip pictures
            setTimeout(makeThumbs, 1800);
        },
        onremove: () => (window.removeEventListener("keydown", onkey), document.removeEventListener("fullscreenchange", onfull), observer.disconnect()),
        view: () => (
            <article class="ResearchSlides" data-presenting={presenting ? "" : undefined} oncreate={({ dom }) => (root = dom as HTMLElement)}>
                <header>
                    <div>
                        <h3 class="vp:sh-text-gradient-linear vp:text-xl">{title}</h3>
                        <small>
                            {$L.l1906} {index + 1} {$L.l1907} {slides.length}
                        </small>
                    </div>
                    <nav>
                        <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" disabled={index == 0} onclick={() => go(index - 1)}>
                            <i class="vp:i-[hugeicons--arrow-left-01]" />
                        </button>
                        <span data-slides-count>
                            {index + 1} / {slides.length}
                        </span>
                        <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" disabled={index == slides.length - 1} onclick={() => go(index + 1)}>
                            <i class="vp:i-[hugeicons--arrow-right-01]" />
                        </button>
                        <button type="button" class="vp:btn vp:btn-sm vp:rounded-full" data-slides-present onclick={present}>
                            <i class="vp:i-[hugeicons--play]" /> Present
                        </button>
                        {saved && (
                            <a class="vp:btn vp:btn-sm vp:btn-ghost vp:text-success" href={`/workiq/file/${saved.id}`} onclick={(e: Event) => (e.preventDefault(), $U.dialog.close(attrs), m.route.set(`/workiq/file/${saved!.id}`))}>
                                <i class="vp:i-[hugeicons--checkmark-circle-02]" />
                                {$L.l2849}
                            </a>
                        )}
                        <span data-slides-save data-highlight={attrs.save ? "" : undefined}>
                            <small>{$L.l2523}</small>
                            <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" disabled={!!exporting} onclick={() => exportAs("pptx", "workiq")}>
                                <i class={exporting == "pptx" ? "vp:i-[svg-spinners--ring-resize]" : "vp:i-[hugeicons--ppt-02]"} />
                                {$L.l2850}
                            </button>
                            <button type="button" class="vp:btn vp:btn-sm vp:btn-outline vp:btn-primary" disabled={!!exporting} onclick={() => exportAs("pdf", "workiq")}>
                                <i class={exporting == "pdf" ? "vp:i-[svg-spinners--ring-resize]" : "vp:i-[hugeicons--pdf-02]"} />
                                {$L.l1955}
                            </button>
                            <i data-slides-divider />
                            <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" title={$L.l2851} disabled={!!exporting} onclick={() => exportAs("pptx", "download")}>
                                <i class="vp:i-[hugeicons--download-04]" />
                                .pptx
                            </button>
                            <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" title={$L.l1903} disabled={!!exporting} onclick={() => exportAs("pdf", "download")}>
                                <i class="vp:i-[hugeicons--download-04]" />
                                .pdf
                            </button>
                        </span>
                    </nav>
                    {m(DialogControls, { dialog: attrs })}
                </header>
                <div data-slides-body>
                <ol data-slides-thumbs oncreate={({ dom }) => (strip = dom as HTMLElement)}>
                    {slides.map((s, k) => (
                        <li data-thumb={k}>
                            <button type="button" aria-current={k == index ? "true" : "false"} title={s.title} onclick={() => go(k)}>
                                <small data-thumb-n>{k + 1}</small>
                                <figure style={{ aspectRatio: "16 / 9" }}>
                                    {thumbs.get(k) ? <img src={thumbs.get(k)} alt="" /> : <b>{s.title}</b>}
                                    <span>{k + 1}</span>
                                </figure>
                            </button>
                        </li>
                    ))}
                </ol>
                <div
                    data-slides-stage
                    oncreate={({ dom }) => ((stage = dom as HTMLElement), observer.observe(dom), fit())}
                    onclick={() => presenting && go(index + 1)}
                >
                    <i data-slides-progress style={{ width: `${((index + 1) / slides.length) * 100}%` }} />
                    <div data-slides-viewport style={{ width: `${W * scale}px`, height: `${H * scale}px` }}>
                        <div
                            data-slides-track
                            style={{ width: `${W * slides.length}px`, transform: `scale(${scale}) translateX(${-index * W}px)` }}
                        >
                            {slides.map((slide, k) => (
                                <section data-slide={slide.kind} aria-hidden={k == index ? "false" : "true"} style={{ width: `${W}px`, height: `${H}px` }}>
                                    {slide.kind == "cover" ? (
                                        <>
                                            <small data-slide-kicker>PulseIQ{attrs.research === false ? "" : ` · ${$L.l1792}`}</small>
                                            <h1 oncreate={fitText} onupdate={fitText}>
                                                {slide.title}
                                            </h1>
                                            {slide.figures && <div data-slide-figures>{m.trust(safeHtml(slide.figures))}</div>}
                                            <div data-slide-answer oncreate={fitText} onupdate={fitText}>
                                                {m.trust(safeHtml(slide.answer))}
                                            </div>
                                            <footer>
                                                {slide.question && (
                                                    <p>
                                                        <b>{$L.l1908}:</b> {slide.question}
                                                    </p>
                                                )}
                                                <p>
                                                    {slide.product ? `${slide.product} · ` : ""}
                                                    {slide.date}
                                                </p>
                                            </footer>
                                        </>
                                    ) : slide.kind == "section" ? (
                                        <>
                                            <small data-slide-topic>
                                                {slide.step && <span data-step-badge>{slide.step}</span>}
                                                {slide.title}
                                            </small>
                                            {slide.lead ? (
                                                <h2 data-slide-lead oncreate={fitText} onupdate={fitText}>
                                                    {m.trust(safeHtml(slide.lead))}
                                                </h2>
                                            ) : (
                                                <h2>{slide.title}</h2>
                                            )}
                                            <div data-slide-body data-has-text={slide.html && slide.visual ? "on" : undefined}>
                                                {slide.html && (
                                                    <div data-slide-text oncreate={fitText} onupdate={fitText}>
                                                        {m.trust(safeHtml(slide.html))}
                                                    </div>
                                                )}
                                                {slide.visual && (
                                                    <div data-slide-visual>{m(ResponseChunks, { chunks: [slide.visual], colorStore: attrs.colorStore })}</div>
                                                )}
                                            </div>
                                        </>
                                    ) : slide.kind == "checks" ? (
                                        <>
                                            <h2>{slide.title}</h2>
                                            <div data-slide-checks data-columns={String(slide.groups.length)}>
                                                {slide.groups.map((g) => (
                                                    <section>
                                                        <small data-slide-topic>{g.title}</small>
                                                        <ul oncreate={fitText} onupdate={fitText}>
                                                            {g.items.map((item) => (
                                                                <li data-check={item.status}>
                                                                    <i
                                                                        class={
                                                                            item.status == "differ"
                                                                                ? "vp:i-[hugeicons--alert-02]"
                                                                                : item.status == "agree"
                                                                                  ? "vp:i-[hugeicons--checkmark-circle-02]"
                                                                                  : "vp:i-[hugeicons--information-circle]"
                                                                        }
                                                                    />
                                                                    <div>{m.trust(safeHtml(item.text))}</div>
                                                                </li>
                                                            ))}
                                                        </ul>
                                                    </section>
                                                ))}
                                            </div>
                                        </>
                                    ) : slide.kind == "text" ? (
                                        <>
                                            <h2>{slide.title}</h2>
                                            <div data-slide-text data-wide oncreate={fitText} onupdate={fitText}>
                                                {m.trust(safeHtml(slide.html))}
                                            </div>
                                        </>
                                    ) : (
                                        <>
                                            <h2>{slide.title}</h2>
                                            <ol data-slide-list>
                                                {slide.items.map((item) => (
                                                    <li>{m.trust(safeHtml(item))}</li>
                                                ))}
                                            </ol>
                                        </>
                                    )}
                                    <span data-slide-number>
                                        {k + 1} / {slides.length}
                                    </span>
                                    <span data-slide-brand>ValuePulse · PulseIQ</span>
                                </section>
                            ))}
                        </div>
                    </div>
                </div>

                </div>
            </article>
        ),
    };
};
