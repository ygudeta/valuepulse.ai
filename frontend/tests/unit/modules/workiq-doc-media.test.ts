import m from "mithril";
import { describe, expect, it } from "vitest";
import { DocMediaStrip } from "@modules/workiq/WorkIqMedia";

const render = (items: any[]) => {
    const host = document.createElement("div");
    m.render(host, m(DocMediaStrip, { items }));
    return host;
};

describe("DocMediaStrip (A13-A16: the players a document's links make)", () => {
    it("shows nothing when the document links to no media", () => {
        expect(render([]).querySelector("[data-doc-media]")).toBeNull();
    });

    it("gives a video and an audio file a player that reads the file's own URL (a reference, never copied bytes)", () => {
        const host = render([
            { id: "v-1", kind: "video", access: true, name: "factory-test-journey.mp4" },
            { id: "a-1", kind: "audio", access: true, name: "factory-test-voice.mp3" },
        ]);
        const video = host.querySelector("video")!;
        expect(video.hasAttribute("controls")).toBe(true);
        expect(video.getAttribute("src")).toMatch(/\/workiq\/files\/v-1\/content$/);
        expect(host.querySelector("audio")!.getAttribute("src")).toMatch(/\/workiq\/files\/a-1\/content$/);
        expect(host.querySelector("figcaption a")!.textContent).toBe("factory-test-journey.mp4");
    });

    it("shows a no-access placeholder, with no player and no request for the file, when the person may not play it", () => {
        const host = render([{ id: "v-2", kind: "video", access: false, name: null }]);
        expect(host.querySelector("[data-no-access]")).not.toBeNull();
        expect(host.querySelector("video, audio")).toBeNull();
        expect(host.innerHTML).not.toContain("v-2");
    });
});
