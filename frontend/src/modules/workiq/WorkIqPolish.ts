import PptxGenJS from "pptxgenjs";

/**
 * Making WorkIQ files look professional, following the xlsx and pptx skill rules:
 * - Sheets: Arial, a named table with a styled header and filters, number formats by column type (currency, %, counts,
 *   dates), a data bar on the main measure, autofit widths, frozen header. Data stays as values; nothing hardcoded.
 * - Datasets from data products land in their own sheet the same way, with a Sources sheet (product, question, SQL, time).
 * - Decks are rebuilt as structured decks: a topic palette, dark title and closing slides around light content slides,
 *   stat callouts for numbers, card grids for short lists, native tables; safe fonts (Cambria titles, Calibri body),
 *   no accent lines under titles, no centered body text.
 */

type Editor = { execute: (command: string, params?: unknown) => Promise<any> };
export type Dataset = { title: string; columns: Array<string>; rows: Array<Array<string>> };

export const PALETTES: Array<{
    name: string;
    primary: string;
    secondary: string;
    accent: string;
    light: string;
    text: string;
}> = [
    {
        name: "Midnight Executive",
        primary: "1E2761",
        secondary: "CADCFC",
        accent: "F2A541",
        light: "F5F7FC",
        text: "1F2937",
    },
    { name: "Ocean", primary: "065A82", secondary: "1C7293", accent: "F4A259", light: "F1F7FA", text: "1F2937" },
    {
        name: "Forest & Moss",
        primary: "2C5F2D",
        secondary: "97BC62",
        accent: "E9C46A",
        light: "F5F8F1",
        text: "1F2933",
    },
    {
        name: "Charcoal Minimal",
        primary: "36454F",
        secondary: "9AA5AE",
        accent: "E76F51",
        light: "F4F5F6",
        text: "212121",
    },
    {
        name: "Berry & Cream",
        primary: "6D2E46",
        secondary: "A26769",
        accent: "D4A373",
        light: "FAF5F0",
        text: "2B1F24",
    },
];

const col = (n: number) => {
    let s = "";
    for (n++; n > 0; n = Math.floor((n - 1) / 26)) s = String.fromCharCode(65 + ((n - 1) % 26)) + s;
    return s;
};
const num = (v: string) => {
    const t = String(v ?? "").replace(/[$,%\s]/g, "");
    return t !== "" && !isNaN(Number(t)) ? Number(t) : null;
};
const kindOf = (name: string, values: Array<string>) => {
    const n = name.toLowerCase();
    const nums = values.map(num).filter((x) => x !== null) as Array<number>;
    if (values.length && nums.length >= values.filter((v) => v !== "" && v != null).length * 0.9 && nums.length) {
        if (/(year|^yr$)/.test(n)) return "year";
        if (/(rate|pct|percent|share|ratio)/.test(n) || values.some((v) => String(v).trim().endsWith("%")))
            return "percent";
        if (/(amount|revenue|price|cost|payment|balance|sales|value|income|spend|fee|usd|\$)/.test(n))
            return "currency";
        return nums.every((x) => Number.isInteger(x)) ? "count" : "decimal";
    }
    if (values.some((v) => /^\d{4}-\d{2}-\d{2}/.test(String(v)))) return "date";
    return "text";
};

/** Polishes the used range of the active sheet (or `sheet`), whose first row is the header. */
export const polishSheet = async (ed: Editor, sheet?: string) => {
    const read = await ed.execute("sheet.read", sheet ? { sheet } : {});
    const rows: Array<Array<any>> = read?.rows ?? read?.values ?? read ?? [];
    if (!Array.isArray(rows) || rows.length < 1) return { columns: 0, rows: 0 };
    const width = Math.max(...rows.map((r) => (Array.isArray(r) ? r.length : 0)));
    const height = rows.length;
    const range = `A1:${col(width - 1)}${height}`;
    const on = (r: string) => (sheet ? `${sheet}!${r}` : r);
    const run = (c: string, p: Record<string, unknown>) => ed.execute(c, p).catch(() => undefined);
    await run("home.fontName", { range: on(range), name: "Arial" });
    await run("insert.table", { range: on(range), header: true, style: "TableStyleMedium2" });
    await run("home.bold", { range: on(`A1:${col(width - 1)}1`), on: true });
    let measure = -1;
    for (let c = 0; c < width; c++) {
        const values = rows.slice(1).map((r) => (r?.[c] ?? "") + "");
        const k = kindOf(String(rows[0]?.[c] ?? ""), values);
        const r = on(`${col(c)}2:${col(c)}${height}`);
        if (k == "currency") await run("home.numberFormat", { range: r, code: "$#,##0;($#,##0);-" });
        else if (k == "percent") await run("home.numberFormat", { range: r, code: "0.0%" });
        else if (k == "count") await run("home.numberFormat", { range: r, code: "#,##0" });
        else if (k == "decimal") await run("home.numberFormat", { range: r, code: "#,##0.00" });
        else if (k == "date") await run("home.numberFormat", { range: r, format: "Short Date" });
        if (["currency", "count", "decimal"].includes(k) && measure < 0) measure = c;
        if (k != "text" && k != "date") await run("home.alignRight", { range: r });
    }
    if (measure >= 0 && height > 2)
        await run("home.conditionalFormat", {
            range: on(`${col(measure)}2:${col(measure)}${height}`),
            rule: { type: "dataBar", color: "#5B8DEF" },
        });
    await run("home.autofitColumnWidth", { ...(sheet ? { sheet } : {}), cols: `A:${col(width - 1)}` });
    await run("view.freezePanes", { ...(sheet ? { sheet } : {}), cell: "A2" });
    return { columns: width, rows: height - 1 };
};

/** A dataset from a data product as its own polished sheet, plus a Sources sheet saying where it came from. */
export const datasetToSheet = async (
    ed: Editor,
    data: Dataset,
    source: { product: string; question: string; sql?: string },
) => {
    const name =
        (data.title || "Data")
            .replace(/[\[\]:*?/\\]/g, " ")
            .replace(/^\[\d+\]\s*/, "")
            .slice(0, 31)
            .trim() || "Data";
    await ed.execute("home.insertSheet", { name }).catch(() => undefined);
    const values = [
        data.columns,
        ...data.rows.map((r) => r.map((v) => (num(v) !== null && !String(v).trim().endsWith("%") ? num(v) : v))),
    ];
    await ed.execute("range.setValues", { range: `${name}!A1`, values });
    const result = await polishSheet(ed, name);
    await ed.execute("home.insertSheet", { name: "Sources" }).catch(() => undefined);
    const at = new Date().toISOString().replace("T", " ").slice(0, 16) + " UTC";
    await ed
        .execute("range.setValues", {
            range: "Sources!A1",
            parse: false,
            values: [
                ["Sheet", "Data product", "Question", "SQL", "Retrieved"],
                [name, source.product, source.question, source.sql ?? "", at],
            ],
        })
        .catch(() => undefined);
    await ed.execute("home.bold", { range: "Sources!A1:E1", on: true }).catch(() => undefined);
    await ed.execute("sheet.activate", { sheet: name }).catch(() => undefined);
    return { sheet: name, ...result };
};

type SlideContent = { title: string; lines: Array<string>; table?: Array<Array<string>> | null; notes?: string };

/** The deck's content as titles and lines (DeckCraft's slide inspector). */
export const readDeck = async (ed: Editor): Promise<{ title: string; slides: Array<SlideContent> }> => {
    const doc = await ed.execute("document.inspect", {});
    const count = doc?.slides?.length ?? 0;
    const slides: Array<SlideContent> = [];
    for (let i = 0; i < count; i++) {
        const s = await ed.execute("slide.inspect", { index: i }).catch(() => null);
        const shapes: Array<any> = s?.shapes ?? [];
        const texts = shapes.map((sh) => String(sh.text ?? "").trim()).filter(Boolean);
        const titleShape = shapes.find((sh) => /title/i.test(String(sh.placeholder ?? sh.kind ?? sh.name ?? "")));
        const title = (titleShape?.text ?? doc.slides[i]?.title ?? texts[0] ?? "").trim();
        const table = shapes.find((sh) => Array.isArray(sh.table?.rows ?? sh.rows))?.table?.rows ?? null;
        const lines = texts
            .filter((t) => t != title)
            .flatMap((t) => t.split(/\n|\u000b/))
            .map((t) => t.trim())
            .filter(Boolean);
        slides.push({ title, lines, table, notes: typeof s?.notes == "string" ? s.notes : s?.notes?.text });
    }
    return { title: slides[0]?.title ?? "Presentation", slides };
};

const STAT = /(-?[$€£]?\d[\d,.]*\s?(%|x|k|m|bn|min|pts)?)/i;

/** Builds a structured, designed deck (16:9) from content: title → content slides → closing. Returns .pptx bytes. */
export const buildDeck = async (
    content: { title: string; subtitle?: string; slides: Array<SlideContent> },
    paletteName?: string,
) => {
    const P = PALETTES.find((p) => p.name == paletteName) ?? PALETTES[0]!;
    const pres = new PptxGenJS();
    pres.layout = "LAYOUT_WIDE"; // 13.33" × 7.5"
    pres.theme = { headFontFace: "Cambria", bodyFontFace: "Calibri" };
    const W = 13.33,
        M = 0.6;
    const titleOpts = () => ({
        x: M,
        y: 0.45,
        w: W - 2 * M,
        h: 0.9,
        fontFace: "Cambria",
        fontSize: 32,
        bold: true,
        color: P.primary,
        margin: 0,
    });
    const [first, ...rest] = content.slides;

    // title slide: dark
    const t = pres.addSlide();
    t.background = { color: P.primary };
    t.addShape(pres.ShapeType.ellipse, {
        x: W - 4.2,
        y: -1.4,
        w: 6,
        h: 6,
        fill: { color: P.secondary, transparency: 80 },
        line: { color: P.secondary, transparency: 100 },
    });
    t.addText(first?.title || content.title, {
        x: M,
        y: 2.3,
        w: 9.5,
        h: 1.6,
        fontFace: "Cambria",
        fontSize: 44,
        bold: true,
        color: "FFFFFF",
        margin: 0,
        valign: "bottom",
    });
    t.addText(content.subtitle ?? first?.lines.join(" · ") ?? "", {
        x: M,
        y: 4.1,
        w: 9.5,
        h: 0.8,
        fontFace: "Calibri",
        fontSize: 18,
        color: "E6EDF5", // light on the dark title slide, whatever the palette
        margin: 0,
    });
    if (first?.notes) t.addNotes(first.notes);

    const body = rest.length ? rest : [];
    body.forEach((s, i) => {
        const isLast = i == body.length - 1 && /(next|thank|question|summary|recommend|conclusion|ask)/i.test(s.title);
        const slide = pres.addSlide();
        if (isLast) {
            slide.background = { color: P.primary };
            slide.addText(s.title, {
                x: M,
                y: 0.9,
                w: W - 2 * M,
                h: 1.2,
                fontFace: "Cambria",
                fontSize: 36,
                bold: true,
                color: "FFFFFF",
                margin: 0,
            });
            s.lines.slice(0, 5).forEach((l, j) => {
                slide.addShape(pres.ShapeType.ellipse, {
                    x: M,
                    y: 2.45 + j * 0.85,
                    w: 0.42,
                    h: 0.42,
                    fill: { color: P.accent },
                    line: { color: P.accent },
                });
                slide.addText(String(j + 1), {
                    x: M,
                    y: 2.45 + j * 0.85,
                    w: 0.42,
                    h: 0.42,
                    align: "center",
                    valign: "middle",
                    fontSize: 14,
                    bold: true,
                    color: P.primary,
                    margin: 0,
                });
                slide.addText(l, {
                    x: M + 0.65,
                    y: 2.4 + j * 0.85,
                    w: W - 2 * M - 0.7,
                    h: 0.55,
                    fontSize: 18,
                    color: "FFFFFF",
                    margin: 0,
                    valign: "middle",
                });
            });
        } else {
            slide.background = { color: "FFFFFF" };
            slide.addText(s.title || content.title, titleOpts());
            const stats = s.lines.map((l) => ({ l, m: l.match(STAT) })).filter((x) => x.m && x.l.length < 120);
            if (s.table && s.table.length > 1) {
                // native table: shaded header row, banded rows
                const rows = s.table.slice(0, 12).map((r, ri) =>
                    r.slice(0, 6).map((c) => ({
                        text: String(c ?? ""),
                        options:
                            ri == 0
                                ? { bold: true, color: "FFFFFF", fill: { color: P.primary } }
                                : { color: P.text, fill: { color: ri % 2 ? "FFFFFF" : P.light } },
                    })),
                );
                slide.addTable(rows as any, {
                    x: M,
                    y: 1.6,
                    w: W - 2 * M,
                    fontFace: "Calibri",
                    fontSize: 13,
                    border: { type: "solid", pt: 0.5, color: "D9DEE5" },
                    margin: 0.08,
                });
                if (s.lines.length)
                    slide.addText(s.lines[0]!, {
                        x: M,
                        y: 6.6,
                        w: W - 2 * M,
                        h: 0.5,
                        fontSize: 14,
                        italic: true,
                        color: P.text,
                        margin: 0,
                    });
            } else if (stats.length >= 2) {
                // stat callouts: big numbers with short labels, then the rest as a list
                const top = stats.slice(0, 3);
                const cw = (W - 2 * M - (top.length - 1) * 0.4) / top.length;
                top.forEach((st, j) => {
                    const x = M + j * (cw + 0.4);
                    slide.addShape(pres.ShapeType.roundRect, {
                        x,
                        y: 1.7,
                        w: cw,
                        h: 2.3,
                        fill: { color: P.light },
                        line: { color: P.light },
                        rectRadius: 0.12,
                    });
                    slide.addText(st.m![1]!.trim(), {
                        x: x + 0.3,
                        y: 1.9,
                        w: cw - 0.6,
                        h: 1.2,
                        fontFace: "Cambria",
                        fontSize: 54,
                        bold: true,
                        color: P.primary,
                        margin: 0,
                    });
                    slide.addText(
                        st.l
                            .replace(st.m![1]!, "")
                            .replace(/^[\s:–-]+/, "")
                            .trim() || st.l,
                        {
                            x: x + 0.3,
                            y: 3.1,
                            w: cw - 0.6,
                            h: 0.8,
                            fontSize: 14,
                            color: P.text,
                            margin: 0,
                            valign: "top",
                        },
                    );
                });
                const others = s.lines.filter((l) => !top.some((st) => st.l == l)).slice(0, 4);
                if (others.length)
                    slide.addText(
                        others.map((l, j) => ({
                            text: l,
                            options: { bullet: true, breakLine: j < others.length - 1 },
                        })),
                        {
                            x: M,
                            y: 4.4,
                            w: W - 2 * M,
                            h: 2.6,
                            fontSize: 16,
                            color: P.text,
                            paraSpaceAfter: 8,
                            valign: "top",
                            margin: 0,
                        },
                    );
            } else if (s.lines.length > 0 && s.lines.length <= 4) {
                // card grid: icon circle + text per point
                const n = s.lines.length,
                    cols = n <= 2 ? n : 2,
                    rowsN = Math.ceil(n / cols);
                const cw = (W - 2 * M - (cols - 1) * 0.4) / cols,
                    ch = (5.2 - (rowsN - 1) * 0.35) / rowsN;
                s.lines.forEach((l, j) => {
                    const x = M + (j % cols) * (cw + 0.4),
                        y = 1.7 + Math.floor(j / cols) * (ch + 0.35);
                    slide.addShape(pres.ShapeType.roundRect, {
                        x,
                        y,
                        w: cw,
                        h: ch,
                        fill: { color: P.light },
                        line: { color: P.light },
                        rectRadius: 0.12,
                    });
                    slide.addShape(pres.ShapeType.ellipse, {
                        x: x + 0.35,
                        y: y + 0.35,
                        w: 0.6,
                        h: 0.6,
                        fill: { color: P.primary },
                        line: { color: P.primary },
                    });
                    slide.addText(String(j + 1), {
                        x: x + 0.35,
                        y: y + 0.35,
                        w: 0.6,
                        h: 0.6,
                        align: "center",
                        valign: "middle",
                        fontSize: 18,
                        bold: true,
                        color: "FFFFFF",
                        margin: 0,
                    });
                    slide.addText(l, {
                        x: x + 1.15,
                        y: y + 0.3,
                        w: cw - 1.45,
                        h: ch - 0.6,
                        fontSize: 18,
                        color: P.text,
                        margin: 0,
                        valign: "top",
                    });
                });
            } else {
                // two columns: points on the left, the key point highlighted on the right
                const pts = s.lines.slice(0, 8);
                slide.addText(
                    pts.map((l, j) => ({ text: l, options: { bullet: true, breakLine: j < pts.length - 1 } })),
                    {
                        x: M,
                        y: 1.6,
                        w: 7.4,
                        h: 5.3,
                        fontSize: 17,
                        color: P.text,
                        paraSpaceAfter: 10,
                        valign: "top",
                        margin: 0,
                    },
                );
                slide.addShape(pres.ShapeType.roundRect, {
                    x: 8.5,
                    y: 1.6,
                    w: W - 8.5 - M,
                    h: 5.3,
                    fill: { color: P.primary },
                    line: { color: P.primary },
                    rectRadius: 0.12,
                });
                slide.addText(pts[0] ?? "", {
                    x: 8.8,
                    y: 1.9,
                    w: W - 9.1 - M,
                    h: 4.7,
                    fontFace: "Cambria",
                    fontSize: 22,
                    italic: true,
                    color: "FFFFFF",
                    margin: 0,
                    valign: "middle",
                });
            }
            slide.addText(String(i + 2), {
                x: W - M - 0.5,
                y: 7.0,
                w: 0.5,
                h: 0.3,
                fontSize: 10,
                color: "9CA3AF",
                align: "right",
                margin: 0,
            });
        }
        if (s.notes) slide.addNotes(s.notes);
    });
    const out = (await pres.write({ outputType: "arraybuffer" })) as ArrayBuffer;
    return out;
};
