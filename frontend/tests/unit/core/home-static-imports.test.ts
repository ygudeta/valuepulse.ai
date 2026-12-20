import fs from "node:fs";
import path from "node:path";
import { describe, test, expect } from "vitest";

/**
 * The home page must open without the heavy libraries: they are downloaded on demand. This follows the static imports
 * (not `import type`, not `import()`) from the app's entry and the home screen through src/ and fails with the chain
 * that pulls one in, so a new static import on the home path is caught before it reaches a build.
 */
const root = path.resolve(__dirname, "../../..");
const heavy = /^(echarts|zrender|leaflet|monaco-editor|monaco-sql-languages|@tiptap|prosemirror|@duckdb|pptxgenjs|jszip|qrcode)(\/|$)/;
const alias: Record<string, string> = { "@core/": "src/core/", "@elements/": "src/elements/", "@modules/": "src/modules/", "@styles/": "src/styles/" };
const exts = ["", ".ts", ".tsx", ".js", "/index.ts", "/index.tsx"];

const resolveSpec = (from: string, spec: string) => {
    let base: string | undefined;
    for (const [a, p] of Object.entries(alias)) if (spec.startsWith(a)) base = path.join(root, p + spec.slice(a.length));
    if (!base && spec.startsWith(".")) base = path.join(path.dirname(from), spec);
    if (!base) return null;
    for (const e of exts) if (fs.existsSync(base + e) && fs.statSync(base + e).isFile()) return base + e;
    return null;
};

const staticImports = (file: string) => {
    const src = fs
        .readFileSync(file, "utf8")
        .replace(/\/\*[\s\S]*?\*\//g, "")
        .replace(/^\s*\/\/.*$/gm, "");
    const out: Array<string> = [];
    const re = /^\s*(?:import|export)\s+(?!type\b)([\s\S]*?)\s*from\s*["']([^"']+)["']|^\s*import\s*["']([^"']+)["']/gm;
    for (const mm of src.matchAll(re)) {
        const names = mm[1]?.trim();
        // import { type A, type B } from "x" is erased too
        if (names && /^\{[\s\S]*\}$/.test(names) && names.replace(/[{}\s]/g, "").split(",").filter(Boolean).every((x) => x.startsWith("type")))
            continue;
        out.push(mm[2] ?? mm[3]);
    }
    return out;
};

const heavyChains = (starts: Array<string>) => {
    const prev = new Map<string, string | null>();
    const queue: Array<string> = [];
    for (const s of starts) {
        const f = path.join(root, s);
        prev.set(f, null);
        queue.push(f);
    }
    const chains: Array<string> = [];
    while (queue.length) {
        const f = queue.shift()!;
        if (!/\.(ts|tsx|js)$/.test(f)) continue;
        for (const spec of staticImports(f)) {
            if (heavy.test(spec)) {
                const chain: Array<string> = [];
                for (let c: string | null | undefined = f; c; c = prev.get(c)) chain.unshift(path.relative(root, c));
                chains.push(`${spec} <- ${chain.join(" > ")}`);
                continue;
            }
            const r = resolveSpec(f, spec);
            if (r && !prev.has(r)) prev.set(r, f), queue.push(r);
        }
    }
    return { chains, reached: prev.size };
};

describe("home page first load", () => {
    test("no chart, map, code editor, rich-text, DuckDB, PowerPoint, zip or QR library is imported statically", () => {
        const { chains, reached } = heavyChains(["src/core/app.ts", "src/modules/home/HomePage.tsx"]);
        expect(reached).toBeGreaterThan(50); // the walk really followed the home path
        expect(chains).toEqual([]);
    });

    test("the check itself finds a heavy library behind a static import", () => {
        // the chart board draws with echarts: walking from it must report that
        const { chains } = heavyChains(["src/elements/ChartBoard.tsx"]);
        expect(chains.some((c) => c.startsWith("echarts"))).toBe(true);
    });
});
