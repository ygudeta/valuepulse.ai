import { describe, expect, it, vi } from "vitest";
import { WorkIqMedia } from "@modules/workiq/WorkIqMedia";

const video = {
    kind: "video" as const,
    name: "journey.mp4",
    fileId: "f-1",
    poster: "UE5H",
    caption: "Release walkthrough",
    origin: "https://app.example",
    label: "Watch: %name%",
};

describe("WorkIqMedia.insertInto (A17: a video in a document carries a poster and a link)", () => {
    it("writes the captioned link, then the poster picture", async () => {
        const execute = vi.fn().mockResolvedValue(undefined);
        const result = await WorkIqMedia.insertInto({ execute }, video);
        expect(execute.mock.calls).toEqual([
            ["insert.link", { url: "https://app.example/workiq/file/f-1", text: "Watch: journey.mp4 — Release walkthrough" }],
            ["text.insert", { text: " " }],
            ["insert.picture", { data: "UE5H", alt: "journey.mp4" }],
        ]);
        expect(result.poster).toBe(true);
    });

    it("keeps the link and reports no poster when there is none or the editor refuses it", async () => {
        const execute = vi.fn().mockResolvedValue(undefined);
        expect((await WorkIqMedia.insertInto({ execute }, { ...video, poster: "" })).poster).toBe(false);
        expect(execute.mock.calls.map((c) => c[0])).toEqual(["insert.link", "text.insert"]);

        const refusing = vi.fn(async (command: string) => {
            if (command == "insert.picture") throw new Error("no");
        });
        expect((await WorkIqMedia.insertInto({ execute: refusing }, video)).poster).toBe(false);
    });

    it("fails when the link is refused, without adding a picture", async () => {
        const execute = vi.fn().mockRejectedValue(new Error("not ready"));
        await expect(WorkIqMedia.insertInto({ execute }, video)).rejects.toThrow("not ready");
        expect(execute).toHaveBeenCalledTimes(1);
    });
});

describe("WorkIqMedia.nativeCommand (presentations still embed the media itself)", () => {
    it("uses the editor's own command outside Word documents", () => {
        expect(WorkIqMedia.nativeCommand("deckcraft", "video")).toBe("insert.video");
        expect(WorkIqMedia.nativeCommand("deckcraft", "audio")).toBe("insert.audio");
        expect(WorkIqMedia.nativeCommand("wordcraft", "video")).toBeNull();
    });
});
