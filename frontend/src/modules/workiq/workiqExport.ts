/**
 * Downloads the editors can't write in the browser (DeckCraft exports to a path only): slides are rendered to images
 * here and packed into PNG, JPEG or an image-per-page PDF, and the outline is written from the slide titles and notes.
 */
const b64ToBytes = (b64: string) => Uint8Array.from(atob(b64), (c) => c.charCodeAt(0));

export const pngToJpeg = async (png: Uint8Array, quality = 0.92): Promise<Uint8Array> => {
    const bmp = await createImageBitmap(new Blob([png as BlobPart], { type: "image/png" }));
    const canvas = document.createElement("canvas");
    canvas.width = bmp.width;
    canvas.height = bmp.height;
    const ctx = canvas.getContext("2d")!;
    ctx.fillStyle = "#fff";
    ctx.fillRect(0, 0, canvas.width, canvas.height);
    ctx.drawImage(bmp, 0, 0);
    const blob = await new Promise<Blob>((ok, no) =>
        canvas.toBlob((b) => (b ? ok(b) : no(new Error("jpeg"))), "image/jpeg", quality),
    );
    return new Uint8Array(await blob.arrayBuffer());
};

/** A PDF with one full-page JPEG per page (pages sized in points). */
export const jpegsToPdf = (
    pages: Array<{ jpeg: Uint8Array; px: [number, number]; pt: [number, number] }>,
): Uint8Array => {
    const enc = new TextEncoder();
    const parts: Array<Uint8Array> = [];
    const offsets: Array<number> = [];
    let size = 0;
    const push = (x: string | Uint8Array) => {
        const b = typeof x == "string" ? enc.encode(x) : x;
        parts.push(b);
        size += b.length;
    };
    const obj = (n: number, body: () => void) => {
        offsets[n] = size;
        push(`${n} 0 obj\n`);
        body();
        push("\nendobj\n");
    };
    push("%PDF-1.4\n%\xE2\xE3\xCF\xD3\n");
    const n = pages.length;
    // 1 catalog, 2 pages, then per page: page, content, image
    const pageId = (i: number) => 3 + i * 3;
    obj(1, () => push("<< /Type /Catalog /Pages 2 0 R >>"));
    obj(2, () => push(`<< /Type /Pages /Count ${n} /Kids [${pages.map((_, i) => `${pageId(i)} 0 R`).join(" ")}] >>`));
    pages.forEach((p, i) => {
        const [w, h] = p.pt;
        const content = `q ${w} 0 0 ${h} 0 0 cm /Im0 Do Q`;
        obj(pageId(i), () =>
            push(
                `<< /Type /Page /Parent 2 0 R /MediaBox [0 0 ${w} ${h}] /Resources << /XObject << /Im0 ${pageId(i) + 2} 0 R >> >> /Contents ${pageId(i) + 1} 0 R >>`,
            ),
        );
        obj(pageId(i) + 1, () => push(`<< /Length ${content.length} >>\nstream\n${content}\nendstream`));
        obj(pageId(i) + 2, () => {
            push(
                `<< /Type /XObject /Subtype /Image /Width ${p.px[0]} /Height ${p.px[1]} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length ${p.jpeg.length} >>\nstream\n`,
            );
            push(p.jpeg);
            push("\nendstream");
        });
    });
    const xref = size;
    const count = 3 + n * 3;
    push(`xref\n0 ${count}\n0000000000 65535 f \n`);
    for (let i = 1; i < count; i++) push(`${String(offsets[i]).padStart(10, "0")} 00000 n \n`);
    push(`trailer\n<< /Size ${count} /Root 1 0 R >>\nstartxref\n${xref}\n%%EOF\n`);
    const out = new Uint8Array(size);
    let at = 0;
    for (const b of parts) (out.set(b, at), (at += b.length));
    return out;
};

/** DeckCraft: PNG / JPEG of the current slide, a PDF of every shown slide, or a text outline. */
export const deckExport = async (
    ed: any,
    ext: string,
    current: number,
): Promise<{ bytes: Uint8Array; ext: string } | null> => {
    const scale = 2;
    const render = async (slide: number) => {
        const r: any = await ed.execute("file.render", { slide, scale });
        return { png: b64ToBytes(r.png), px: [r.width, r.height] as [number, number] };
    };
    if (ext == "png") return { bytes: (await render(current)).png, ext: "png" };
    if (ext == "jpeg") return { bytes: await pngToJpeg((await render(current)).png), ext: "jpg" };
    const doc: any = await ed.docInspect({});
    const slides: Array<any> = (doc?.slides ?? []).filter((s: any) => !s.hidden);
    if (ext == "pdf") {
        const pages = [];
        for (const s of slides) {
            const r = await render(s.index);
            pages.push({
                jpeg: await pngToJpeg(r.png, 0.9),
                px: r.px,
                pt: [r.px[0] / scale, r.px[1] / scale] as [number, number],
            });
        }
        return { bytes: jpegsToPdf(pages), ext: "pdf" };
    }
    if (ext == "txt") {
        const text = slides
            .map(
                (s, i) =>
                    `${i + 1}. ${s.title || "Untitled slide"}${s.notes ? `\n   Notes: ${String(s.notes).replace(/\n/g, "\n   ")}` : ""}`,
            )
            .join("\n\n");
        return { bytes: new TextEncoder().encode(`${doc?.title ?? ""}\n\n${text}\n`), ext: "txt" };
    }
    return null;
};
