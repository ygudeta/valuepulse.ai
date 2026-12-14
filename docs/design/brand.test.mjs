// Drift check for the brand guide. From frontend/:  npx vitest run --root ../docs/design --globals
// (describe / it / expect are vitest globals, so this file needs no dependency outside frontend/node_modules.)
import { existsSync, readFileSync } from "node:fs";
import { resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { build, contrast, formatTokens, guideBlock, oklchToHex, swatches, GUIDE_FILE, TOKENS_FILE } from "./brand-tokens.mjs";

const here = fileURLToPath(new URL(".", import.meta.url));
const guide = () => readFileSync(GUIDE_FILE, "utf8");

describe("contrast maths", () => {
    it("matches the WCAG reference values", () => {
        expect(contrast("#000000", "#ffffff")).toBeCloseTo(21, 5);
        expect(contrast("#777777", "#ffffff")).toBeCloseTo(4.48, 2);
        expect(oklchToHex("oklch(100% 0 0)")).toBe("#ffffff");
        expect(oklchToHex("oklch(0% 0 0)")).toBe("#000000");
    });
});

describe("generated values", () => {
    it("brand.tokens.json matches theme.css and associatives.ts", () => {
        const text = readFileSync(TOKENS_FILE, "utf8");
        expect(() => JSON.parse(text)).not.toThrow();
        expect(text).toBe(formatTokens(build().tokens) + "\n");
    });
    it("img/palettes.svg matches the palettes", () => {
        expect(readFileSync(resolve(here, "img/palettes.svg"), "utf8")).toBe(swatches(build().tokens));
    });
    it("colour tables in brand.md are current", () => {
        expect(guideBlock(guide(), "colour").text).toBe(build().colour);
    });
    it("chart tables in brand.md are current", () => {
        expect(guideBlock(guide(), "charts").text).toBe(build().charts);
    });
});

describe("brand.md", () => {
    it("has the required sections in order", () => {
        const headings = [...guide().matchAll(/^## (.+)$/gm)].map((m) => m[1]);
        expect(headings).toEqual(["Logo", "Colour", "Typography", "Spacing and radius", "Icons", "Charts", "Do and don't", "Rules for agents"]);
    });
    it("states the type sizes and radius values that theme.css has", () => {
        const theme = readFileSync(resolve(here, "../../frontend/src/styles/theme.css"), "utf8");
        const values = [...theme.matchAll(/--(?:text-(?:xsx|xsd|smx|smd)|radius-[a-z]+|size-[a-z]+|container-[0-9a-z]+):\s*([^;]+);/g)];
        expect(values.length).toBeGreaterThan(10);
        for (const [, value] of values) expect(guide()).toContain(value);
    });
    it("only names icon classes that exist in the app", () => {
        const source = readFileSync(resolve(here, "../../frontend/src/core/associatives.ts"), "utf8");
        const classes = [...guide().matchAll(/`(vp:i-\[[a-z0-9]+(?:-[a-z0-9]+)*--[a-z0-9-]+\])`/g)].map((m) => m[1]);
        expect(classes.length).toBeGreaterThanOrEqual(5);
        for (const c of classes) expect(source).toContain(c);
    });
    it("links only screenshots that exist, with at least 4 do/don't pairs", () => {
        const images = [...guide().matchAll(/\]\((img\/[^)]+\.png)\)/g)].map((m) => m[1]);
        for (const image of images) expect(existsSync(resolve(here, image)), image).toBe(true);
        const dont = images.filter((i) => /-dont-(light|dark)\.png$/.test(i));
        expect(dont.length).toBeGreaterThanOrEqual(4);
        for (const image of dont) expect(images).toContain(image.replace("-dont-", "-do-"));
    });
    it("has no email address and no test-data names", () => {
        const text = guide() + readFileSync(TOKENS_FILE, "utf8");
        expect(text).not.toMatch(/[\w.+-]+@[\w-]+\.[a-z]{2,}/i);
        expect(text).not.toContain("factory-test");
    });
});
