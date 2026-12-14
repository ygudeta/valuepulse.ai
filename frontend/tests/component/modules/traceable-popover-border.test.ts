import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";

const css = readFileSync(resolve(__dirname, "../../../src/styles/aichats.css"), "utf8");

describe("number popover in a chat table", () => {
    // the table view strips the border and corners of its own wrapper divs; the popover is a div inside it too
    it("keeps its border: the table reset leaves the popover out", () => {
        expect(css).toContain("[data-chunk-table] :not([data-expander-full]) > div:not([data-traceable-popover]),");
        expect(css).not.toContain("[data-chunk-table] :not([data-expander-full]) > div,");
    });
});
