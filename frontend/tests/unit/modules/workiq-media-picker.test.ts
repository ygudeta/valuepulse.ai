import { describe, expect, it } from "vitest";
import { WorkIqMedia } from "@modules/workiq/WorkIqMedia";

describe("Insert > Video or audio > Upload in a document", () => {
    it("offers only types that get a player", () => {
        for (const kind of ["video", "audio"] as const)
            for (const ext of WorkIqMedia.accept(kind).split(",")) expect(WorkIqMedia.kind("a" + ext)).toBe(kind);
        expect(WorkIqMedia.accept("audio")).not.toContain("flac");
        expect(WorkIqMedia.accept("video")).not.toContain("avi");
    });

    it("uploads next to the document only when this person can add files there, else to My files", async () => {
        expect(await WorkIqMedia.uploadFolder("f-1", async () => true)).toBe("f-1");
        expect(await WorkIqMedia.uploadFolder("f-1", async () => false)).toBeNull();
        expect(await WorkIqMedia.uploadFolder("f-1", async () => Promise.reject(new Error("404")))).toBeNull();
        expect(await WorkIqMedia.uploadFolder(null, async () => true)).toBeNull();
    });
});
