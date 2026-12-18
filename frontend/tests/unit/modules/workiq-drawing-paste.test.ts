import { describe, expect, it } from "vitest";
import {
    blockedSidebar,
    droppable,
    fetchesPictures,
    pasteAsText,
    unprefixIds,
} from "../../../src/modules/workiq/drawingScene";

describe("what is pasted onto a drawing", () => {
    it("keeps Mermaid as text, so the editor never renders it in the app's page", () => {
        const text = 'flowchart LR\n  A@{ "img": "https://imgkey.outside.invalid/y.png" } --> B';
        expect(pasteAsText({ text })).toBe(text);
    });

    it("keeps pasted shapes, without web pictures, links or embedded pages", () => {
        const data: any = {
            elements: [
                { id: "a", type: "rectangle", link: "https://outside.invalid" },
                { id: "b", type: "iframe" },
            ],
            files: {
                web: { dataURL: "https://outside.invalid/x.png" },
                own: { dataURL: "data:image/png;base64,AA==" },
            },
        };
        expect(pasteAsText(data)).toBeNull();
        expect(data.elements).toEqual([{ id: "a", type: "rectangle", link: null }]);
        expect(Object.keys(data.files)).toEqual(["own"]);
    });

    it("notices web content whose pictures the editor would download", () => {
        expect(fetchesPictures('<p>a<img src="https://outside.invalid/x.png"></p>')).toBe(true);
        expect(fetchesPictures('<img src="data:image/png;base64,AA=="><b>text</b>')).toBe(false);
        expect(fetchesPictures("")).toBe(false);
    });

    it("scans pasted HTML as text and counts any picture that isn't embedded data as one that would be fetched", () => {
        expect(fetchesPictures("<IMG SRC='//outside.invalid/x.png'>")).toBe(true);
        expect(fetchesPictures("<img/src=https://outside.invalid/x.png>")).toBe(true);
        expect(fetchesPictures('<img src="data:image/png;base64,AA==" srcset="https://outside.invalid/2x.png 2x">')).toBe(true);
        expect(fetchesPictures('<picture><source srcset="https://outside.invalid/x.webp"></picture>')).toBe(true);
        expect(fetchesPictures('<img src="&#104;ttps://outside.invalid/x.png">')).toBe(true);
        expect(fetchesPictures("<p>no pictures, just <b>text</b> about an img tag</p>")).toBe(false);
        // the HTML is never turned into a document: a script in it is just text to the scan
        expect(fetchesPictures('<script>document.title="ran"</script><img src="x" onerror="document.title=1">')).toBe(true);
    });

    it("accepts dropped photos, not files that can carry a drawing", () => {
        expect(droppable([{ type: "image/jpeg" }, { type: "image/webp" }])).toBe(true);
        for (const type of ["", "application/json", "image/png", "image/svg+xml"])
            expect(droppable([{ type }])).toBe(false);
    });

    it("leaves search in the sidebar and closes the public library", () => {
        expect(blockedSidebar({ openSidebar: { tab: "search" } })).toBe(false);
        expect(blockedSidebar({ openSidebar: { tab: "library" } })).toBe(true);
        expect(blockedSidebar({ openSidebar: null })).toBe(false);
    });
});

describe("element ids of a rendered Mermaid diagram", () => {
    it("lose the render's prefix, which the converter does not expect", () => {
        const svg = '<svg id="m-0"><g id="m-0-classId-Agent-0"/><g data-id="m-0-x" id="m-0-sg1"/></svg>';
        expect(unprefixIds(svg, "m-0")).toBe('<svg id="m-0"><g id="classId-Agent-0"/><g data-id="m-0-x" id="sg1"/></svg>');
    });
});
