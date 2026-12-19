import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import m from "mithril";

/** A stand-in for the editor that, like Excalidraw, reports an empty canvas while it closes. */
const fake = vi.hoisted(() => ({ elements: [] as any[], version: 0, changed: () => {} }));
vi.mock("../../../src/modules/workiq/drawingEngine", () => ({
    checkMermaid: vi.fn(),
    mountEditor: vi.fn(async (_host: HTMLElement, options: { scene: any; changed: () => void }) => {
        fake.elements = [...options.scene.elements];
        fake.version = 1;
        fake.changed = options.changed;
        return {
            scene: () => ({ elements: [...fake.elements], appState: {}, files: {} }),
            version: () => fake.version,
            pictures: async () => ({}),
            drawMermaid: async () => {},
            theme: () => {},
            unmount: () => {
                fake.elements = [];
                fake.version = 0;
                options.changed();
            },
        };
    }),
}));

import { svgText } from "../../../src/modules/workiq/drawingScene";
import { convertInFrame } from "../../../src/modules/workiq/mermaidSandbox";
import { WorkIqDrawingView } from "../../../src/modules/workiq/WorkIqDrawing";
import { drawingApi } from "../../../src/modules/workiq/workiqDrawings";

const root = resolve(__dirname, "../../..");
/** The two texts that got past safeMermaid and made the browser call another host. */
const PAYLOADS = [
    'flowchart LR\n  A["<im<a>g src=https://rejoined.outside.invalid/x.png>"]',
    'flowchart LR\n  A@{ "img": "https://imgkey.outside.invalid/y.png" }',
];

describe("Mermaid is rendered where no other host can be reached", () => {
    const html = readFileSync(resolve(root, "mermaid-frame.html"), "utf8");
    const policy = Object.fromEntries(
        html
            .match(/http-equiv="Content-Security-Policy"\s+content="([^"]+)"/)![1]
            .split(";")
            .map((d) => d.trim().split(/\s+/))
            .map(([name, ...sources]) => [name, sources]),
    );

    it("has a policy that lets nothing in from outside, ahead of any script", () => {
        expect(policy["default-src"]).toEqual(["'none'"]);
        expect(policy["img-src"]).toEqual(["data:", "blob:"]);
        for (const sources of Object.values(policy) as string[][])
            for (const source of sources) expect(source).toMatch(/^('none'|'self'|'unsafe-inline'|data:|blob:)$/);
        expect(policy["script-src"]).toEqual(["'self'"]);
        expect(html.indexOf("Content-Security-Policy\"")).toBeLessThan(html.indexOf("<script"));
    });

    it("is the only place the converter runs, and is part of the build", () => {
        const source = (file: string) => readFileSync(resolve(root, "src/modules/workiq", file), "utf8");
        expect(source("drawingEngine.ts")).not.toContain("@excalidraw/mermaid-to-excalidraw");
        expect(source("drawingEngine.ts")).toContain("convertInFrame(");
        expect(source("mermaidFrame.ts")).toContain("@excalidraw/mermaid-to-excalidraw");
        expect(readFileSync(resolve(root, "vite.config.ts"), "utf8")).toContain("mermaid-frame.html");
    });

    it.each(PAYLOADS)("hands %s to a sandboxed frame and puts none of it in the app's page", async (text) => {
        const done = convertInFrame(text, 50).catch((e) => e.message);
        const frame = document.querySelector("iframe")!;
        expect(frame.getAttribute("src")).toBe("/mermaid-frame.html");
        expect(frame.getAttribute("sandbox")).toBe("allow-scripts allow-same-origin");
        expect(document.body.innerHTML).not.toContain("outside.invalid");
        // with no renderer there, it fails instead of rendering here
        expect(await done).toBe("The Mermaid renderer did not answer.");
        expect(document.querySelector("iframe")).toBeNull();
    });
});

describe("a drawing's SVG", () => {
    // happy-dom's own serialiser writes &nbsp;, unlike a browser's, so what a browser does with U+00A0 is checked in the
    // UI journey (.factory/journey.mjs); here: the XML serialiser is what writes the file
    it("is written by the XML serialiser, not as HTML", () => {
        const svg = document.createElementNS("http://www.w3.org/2000/svg", "svg");
        const xml = vi.spyOn(XMLSerializer.prototype, "serializeToString").mockReturnValue("<svg/>");
        expect(svgText(svg)).toBe("<svg/>");
        expect(xml).toHaveBeenCalledWith(svg);
        xml.mockRestore();
        const engine = readFileSync(resolve(root, "src/modules/workiq/drawingEngine.ts"), "utf8");
        expect(engine).toContain("svgText(svg)");
        expect(engine).not.toContain("outerHTML");
    });
});

describe("leaving a drawing at once after an edit", () => {
    const box = { id: "a", type: "rectangle" };
    let stored: any;
    let saves: any[];
    let host: HTMLElement;
    const file = { id: "d1", name: "Org chart", kind: "drawing", version: 1, role: "owner" } as any;
    const screen = () => ({ view: () => m(WorkIqDrawingView, { file, reload: async () => {} }) });
    const settle = async () => {
        for (let i = 0; i < 5; i++) {
            await vi.advanceTimersByTimeAsync(20);
            m.redraw.sync();
        }
    };

    beforeEach(() => {
        vi.useFakeTimers();
        stored = { id: "d1", name: "Org chart", version: 1, drawn: true, excalidraw: { elements: [box] } };
        saves = [];
        vi.spyOn(drawingApi, "get").mockImplementation(async () => structuredClone(stored));
        vi.spyOn(drawingApi, "save").mockImplementation(async (_id: string, body: any) => {
            await new Promise((done) => setTimeout(done, 500)); // a save takes a moment
            saves.push(body);
            stored = { ...stored, version: stored.version + 1, excalidraw: body.excalidraw };
            return structuredClone(stored);
        });
        host = document.body.appendChild(document.createElement("div"));
    });
    afterEach(() => {
        m.mount(host, null);
        host.remove();
        vi.useRealTimers();
        vi.restoreAllMocks();
    });

    it("stores the edit once, never an empty drawing, and shows it on reopening", async () => {
        m.mount(host, screen());
        await settle();
        fake.elements.push({ id: "note", type: "text" });
        fake.version++;
        fake.changed();

        m.mount(host, null); // back at once
        m.mount(host, screen()); // and open again while the save is still running
        await vi.advanceTimersByTimeAsync(5000);
        await settle();

        expect(saves.map((s) => s.excalidraw.elements.map((e: any) => e.id))).toEqual([["a", "note"]]);
        expect(fake.elements.map((e) => e.id)).toEqual(["a", "note"]);
    });
});
