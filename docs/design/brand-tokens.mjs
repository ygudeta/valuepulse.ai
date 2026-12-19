// Brand token + contrast script for docs/design/brand.md. No dependencies.
//
//   Regenerate (from the repo root):  node docs/design/brand-tokens.mjs
//   Check for drift (from frontend/): npx vitest run --root ../docs/design --globals
//
// Reads colour tokens from frontend/src/styles/theme.css and chart palettes from frontend/src/core/associatives.ts,
// converts oklch to sRGB hex, measures WCAG 2.x contrast, and produces brand.tokens.json plus the tables between the
// "generated" markers in brand.md.
import { readFileSync, writeFileSync } from "node:fs";
import { resolve } from "node:path";
import { fileURLToPath } from "node:url";

const here = fileURLToPath(new URL(".", import.meta.url));
const repo = (p) => resolve(here, "../..", p);
export const TOKENS_FILE = resolve(here, "brand.tokens.json");
export const GUIDE_FILE = resolve(here, "brand.md");

// ---- colour maths
export function oklchToHex(str) {
    const m = str.match(/oklch\(\s*([\d.]+)%\s+([\d.]+)\s+([\d.]+)\s*\)/);
    if (!m) throw new Error("bad oklch " + str);
    const L = parseFloat(m[1]) / 100;
    const C = parseFloat(m[2]);
    const h = (parseFloat(m[3]) * Math.PI) / 180;
    const a = C * Math.cos(h);
    const b = C * Math.sin(h);
    const l = (L + 0.3963377774 * a + 0.2158037573 * b) ** 3;
    const mid = (L - 0.1055613458 * a - 0.0638541728 * b) ** 3;
    const s = (L - 0.0894841775 * a - 1.291485548 * b) ** 3;
    const linear = [
        4.0767416621 * l - 3.3077115913 * mid + 0.2309699292 * s,
        -1.2684380046 * l + 2.6097574011 * mid - 0.3413193965 * s,
        -0.0041960863 * l - 0.7034186147 * mid + 1.707614701 * s,
    ].map((v) => Math.min(1, Math.max(0, v))); // out-of-gamut channels are clipped to sRGB
    const encode = (v) => (v <= 0.0031308 ? 12.92 * v : 1.055 * v ** (1 / 2.4) - 0.055);
    return "#" + linear.map((v) => Math.round(encode(v) * 255).toString(16).padStart(2, "0")).join("");
}

const luminance = (hex) => {
    const c = [1, 3, 5]
        .map((i) => parseInt(hex.slice(i, i + 2), 16) / 255)
        .map((v) => (v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4));
    return 0.2126 * c[0] + 0.7152 * c[1] + 0.0722 * c[2];
};

export const contrast = (a, b) => {
    const [x, y] = [luminance(a), luminance(b)].sort((p, q) => q - p);
    return (x + 0.05) / (y + 0.05);
};

// ---- sources
function parseTheme(theme, name) {
    const block = theme.match(new RegExp(`name:\\s*"${name}";[\\s\\S]*?\\n\\}`))[0];
    const out = {};
    for (const m of block.matchAll(/--([a-z0-9-]+):\s*([^;]+);/g)) out[m[1]] = m[2].trim();
    return out;
}

function parsePalettes(source) {
    const from = source.slice(source.indexOf("palettes: {"));
    const hexes = (s) => [...s.matchAll(/"(#[0-9a-fA-F]{6})"/g)].map((m) => m[1]);
    const grab = (name) => {
        const i = from.indexOf(name + ": {");
        const seg = from.slice(i, from.indexOf("}", i));
        return { light: hexes(seg.match(/light:\s*\[([^\]]*)\]/)[1]), dark: hexes(seg.match(/dark:\s*\[([^\]]*)\]/)[1]) };
    };
    const other = from.match(/other:\s*\{\s*light:\s*"(#[0-9a-fA-F]{6})",\s*dark:\s*"(#[0-9a-fA-F]{6})"/);
    return {
        pulse: grab("pulse"),
        classic: grab("classic"),
        colorblind: grab("colorblind"),
        sequential: grab("sequential"),
        diverging: grab("diverging"),
        other: { light: [other[1]], dark: [other[2]] },
    };
}

const TEXT_PAIRS = [
    ["base-content", "base-100"],
    ["base-content", "base-200"],
    ["base-content", "base-300"],
    ["ash", "base-100"],
    ["ash", "base-200"],
    ["primary", "base-100"],
    ["primary-content", "primary"],
    ["secondary-content", "secondary"],
    ["accent-content", "accent"],
    ["neutral-content", "neutral"],
    ["info-content", "info"],
    ["success-content", "success"],
    ["warning-content", "warning"],
    ["error-content", "error"],
    ["info", "base-100"],
    ["success", "base-100"],
    ["warning", "base-100"],
    ["error", "base-100"],
    ["tertiary", "base-100"],
];

const NAMES = {
    pulse: "pulse (default, categories)",
    classic: "classic (categories)",
    colorblind: "colorblind (categories)",
    sequential: "sequential (magnitude, one hue)",
    diverging: "diverging (signed measure)",
    other: "other (folded small categories)",
};

/** Everything derived from the two source files. Pure: reads, never writes. */
export function build(themeCss, associativesTs) {
    const theme = themeCss ?? readFileSync(repo("frontend/src/styles/theme.css"), "utf8");
    const assoc = associativesTs ?? readFileSync(repo("frontend/src/core/associatives.ts"), "utf8");
    const themes = { light: parseTheme(theme, "light"), dark: parseTheme(theme, "dark") };
    const colourNames = Object.keys(themes.light)
        .filter((k) => k.startsWith("color-") && k !== "color-scheme")
        .map((k) => k.slice(6));
    const surfaces = { light: "#ffffff", dark: oklchToHex(themes.dark["color-base-100"]) };
    const palettes = parsePalettes(assoc);

    const tokens = { generatedBy: "docs/design/brand-tokens.mjs", cardSurfaces: surfaces, targets: { text: 4.5, chartMark: 3 }, colours: {}, shape: {}, textPairs: {}, palettes: {} };
    for (const name of colourNames) {
        tokens.colours[name] = {};
        for (const t of ["light", "dark"]) {
            const value = themes[t]["color-" + name];
            tokens.colours[name][t] = { oklch: value, hex: oklchToHex(value) };
        }
    }
    for (const k of Object.keys(themes.light).filter((k) => !k.startsWith("color-")))
        tokens.shape[k] = { light: themes.light[k], dark: themes.dark[k] };
    for (const [fg, bg] of TEXT_PAIRS) {
        const ratio = (t) => +contrast(tokens.colours[fg][t].hex, tokens.colours[bg][t].hex).toFixed(2);
        tokens.textPairs[`${fg} on ${bg}`] = { light: ratio("light"), dark: ratio("dark") };
    }
    for (const [name, p] of Object.entries(palettes)) {
        tokens.palettes[name] = {};
        for (const t of ["light", "dark"]) {
            tokens.palettes[name][t] = p[t].map((hex) => {
                const r = contrast(hex, surfaces[t]);
                return { hex, contrast: +r.toFixed(2), belowTarget: r < 3 };
            });
        }
    }

    // ---- markdown
    const code = (v) => "`" + v + "`";
    let colour = "| Token | Light oklch | Light hex | Dark oklch | Dark hex |\n|---|---|---|---|---|\n";
    for (const [name, c] of Object.entries(tokens.colours))
        colour += `| ${code(name)} | ${code(c.light.oklch)} | ${code(c.light.hex)} | ${code(c.dark.oklch)} | ${code(c.dark.hex)} |\n`;
    const flagText = (r) => `${r.toFixed(2)}:1${r < 4.5 ? " **below 4.5:1**" : ""}`;
    colour += "\nContrast of common pairs (text target 4.5:1):\n\n| Pair | Light | Dark |\n|---|---|---|\n";
    for (const [pair, v] of Object.entries(tokens.textPairs)) colour += `| ${pair} | ${flagText(v.light)} | ${flagText(v.dark)} |\n`;

    const cell = (s) => (s ? `${code(s.hex)} | ${s.contrast.toFixed(2)}:1${s.belowTarget ? " **below target**" : ""}` : "none | none");
    let charts = `Light card ${code(surfaces.light)}, dark card ${code(surfaces.dark)} (dark ${code("base-100")}).\n`;
    let total = 0;
    let below = 0;
    for (const [name, p] of Object.entries(tokens.palettes)) {
        charts += `\n### ${NAMES[name]}\n\n| Slot | Light | Contrast on light card | Dark | Contrast on dark card |\n|---|---|---|---|---|\n`;
        for (let i = 0; i < Math.max(p.light.length, p.dark.length); i++) charts += `| ${i + 1} | ${cell(p.light[i])} | ${cell(p.dark[i])} |\n`;
        for (const s of [...p.light, ...p.dark]) {
            total++;
            if (s.belowTarget) below++;
        }
    }
    charts += `\n${total} chart colour values measured; ${below} are below the 3:1 target.\n`;

    return { tokens, colour, charts };
}

/** Palette swatches (img/palettes.svg): one row per palette in slot order, light card on top, dark card below. */
export function swatches(tokens) {
    const names = Object.keys(tokens.palettes);
    const half = 34 + names.length * 34;
    let svg = `<svg xmlns="http://www.w3.org/2000/svg" width="620" height="${half * 2}" font-family="sans-serif" font-size="13">\n`;
    ["light", "dark"].forEach((theme, t) => {
        const top = t * half;
        const ink = tokens.colours["base-content"][theme].hex;
        svg += `<rect y="${top}" width="620" height="${half}" fill="${tokens.cardSurfaces[theme]}"/>\n`;
        svg += `<text x="12" y="${top + 22}" fill="${ink}" font-weight="bold">${theme} card</text>\n`;
        names.forEach((name, row) => {
            const y = top + 34 + row * 34;
            svg += `<text x="12" y="${y + 17}" fill="${ink}">${name}</text>\n`;
            tokens.palettes[name][theme].forEach((s, i) => {
                const x = 110 + i * 62;
                svg += `<rect x="${x}" y="${y}" width="56" height="26" rx="5" fill="${s.hex}"/>\n`;
            });
        });
    });
    return svg + "</svg>\n";
}

/** brand.tokens.json as text: one line per entry so diffs stay readable. */
export function formatTokens(value, depth = 0) {
    const pad = "  ".repeat(depth + 1);
    if (Array.isArray(value)) return `[\n${value.map((v) => pad + JSON.stringify(v)).join(",\n")}\n${"  ".repeat(depth)}]`;
    const isObject = typeof value === "object" && value !== null;
    if (!isObject || (depth >= 2 && !Object.values(value).some(Array.isArray))) return JSON.stringify(value);
    const body = Object.entries(value)
        .map(([k, v]) => `${pad}${JSON.stringify(k)}: ${formatTokens(v, depth + 1)}`)
        .join(",\n");
    return `{\n${body}\n${"  ".repeat(depth)}}`;
}

/** The text between the "generated" markers of one block in brand.md. */
export function guideBlock(guide, name) {
    const open = `<!-- generated:${name} -->\n`;
    const close = `<!-- /generated:${name} -->`;
    const start = guide.indexOf(open);
    const end = guide.indexOf(close);
    if (start < 0 || end < 0) throw new Error("brand.md has no generated block " + name);
    return { text: guide.slice(start + open.length, end), start: start + open.length, end };
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
    const { tokens, colour, charts } = build();
    writeFileSync(TOKENS_FILE, formatTokens(tokens) + "\n");
    writeFileSync(resolve(here, "img/palettes.svg"), swatches(tokens));
    let guide = readFileSync(GUIDE_FILE, "utf8");
    for (const [name, text] of Object.entries({ colour, charts })) {
        const block = guideBlock(guide, name);
        guide = guide.slice(0, block.start) + text + guide.slice(block.end);
    }
    writeFileSync(GUIDE_FILE, guide);
    console.log("brand.tokens.json and the generated tables in brand.md are up to date");
}
