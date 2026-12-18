import { describe, expect, it, vi } from "vitest";
import { WorkIqMedia } from "@modules/workiq/WorkIqMedia";

const steps = (result: "saved" | "unsaved" | "failed", ready = true) => ({
    ready: () => ready,
    store: vi.fn(async () => ({ id: "f-1" })),
    insert: vi.fn(async () => result),
    discard: vi.fn(async () => undefined),
});

describe("WorkIqMedia.upload (A13: a failed insert leaves no stray file behind)", () => {
    it("stores nothing when the editor is not ready", async () => {
        const o = steps("saved", false);
        expect(await WorkIqMedia.upload(o)).toBe("not-ready");
        expect(o.store).not.toHaveBeenCalled();
        expect(o.insert).not.toHaveBeenCalled();
    });

    it("discards the stored file when the editor refuses the insert", async () => {
        const o = steps("failed");
        expect(await WorkIqMedia.upload(o)).toBe("failed");
        expect(o.discard).toHaveBeenCalledWith({ id: "f-1" });
    });

    it("says the file was left behind when it cannot be discarded", async () => {
        const o = { ...steps("failed"), discard: async () => Promise.reject(new Error("offline")) };
        expect(await WorkIqMedia.upload(o)).toBe("left");
    });

    it("keeps the file once the document links it, saved or not yet", async () => {
        for (const result of ["saved", "unsaved"] as const) {
            const o = steps(result);
            expect(await WorkIqMedia.upload(o)).toBe(result);
            expect(o.discard).not.toHaveBeenCalled();
        }
    });
});

describe("WorkIqMedia.insertInto (a link that is in the document counts as inserted)", () => {
    it("does not fail when only the space after the link is refused", async () => {
        const execute = vi.fn(async (command: string) => {
            if (command == "text.insert") throw new Error("no");
        });
        await expect(
            WorkIqMedia.insertInto(
                { execute },
                {
                    kind: "audio",
                    name: "voice.wav",
                    fileId: "f-1",
                    poster: "",
                    caption: "",
                    origin: "https://app.example",
                    label: "Watch: %name%",
                },
            ),
        ).resolves.toEqual({ poster: false });
    });
});
