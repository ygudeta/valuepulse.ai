/**
 * Charts of a linked sheet: the spreadsheet editor leaves a chart's data range as it is when the range it points at grows,
 * so after a refresh the host reads the workbook's chart XML and points each chart that ended at the linked range's old
 * last row at the new one. This file holds the small readers that need (a zip reader and the chart/drawing parsers).
 */

const text = (b: Uint8Array) => new TextDecoder().decode(b);

const inflate = async (data: Uint8Array) =>
    new Response(new Blob([data as BlobPart]).stream().pipeThrough(new DecompressionStream("deflate-raw"))).text();

/** The text of the files in a zip (an .xlsx) whose name matches. Stored and deflated entries only. */
export const unzipText = async (bytes: Uint8Array, want: RegExp): Promise<Map<string, string>> => {
    const dv = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
    let end = bytes.length - 22;
    while (end >= 0 && dv.getUint32(end, true) != 0x06054b50) end--;
    const out = new Map<string, string>();
    if (end < 0) return out;
    const count = dv.getUint16(end + 10, true);
    let p = dv.getUint32(end + 16, true);
    for (let i = 0; i < count && dv.getUint32(p, true) == 0x02014b50; i++) {
        const method = dv.getUint16(p + 10, true),
            size = dv.getUint32(p + 20, true),
            nameLen = dv.getUint16(p + 28, true),
            extraLen = dv.getUint16(p + 30, true),
            commentLen = dv.getUint16(p + 32, true),
            local = dv.getUint32(p + 42, true),
            name = text(bytes.subarray(p + 46, p + 46 + nameLen));
        p += 46 + nameLen + extraLen + commentLen;
        if (!want.test(name)) continue;
        const start = local + 30 + dv.getUint16(local + 26, true) + dv.getUint16(local + 28, true);
        const data = bytes.subarray(start, start + size);
        out.set(name, method == 0 ? text(data) : method == 8 ? await inflate(data) : "");
    }
    return out;
};

export const colIndex = (name: string) => [...name].reduce((n, ch) => n * 26 + ch.charCodeAt(0) - 64, 0);
export const colName = (n: number) => {
    let s = "";
    for (; n > 0; n = Math.floor((n - 1) / 26)) s = String.fromCharCode(65 + ((n - 1) % 26)) + s;
    return s;
};

export type Ref = { sheet: string; c1: number; r1: number; c2: number; r2: number };
/** `Data!$B$2:$B$9` or `'My Data'!$B$2` */
export const parseRef = (f: string): Ref | null => {
    const m = /^(?:'((?:[^']|'')+)'|([^!]+))!\$?([A-Z]+)\$?(\d+)(?::\$?([A-Z]+)\$?(\d+))?$/.exec(f.trim());
    if (!m) return null;
    const c1 = colIndex(m[3]!),
        r1 = +m[4]!;
    return { sheet: (m[1] ?? m[2])!.replace(/''/g, "'"), c1, r1, c2: m[5] ? colIndex(m[5]) : c1, r2: m[6] ? +m[6] : r1 };
};

export type ChartData = { at: string; series: Array<{ name?: Ref; cat?: Ref; val?: Ref }> };

/** Every chart of the workbook: where it sits (its anchor cell) and the ranges of its series. */
export const chartsOf = async (xlsx: Uint8Array): Promise<Array<ChartData>> => {
    const files = await unzipText(xlsx, /^xl\/(drawings\/(_rels\/)?drawing\d+\.xml(\.rels)?|charts\/chart\d+\.xml)$/);
    const out: Array<ChartData> = [];
    for (const [name, xml] of files) {
        const d = /^xl\/drawings\/drawing(\d+)\.xml$/.exec(name);
        if (!d) continue;
        const rels = new Map<string, string>();
        for (const r of (files.get(`xl/drawings/_rels/drawing${d[1]}.xml.rels`) ?? "").match(/<Relationship [^>]*>/g) ?? []) {
            const id = /\bId="([^"]+)"/.exec(r)?.[1],
                target = /\bTarget="([^"]+)"/.exec(r)?.[1];
            if (id && target) rels.set(id, target);
        }
        for (const a of xml.match(/<xdr:(?:two|one)CellAnchor[\s\S]*?<\/xdr:(?:two|one)CellAnchor>/g) ?? []) {
            const from = /<xdr:from>\s*<xdr:col>(\d+)<\/xdr:col>[\s\S]*?<xdr:row>(\d+)<\/xdr:row>/.exec(a),
                rid = /<c:chart\b[^>]*\br:id="([^"]+)"/.exec(a)?.[1],
                target = rid ? rels.get(rid) : undefined;
            if (!from || !target) continue;
            const chart = files.get(`xl/charts/${target.split("/").pop()}`);
            if (!chart) continue;
            const f = (block: string, tag: string) => {
                const x = new RegExp(`<c:${tag}>[\\s\\S]*?<c:f>([^<]+)</c:f>`).exec(block)?.[1];
                return x ? (parseRef(x.replace(/&apos;/g, "'").replace(/&amp;/g, "&")) ?? undefined) : undefined;
            };
            out.push({
                at: `${colName(+from[1]! + 1)}${+from[2]! + 1}`,
                series: (chart.match(/<c:ser>[\s\S]*?<\/c:ser>/g) ?? []).map((s) => ({
                    name: f(s, "tx"),
                    cat: f(s, "cat") ?? f(s, "xVal"),
                    val: f(s, "val") ?? f(s, "yVal"),
                })),
            });
        }
    }
    return out;
};
