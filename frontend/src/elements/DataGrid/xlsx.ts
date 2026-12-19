/**
 * A small .xlsx writer (one sheet, stored zip) for the pivot export: header rows in bold, numbers as numbers, group
 * rows bold, nested rows indented. Nothing leaves the browser.
 */
export type XCell = number | string | null;
export interface XRow {
    cells: Array<XCell>;
    bold?: boolean;
    indent?: number;
}

const enc = new TextEncoder();
const esc = (s: string) =>
    s
        .replace(/&/g, "&amp;")
        .replace(/</g, "&lt;")
        .replace(/>/g, "&gt;")
        .replace(/"/g, "&quot;")
        // characters XML 1.0 cannot carry
        // eslint-disable-next-line no-control-regex
        .replace(/[\u0000-\u0008\u000B\u000C\u000E-\u001F]/g, "");

const colName = (i: number) => {
    let s = "";
    for (let n = i + 1; n > 0; n = Math.floor((n - 1) / 26)) s = String.fromCharCode(65 + ((n - 1) % 26)) + s;
    return s;
};

const CRC = (() => {
    const t = new Uint32Array(256);
    for (let n = 0; n < 256; n++) {
        let c = n;
        for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1;
        t[n] = c >>> 0;
    }
    return t;
})();
export const crc32 = (b: Uint8Array) => {
    let c = 0xffffffff;
    for (let i = 0; i < b.length; i++) c = CRC[(c ^ b[i]!) & 0xff]! ^ (c >>> 8);
    return (c ^ 0xffffffff) >>> 0;
};

/** a zip with the files stored uncompressed */
export const zip = (files: Array<{ name: string; data: Uint8Array }>): Uint8Array => {
    const parts: Array<Uint8Array> = [];
    const central: Array<Uint8Array> = [];
    let offset = 0;
    const u16 = (v: number) => [v & 255, (v >> 8) & 255];
    const u32 = (v: number) => [v & 255, (v >> 8) & 255, (v >> 16) & 255, (v >>> 24) & 255];
    for (const f of files) {
        const name = enc.encode(f.name),
            crc = crc32(f.data);
        const local = new Uint8Array([
            ...u32(0x04034b50), ...u16(20), ...u16(0x0800), ...u16(0), ...u16(0), ...u16(0x21),
            ...u32(crc), ...u32(f.data.length), ...u32(f.data.length), ...u16(name.length), ...u16(0),
        ]);
        parts.push(local, name, f.data);
        central.push(
            new Uint8Array([
                ...u32(0x02014b50), ...u16(20), ...u16(20), ...u16(0x0800), ...u16(0), ...u16(0), ...u16(0x21),
                ...u32(crc), ...u32(f.data.length), ...u32(f.data.length), ...u16(name.length), ...u16(0), ...u16(0),
                ...u16(0), ...u16(0), ...u32(0), ...u32(offset),
            ]),
            name,
        );
        offset += local.length + name.length + f.data.length;
    }
    const cdSize = central.reduce((s, x) => s + x.length, 0);
    const end = new Uint8Array([
        ...u32(0x06054b50), ...u16(0), ...u16(0), ...u16(files.length), ...u16(files.length), ...u32(cdSize), ...u32(offset), ...u16(0),
    ]);
    const all = [...parts, ...central, end];
    const out = new Uint8Array(all.reduce((s, x) => s + x.length, 0));
    let at = 0;
    for (const x of all) (out.set(x, at), (at += x.length));
    return out;
};

const MAX_INDENT = 4;
/** style index: normal/bold × indent 0..MAX_INDENT */
const style = (bold: boolean, indent: number) => (bold ? MAX_INDENT + 1 : 0) + Math.min(indent, MAX_INDENT);

/** the workbook's bytes: `header` rows (bold) then `rows` */
export const xlsx = (sheet: string, header: Array<Array<string>>, rows: Array<XRow>): Uint8Array => {
    const all: Array<XRow> = [...header.map((h) => ({ cells: h, bold: true })), ...rows];
    const sheetXml = `<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetViews><sheetView workbookViewId="0"><pane ySplit="${header.length}" xSplit="1" topLeftCell="B${header.length + 1}" activePane="bottomRight" state="frozen"/></sheetView></sheetViews><cols><col min="1" max="1" width="32" customWidth="1"/></cols><sheetData>${all
        .map(
            (r, ri) =>
                `<row r="${ri + 1}">${r.cells
                    .map((c, ci) => {
                        const ref = `${colName(ci)}${ri + 1}`;
                        const s = style(!!r.bold, ci == 0 && ri >= header.length ? (r.indent ?? 0) : 0);
                        if (c === null || c === "") return `<c r="${ref}" s="${s}"/>`;
                        if (typeof c == "number" && Number.isFinite(c)) return `<c r="${ref}" s="${s}"><v>${c}</v></c>`;
                        return `<c r="${ref}" s="${s}" t="inlineStr"><is><t xml:space="preserve">${esc(String(c))}</t></is></c>`;
                    })
                    .join("")}</row>`,
        )
        .join("")}</sheetData></worksheet>`;
    const xfs = Array.from({ length: (MAX_INDENT + 1) * 2 }, (_, i) => {
        const bold = i > MAX_INDENT,
            indent = i % (MAX_INDENT + 1);
        return `<xf numFmtId="0" fontId="${bold ? 1 : 0}" fillId="0" borderId="0" xfId="0" applyFont="1"${indent ? ` applyAlignment="1"><alignment horizontal="left" indent="${indent}"/></xf>` : "/>"}`;
    }).join("");
    const styles = `<?xml version="1.0" encoding="UTF-8" standalone="yes"?><styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs><cellXfs count="${(MAX_INDENT + 1) * 2}">${xfs}</cellXfs></styleSheet>`;
    const name = esc(sheet.replace(/[\\/?*[\]:]/g, " ").slice(0, 31) || "Pivot");
    const files = [
        ["[Content_Types].xml", `<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/></Types>`],
        ["_rels/.rels", `<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>`],
        ["xl/workbook.xml", `<?xml version="1.0" encoding="UTF-8" standalone="yes"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="${name}" sheetId="1" r:id="rId1"/></sheets></workbook>`],
        ["xl/_rels/workbook.xml.rels", `<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>`],
        ["xl/styles.xml", styles],
        ["xl/worksheets/sheet1.xml", sheetXml],
    ] as const;
    return zip(files.map(([n, x]) => ({ name: n, data: enc.encode(x) })));
};
