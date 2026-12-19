import { orgLayout, orgTitle, type OrgRow } from "./orgTree";

/** A one-page PDF holding a single JPEG picture, page size = picture size (points = pixels). */
export const pdfFromJpeg = (jpeg: Uint8Array, w: number, h: number) => {
    const enc = new TextEncoder(),
        parts: Array<Uint8Array> = [],
        offs: Array<number> = [];
    let len = 0;
    const add = (b: Uint8Array | string) => {
        const u = typeof b == "string" ? enc.encode(b) : b;
        parts.push(u);
        len += u.length;
    };
    const obj = (n: number, head: string, body?: Uint8Array) => {
        offs[n] = len;
        add(`${n} 0 obj\n${head}\n`);
        if (body) (add("stream\n"), add(body), add("\nendstream\n"));
        add("endobj\n");
    };
    const content = enc.encode(`q ${w} 0 0 ${h} 0 0 cm /Im0 Do Q`);
    add("%PDF-1.4\n");
    obj(1, "<< /Type /Catalog /Pages 2 0 R >>");
    obj(2, "<< /Type /Pages /Kids [3 0 R] /Count 1 >>");
    obj(3, `<< /Type /Page /Parent 2 0 R /MediaBox [0 0 ${w} ${h}] /Resources << /XObject << /Im0 4 0 R >> >> /Contents 5 0 R >>`);
    obj(4, `<< /Type /XObject /Subtype /Image /Width ${w} /Height ${h} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length ${jpeg.length} >>`, jpeg);
    obj(5, `<< /Length ${content.length} >>`, content);
    const xref = len;
    add(`xref\n0 6\n0000000000 65535 f \n${[1, 2, 3, 4, 5].map((n) => `${String(offs[n]).padStart(10, "0")} 00000 n \n`).join("")}`);
    add(`trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n${xref}\n%%EOF`);
    const out = new Uint8Array(len);
    let at = 0;
    parts.forEach((p) => (out.set(p, at), (at += p.length)));
    return out;
};

const CARD = { w: 200, h: 64, gx: 24, gy: 40, pad: 24 };

/** Draw the rows exactly as shown (cards and right-angle connectors) on a canvas. */
export const drawOrg = (rows: Array<OrgRow>, scale = 2) => {
    const { pos, width, height } = orgLayout(rows, CARD.w, CARD.h, CARD.gx, CARD.gy);
    const canvas = document.createElement("canvas");
    // keep the picture within what browsers can draw
    const k = Math.min(scale, 16000 / Math.max(1, width + CARD.pad * 2), 16000 / Math.max(1, height + CARD.pad * 2));
    canvas.width = Math.ceil((width + CARD.pad * 2) * k);
    canvas.height = Math.ceil((height + CARD.pad * 2) * k);
    const ctx = canvas.getContext("2d");
    if (!ctx) throw new Error("no canvas");
    ctx.scale(k, k);
    ctx.fillStyle = "#ffffff";
    ctx.fillRect(0, 0, canvas.width, canvas.height);
    ctx.translate(CARD.pad, CARD.pad);
    ctx.strokeStyle = "#64748b";
    ctx.lineWidth = 1.5;
    rows.forEach((r) => {
        const a = r.parent ? pos.get(r.parent) : null,
            b = pos.get(r.key)!;
        if (!a) return;
        const y1 = a.y + CARD.h,
            mid = y1 + CARD.gy / 2;
        ctx.beginPath();
        ctx.moveTo(a.x + CARD.w / 2, y1);
        ctx.lineTo(a.x + CARD.w / 2, mid);
        ctx.lineTo(b.x + CARD.w / 2, mid);
        ctx.lineTo(b.x + CARD.w / 2, b.y);
        ctx.stroke();
    });
    const fit = (text: string, max: number) => {
        let t = text;
        while (t.length > 1 && ctx.measureText(t).width > max) t = t.slice(0, -2) + "…";
        return t;
    };
    rows.forEach((r) => {
        const p = pos.get(r.key)!;
        ctx.fillStyle = "#ffffff";
        ctx.strokeStyle = r.member?.kind == "agent" ? "#2563eb" : "#94a3b8";
        ctx.lineWidth = 1.5;
        ctx.beginPath();
        ctx.roundRect(p.x, p.y, CARD.w, CARD.h, 12);
        ctx.fill();
        ctx.stroke();
        ctx.fillStyle = "#0f172a";
        ctx.font = "600 14px sans-serif";
        ctx.fillText(fit(r.label, CARD.w - 24), p.x + 12, p.y + 24);
        ctx.fillStyle = "#475569";
        ctx.font = "12px sans-serif";
        const sub =
            r.kind == "member"
                ? [r.member?.kind == "agent" ? "AI agent" : "", orgTitle(r.member!)].filter(Boolean).join(" · ")
                : `${r.total} ${r.total == 1 ? "member" : "members"}`;
        ctx.fillText(fit(sub, CARD.w - 24), p.x + 12, p.y + 42);
        if (r.direct) ctx.fillText(`${r.direct} direct`, p.x + 12, p.y + 57);
    });
    return canvas;
};

const blobOf = (canvas: HTMLCanvasElement, type: string, q?: number) =>
    new Promise<Blob>((ok, no) => canvas.toBlob((b) => (b ? ok(b) : no(new Error("export failed"))), type, q));

/** Build the PNG or PDF file for the rows shown. */
export const orgFile = async (rows: Array<OrgRow>, format: "png" | "pdf") => {
    const canvas = drawOrg(rows);
    if (format == "png") return blobOf(canvas, "image/png");
    const jpeg = new Uint8Array(await (await blobOf(canvas, "image/jpeg", 0.92)).arrayBuffer());
    return new Blob([pdfFromJpeg(jpeg, canvas.width, canvas.height) as BlobPart], { type: "application/pdf" });
};

/** Save the file for the rows shown. Throws when the file cannot be made. */
export const exportOrg = async (rows: Array<OrgRow>, format: "png" | "pdf") => {
    const url = URL.createObjectURL(await orgFile(rows, format));
    const a = document.createElement("a");
    a.href = url;
    a.download = `org-chart.${format}`;
    document.body.appendChild(a);
    a.click();
    a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 4000);
};
