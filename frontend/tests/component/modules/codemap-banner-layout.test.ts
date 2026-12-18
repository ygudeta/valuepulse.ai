import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";

const css = readFileSync(resolve(__dirname, "../../../src/styles/workiq.css"), "utf8");

describe("code map banner on a wiki page", () => {
    // [data-wiki-body] is two columns: the article and a 14rem "On this page". The banner sits in the same grid,
    // so unless it takes a whole row it pushes the article into the narrow column.
    it("takes a whole row, so the article keeps the wide column", () => {
        const start = css.indexOf("[data-wiki-body] {");
        const rule = css.slice(start, css.indexOf("[data-wiki-toc] {", start));
        expect(rule).toMatch(/& \[data-codemap-banner\] \{[^}]*grid-column: 1 \/ -1;/);
    });
});
