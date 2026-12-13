import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";

const css = readFileSync(resolve(__dirname, "../../../src/styles/home.css"), "utf8");

describe("toast list on a phone", () => {
    // The desktop rule sets `bottom` with :not([data-toasts-corner]). If the phone rule is less specific, `bottom`
    // survives next to the phone's `top`, and the empty list covers the screen and swallows taps (e.g. on a number).
    it("undoes the desktop bottom offset with a selector at least as specific", () => {
        const desktop = "body:has(.HomePage [data-chat-input][data-input-sticky]) .PageCommons > ul:not([data-toasts-corner])";
        const phone = css.slice(css.indexOf("@media (max-width: 640px) {\n    body:has(.HomePage) .PageCommons > ul,"));
        const rule = phone.slice(0, phone.indexOf("& > li"));
        expect(rule).toContain(`${desktop} {`);
        expect(rule).toContain("bottom: auto;");
    });
});
