import { describe, expect, it } from "vitest";
import { WorkIqMedia } from "@modules/workiq/WorkIqMedia";

describe("WorkIqMedia", () => {
    it("tells pictures, video and audio apart by file name", () => {
        expect(WorkIqMedia.kind("journey.mp4")).toBe("video");
        expect(WorkIqMedia.kind("Journey.GIF")).toBe("image");
        expect(WorkIqMedia.kind("pic.svg")).toBe("image");
        expect(WorkIqMedia.kind("voice.m4a")).toBe("audio");
        expect(WorkIqMedia.kind("clip.mkv")).toBe("video");
    });
    it("leaves documents and unknown files alone", () => {
        expect(WorkIqMedia.kind("plan.docx")).toBeNull();
        expect(WorkIqMedia.kind("noext")).toBeNull();
        expect(WorkIqMedia.mime("plan.docx")).toBe("");
    });
    it("puts a video in a document as a poster picture plus a 'Watch: name' link to the file, never its bytes (what a Word export keeps)", () => {
        const plan = WorkIqMedia.docPlan("video", "journey.mp4", "f-1", "UE5H", "https://app.example", "Watch: %name%");
        expect(plan).toEqual([
            { command: "picture", data: "UE5H", alt: "journey.mp4" },
            { command: "link", url: "https://app.example/workiq/file/f-1", text: "Watch: journey.mp4" },
        ]);
    });
    it("still links a video whose poster could not be made, and links audio without a picture", () => {
        expect(WorkIqMedia.docPlan("video", "a.mp4", "f-2", "", "https://x", "Watch: %name%").map((s) => s.command)).toEqual(["link"]);
        expect(WorkIqMedia.docPlan("audio", "a.mp3", "f-3", "UE5H", "https://x", "Listen: %name%").map((s) => s.command)).toEqual(["link"]);
    });
    it("gives the type the browser is asked about", () => {
        expect(WorkIqMedia.mime("a.mp4")).toBe("video/mp4");
        expect(WorkIqMedia.mime("a.webm")).toBe("video/webm");
        expect(WorkIqMedia.mime("a.mp3")).toBe("audio/mpeg");
    });
});
