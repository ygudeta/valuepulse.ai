import { expect, test } from "@playwright/test";

/**
 * The real converter, in the page that runs it (mermaid-frame.html): it needs a browser that can lay out SVG, so this
 * cannot be a unit test. Opened on its own, the page is its own parent, so it answers the messages sent here.
 */
const SUPPORTED: Record<string, { text: string; words: string[] }> = {
    flowchart: { text: "flowchart LR\n  A[Owner] --> B[Agent registry]", words: ["Owner", "Agent registry"] },
    subgraph: {
        text: "flowchart LR\n  subgraph Platform\n    A[Registry] --> B[Audit]\n  end\n  C[Owner] --> A",
        words: ["Platform", "Registry", "Audit", "Owner"],
    },
    sequence: { text: "sequenceDiagram\n  Owner->>Agent: Draw it\n  Agent-->>Owner: Done", words: ["Owner", "Agent", "Draw it"] },
    class: {
        text: "classDiagram\n  class Agent {\n    +String name\n    +draw()\n  }\n  Agent <|-- Meridian",
        words: ["Agent", "Meridian", "name", "draw"],
    },
};

for (const [type, { text, words }] of Object.entries(SUPPORTED)) {
    test(`a ${type} becomes editable shapes`, async ({ page }) => {
        await page.goto("/mermaid-frame.html", { waitUntil: "networkidle" });
        const reply: any = await page.evaluate(
            (mermaid) =>
                new Promise((done) => {
                    window.addEventListener("message", (e) => e.data?.type == "vp-mermaid-done" && done(e.data));
                    window.postMessage({ type: "vp-mermaid", text: mermaid }, window.location.origin);
                }),
            text,
        );
        expect(reply.error).toBeUndefined();
        // a diagram the converter gives up on comes back as one flat picture
        expect(reply.elements.filter((e: any) => e.type == "image")).toEqual([]);
        expect(reply.elements.length).toBeGreaterThan(1);
        const drawn = JSON.stringify(reply.elements);
        for (const word of words) expect(drawn).toContain(word);
    });
}
