import { afterEach, describe, expect, it, vi } from "vitest";
import { WorkIqMedia } from "@modules/workiq/WorkIqMedia";

/** MediaError codes: 1 aborted, 2 network, 3 decode, 4 source not supported (also what a refused request gives) */
describe("why a player failed", () => {
    afterEach(() => vi.unstubAllGlobals());

    const answers = (reply: () => Promise<{ ok: boolean }>) => {
        const fetch = vi.fn(reply);
        vi.stubGlobal("fetch", fetch);
        return fetch;
    };

    it("is a format problem only when the file itself does arrive", async () => {
        const fetch = answers(async () => ({ ok: true }));
        expect(await WorkIqMedia.failure(4, "/f/content")).toBe("format");
        expect(await WorkIqMedia.failure(3, "/f/content")).toBe("format");
        expect(fetch).toHaveBeenCalledWith("/f/content", expect.objectContaining({ credentials: "include" }));
    });

    it("is a loading problem when the file is refused or gone", async () => {
        answers(async () => ({ ok: false }));
        expect(await WorkIqMedia.failure(4, "/f/content")).toBe("load");
    });

    it("is a loading problem when the connection is down", async () => {
        answers(async () => {
            throw new TypeError("Failed to fetch");
        });
        expect(await WorkIqMedia.failure(4, "/f/content")).toBe("load");
        expect(await WorkIqMedia.failure(2, "/f/content")).toBe("load");
    });

    it("is nothing to report when the load was only stopped", async () => {
        answers(async () => ({ ok: true }));
        expect(await WorkIqMedia.failure(1, "/f/content")).toBeNull();
    });
});
