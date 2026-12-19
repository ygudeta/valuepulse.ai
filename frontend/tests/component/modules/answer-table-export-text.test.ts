import { describe, expect, it } from "vitest";
import { csv } from "@modules/aichats/AnswerActions";
import { xlsx } from "@elements/DataGrid/xlsx";

const IMG = "<img src=x onerror=window.__xss=1>";
const BOLD = "<b>bold</b>";

describe("answer exports carry the literal text of warehouse values", () => {
    it("csv holds the markup text as is, with no entities", () => {
        const out = csv({ columns: ["region", BOLD], rows: [[IMG, "1,234.50"]] });
        expect(out).toContain(IMG);
        expect(out).toContain(BOLD);
        expect(out).not.toContain("&lt;");
        expect(out).not.toContain("&amp;");
    });

    it("xlsx escapes the text once for XML (a reader shows the literal text), never twice", () => {
        const text = new TextDecoder().decode(xlsx("Answer", [["region", BOLD]], [{ cells: [IMG, 3] }]));
        // XML needs one level of escaping; opening the file shows <b>bold</b>
        expect(text).toContain("&lt;b&gt;bold&lt;/b&gt;");
        expect(text).toContain("&lt;img src=x onerror=window.__xss=1&gt;");
        expect(text).not.toContain("&amp;lt;");
        expect(text).not.toContain("<img");
    });
});
