import { describe, expect, it } from "vitest";
import { WorkIqMedia } from "@modules/workiq/WorkIqMedia";

describe("what a document takes as video or audio", () => {
    it("neither offers nor takes an MKV, although the viewer still tries to play one", () => {
        expect(WorkIqMedia.accept("video").split(",")).toEqual([".mp4", ".m4v", ".webm", ".mov"]);
        expect(WorkIqMedia.insertable("clip.MKV", "video")).toBe(false);
        expect(WorkIqMedia.kind("clip.mkv")).toBe("video");
    });

    it("takes a file only as its own kind", () => {
        expect(WorkIqMedia.insertable("clip.mp4", "video")).toBe(true);
        expect(WorkIqMedia.insertable("clip.mp4", "audio")).toBe(false);
        expect(WorkIqMedia.insertable("voice.wav", "audio")).toBe(true);
        expect(WorkIqMedia.insertable("notes.txt", "video")).toBe(false);
    });
});
