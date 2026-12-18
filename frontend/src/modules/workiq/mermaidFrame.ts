/**
 * Runs inside mermaid-frame.html only, under its Content-Security-Policy: turns Mermaid text into converter skeleton
 * elements and hands them back to the app. See mermaidSandbox.ts for the other side.
 */
import { parseMermaidToExcalidraw } from "@excalidraw/mermaid-to-excalidraw";
import mermaid from "mermaid";
import { unprefixIds } from "./drawingScene";

// without this, class diagrams and subgraphs fail to convert ("DOM Node ... not found", "SubGraph element not found")
const render = mermaid.render.bind(mermaid);
mermaid.render = async (id, text, container) => {
    const result = await render(id, text, container);
    return { ...result, svg: unprefixIds(result.svg, id) };
};

window.addEventListener("message", async (e) => {
    if (e.source !== window.parent || e.origin !== window.location.origin || e.data?.type != "vp-mermaid") return;
    const reply = (message: object) => window.parent.postMessage(message, window.location.origin);
    try {
        const result = await parseMermaidToExcalidraw(String(e.data.text));
        reply({ type: "vp-mermaid-done", elements: result.elements ?? [], files: result.files ?? {} });
    } catch (error: any) {
        reply({ type: "vp-mermaid-done", error: String(error?.message ?? error) });
    }
});
window.parent.postMessage({ type: "vp-mermaid-ready" }, window.location.origin);
