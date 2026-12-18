/**
 * Mermaid renders its input into a page as it converts it, so it never does that in the app's page: each conversion
 * gets a hidden frame whose Content-Security-Policy blocks other hosts, and only the resulting shapes come back.
 * If the frame can't load, nothing is rendered.
 */
export type Converted = { elements: any[]; files: Record<string, any> };

export const convertInFrame = (text: string, timeout = 60_000) =>
    new Promise<Converted>((done, fail) => {
        const frame = document.createElement("iframe");
        frame.setAttribute("sandbox", "allow-scripts allow-same-origin");
        frame.setAttribute("aria-hidden", "true");
        frame.tabIndex = -1;
        // off screen but laid out: Mermaid measures its text
        frame.style.cssText = "position:fixed;left:-10000px;top:0;width:1600px;height:900px;border:0;visibility:hidden";

        const finish = () => {
            window.clearTimeout(timer);
            window.removeEventListener("message", listen);
            frame.remove();
        };
        const listen = (e: MessageEvent) => {
            if (e.source !== frame.contentWindow || e.origin !== window.location.origin) return;
            if (e.data?.type == "vp-mermaid-ready")
                frame.contentWindow!.postMessage({ type: "vp-mermaid", text }, window.location.origin);
            if (e.data?.type != "vp-mermaid-done") return;
            finish();
            if (e.data.error) fail(new Error(e.data.error));
            else done({ elements: e.data.elements, files: e.data.files });
        };
        const timer = window.setTimeout(() => {
            finish();
            fail(new Error("The Mermaid renderer did not answer."));
        }, timeout);

        window.addEventListener("message", listen);
        frame.src = "/mermaid-frame.html";
        document.body.appendChild(frame);
    });
