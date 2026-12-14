import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";

const css = readFileSync(resolve(__dirname, "../../../src/styles/work.css"), "utf8");

describe("Work side menu", () => {
    // jsdom has no layout, so this guards the rule; the journey measures the real rows. An implicit grid column grows
    // to the longest nowrap project name, which pushed the Inbox unread count under the page.
    it("keeps its column no wider than the menu", () => {
        expect(css).toMatch(/\[data-workiq-rail\] nav \{\s*grid-template-columns: minmax\(0, 1fr\);/);
    });
});
